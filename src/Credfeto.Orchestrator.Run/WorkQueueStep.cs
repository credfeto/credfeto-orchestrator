using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// main's next step after the login (slice 116 of ~122 of #252): the work queue, in main's order and with its messages.
// main's "Fetching priorities" line, then lib/github's read_work_queue (the login asked for again when it is still
// empty, $(mktemp), the tool's discovery work-queue run with its stdout on that file, the file read as `mapfile -d ''`
// reads it and removed with rm -f, the answer read with the shell's tests) and main's handling of what it returned: an
// unreachable feed sends lib/discord's notify_discord_priorities_unreachable notice, and every failure ends with main's
// die. A list it read is handed to the oneshot run exec runs on an open descriptor of the removed file (close-on-exec
// until then, so no command the tool runs before gets it), which that oneshot reads with the shell's own parsing. Each command is the one bash ran, run as a process, so this process starts
// no HTTP client, socket or timer before run exec replaces it with oneshot.
public sealed class WorkQueueStep
{
    private const int DIE_STATUS = 1;

    private const string SKIP_REPOS = "ORCHESTRATOR_SKIP_REPOS";

    private const string NOTICE_KEY = "priorities_unreachable";

    private const string NOTICE_KIND = "priorities-unreachable";

    // The most digits a count in the answer may have for the tool to read it as bash would
    private const int MAX_COUNT_DIGITS = 9;

    private const int FIELDS_PER_ITEM = 4;

    private const int RECORDS_PER_ITEM = FIELDS_PER_ITEM + 1;

    // ok, the count, the list, the ignored-entry count
    private const int HEAD_RECORDS = 4;

    private static readonly byte[] DigitsPattern = "^[0-9]+$"u8.ToArray();

    private static readonly string[] Gates = ["ok", "bad-id", "bad-type", "bad-repo", "skip-setting"];

    private readonly GitHubSteps _gitHub;
    private readonly IBashLog _log;
    private readonly DedupNotice _notice;
    private readonly IStartUpTools _tools;

    public WorkQueueStep(IStartUpTools tools, IBashLog log, GitHubSteps gitHub)
    {
        this._tools = tools;
        this._log = log;
        this._gitHub = gitHub;
        this._notice = new(tools: tools, log: log);
    }

    // Passed with the login and the answer's descriptor (-1 when it could not be opened again, and the oneshot then
    // reads the queue itself), or Stopped with status 1 when main would have died
    public async ValueTask<WorkQueueOutcome> RunAsync(
        StartUpValues values,
        EnvSettings settings,
        ReadOnlyMemory<byte> login,
        CancellationToken cancellationToken
    )
    {
        await this._log.InfoAsync(
            cancellationToken: cancellationToken,
            message: new MessageBytes()
                .Add("Fetching priorities from "u8)
                .Add(values.PrioritiesUrl.Span)
                .Add("..."u8)
                .ToArray()
        );

        // read_work_queue: `if resolve_gh_me && [ -n "${_GH_ME}" ]`, which asks again while the login is empty
        if (login.IsEmpty)
        {
            login = await this._gitHub.ResolveLoginAsync(
                values: values,
                settings: settings,
                cancellationToken: cancellationToken
            );
        }

        byte[]? file = await this.TemporaryFileAsync(
            values: values,
            settings: settings,
            cancellationToken: cancellationToken
        );

        if (file is null)
        {
            return await this.ListDiesAsync(cancellationToken);
        }

        (int status, IReadOnlyList<byte[]> answer, int descriptor) = await this.ReadAnswerAsync(
            values: values,
            settings: settings,
            login: login,
            file: file,
            cancellationToken: cancellationToken
        );

        WorkQueueOutcome outcome = await this.ApplyAsync(
            values: values,
            settings: settings,
            status: status,
            answer: answer,
            cancellationToken: cancellationToken
        );

        return this.HandBack(outcome: outcome, login: login, descriptor: descriptor);
    }

