using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// The rest of main's direct pull-request path (slice 124 of ~128 of #252), for a pull request whose stand-off check the
// run answered "none", run by the tool's run for the child oneshot whose loop it drives, as that oneshot's bash ran it
// from main's "Non-blocked, open PR = active work" line to the Work block: the review and issue comment reads
// (RestReads), the required-checks lookup, the fingerprint and the saved one, the draft and merge-state fields, the
// stuck-behind check and the unaddressed-comment check; the CI gate (RestCiGate: the head check runs, pr_ci_gate, the
// CI-timeout block, the waiting notice, the pending-state clear); then settled, auto-merge and the idle budget
// (RestSettled). Each command runs with the child's environment, in its working directory, with the signal mask and
// dispositions bash's children got and its standard files as bash set them up, and main's and lib's info and warn lines
// are printed here, in bash's order. The answer is the fields "rest", the verdict, the detail (died's reason, the merge
// state an idle-exhausted-merge-state block names, else empty) and the descriptor of a memory file holding what main's
// locals and bash's caches would hold (RestState), each ended by a NUL: the records pr_json, pr_review_comments,
// pr_issue_comments, pr_required_checks, pr_base_requires_checks, pr_required_checks_lookup_failed, pr_fp, saved_fp,
// pr_is_draft, pr_merge_state, pr_has_unaddressed_comment, review_pipeline_finished, pr_idle_advance, pr_next_phase,
// "set" when a counter load set PR_INVOCATION_TOTAL and PR_INVOCATION_IDLE (else empty) and both, the repository's
// auto-merge cache, "1" when the board listing is fetched for REPO_FULL (else empty), then each listing entry a fetch
// outside a command substitution set, its key and option id. The child maps the verdict to main's counts, status-log
// entry and continue; "work" goes on to the Work block. It refuses (the descriptor empty), and bash takes the whole
// path, when it cannot run it exactly as bash would and nothing that changes anything has run: a setting bash's tests
// would read differently, a PATH or HOME that is not UTF-8, a command not found as bash finds it, another working
// directory, standard files, umask or cgroup, an environment holding one of the path's names or a function shadowing
// one of its commands or a builtin, a session or state directory the writes would fail in, or a NUL in what a command
// printed before the first write.
public sealed class PullRequestRest
{
    // The commands the path runs besides ORCHESTRATOR_CMD and the hash, in RestPlan's order
    private static readonly IReadOnlyList<string> PlanCommands = ["jq", "grep", "awk", "curl"];

    public const string ReviewCommentsFailed = "review-comments-failed";

    public const string IssueCommentsFailed = "issue-comments-failed";

    public const string CiPending = "ci-pending";

    public const string CiUnknown = "ci-unknown";

    public const string AutoMergeArmed = "auto-merge-armed";

    public const string Settled = "settled";

    public const string CountersUnknown = "counters-unknown";

    public const string IdleExhaustedMergeState = "idle-exhausted-merge-state";

    public const string IdleExhaustedFailure = "idle-exhausted-failure";

    public const string IdleExhaustedReview = "idle-exhausted-review";

    public const string IdleExhaustedComment = "idle-exhausted-comment";

    public const string IdleExhausted = "idle-exhausted";

    public const string Work = "work";

    public const string Died = "died";

    public const string Refused = "refused";

    private const string SKIPPING = " - skipping this item for now";

    private readonly IPullRequestRestTools _tools;

    public PullRequestRest(IPullRequestRestTools tools)
    {
        this._tools = tools;
    }

    public static byte[] RefusedAnswer => Answer(verdict: Refused, reason: [], descriptor: string.Empty);

    // The records the last Take's answer handed back (RestState's, each ended by a NUL), for a caller in this process
    // (slice 127 of 128 of #252, PullRequestPath); null when it refused
    public byte[]? LastRecords { get; private set; }

    // The path for the pull request the run read (its JSON and fields) and whose stand-off it answered none, with the
    // trusted logins that check left in main's trusted_logins
    public ValueTask<byte[]> TakeAsync(
        PullRequestRestRequest request,
        PullRequestOpenRead read,
        ReadOnlyMemory<byte> trustedLogins,
        int child,
        CancellationToken cancellationToken
    )
    {
        return this.TakeAsync(
            request: request,
            read: read,
            trustedLogins: trustedLogins,
            child: child,
            issueChanged: null,
            cancellationToken: cancellationToken
        );
    }

