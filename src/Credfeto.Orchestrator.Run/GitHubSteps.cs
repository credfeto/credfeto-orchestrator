using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// main's steps after the run lock and the daily digest (slice 115 of ~122 of #252), in main's order and with its
// messages: the GitHub health gate (lib/github-health's github_health_gate), accepting the owner's pending repository
// invitations (lib/github's accept_owner_repo_invitations) and resolving the GitHub login (resolve_gh_me, with main's
// warning when it fails). Each read is the command bash ran, the tool run again as a process with the same arguments
// (IStartUpTools.ToolReadAsync), read as bash read it: through $(...) and the same tests. This process therefore starts
// no HTTP client, socket or timer of its own before run exec replaces it with oneshot.
public sealed class GitHubSteps
{
    private const int DIE_STATUS = 1;

    // github_health_gate's skip: main's exit 0
    private const int SKIPPED = 0;

    private const string ME_VARIABLE = "_GH_ME";

    private static readonly byte[] IdPattern = "^[0-9]+$"u8.ToArray();

    private static readonly byte[] RepositoryPattern = "^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$"u8.ToArray();

    private readonly IBashLog _log;
    private readonly IStartUpTools _tools;

    public GitHubSteps(IStartUpTools tools, IBashLog log)
    {
        this._tools = tools;
        this._log = log;
    }

    // Passed with the login (empty when it could not be resolved), or Stopped with the status the run ends with: 0 for
    // the gate's skipped tick, 1 when the gate died
    public async ValueTask<GitHubOutcome> RunAsync(
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        int? stopped = await this.HealthGateAsync(
            values: values,
            settings: settings,
            cancellationToken: cancellationToken
        );

        if (stopped is not null)
        {
            return GitHubOutcome.Stopped(stopped.Value);
        }

        await this.InvitationsAsync(values: values, settings: settings, cancellationToken: cancellationToken);

        byte[] login = await this.LoginAsync(values: values, settings: settings, cancellationToken: cancellationToken);

        return GitHubOutcome.Passed(login);
    }

    // github_health_gate: the tool's discovery github-gate answer, read with LC_ALL=C: nothing carries on, "skip <m>"
    // warns and ends the tick, "warn <m>" warns and carries on; no answer, more than one line or any other line dies
    private async ValueTask<int?> HealthGateAsync(
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        ToolAnswer answer = await this._tools.ToolReadAsync(
            arguments: GateArguments(values),
            values: values,
            settings: settings,
            cancellationToken: cancellationToken
        );

        if (answer.Status != 0)
        {
            return await this.GateDiesAsync(
                values: values,
                reason: " discovery github-gate gave no answer"u8.ToArray(),
                cancellationToken: cancellationToken
            );
        }

        byte[] text = CommandSubstitution.Text(answer.Output.Span);

        if (text.Length == 0)
        {
            return null;
        }

        if (Array.IndexOf(array: text, value: (byte)'\n') < 0)
        {
            if (text.AsSpan().StartsWith("skip "u8))
            {
                await this._log.WarnAsync(
                    message: text.AsMemory("skip "u8.Length),
                    cancellationToken: cancellationToken
                );

                return SKIPPED;
            }

            if (text.AsSpan().StartsWith("warn "u8))
            {
                await this._log.WarnAsync(
                    message: text.AsMemory("warn "u8.Length),
                    cancellationToken: cancellationToken
                );

                return null;
            }
        }

        return await this.GateDiesAsync(
            values: values,
            reason: " discovery github-gate printed a line oneshot does not apply"u8.ToArray(),
            cancellationToken: cancellationToken
        );
    }

    // github_health_gate's arguments: the status URL, then each list's items in order
    private static List<ReadOnlyMemory<byte>> GateArguments(StartUpValues values)
    {
        List<ReadOnlyMemory<byte>> arguments =
        [
            Bytes("discovery"),
            Bytes("github-gate"),
            Bytes("--url"),
            values.StatusUrl,
        ];
        AddEach(arguments: arguments, option: "--component", items: values.Components);
        AddEach(arguments: arguments, option: "--serious-impact", items: values.SeriousImpacts);
        AddEach(arguments: arguments, option: "--outage-status", items: values.OutageStatuses);

        return arguments;
    }

    private async ValueTask<int?> GateDiesAsync(
        StartUpValues values,
        byte[] reason,
        CancellationToken cancellationToken
    )
    {
        await this._log.DieAsync(
            cancellationToken: cancellationToken,
            message: new MessageBytes()
                .Add("Could not check GitHub's status: "u8)
                .Add(values.Command.Span)
                .Add(reason)
                .ToArray()
        );

        return DIE_STATUS;
    }

