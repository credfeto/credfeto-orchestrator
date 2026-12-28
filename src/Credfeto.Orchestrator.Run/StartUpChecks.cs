using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// The start-up checks oneshot's main ran after handing the tick to the tool (slice 110 of ~119 of #252), in main's
// order, with main's messages: check_required_tools, load_env_config's reading of .env (its warnings printed here, so
// the re-run applies the file without repeating them), the version line and (slice 111 of ~119) the stale-checkout
// check with its Discord notice (StaleCheckout), (slice 112 of ~120) the host checks (HostChecks) and (slice 113 of
// ~120) the cgroup leaf (CgroupLeaf) and the disk-space guard (DiskSpaceGuard), then (slice 114 of ~122) main's next
// steps, the run lock (RunLock) and the daily digest (DigestRollover), then (slice 115 of ~122) the GitHub health
// gate, the owner's repository invitations and the GitHub login (GitHubSteps), whose reads run the tool as a process,
// then (slice 116 of ~122) the work queue (WorkQueueStep).
// Each asks the same command bash asked, answered in this process, and reads the answer as bash read it: through
// $(...) and the same allow-lists. A check
// that would have died prints die's line and returns false; oneshot's EXIT trap then stops the ssh-agent
// (StopSshAgentAsync) and the run ends with status 1, as bash's exit did; the disk-space guard's skipped tick ends it
// with status 0 the same way.
public sealed class StartUpChecks
{
    private const int DIE_STATUS = 1;

    private const string CGROUP_PARENT = "PODMAN_CGROUP_PARENT";

    private static readonly byte[][] MissingTools =
    [
        .. new[]
        {
            "curl",
            "jq",
            "podman",
            "gh",
            "git",
            "awk",
            "grep",
            "flock",
            "timeout",
            "sha256sum or shasum",
        }.Select(static tool => Encoding.ASCII.GetBytes("missing " + tool)),
    ];

    // _apply_env_config_line's allow-lists
    private static readonly byte[][] SetNames =
    [
        .. new[]
        {
            "DISCORD_WEBHOOK_URL",
            "DISCORD_WEBHOOK_URL_BLOCKED",
            "DISCORD_WEBHOOK_URL_BLOCKED_ISSUE",
            "DISCORD_WEBHOOK_URL_BLOCKED_PR",
            "DISCORD_WEBHOOK_URL_AWAITING_APPROVAL",
            "DISCORD_WEBHOOK_URL_PERMISSIONS",
            "DISCORD_WEBHOOK_URL_SLOW_PULL",
            "GIT_USER_NAME",
            "GIT_USER_EMAIL",
            "GIT_SIGNING_KEY",
            "WHITELISTED_USERS",
            "TRUSTED_APPS",
            "CI_CHECK_TIMEOUT_MINUTES",
            "KB_MCP_TOKEN",
            "ORCHESTRATOR_CONTAINER_MEMORY",
            "ORCHESTRATOR_CONTAINER_MEMORY_RESERVE_MB",
            "ORCHESTRATOR_SKIP_REPOS",
        }.Select(Encoding.ASCII.GetBytes),
    ];

    private static readonly byte[][] ExportNames =
    [
        .. new[] { "GH_HOST", "GH_ENTERPRISE_TOKEN", "GH_TOKEN" }.Select(Encoding.ASCII.GetBytes),
    ];

    private readonly CgroupLeaf _cgroup;
    private readonly DigestRollover _digest;
    private readonly DiskSpaceGuard _disk;
    private readonly GitHubSteps _gitHub;
    private readonly HostChecks _host;
    private readonly IBashLog _log;
    private readonly RunLock _runLock;
    private readonly StaleCheckout _stale;
    private readonly IStartUpTools _tools;
    private readonly WorkQueueStep _workQueue;

    public StartUpChecks(IStartUpTools tools, IBashLog log)
    {
        this._tools = tools;
        this._log = log;
        this._stale = new(tools: tools, log: log);
        this._host = new(tools: tools, log: log);
        this._cgroup = new(tools: tools, log: log);
        this._disk = new(tools: tools, log: log);
        this._runLock = new(tools: tools, log: log);
        this._digest = new(tools: tools, log: log);
        this._gitHub = new(tools: tools, log: log);
        this._workQueue = new(tools: tools, log: log, gitHub: this._gitHub);
    }

    public static int StopStatus => DIE_STATUS;

    // run check's refusal for a process whose start-up checks bash must run (CgroupLeaf.Refusal), or null
    public string? Refusal()
    {
        return this._cgroup.Refusal();
    }