    // As Take, with oneshot's pivot check (slice 127 of 128 of #252): for an unchanged pull request, whether the Issue
    // it was reached from changed (after its info line), in which case it goes on to the Work block; it throws
    // RestDiedException for an Issue fingerprint that could not be computed
    public async ValueTask<byte[]> TakeAsync(
        PullRequestRestRequest request,
        PullRequestOpenRead read,
        ReadOnlyMemory<byte> trustedLogins,
        int child,
        Func<bool>? issueChanged,
        CancellationToken cancellationToken
    )
    {
        this.LastRecords = null;
        RestPlan? plan = this.Prepare(request: request, child: child);
        IReadOnlyList<(byte[] Name, byte[] Id)>? options = RestOptions.Parse(
            count: request.OptionCount.Span,
            options: request.Options.Span
        );

        if (plan is null || options is null)
        {
            return RefusedAnswer;
        }

        RestRun run = new(
            tools: this._tools,
            request: request,
            plan: plan,
            read: read,
            trustedLogins: trustedLogins,
            options: options
        )
        {
            IssueChanged = issueChanged,
        };

        try
        {
            string verdict = await RunAsync(run: run, cancellationToken: cancellationToken);
            byte[] detail = StringComparer.Ordinal.Equals(x: verdict, y: IdleExhaustedMergeState)
                ? run.State.MergeState
                : [];

            return this.HandBack(run: run, verdict: verdict, reason: detail);
        }
        catch (RestDiedException died)
        {
            return this.HandBack(run: run, verdict: Died, reason: Encoding.ASCII.GetBytes(died.Message));
        }
        catch (RestRefusedException)
        {
            return RefusedAnswer;
        }
    }

    // The commands found as bash finds them, or null when bash's path could differ from the run's
    private RestPlan? Prepare(PullRequestRestRequest request, int child)
    {
        IReadOnlyList<string>? directories = ShellCommands.Directories(path: request.Path, home: request.Home);

        // [[ a > b ]] on the comment timestamps compares as strcoll does: a locale whose order the run does not know
        // refuses
        bool knownOrder =
            StateTextLocales.IsEnglishCollation(Encoding.UTF8.GetString(request.Collation.Span)) is not null;

        if (directories is null || !knownOrder || !PlainSettings(request) || !RestNames.Clean(request))
        {
            return null;
        }

        bool same =
            this._tools.SameWorkingDirectory(child)
            && this._tools.SameStandardFiles(child)
            && this._tools.SameSettings(child)
            && this.Writable(request.SessionDirectory.Span)
            && this.Writable(request.StateDirectory.Span);

        return same ? this.Found(request: request, directories: directories) : null;
    }

    // Every number bash's tests on the path read the same way in any locale
    private static bool PlainSettings(PullRequestRestRequest request)
    {
        ReadOnlyMemory<byte>[] numbers =
        [
            request.Attempts,
            request.Delay,
            request.CiTimeoutMinutes,
            request.UnknownMergeStateMinutes,
            request.MaxIdle,
            request.MaxTotalInvocations,
        ];

        foreach (ReadOnlyMemory<byte> number in numbers)
        {
            if (!PullRequestRead.Plain(text: number.Span, value: out _))
            {
                return false;
            }
        }

        return true;
    }

    // A directory the path writes in: one that is not there yet (made with its parents) or one this process may create
    // a file in
    private bool Writable(ReadOnlySpan<byte> directory)
    {
        return !directory.IsEmpty && (!this._tools.Exists(directory) || this._tools.IsWritableDirectory(directory));
    }

    private RestPlan? Found(PullRequestRestRequest request, IReadOnlyList<string> directories)
    {
        byte[]? command = ShellCommands.Find(
            tools: this._tools,
            command: request.Command.Span,
            directories: directories
        );
        byte[]? sha = this._tools.Find(directories: directories, name: "sha256sum");
        byte[]? hash = sha ?? this._tools.Find(directories: directories, name: "shasum");
        List<byte[]> found = [];

        foreach (string name in PlanCommands)
        {
            if (this._tools.Find(directories: directories, name: name) is not { } path)
            {
                return null;
            }

            found.Add(path);
        }

        string hashName = sha is null ? "shasum" : "sha256sum";

        return command is null || hash is null
            ? null
            : Plan(command: command, found: found, hash: hash, hashName: hashName);
    }

    private static RestPlan Plan(byte[] command, List<byte[]> found, byte[] hash, string hashName)
    {
        return new(
            Command: command,
            Jq: found[0],
            Grep: found[1],
            Awk: found[2],
            Hash: hash,
            HashName: hashName,
            Curl: found[3]
        );
    }

