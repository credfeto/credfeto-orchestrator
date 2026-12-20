using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// The start-up checks main ran after the stale-checkout check (slice 112 of ~120 of #252), in its order and with its
// messages: validate_config (the tool's config validate, its error and hint lines printed as bash printed them), the
// signing key check (gpg --list-secret-keys of GIT_SIGNING_KEY) and preload_ssh_keys (the agent's keys asked over the
// ssh-agent protocol, the host-health Discord notices, ssh-add -q). A check that died prints die's line and returns
// false; one whose notice found a recorded time bash's arithmetic failed on returns false having warned, since that
// ended main without die's line.
public sealed class HostChecks
{
    private const string GPG = "gpg";

    private const string SSH_ADD = "ssh-add";

    private const string HOST_HEALTH = "host-health";

    // ssh-add -l's status for an agent nothing answers at (the tool's 4 is bash's 2), and the one bash gave no answer
    private const int UNREACHABLE = 4;

    private const int NO_ANSWER = 3;

    private readonly IBashLog _log;
    private readonly DedupNotice _notice;
    private readonly IStartUpTools _tools;

    public HostChecks(IStartUpTools tools, IBashLog log)
    {
        this._tools = tools;
        this._log = log;
        this._notice = new(tools: tools, log: log);
    }

    public async ValueTask<bool> RunAsync(
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        return await this.ValidateAsync(values: values, settings: settings, cancellationToken: cancellationToken)
            && await this.SigningKeyAsync(values: values, settings: settings, cancellationToken: cancellationToken)
            && await this.PreloadAsync(values: values, settings: settings, cancellationToken: cancellationToken);
    }

    // validate_config: one "error" line per problem, each optionally followed by "hint" lines, read with LC_ALL=C
    private async ValueTask<bool> ValidateAsync(
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        ToolAnswer answer = await this._tools.ConfigAsync(
            arguments: this.ValidateArguments(values: values, settings: settings),
            cancellationToken: cancellationToken
        );

        if (answer.Status != 0)
        {
            return await this.DieAsync(
                cancellationToken: cancellationToken,
                message: ValidateMessage(values: values, end: " config validate gave no answer"u8)
            );
        }

        byte[] text = CommandSubstitution.Text(answer.Output.Span);
        int errors = 0;

        if (text.Length > 0)
        {
            foreach (ReadOnlyMemory<byte> line in StartUpChecks.Lines(text))
            {
                int? printed = await this.ValidationLineAsync(line: line, errors: errors, cancellationToken);

                if (printed is null)
                {
                    return await this.DieAsync(
                        cancellationToken: cancellationToken,
                        message: ValidateMessage(
                            values: values,
                            end: " config validate printed a line oneshot does not apply"u8
                        )
                    );
                }

                errors += printed.Value;
            }
        }

        return errors == 0
            || await this.DieAsync(
                message: "Config validation failed — fix the above and re-run"u8.ToArray(),
                cancellationToken: cancellationToken
            );
    }

    // 1 for an error line, 0 for a hint after one, null for any other line (both printed as bash's printf did)
    private async ValueTask<int?> ValidationLineAsync(
        ReadOnlyMemory<byte> line,
        int errors,
        CancellationToken cancellationToken
    )
    {
        if (line.Span.StartsWith("error "u8))
        {
            await this._log.ErrorTextAsync(
                text: new MessageBytes().Add("\n✗ "u8).Add(line.Span["error "u8.Length..]).Add("\n"u8).ToArray(),
                cancellationToken: cancellationToken
            );

            return 1;
        }

        if (line.Span.StartsWith("hint "u8) && errors > 0)
        {
            await this._log.ErrorTextAsync(
                text: new MessageBytes().Add("  "u8).Add(line.Span["hint "u8.Length..]).Add("\n"u8).ToArray(),
                cancellationToken: cancellationToken
            );

            return 0;
        }

        return null;
    }

