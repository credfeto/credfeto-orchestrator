using System;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// lib/github-status's blocking paths for PullRequestRest (slice 124 of ~128 of #252): block_pr_for_ci_timeout and the
// four idle-exhausted blocks, each with its reason as bash words it, append_last_diagnostic_to_reason's diagnostic
// after it (not for the CI timeout), then apply_blocked_label_with_reason (RestBlockingLabel)
internal static class RestBlocking
{
    private const string BUDGET = "idle-invocation budget (";

    private const string UNTIL = "Blocking this PR until a human investigates.";

    // block_pr_for_ci_timeout <number> <item_repo>: its info line, the block, and the pending state cleared once the
    // label is confirmed
    public static void BlockForCiTimeout(RestRun run)
    {
        string minutes = Encoding.ASCII.GetString(run.Request.CiTimeoutMinutes.Span);
        string text = "CI checks have been pending for over " + minutes + " minutes. " + UNTIL;
        byte[] reason = Encoding.ASCII.GetBytes(text);
        run.Info(run.PullRequestText(": CI checks pending past " + minutes + "-minute timeout - blocking"));

        if (RestBlockingLabel.ApplyWithReason(run: run, reason: reason))
        {
            RestCiGate.ClearPending(run);
        }
    }

    // block_pr_for_idle_exhausted_failure <number> <item_repo>
    public static void IdleExhaustedFailure(RestRun run)
    {
        byte[] reason = Text(
            start: "This PR has a failed required check and the automation's " + BUDGET,
            run: run,
            end: ") is exhausted without further progress. " + UNTIL
        );
        Block(run: run, reason: reason);
    }

    // block_pr_for_idle_exhausted_review <number> <item_repo>
    public static void IdleExhaustedReview(RestRun run)
    {
        byte[] reason = Text(
            start: "This PR has an unaddressed review requesting changes and the automation's " + BUDGET,
            run: run,
            end: ") is exhausted without further progress. " + UNTIL
        );
        Block(run: run, reason: reason);
    }

    // block_pr_for_idle_exhausted_no_progress <number> <item_repo> "${pr_required_checks_lookup_failed}" "${pr_json}"
    // [true]
    public static void IdleExhaustedNoProgress(RestRun run, bool unaddressed)
    {
        byte[] reason = RestBlockingReasons.NoProgress(run: run, unaddressed: unaddressed);

        if (run.State.Json.Length > 0 && !run.Request.ProjectId.IsEmpty)
        {
            RestBoard.FetchListing(run);
            byte[] status = RestBoard.Substatus(run);
            byte[] phase = RestBlockingReasons.NextPhase(run: run, boardStatus: status);
            reason = [.. reason, .. " Board status: "u8, .. status, .. "; next phase due: "u8, .. phase, (byte)'.'];
        }

        Block(run: run, reason: reason);
    }

    // block_pr_for_idle_exhausted_merge_state <number> <item_repo> "${pr_merge_state}"
    public static void IdleExhaustedMergeState(RestRun run)
    {
        byte[] reason = run.State.MergeState.AsSpan().SequenceEqual("DIRTY"u8)
            ? Text(
                "This PR has merge conflicts that the automation could not resolve: its " + BUDGET,
                run,
                ") is exhausted without a resolution being pushed. Blocking this PR until a human resolves the conflicts."
            )
            : Text(
                "This PR's branch is behind its base and the automation could not bring it up to date: its " + BUDGET,
                run,
                ") is exhausted without further progress. " + UNTIL
            );
        Block(run: run, reason: reason);
    }

    // "<start>${MAX_PR_IDLE_INVOCATIONS}<end>"
    public static byte[] Text(string start, RestRun run, string end)
    {
        return [.. Encoding.ASCII.GetBytes(start), .. run.Request.MaxIdle.Span, .. Encoding.ASCII.GetBytes(end)];
    }

    // reason=$(append_last_diagnostic_to_reason PullRequest <number> "${reason}"), then
    // apply_blocked_label_with_reason PullRequest <number> <item_repo> "${reason}"
    private static void Block(RestRun run, byte[] reason)
    {
        byte[] full = RestBlockingReasons.WithLastDiagnostic(run: run, reason: reason);
        _ = RestBlockingLabel.ApplyWithReason(run: run, reason: full);
    }
}