    // Why the tool cannot take the run lock and run the daily digest as bash would (RunLock.Refusal), or null: run check
    // refuses then, and run exec leaves both to the oneshot it runs
    public string? LockRefusal(StartUpValues values)
    {
        return this._runLock.Refusal(values);
    }

    // Passed, with the cgroup parent, when every check passed and the version line was printed; Stopped when one
    // stopped the run, having said why
    public ValueTask<StartUpOutcome> RunAsync(StartUpValues values, CancellationToken cancellationToken)
    {
        return this.RunAsync(values: values, tick: false, cancellationToken: cancellationToken);
    }

    // The same checks for the tool's run tick (slice 128 of 128 of #252), which nothing follows: the run lock and the
    // daily digest are always the tool's (a lock file that cannot be opened dies), and the outcome carries the .env's
    // settings and the work queue's answer
    public ValueTask<StartUpOutcome> RunTickAsync(StartUpValues values, CancellationToken cancellationToken)
    {
        return this.RunAsync(values: values, tick: true, cancellationToken: cancellationToken);
    }

    private async ValueTask<StartUpOutcome> RunAsync(
        StartUpValues values,
        bool tick,
        CancellationToken cancellationToken
    )
    {
        if (!await this.RequiredToolsAsync(values: values, cancellationToken: cancellationToken))
        {
            return StartUpOutcome.Stopped(DIE_STATUS);
        }

        EnvSettings? settings = await this.EnvAsync(values: values, cancellationToken: cancellationToken);

        if (settings is null)
        {
            return StartUpOutcome.Stopped(DIE_STATUS);
        }

        byte[] checkoutSha = await this.VersionAsync(
            values: values,
            settings: settings,
            cancellationToken: cancellationToken
        );

        bool passed =
            await this._stale.RunAsync(
                values: values,
                settings: settings,
                checkoutSha: checkoutSha,
                cancellationToken: cancellationToken
            ) && await this._host.RunAsync(values: values, settings: settings, cancellationToken: cancellationToken);

        if (!passed)
        {
            return StartUpOutcome.Stopped(DIE_STATUS);
        }

        byte[] cgroupParent = await this._cgroup.RunAsync(cancellationToken);

        // PODMAN_CGROUP_PARENT="${svcgroup}" (lib/globals emptied it first): exported, the notice's curl and the
        // ssh-agent stop after it see it, as bash's children did
        this._tools.Assign(name: CGROUP_PARENT, value: cgroupParent);
        int? stopped = await this._disk.RunAsync(
            values: values,
            settings: settings,
            cancellationToken: cancellationToken
        );

        if (stopped is not null)
        {
            return StartUpOutcome.Stopped(stopped.Value);
        }

        StartUpOutcome outcome = await this.LockAndDigestAsync(
            values: values,
            settings: settings,
            cgroupParent: cgroupParent,
            tick: tick,
            cancellationToken: cancellationToken
        );

        return outcome with
        {
            Settings = settings,
        };
    }

    // main's run lock and daily digest (slice 114 of ~122), unless they must be left to bash, then the GitHub steps
    // after them (slice 115 of ~122) and the work queue (slice 116 of ~122), whose login and answer run exec hands on
    private async ValueTask<StartUpOutcome> LockAndDigestAsync(
        StartUpValues values,
        EnvSettings settings,
        ReadOnlyMemory<byte> cgroupParent,
        bool tick,
        CancellationToken cancellationToken
    )
    {
        if (!tick && this._runLock.Refusal(values) is not null)
        {
            return StartUpOutcome.Passed(cgroupParent: cgroupParent, locked: false);
        }

        int? held = await this._runLock.RunAsync(values: values, cancellationToken: cancellationToken);

        if (held == RunLock.LeftToBash)
        {
            return tick
                ? await this.LockFileDiesAsync(values: values, cancellationToken: cancellationToken)
                : StartUpOutcome.Passed(cgroupParent: cgroupParent, locked: false);
        }

        if (held is not null)
        {
            return StartUpOutcome.Stopped(held.Value);
        }

        await this._digest.RunAsync(values: values, settings: settings, cancellationToken: cancellationToken);

        GitHubOutcome gitHub = await this._gitHub.RunAsync(
            values: values,
            settings: settings,
            cancellationToken: cancellationToken
        );

        if (gitHub.StopStatus is { } stopped)
        {
            return StartUpOutcome.Stopped(stopped);
        }

        WorkQueueOutcome queue = await this._workQueue.RunAsync(
            values: values,
            settings: settings,
            login: gitHub.Login,
            cancellationToken: cancellationToken
        );

        return queue.StopStatus is { } ended
            ? StartUpOutcome.Stopped(ended)
            : StartUpOutcome.Passed(cgroupParent: cgroupParent, locked: true) with
            {
                Login = queue.Login,
                WorkQueue = queue.Descriptor,
                ItemCount = queue.ItemCount,
                WorkQueueAnswer = queue.Answer,
            };
    }