    // main's lines from the comment reads to the Work block: the verdict
    private static async ValueTask<string> RunAsync(RestRun run, CancellationToken cancellationToken)
    {
        if (!await RestReads.ReviewCommentsAsync(run, cancellationToken: cancellationToken))
        {
            byte[] warning = Failed(run: run, what: "Failed to fetch review comments for PR #");
            run.Warn(warning);

            return ReviewCommentsFailed;
        }

        if (!await RestReads.IssueCommentsAsync(run, cancellationToken: cancellationToken))
        {
            byte[] warning = Failed(run: run, what: "Failed to fetch issue comments for PR #");
            run.Warn(warning);

            return IssueCommentsFailed;
        }

        RestReads.RequiredChecks(run);
        await RestReads.FingerprintAsync(run, cancellationToken: cancellationToken);
        await RestReads.SavedFingerprintAsync(run, cancellationToken: cancellationToken);
        run.State.Draft = run.Field(RestFields.DRAFT);
        run.State.MergeState = run.Field(RestFields.MERGE_STATE);

        if (await RestReads.StuckBehindAsync(run, cancellationToken: cancellationToken))
        {
            run.Info(
                run.PullRequestText(": merge state UNKNOWN and the branch is behind its base - treating as BEHIND")
            );
            run.State.MergeState = "BEHIND"u8.ToArray();
        }

        await RestReads.UnaddressedAsync(run, cancellationToken: cancellationToken);

        return await CiGateAsync(run: run, cancellationToken: cancellationToken)
            ?? await RestSettled.DecideAsync(run: run, cancellationToken: cancellationToken);
    }

    // The CI gate's lines: the verdict that ends the item there, or null when CI is clear (the pending state cleared)
    private static async ValueTask<string?> CiGateAsync(RestRun run, CancellationToken cancellationToken)
    {
        RestCiGate.Annotate(run);
        string gate = RestCiGate.Gate(run);

        switch (gate)
        {
            case RestCiGate.TimedOut:
                RestBlocking.BlockForCiTimeout(run);

                return CiPending;
            case RestCiGate.Pending:
                run.Info(run.PullRequestText(": CI checks pending - deferring"));
                await RestNotices.WaitingAsync(
                    run: run,
                    progress: "Waiting on CI",
                    cancellationToken: cancellationToken
                );

                return CiPending;
            case RestCiGate.Clear:
                RestCiGate.ClearPending(run);

                return null;
            default:
                byte[] warning =
                [
                    .. "Failed to determine whether the CI checks of PR #"u8,
                    .. run.Request.Number.Span,
                    .. " in "u8,
                    .. run.Request.Repository.Span,
                    .. " are pending"u8,
                    .. Encoding.ASCII.GetBytes(SKIPPING),
                ];
                run.Warn(warning);

                return CiUnknown;
        }
    }

    // "<what><number> in <repository> - skipping this item for now"
    private static byte[] Failed(RestRun run, string what)
    {
        return
        [
            .. Encoding.ASCII.GetBytes(what),
            .. run.Request.Number.Span,
            .. " in "u8,
            .. run.Request.Repository.Span,
            .. Encoding.ASCII.GetBytes(SKIPPING),
        ];
    }

    // The answer with the state handed back in a memory file; when it could not be made, refused before any write
    private byte[] HandBack(RestRun run, string verdict, byte[] reason)
    {
        byte[] records = Records(run.State);
        this.LastRecords = records;
        int descriptor = this._tools.HandBack(records);

        if (descriptor >= 0)
        {
            return Answer(
                verdict: verdict,
                reason: reason,
                descriptor: descriptor.ToString(CultureInfo.InvariantCulture)
            );
        }

        // After a write a refusal would have bash run the path again: the verdict with no descriptor, which the child
        // takes as an unusable answer (the item skipped)
        return run.Wrote ? Answer(verdict: verdict, reason: reason, descriptor: string.Empty) : RefusedAnswer;
    }

    // RestState's records, each ended by a NUL
    private static byte[] Records(RestState state)
    {
        List<byte> records = [];
        byte[] counted = state.InvocationTotal is null ? [] : "set"u8.ToArray();
        byte[][] fixedRecords =
        [
            state.Json,
            state.ReviewComments,
            state.IssueComments,
            state.RequiredChecks,
            state.BaseRequiresChecks,
            state.LookupFailed,
            state.Fingerprint,
            state.SavedFingerprint,
            state.Draft,
            state.MergeState,
            state.Unaddressed,
            state.PipelineFinished,
            state.IdleAdvance,
            state.NextPhase,
            counted,
            state.InvocationTotal ?? [],
            state.InvocationIdle ?? [],
            state.AutoMergeAllowed,
            state.ListingFetched ? "1"u8.ToArray() : [],
        ];

        foreach (byte[] record in fixedRecords)
        {
            records.AddRange(record);
            records.Add(0);
        }

        foreach ((byte[] key, byte[] optionId) in state.ListingEntries)
        {
            records.AddRange(key);
            records.Add(0);
            records.AddRange(optionId);
            records.Add(0);
        }

        return [.. records];
    }

    private static byte[] Answer(string verdict, byte[] reason, string descriptor)
    {
        return
        [
            .. "rest\0"u8,
            .. Encoding.ASCII.GetBytes(verdict + "\0"),
            .. reason,
            .. "\0"u8,
            .. Encoding.ASCII.GetBytes(descriptor + "\0"),
        ];
    }
}