    // The outcome with the answer's descriptor, kept open across run exec's exec only now that the queue passed (the
    // notice and rm -f never got it), or closed when the run ends or it cannot be kept
    private WorkQueueOutcome HandBack(WorkQueueOutcome outcome, ReadOnlyMemory<byte> login, int descriptor)
    {
        if (descriptor < 0)
        {
            return outcome.StopStatus is null ? Passed(outcome: outcome, login: login, descriptor: -1) : outcome;
        }

        if (outcome.StopStatus is null && this._tools.KeepAcrossExec(descriptor))
        {
            return Passed(outcome: outcome, login: login, descriptor: descriptor);
        }

        this._tools.CloseDescriptor(descriptor);

        return outcome.StopStatus is null ? Passed(outcome: outcome, login: login, descriptor: -1) : outcome;
    }

    private static WorkQueueOutcome Passed(WorkQueueOutcome outcome, ReadOnlyMemory<byte> login, int descriptor)
    {
        return WorkQueueOutcome.Passed(login: login, descriptor: descriptor) with
        {
            ItemCount = outcome.ItemCount,
            Answer = outcome.Answer,
        };
    }

    // answer_file=$(mktemp) || return 3: the file's name, or null when mktemp failed (having said why)
    private async ValueTask<byte[]?> TemporaryFileAsync(
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        ToolAnswer made = await this._tools.CommandOutputAsync(
            command: new(Name: "mktemp", Arguments: [], DiscardOutput: false, Values: values, Settings: settings)
            {
                AsIs = true,
            },
            cancellationToken: cancellationToken
        );

        return made.Status == 0 ? CommandSubstitution.Text(made.Output.Span) : null;
    }

    // `_work_queue_answer ... > "${answer_file}" || cmd_rc=$?`, `mapfile -d '' -t answer < "${answer_file}"` only when
    // it succeeded, then `rm -f "${answer_file}"`; before the removal, the file is opened again for the hand-back
    private async ValueTask<(int Status, IReadOnlyList<byte[]> Answer, int Descriptor)> ReadAnswerAsync(
        StartUpValues values,
        EnvSettings settings,
        ReadOnlyMemory<byte> login,
        byte[] file,
        CancellationToken cancellationToken
    )
    {
        int status = await this._tools.ToolToFileAsync(
            arguments: this.Arguments(values: values, settings: settings, login: login),
            values: values,
            settings: settings,
            path: file,
            cancellationToken: cancellationToken
        );

        IReadOnlyList<byte[]> answer = [];
        int descriptor = -1;

        if (status == 0)
        {
            answer = Records(this._tools.ReadAll(file) ?? []);
            descriptor = this._tools.OpenForHandBack(file);
        }

        _ = await this._tools.CommandAsync(
            command: new(
                Name: "rm",
                Arguments: ["-f"u8.ToArray(), file],
                DiscardOutput: false,
                Values: values,
                Settings: settings
            )
            {
                AsIs = true,
            },
            cancellationToken: cancellationToken
        );

        return (status, answer, descriptor);
    }

    // read_work_queue's options: --url, --user only with a login, --owner only with an owner, --skip-repos (the .env's
    // last set line, else the value bash had from its environment), --attempts and --delay-secs
    private List<ReadOnlyMemory<byte>> Arguments(StartUpValues values, EnvSettings settings, ReadOnlyMemory<byte> login)
    {
        List<ReadOnlyMemory<byte>> arguments =
        [
            "discovery"u8.ToArray(),
            "work-queue"u8.ToArray(),
            "--url"u8.ToArray(),
            values.PrioritiesUrl,
        ];

        if (!login.IsEmpty)
        {
            arguments.Add("--user"u8.ToArray());
            arguments.Add(login);
        }

        if (values.Owner.Length != 0)
        {
            arguments.Add("--owner"u8.ToArray());
            arguments.Add(Encoding.UTF8.GetBytes(values.Owner));
        }

        ReadOnlyMemory<byte> skipRepos = settings.SetValue(SKIP_REPOS)
            ?? this._tools.VariableBytes(SKIP_REPOS)
            ?? ReadOnlyMemory<byte>.Empty;
        arguments.Add("--skip-repos"u8.ToArray());
        arguments.Add(skipRepos);
        arguments.Add("--attempts"u8.ToArray());
        arguments.Add(Encoding.ASCII.GetBytes(values.PrioritiesAttempts));
        arguments.Add("--delay-secs"u8.ToArray());
        arguments.Add(Encoding.ASCII.GetBytes(values.PrioritiesDelay));

        return arguments;
    }

