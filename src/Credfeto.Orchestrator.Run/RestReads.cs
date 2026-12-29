using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// main's comment reads, set_pr_required_checks, the fingerprint and the saved one for PullRequestRest (slice 124 of
// ~128 of #252), with pr_merge_state_stuck_behind (RestReadsBehind) and set_pr_has_unaddressed_comment
// (RestReadsUnaddressed), each command as lib runs it
internal static class RestReads
{
    private static readonly byte[] False = "false"u8.ToArray();

    private static readonly byte[] True = "true"u8.ToArray();

    // pr_review_comments=$(fetch_pr_review_comments "${item_id}"): false when the retries ran out
    public static async ValueTask<bool> ReviewCommentsAsync(RestRun run, CancellationToken cancellationToken)
    {
        byte[]? comments = await CommentListAsync(
            run: run,
            read: "pr-review-comments",
            cancellationToken: cancellationToken
        );

        if (comments is null)
        {
            return false;
        }

        run.State.ReviewComments = comments;

        return true;
    }

    // pr_issue_comments=$(fetch_pr_issue_comments "${item_id}"): false when the retries ran out
    public static async ValueTask<bool> IssueCommentsAsync(RestRun run, CancellationToken cancellationToken)
    {
        byte[]? comments = await CommentListAsync(
            run: run,
            read: "pr-issue-comments",
            cancellationToken: cancellationToken
        );

        if (comments is null)
        {
            return false;
        }

        run.State.IssueComments = comments;

        return true;
    }

    // set_pr_required_checks "${item_id}": the lookups unless every check passed, then pr_json annotated
    public static void RequiredChecks(RestRun run)
    {
        RestState state = run.State;
        state.RequiredChecks = [];
        state.BaseRequiresChecks = [];
        state.LookupFailed = False;

        if (!OnlyPassedChecks(run))
        {
            LookUpRequiredChecks(run);
        }

        state.Json = Annotated(run);
    }

    // pr_fp=$(fingerprint_pr_json "${pr_json}" "${trusted_logins}" "${pr_review_comments}") || die
    public static async ValueTask FingerprintAsync(RestRun run, CancellationToken cancellationToken)
    {
        byte[] trusted = OrDefault(value: run.TrustedLogins, fallback: "null"u8);
        byte[] comments = OrDefault(value: run.State.ReviewComments, fallback: "[]"u8);
        byte[]? fingerprint = run.FingerprintPullRequest(trusted: trusted, comments: comments);

        run.State.Fingerprint = fingerprint ?? throw new RestDiedException(RestDeaths.FINGERPRINT);
    }

    // saved_fp=$(load_pr_fingerprint "${item_id}")
    public static async ValueTask SavedFingerprintAsync(RestRun run, CancellationToken cancellationToken)
    {
        run.State.SavedFingerprint = await run.CatIfFileAsync(
            path: run.SessionFile(".fingerprint"),
            cancellationToken: cancellationToken
        );
    }

    // pr_merge_state_stuck_behind "${item_id}" "${item_repo}" "${pr_merge_state}" (the first writes)
    public static ValueTask<bool> StuckBehindAsync(RestRun run, CancellationToken cancellationToken)
    {
        return RestReadsBehind.StuckBehindAsync(run, cancellationToken: cancellationToken);
    }

    // set_pr_has_unaddressed_comment "${item_id}"
    public static async ValueTask UnaddressedAsync(RestRun run, CancellationToken cancellationToken)
    {
        bool unaddressed = await RestReadsUnaddressed.HasUnaddressedAsync(
            run: run,
            cancellationToken: cancellationToken
        );
        run.State.Unaddressed = unaddressed ? True : False;
    }

    // "${value:-fallback}"
    public static byte[] OrDefault(byte[] value, ReadOnlySpan<byte> fallback)
    {
        return value.Length == 0 ? fallback.ToArray() : value;
    }