    private List<string> ValidateArguments(StartUpValues values, EnvSettings settings)
    {
        List<string> arguments =
        [
            "config",
            "validate",
            "--config-dir",
            values.ConfigDirectory,
            "--uid",
            this._tools.EffectiveUserId().ToString(CultureInfo.InvariantCulture),
        ];

        if (values.Owner.Length > 0)
        {
            arguments.AddRange(["--owner", values.Owner]);
        }

        foreach (string name in new[] { "GIT_USER_NAME", "GIT_USER_EMAIL", "GIT_SIGNING_KEY" })
        {
            if (settings.Setting(name).IsEmpty)
            {
                arguments.AddRange(["--missing", name]);
            }
        }

        if (
            !this.Value(name: "GH_HOST", settings: settings).IsEmpty
            && !this.Value(name: "GH_ENTERPRISE_TOKEN", settings: settings).IsEmpty
        )
        {
            arguments.Add("--gh-proxy");
        }

        return arguments;
    }

    // A variable bash had then: the last .env export of it, else the one in the environment it gave the tool
    private ReadOnlyMemory<byte> Value(string name, EnvSettings settings)
    {
        EnvExport? export = settings.Exports.LastOrDefault(e => StringComparer.Ordinal.Equals(x: e.Name, y: name));

        return export is not null ? export.Value : Encoding.UTF8.GetBytes(this._tools.Variable(name) ?? string.Empty);
    }

    private static byte[] ValidateMessage(StartUpValues values, ReadOnlySpan<byte> end)
    {
        return new MessageBytes()
            .Add("Could not validate the config in "u8)
            .Add(values.ConfigDirectoryBytes.Span)
            .Add(": "u8)
            .Add(values.Command.Span)
            .Add(end)
            .ToArray();
    }

    // main's signing key check: with GIT_SIGNING_KEY set, gpg --batch --no-tty --list-secret-keys of it, both outputs
    // thrown away
    private async ValueTask<bool> SigningKeyAsync(
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        ReadOnlyMemory<byte> key = settings.Setting("GIT_SIGNING_KEY");

        if (key.IsEmpty)
        {
            return true;
        }

        int status = await this._tools.CommandAsync(
            command: new(
                Name: GPG,
                Arguments: ["--batch"u8.ToArray(), "--no-tty"u8.ToArray(), "--list-secret-keys"u8.ToArray(), key],
                DiscardOutput: true,
                Values: values,
                Settings: settings
            ),
            cancellationToken: cancellationToken
        );

        return status == 0
            || await this.DieAsync(
                cancellationToken: cancellationToken,
                message: new MessageBytes()
                    .Add("Signing key "u8)
                    .Add(key.Span)
                    .Add(" is set in .env but not found in the GPG keyring — import it with "u8)
                    .Add("'gpg --import <key-file>'"u8)
                    .ToArray()
            );
    }

    // preload_ssh_keys: nothing without a socket at SSH_AUTH_SOCK; an agent that holds a key is left alone
    private async ValueTask<bool> PreloadAsync(
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        ReadOnlyMemory<byte>? socket = values.SshAuthSockBytes;

        if (socket is null || !this._tools.IsSocket(socket.Value))
        {
            return true;
        }

        int state = await this.KeyStateAsync(values: values, socket: socket.Value, cancellationToken);

        return state switch
        {
            0 => true,
            1 => await this.AddKeysAsync(values: values, settings: settings, socket: socket.Value, cancellationToken),
            2 => await this.HostHealthDieAsync(
                values: values,
                settings: settings,
                key: "ssh_agent_down",
                notice: new MessageBytes()
                    .Add("Cannot preload SSH keys: the agent at `"u8)
                    .Add(socket.Value.Span)
                    .Add("` is unreachable — the socket exists but nothing is listening on it."u8)
                    .ToArray(),
                die: new MessageBytes()
                    .Add("ssh-add: cannot connect to the agent at "u8)
                    .Add(socket.Value.Span)
                    .Add(" — the socket exists but nothing is listening on it"u8)
                    .ToArray(),
                cancellationToken: cancellationToken
            ),
            _ => await this.HostHealthDieAsync(
                values: values,
                settings: settings,
                key: "ssh_agent_unknown",
                notice: new MessageBytes()
                    .Add("Cannot preload SSH keys: the keys of the agent at `"u8)
                    .Add(socket.Value.Span)
                    .Add("` could not be checked — `"u8)
                    .Add(values.Command.Span)
                    .Add(" agent ssh-key-state` gave no answer (its exit status is in the run's log)."u8)
                    .ToArray(),
                die: new MessageBytes()
                    .Add("Cannot tell whether the agent at "u8)
                    .Add(socket.Value.Span)
                    .Add(" holds a key — "u8)
                    .Add(values.Command.Span)
                    .Add(" agent ssh-key-state gave no answer"u8)
                    .ToArray(),
                cancellationToken: cancellationToken
            ),
        };
    }