    // read_work_queue's answer as main took it: rc 1 (unreachable) warns, sends the notice and dies; rc 2 (unparseable)
    // warns and dies; rc 3 (the tool failed or gave an answer the shell cannot read) warns and dies with its own words
    private async ValueTask<WorkQueueOutcome> ApplyAsync(
        StartUpValues values,
        EnvSettings settings,
        int status,
        IReadOnlyList<byte[]> answer,
        CancellationToken cancellationToken
    )
    {
        if (status != 0)
        {
            await this._log.WarnAsync(
                cancellationToken: cancellationToken,
                message: new MessageBytes()
                    .Add(values.Command.Span)
                    .Add(" discovery work-queue failed (exit "u8)
                    .Add(Encoding.ASCII.GetBytes(status.ToString(CultureInfo.InvariantCulture)))
                    .Add(") - cannot read the work list"u8)
                    .ToArray()
            );

            return await this.ListDiesAsync(cancellationToken);
        }

        if (answer.Count == 2 && answer[0].AsSpan().SequenceEqual("unreachable"u8))
        {
            return await this.UnreachableAsync(
                values: values,
                settings: settings,
                feed: answer[1],
                cancellationToken: cancellationToken
            );
        }

        if (answer.Count == 2 && answer[0].AsSpan().SequenceEqual("unparseable"u8))
        {
            await this._log.WarnAsync(
                cancellationToken: cancellationToken,
                message: new MessageBytes().Add("Failed to parse priorities JSON from "u8).Add(answer[1]).ToArray()
            );

            return await this.FetchDiesAsync(values: values, cancellationToken: cancellationToken);
        }

        if (this.ItemCount(answer) is { } count)
        {
            return WorkQueueOutcome.Passed(login: ReadOnlyMemory<byte>.Empty, descriptor: -1) with
            {
                ItemCount = count,
                Answer = answer,
            };
        }

        await this._log.WarnAsync(
            cancellationToken: cancellationToken,
            message: new MessageBytes()
                .Add(values.Command.Span)
                .Add(" discovery work-queue printed an answer the shell cannot read - cannot read the work list"u8)
                .ToArray()
        );

        return await this.ListDiesAsync(cancellationToken);
    }

    private async ValueTask<WorkQueueOutcome> UnreachableAsync(
        StartUpValues values,
        EnvSettings settings,
        byte[] feed,
        CancellationToken cancellationToken
    )
    {
        await this._log.WarnAsync(
            cancellationToken: cancellationToken,
            message: new MessageBytes()
                .Add("Failed to fetch priorities from "u8)
                .Add(feed)
                .Add(" after "u8)
                .Add(Encoding.ASCII.GetBytes(values.PrioritiesAttempts))
                .Add(" attempt(s)"u8)
                .ToArray()
        );

        // notify_discord_priorities_unreachable: one shared dedup file for every owner, the owner in the title only
        string title =
            "Priorities API Unreachable" + (values.Owner.Length == 0 ? string.Empty : " [" + values.Owner + "]");
        NoticeDecision decision = await this._notice.SendAsync(
            request: new(
                Values: values,
                Settings: settings,
                StateFile: DedupNotice.StateFile(values: values, key: NOTICE_KEY, owner: string.Empty),
                Kind: NOTICE_KIND,
                Name: NOTICE_KIND,
                Options:
                [
                    "--title"u8.ToArray(),
                    Encoding.UTF8.GetBytes(title),
                    "--url"u8.ToArray(),
                    values.PrioritiesUrl,
                    "--attempts"u8.ToArray(),
                    Encoding.ASCII.GetBytes(values.PrioritiesAttempts),
                ]
            ),
            cancellationToken: cancellationToken
        );

        return decision == NoticeDecision.Ended
            ? WorkQueueOutcome.Stopped(DIE_STATUS)
            : await this.FetchDiesAsync(values: values, cancellationToken: cancellationToken);
    }