    // _fetch_pr_comment_list <item_id> <read> inside main's $(...): each attempt's read, the delay slept between them
    private static async ValueTask<byte[]?> CommentListAsync(
        RestRun run,
        string read,
        CancellationToken cancellationToken
    )
    {
        _ = PullRequestRead.Plain(text: run.Request.Attempts.Span, value: out int attempts);
        _ = PullRequestRead.Plain(text: run.Request.Delay.Span, value: out int delay);
        IReadOnlyList<ReadOnlyMemory<byte>> words =
        [
            RestRun.Ascii(read),
            RestRun.Ascii("--repo"),
            run.Request.RepositoryFull,
            RestRun.Ascii("--pr"),
            run.Request.Number,
        ];

        for (int attempt = 1; attempt <= attempts; attempt++)
        {
            (int status, byte[] text) = run.GitHubRead(words);

            if (status == 0)
            {
                return text;
            }

            if (attempt < attempts && delay > 0)
            {
                await run.SleepInSubstitutionAsync(cancellationToken: cancellationToken);
            }
        }

        return null;
    }

    // pr_json_has_only_passed_checks "${pr_json}" (> /dev/null 2>&1)
    private static bool OnlyPassedChecks(RestRun run)
    {
        (int status, _) = run.Predicate(
            name: "pr-has-only-passed-checks",
            json: run.State.Json,
            options: [],
            output: ShellOutput.Null,
            errors: ShellErrors.Output
        );

        return status == 0;
    }

    // set_pr_required_checks' lookups: fetch_pr_required_check_names, then fetch_branch_requires_status_checks for "[]"
    private static void LookUpRequiredChecks(RestRun run)
    {
        RestState state = run.State;
        (int status, byte[] names) = run.ChecksRead(
            words:
            [
                RestRun.Ascii("required-check-names"),
                RestRun.Ascii("--repo"),
                run.Request.RepositoryFull,
                RestRun.Ascii("--pr"),
                run.Request.Number,
            ],
            io: ShellIo.ReadFromNull
        );

        if (status != 0)
        {
            state.LookupFailed = True;
            byte[] warning = CheckWarning(
                run: run,
                what: ": a failed required check cannot be detected this tick",
                prefix: "Failed to look up the required checks for PR #"
            );
            run.Warn(warning);

            return;
        }

        state.RequiredChecks = names;

        if (names.AsSpan().SequenceEqual("[]"u8) && !BaseRequiresChecks(run))
        {
            state.RequiredChecks = [];
            state.BaseRequiresChecks = [];
            state.LookupFailed = True;
            byte[] warning = CheckWarning(
                run: run,
                what: " requires any check: a failed required check cannot be detected this tick",
                prefix: "Failed to look up whether the base branch of PR #"
            );
            run.Warn(warning);
        }
    }

    // pr_base_requires_checks=$(fetch_branch_requires_status_checks "${base_branch}"): false when it failed or there is
    // no base branch
    private static bool BaseRequiresChecks(RestRun run)
    {
        ReadOnlyMemory<byte> baseBranch = run.Merge(RestFields.BASE_BRANCH);

        if (baseBranch.IsEmpty)
        {
            return false;
        }

        (int status, byte[] requires) = run.GitHubRead([
            RestRun.Ascii("branch-requires-status-checks"),
            RestRun.Ascii("--repo"),
            run.Request.RepositoryFull,
            RestRun.Ascii("--branch"),
            baseBranch,
        ]);
        run.State.BaseRequiresChecks = requires;

        return status == 0;
    }

    // pr_json=$(annotate_pr_json_required_checks "${pr_json}" "${pr_required_checks}" "${pr_base_requires_checks}")
    private static byte[] Annotated(RestRun run)
    {
        RestState state = run.State;
        IReadOnlyList<(string Option, ReadOnlyMemory<byte> Value)> options =
        [
            ("--required-file", state.RequiredChecks),
            ("--base-requires-checks", state.BaseRequiresChecks),
        ];
        (int status, byte[] output) = run.Predicate(
            name: "pr-annotate-required-checks",
            json: state.Json,
            options: options,
            output: ShellOutput.Capture,
            errors: ShellErrors.Null
        );

        byte[] annotated = status == 0 ? output : state.Json;

        return CommandSubstitution.Text(annotated);
    }

    // "<prefix><item_id><what>"
    private static byte[] CheckWarning(RestRun run, string what, string prefix)
    {
        return [.. RestRun.Ascii(prefix), .. run.Request.Number.Span, .. RestRun.Ascii(what)];
    }
}