    // ssh_agent_key_state: ssh-add -l's status, 0, 1 or 2; 3, having warned, when the tool gave no answer
    private async ValueTask<int> KeyStateAsync(
        StartUpValues values,
        ReadOnlyMemory<byte> socket,
        CancellationToken cancellationToken
    )
    {
        int status = await this._tools.SshKeyStateAsync(socket: socket, cancellationToken: cancellationToken);

        switch (status)
        {
            case 0 or 1:
                return status;
            case UNREACHABLE:
                return 2;
        }

        await this._log.WarnAsync(
            cancellationToken: cancellationToken,
            message: new MessageBytes()
                .Add(values.Command.Span)
                .Add(" agent ssh-key-state failed (exit "u8)
                .Add(Encoding.ASCII.GetBytes(status.ToString(CultureInfo.InvariantCulture)))
                .Add("); cannot tell whether the agent holds a key"u8)
                .ToArray()
        );

        return NO_ANSWER;
    }

    // ssh-add -q 2>/dev/null, its stdout this process's
    private async ValueTask<bool> AddKeysAsync(
        StartUpValues values,
        EnvSettings settings,
        ReadOnlyMemory<byte> socket,
        CancellationToken cancellationToken
    )
    {
        int status = await this._tools.CommandAsync(
            command: new(
                Name: SSH_ADD,
                Arguments: ["-q"u8.ToArray()],
                DiscardOutput: false,
                Values: values,
                Settings: settings
            ),
            cancellationToken: cancellationToken
        );

        return status == 0
            || await this.HostHealthDieAsync(
                values: values,
                settings: settings,
                key: "ssh_agent_no_keys",
                notice: new MessageBytes()
                    .Add("Cannot preload SSH keys: no SSH keys could be loaded into the agent at `"u8)
                    .Add(socket.Span)
                    .Add("` — import a key with 'ssh-add <key-file>' on the host."u8)
                    .ToArray(),
                die: "ssh-add: no SSH keys could be loaded — import a key with 'ssh-add <key-file>'"u8.ToArray(),
                cancellationToken: cancellationToken
            );
    }

    // notify_discord_host_health <key> <message>, then die: false either way
    private async ValueTask<bool> HostHealthDieAsync(
        StartUpValues values,
        EnvSettings settings,
        string key,
        byte[] notice,
        byte[] die,
        CancellationToken cancellationToken
    )
    {
        NoticeDecision decision = await this._notice.SendAsync(
            request: new(
                Values: values,
                Settings: settings,
                StateFile: DedupNotice.StateFile(values: values, key: "host_health_" + key, owner: string.Empty),
                Kind: HOST_HEALTH,
                Name: "host health",
                Options:
                [
                    "--title"u8.ToArray(),
                    Encoding.ASCII.GetBytes("Host Health: " + key),
                    "--message"u8.ToArray(),
                    notice,
                ]
            ),
            cancellationToken: cancellationToken
        );

        return decision != NoticeDecision.Ended && await this.DieAsync(message: die, cancellationToken);
    }

    private async ValueTask<bool> DieAsync(byte[] message, CancellationToken cancellationToken)
    {
        await this._log.DieAsync(message: message, cancellationToken: cancellationToken);

        return false;
    }
}