    // accept_owner_repo_invitations: nothing without an owner; each line of the tool's github repo-invitations
    // answer, read by `IFS=$'\t' read -r id repository expired` from a here-string, whose id and repository pass
    // bash's tests, then an expired invitation warned about once (its marker made with mkdir -p and touch, both quiet)
    // and any other accepted with gh. Nothing here stops the run.
    private async ValueTask InvitationsAsync(
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        if (values.Owner.Length == 0)
        {
            return;
        }

        byte[] owner = Encoding.UTF8.GetBytes(values.Owner);
        ToolAnswer answer = await this._tools.ToolReadAsync(
            arguments: [Bytes("github"), Bytes("repo-invitations"), Bytes("--owner"), owner],
            values: values,
            settings: settings,
            cancellationToken: cancellationToken
        );

        if (answer.Status != 0)
        {
            await this._log.WarnAsync(
                cancellationToken: cancellationToken,
                message: new MessageBytes()
                    .Add("Could not read the repository invitations for "u8)
                    .Add(owner)
                    .Add(" - trying again next tick"u8)
                    .ToArray()
            );

            return;
        }

        // bash's here-string: the answer and a newline, on the loop's stdin and so on the stdin of what it runs; when
        // it cannot be made bash runs no loop
        int input = this._tools.OpenHereString(
            content: [.. CommandSubstitution.Text(answer.Output.Span), (byte)'\n'],
            settings: settings
        );

        if (input < 0)
        {
            return;
        }

        try
        {
            await this.EachInvitationAsync(
                values: values,
                settings: settings,
                owner: owner,
                input: input,
                cancellationToken: cancellationToken
            );
        }
        finally
        {
            this._tools.CloseHereString(input);
        }
    }

    private async ValueTask EachInvitationAsync(
        StartUpValues values,
        EnvSettings settings,
        byte[] owner,
        int input,
        CancellationToken cancellationToken
    )
    {
        while (this._tools.ReadHereStringLine(input) is { } line)
        {
            InvitationFields fields = InvitationFields.Read(line);

            if (
                !this._tools.Matches(pattern: IdPattern, text: fields.Id.Span)
                || !this._tools.Matches(pattern: RepositoryPattern, text: fields.Repository.Span)
            )
            {
                continue;
            }

            await this.InvitationAsync(
                values: values,
                settings: settings,
                owner: owner,
                fields: fields,
                input: input,
                cancellationToken: cancellationToken
            );
        }
    }

    private async ValueTask InvitationAsync(
        StartUpValues values,
        EnvSettings settings,
        byte[] owner,
        InvitationFields fields,
        int input,
        CancellationToken cancellationToken
    )
    {
        if (fields.Expired.Span.SequenceEqual("true"u8))
        {
            await this.ExpiredAsync(
                values: values,
                settings: settings,
                owner: owner,
                fields: fields,
                input: input,
                cancellationToken: cancellationToken
            );

            return;
        }

        int status = await this._tools.CommandAsync(
            command: new(
                Name: "gh",
                Arguments:
                [
                    Bytes("api"),
                    Bytes("-X"),
                    Bytes("PATCH"),
                    Bytes(prefix: "user/repository_invitations/", rest: fields.Id.Span),
                ],
                DiscardOutput: true,
                Values: values,
                Settings: settings
            )
            {
                Input = input,
            },
            cancellationToken: cancellationToken
        );

        if (status == 0)
        {
            await this._log.InfoAsync(
                cancellationToken: cancellationToken,
                message: new MessageBytes().Add("✓ Accepted the invitation to "u8).Add(fields.Repository.Span).ToArray()
            );

            return;
        }

        await this._log.WarnAsync(
            cancellationToken: cancellationToken,
            message: new MessageBytes()
                .Add("Could not accept the invitation to "u8)
                .Add(fields.Repository.Span)
                .Add(" - trying again next tick"u8)
                .ToArray()
        );
    }