    // The tick's run lock file could not be opened: there is no bash to leave it to
    private async ValueTask<StartUpOutcome> LockFileDiesAsync(StartUpValues values, CancellationToken cancellationToken)
    {
        string owner = values.Owner.Length == 0 ? "_global" : values.Owner;
        await this._log.DieAsync(
            message: Encoding.UTF8.GetBytes(
                "Failed to open the run lock file " + values.StateDirectory + "/locks/" + owner + ".lock"
            ),
            cancellationToken: cancellationToken
        );

        return StartUpOutcome.Stopped(DIE_STATUS);
    }

    // stop_ssh_agent, the EXIT trap: nothing without a socket; a stop that fails is warned about, never fatal
    public async ValueTask StopSshAgentAsync(StartUpValues values, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(values.SshAuthSock))
        {
            return;
        }

        int status = await this._tools.StopSshAgentAsync(
            socket: values.SshAuthSock,
            user: values.User,
            cancellationToken: cancellationToken
        );

        if (status != 0)
        {
            await this._log.WarnAsync(
                cancellationToken: cancellationToken,
                message: new MessageBytes()
                    .Add(values.Command.Span)
                    .Add(" agent stop-ssh-agent failed (exit "u8)
                    .Add(Number(status))
                    .Add("); leaving the agent running"u8)
                    .ToArray()
            );
        }
    }

    // check_required_tools
    private async ValueTask<bool> RequiredToolsAsync(StartUpValues values, CancellationToken cancellationToken)
    {
        List<string> arguments = ["config", "required-tools"];

        if (values.Path is not null)
        {
            arguments.AddRange(["--path", values.Path]);
        }

        if (values.Home is not null)
        {
            arguments.AddRange(["--home", values.Home]);
        }

        ToolAnswer answer = await this._tools.ConfigAsync(arguments: arguments, cancellationToken: cancellationToken);

        if (answer.Status != 0)
        {
            return await this.DieAsync(
                cancellationToken: cancellationToken,
                message: new MessageBytes()
                    .Add("Could not check the required tools: "u8)
                    .Add(values.Command.Span)
                    .Add(" config required-tools gave no answer"u8)
                    .ToArray()
            );
        }

        byte[] text = CommandSubstitution.Text(answer.Output.Span);

        if (text.Length == 0)
        {
            return true;
        }

        if (MissingTools.Any(missing => missing.AsSpan().SequenceEqual(text)))
        {
            return await this.DieAsync(
                cancellationToken: cancellationToken,
                message: new MessageBytes()
                    .Add("Required tool not found: "u8)
                    .Add(text.AsSpan("missing "u8.Length))
                    .ToArray()
            );
        }

        return await this.DieAsync(
            cancellationToken: cancellationToken,
            message: new MessageBytes()
                .Add("Could not check the required tools: "u8)
                .Add(values.Command.Span)
                .Add(" config required-tools printed a line oneshot does not apply"u8)
                .ToArray()
        );
    }

    // load_env_config's reading of the file: the warnings it prints and the lines it would refuse; the settings the
    // later checks use, or null when it stopped the run
    private async ValueTask<EnvSettings?> EnvAsync(StartUpValues values, CancellationToken cancellationToken)
    {
        ToolAnswer answer = await this._tools.ConfigAsync(
            arguments: ["config", "env"],
            cancellationToken: cancellationToken
        );

        if (answer.Status != 0)
        {
            await this.DieAsync(
                cancellationToken: cancellationToken,
                message: new MessageBytes()
                    .Add("Could not read "u8)
                    .Add(values.EnvFile.Span)
                    .Add(": "u8)
                    .Add(values.Command.Span)
                    .Add(" config env gave no answer"u8)
                    .ToArray()
            );

            return null;
        }

        byte[] text = CommandSubstitution.Text(answer.Output.Span);

        if (text.Length == 0)
        {
            return EnvSettings.None;
        }

        EnvReader reader = new();

        foreach (ReadOnlyMemory<byte> line in Lines(text))
        {
            if (!await this.AppliesAsync(line: line, reader: reader, cancellationToken: cancellationToken))
            {
                await this.DieAsync(
                    cancellationToken: cancellationToken,
                    message: new MessageBytes()
                        .Add("Could not read "u8)
                        .Add(values.EnvFile.Span)
                        .Add(": "u8)
                        .Add(values.Command.Span)
                        .Add(" config env printed a line oneshot does not apply"u8)
                        .ToArray()
                );

                return null;
            }
        }

        return reader.Settings();
    }

    // The lines `while IFS= read -r line; do ...; done <<< "${answer}"` reads: the here-string adds the newline that
    // ends the last one
    internal static List<ReadOnlyMemory<byte>> Lines(byte[] text)
    {
        List<ReadOnlyMemory<byte>> lines = [];
        int start = 0;

        int end = Array.IndexOf(array: text, value: (byte)'\n');

        while (end >= 0)
        {
            lines.Add(text.AsMemory(start: start, length: end - start));
            start = end + 1;
            end = Array.IndexOf(array: text, value: (byte)'\n', startIndex: start);
        }

        lines.Add(text.AsMemory(start));

        return lines;
    }

    // _apply_env_config_line, byte by byte (it runs with LC_ALL=C): a warn line is warned about here; a set or export
    // line must name one of its settings and hold an "=", and reader keeps what the later checks use
    private async ValueTask<bool> AppliesAsync(
        ReadOnlyMemory<byte> line,
        EnvReader reader,
        CancellationToken cancellationToken
    )
    {
        if (line.Span.StartsWith("warn "u8))
        {
            await this._log.WarnAsync(message: line["warn "u8.Length..], cancellationToken: cancellationToken);

            return true;
        }

        if (line.Span.StartsWith("set "u8))
        {
            ReadOnlyMemory<byte> rest = line["set "u8.Length..];

            return IsAssignment(rest: rest.Span, names: SetNames) && reader.Set(rest);
        }

        if (!line.Span.StartsWith("export "u8))
        {
            return false;
        }

        ReadOnlyMemory<byte> exported = line["export "u8.Length..];

        return IsAssignment(rest: exported.Span, names: ExportNames) && reader.Export(exported);
    }

    // ${line%%=*} names one of names, and the line is not that name alone
    private static bool IsAssignment(ReadOnlySpan<byte> rest, byte[][] names)
    {
        int equals = rest.IndexOf((byte)'=');
        ReadOnlySpan<byte> name = equals < 0 ? rest : rest[..equals];

        foreach (byte[] allowed in names)
        {
            if (allowed.AsSpan().SequenceEqual(name))
            {
                return equals >= 0;
            }
        }

        return false;
    }

    // main's version line: the code that runs and, in a pinned re-run, the checkout the unit updates; returns
    // checkout_sha, the checkout's short commit (the code's when they are the same directory)
    private async ValueTask<byte[]> VersionAsync(
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        byte[] head = await this.ShortHeadAsync(
            directory: values.OneshotDirectory,
            values: values,
            settings: settings,
            cancellationToken: cancellationToken
        );

        // [ "${ORCHESTRATOR_CHECKOUT_DIR}" != "${ONESHOT_DIR}" ] compares the bytes
        if (values.CheckoutDirectoryBytes.Span.SequenceEqual(values.OneshotDirectoryBytes.Span))
        {
            await this._log.InfoAsync(
                message: new MessageBytes().Add("oneshot version: "u8).Add(head).ToArray(),
                cancellationToken: cancellationToken
            );

            return head;
        }

        byte[] checkout = await this.ShortHeadAsync(
            directory: values.CheckoutDirectory,
            values: values,
            settings: settings,
            cancellationToken: cancellationToken
        );
        await this._log.InfoAsync(
            cancellationToken: cancellationToken,
            message: new MessageBytes()
                .Add("oneshot version: "u8)
                .Add(head)
                .Add(" (pinned to the installed tool's commit; the checkout "u8)
                .Add(values.CheckoutDirectoryBytes.Span)
                .Add(" is at "u8)
                .Add(checkout)
                .Add(")"u8)
                .ToArray()
        );

        return checkout;
    }

    // $(git -C <directory> rev-parse --short HEAD 2>/dev/null || printf 'unknown')
    private async ValueTask<byte[]> ShortHeadAsync(
        string directory,
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        ToolAnswer answer = await this._tools.GitAsync(
            repository: directory,
            arguments: ["rev-parse", "--short", "HEAD"],
            values: values,
            settings: settings,
            cancellationToken: cancellationToken
        );

        return answer.Status == 0
            ? CommandSubstitution.Text(answer.Output.Span)
            : CommandSubstitution.Text([.. answer.Output.Span, .. "unknown"u8]);
    }

    private async ValueTask<bool> DieAsync(byte[] message, CancellationToken cancellationToken)
    {
        await this._log.DieAsync(message: message, cancellationToken: cancellationToken);

        return false;
    }

    private static byte[] Number(int value)
    {
        return Encoding.ASCII.GetBytes(value.ToString(CultureInfo.InvariantCulture));
    }
}