    // read_work_queue's test of an "ok" answer: the count and the ignored-entry count are digits ([[ =~ ^[0-9]+$ ]] in
    // bash's locale), a list with no items has no ignored entries, the record count is 4 + ignored + count * 5 and every
    // gate is one the loop knows. A count bash would read otherwise than as plain decimal (a leading 0, which its
    // arithmetic takes as octal, digits outside ASCII, which test and arithmetic refuse, or more digits than the tool
    // reads) is an answer the shell cannot read here; the tool's own work-queue read never prints one. The item count when
    // the answer passes, else null.
    private int? ItemCount(IReadOnlyList<byte[]> answer)
    {
        if (answer.Count < HEAD_RECORDS || !answer[0].AsSpan().SequenceEqual("ok"u8))
        {
            return null;
        }

        byte[] countText = answer[1];
        byte[] ignoredText = answer[3];

        if (
            !this._tools.Matches(pattern: DigitsPattern, text: countText)
            || !this._tools.Matches(pattern: DigitsPattern, text: ignoredText)
        )
        {
            return null;
        }

        if (Decimal(countText) is not { } count || Decimal(ignoredText) is not { } ignored)
        {
            return null;
        }

        if (count == 0 && ignored != 0 || answer.Count != HEAD_RECORDS + ignored + count * RECORDS_PER_ITEM)
        {
            return null;
        }

        long gatesFrom = HEAD_RECORDS + ignored + count * FIELDS_PER_ITEM;

        bool gatesKnown = answer
            .Skip((int)gatesFrom)
            .All(gate => Gates.Any(known => gate.AsSpan().SequenceEqual(Encoding.ASCII.GetBytes(known))));

        return gatesKnown ? (int)count : null;
    }

    // 1 to MAX_COUNT_DIGITS ASCII digits with no leading 0 (bare "0" aside), as a number; else null
    private static long? Decimal(byte[] text)
    {
        if (
            text.Length is 0 or > MAX_COUNT_DIGITS
            || text.AsSpan().IndexOfAnyExceptInRange((byte)'0', (byte)'9') >= 0
            || text.Length > 1 && text[0] == (byte)'0'
        )
        {
            return null;
        }

        return long.Parse(s: Encoding.ASCII.GetString(text), provider: CultureInfo.InvariantCulture);
    }

    // mapfile -d '' -t: each record up to a NUL, the NUL dropped; a last record with no NUL is kept, an empty end is not
    public static IReadOnlyList<byte[]> Records(ReadOnlySpan<byte> content)
    {
        List<byte[]> records = [];

        while (!content.IsEmpty)
        {
            int end = content.IndexOf((byte)0);

            if (end < 0)
            {
                records.Add(content.ToArray());

                break;
            }

            records.Add(content[..end].ToArray());
            content = content[(end + 1)..];
        }

        return records;
    }

    // main's `die "Failed to fetch priorities from ${PRIORITIES_URL}"` for rc 1 and 2
    private ValueTask<WorkQueueOutcome> FetchDiesAsync(StartUpValues values, CancellationToken cancellationToken)
    {
        return this.DiesAsync(
            message: new MessageBytes()
                .Add("Failed to fetch priorities from "u8)
                .Add(values.PrioritiesUrl.Span)
                .ToArray(),
            cancellationToken: cancellationToken
        );
    }

    // main's `die "Failed to read the work list from priorities"` for rc 3
    private ValueTask<WorkQueueOutcome> ListDiesAsync(CancellationToken cancellationToken)
    {
        return this.DiesAsync(
            message: "Failed to read the work list from priorities"u8.ToArray(),
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<WorkQueueOutcome> DiesAsync(byte[] message, CancellationToken cancellationToken)
    {
        await this._log.DieAsync(message: message, cancellationToken: cancellationToken);

        return WorkQueueOutcome.Stopped(DIE_STATUS);
    }
}