    // repo_invitation_expired_marker_file_path's marker: an existing regular file keeps it quiet; else the warning,
    // then mkdir -p "${marker%/*}" 2>/dev/null && touch "${marker}" 2>/dev/null
    private async ValueTask ExpiredAsync(
        StartUpValues values,
        EnvSettings settings,
        byte[] owner,
        InvitationFields fields,
        int input,
        CancellationToken cancellationToken
    )
    {
        byte[] marker = new MessageBytes()
            .Add(Encoding.UTF8.GetBytes(values.StateDirectory))
            .Add("/repo-invitations/"u8)
            .Add(owner)
            .Add("/"u8)
            .Add(fields.Id.Span)
            .Add(".expired-warned"u8)
            .ToArray();

        if (this._tools.IsRegularFile(Encoding.UTF8.GetString(marker)))
        {
            return;
        }

        await this._log.WarnAsync(
            cancellationToken: cancellationToken,
            message: new MessageBytes()
                .Add("The invitation to "u8)
                .Add(fields.Repository.Span)
                .Add(" has expired and cannot be accepted - ask the owner to send a new one"u8)
                .ToArray()
        );

        byte[] directory = marker.AsSpan(0, Array.LastIndexOf(array: marker, value: (byte)'/')).ToArray();
        int made = await this._tools.CommandAsync(
            command: new(
                Name: "mkdir",
                Arguments: [Bytes("-p"), directory],
                DiscardOutput: false,
                Values: values,
                Settings: settings
            )
            {
                Input = input,
            },
            cancellationToken: cancellationToken
        );

        if (made == 0)
        {
            _ = await this._tools.CommandAsync(
                command: new(
                    Name: "touch",
                    Arguments: [marker],
                    DiscardOutput: false,
                    Values: values,
                    Settings: settings
                )
                {
                    Input = input,
                },
                cancellationToken: cancellationToken
            );
        }
    }

    // resolve_gh_me, then main's warning when it fails: an _GH_ME bash was given is the login; else the tool's
    // github whoami up to GH_USER_RETRY_ATTEMPTS times, a non-empty answer the login, sleeping
    // GH_USER_RETRY_DELAY_SECS between tries when that is above 0
    private async ValueTask<byte[]> LoginAsync(
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        ReadOnlyMemory<byte>? given = this._tools.VariableBytes(ME_VARIABLE);

        if (given is { Length: > 0 } login)
        {
            return login.ToArray();
        }

        byte[] resolved = await this.ResolveLoginAsync(
            values: values,
            settings: settings,
            cancellationToken: cancellationToken
        );

        if (resolved.Length == 0)
        {
            await this._log.WarnAsync(
                message: "Fetching priorities without the user parameter"u8.ToArray(),
                cancellationToken: cancellationToken
            );
        }

        return resolved;
    }

    // resolve_gh_me's lookup once _GH_ME is empty (also read_work_queue's, slice 116 of ~122): the tool's github whoami
    // up to GH_USER_RETRY_ATTEMPTS times, a non-empty answer the login, sleeping GH_USER_RETRY_DELAY_SECS between tries
    // when that is above 0; else its warning and an empty login
    public async ValueTask<byte[]> ResolveLoginAsync(
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        int attempts = int.Parse(s: values.LoginAttempts, provider: CultureInfo.InvariantCulture);
        bool sleeps = int.Parse(s: values.LoginDelay, provider: CultureInfo.InvariantCulture) > 0;

        for (int attempt = 1; attempt <= attempts; ++attempt)
        {
            ToolAnswer answer = await this._tools.ToolReadAsync(
                arguments: [Bytes("github"), Bytes("whoami")],
                values: values,
                settings: settings,
                cancellationToken: cancellationToken
            );

            if (answer.Status == 0)
            {
                byte[] text = CommandSubstitution.Text(answer.Output.Span);

                if (text.Length > 0)
                {
                    // _GH_ME="${login}": exported to the tool, the commands run after this get it
                    this._tools.Assign(name: ME_VARIABLE, value: text);

                    return text;
                }
            }

            if (attempt < attempts && sleeps)
            {
                await this.SleepAsync(values: values, settings: settings, cancellationToken: cancellationToken);
            }
        }

        await this._log.WarnAsync(
            cancellationToken: cancellationToken,
            message: new MessageBytes()
                .Add("Failed to determine current GitHub user after "u8)
                .Add(Bytes(values.LoginAttempts))
                .Add(" attempt(s)"u8)
                .ToArray()
        );

        return [];
    }

    // sleep "${GH_USER_RETRY_DELAY_SECS}", found in PATH and run as bash ran it
    private async ValueTask SleepAsync(StartUpValues values, EnvSettings settings, CancellationToken cancellationToken)
    {
        _ = await this._tools.CommandAsync(
            command: new(
                Name: "sleep",
                Arguments: [Bytes(values.LoginDelay)],
                DiscardOutput: false,
                Values: values,
                Settings: settings
            )
            {
                AsIs = true,
            },
            cancellationToken: cancellationToken
        );
    }

    private static void AddEach(
        List<ReadOnlyMemory<byte>> arguments,
        string option,
        IReadOnlyList<ReadOnlyMemory<byte>> items
    )
    {
        foreach (ReadOnlyMemory<byte> item in items)
        {
            arguments.Add(Bytes(option));
            arguments.Add(item);
        }
    }

    private static byte[] Bytes(string text)
    {
        return Encoding.UTF8.GetBytes(text);
    }

    private static byte[] Bytes(string prefix, ReadOnlySpan<byte> rest)
    {
        return [.. Encoding.UTF8.GetBytes(prefix), .. rest];
    }
}
