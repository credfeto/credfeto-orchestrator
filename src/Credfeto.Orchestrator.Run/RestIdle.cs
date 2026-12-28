using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// main's unchanged-fingerprint lines for PullRequestRest (slice 124 of ~128 of #252), from `if [ -n "${saved_fp}" ] &&
// [ "${pr_fp}" = "${saved_fp}" ]` to the fall-through to the Work block: the idle budget of an unchanged BEHIND or
// DIRTY pull request (pr_within_idle_budget), pr_should_advance_unchanged with plan_unchanged_pr_reinvocation, and the
// idle-exhausted blocks, each after main's own info line
internal static class RestIdle
{
    private const string ITEM_TYPE = "PullRequest";

    // The block's verdict: PullRequestRest.Work to fall through to the Work block
    public static string Unchanged(RestRun run)
    {
        byte[] saved = run.State.SavedFingerprint;
        bool same = saved.Length > 0 && run.State.Fingerprint.AsSpan().SequenceEqual(saved);

        if (!same || run.IssueChanged is { } changed && changed())
        {
            return PullRequestRest.Work;
        }

        if (IsMergeState(run: run, state: "BEHIND"u8) || IsMergeState(run: run, state: "DIRTY"u8))
        {
            return MergeStateBudget(run);
        }

        int advance = ShouldAdvance(run);

        if (advance == 0)
        {
            PlanReinvocation(run);
            run.Info(run.PullRequestText(" unchanged - re-invoking to advance the next workflow phase"));
            run.State.IdleAdvance = "1"u8.ToArray();

            return PullRequestRest.Work;
        }

        return advance == 2 ? CountersUnknown(run) : Exhausted(run);
    }

    // pr_within_idle_budget "${item_id}": 0 within it, 1 spent, 2 counters unknown (PR_INVOCATION_TOTAL and
    // PR_INVOCATION_IDLE set as load_pr_invocation_counts sets them)
    public static int WithinBudget(RestRun run)
    {
        run.State.InvocationTotal = "0"u8.ToArray();
        run.State.InvocationIdle = "0"u8.ToArray();
        (byte[] Output, int Status)? read = run.StateRead(
            query: "invocations",
            options:
            [
                RestRun.Ascii("--session-dir"),
                run.Request.SessionDirectory,
                RestRun.Ascii("--type"),
                RestRun.Ascii(ITEM_TYPE),
                RestRun.Ascii("--id"),
                run.Request.Number,
                RestRun.Ascii("--ctype"),
                run.Request.CharacterType,
                RestRun.Ascii("--collate"),
                run.Request.Collation,
            ]
        );

        if (read is not { } answer)
        {
            return 2;
        }

        byte[] text = answer.Output;
        int last = text.AsSpan().LastIndexOf((byte)' ');
        int first = text.AsSpan().IndexOf((byte)' ');
        run.State.InvocationTotal = last < 0 ? text : text[..last];
        run.State.InvocationIdle = first < 0 ? text : text[(first + 1)..];

        long? idle = RestIdleNumber.Read(run.State.InvocationIdle);
        long? most = RestIdleNumber.Read(run.Request.MaxIdle.Span);

        return (idle, most) switch
        {
            (long count, long budget) => count < budget ? 0 : 1,
            _ => 2,
        };
    }

    // An unchanged BEHIND or DIRTY pull request: re-run within the idle budget, else blocked
    private static string MergeStateBudget(RestRun run)
    {
        int status = WithinBudget(run);

        if (status == 2)
        {
            return CountersUnknown(run);
        }

        byte[] mergeState = run.State.MergeState;

        if (status == 0)
        {
            byte[] idle = run.State.InvocationIdle ?? [];
            byte[] most = run.Request.MaxIdle.ToArray();
            byte[] line = run.PullRequestLine(
                " unchanged but "u8.ToArray(),
                mergeState,
                " - re-running (idle budget "u8.ToArray(),
                idle,
                "/"u8.ToArray(),
                most,
                ")"u8.ToArray()
            );
            run.Info(line);
            run.State.IdleAdvance = "1"u8.ToArray();

            return PullRequestRest.Work;
        }

        byte[] exhausted = run.PullRequestLine(
            ": idle budget exhausted while unchanged and "u8.ToArray(),
            mergeState,
            " - blocking"u8.ToArray()
        );
        run.Info(exhausted);
        RestBlocking.IdleExhaustedMergeState(run);

        return PullRequestRest.IdleExhaustedMergeState;
    }

    // pr_should_advance_unchanged "${item_id}" "${pr_json}" "${pr_has_unaddressed_comment}"
    private static int ShouldAdvance(RestRun run)
    {
        bool terminal = RestSettledChecks.IsTerminal(run: run, pipelineFinished: false);

        return terminal && !IsUnaddressed(run) ? 1 : WithinBudget(run);
    }

    // The idle-exhausted blocks: the reason's info line, the block, the verdict
    private static string Exhausted(RestRun run)
    {
        if (RestSettledChecks.HasFailedRequiredCheck(run))
        {
            run.Info(run.PullRequestText(": idle budget exhausted with a failed required check - blocking"));
            RestBlocking.IdleExhaustedFailure(run);

            return PullRequestRest.IdleExhaustedFailure;
        }

        if (RestSettledChecks.HasUnaddressedReviewRequest(run))
        {
            run.Info(run.PullRequestText(": idle budget exhausted with an unaddressed review request - blocking"));
            RestBlocking.IdleExhaustedReview(run);

            return PullRequestRest.IdleExhaustedReview;
        }

        bool unaddressed = IsUnaddressed(run);
        string reason = unaddressed ? "an unaddressed trusted comment" : "no known blocking reason";
        run.Info(run.PullRequestText(": idle budget exhausted with " + reason + " - blocking"));
        RestBlocking.IdleExhaustedNoProgress(run: run, unaddressed: unaddressed);

        return unaddressed ? PullRequestRest.IdleExhaustedComment : PullRequestRest.IdleExhausted;
    }

    // plan_unchanged_pr_reinvocation "${item_id}" "${item_repo}": pr_next_phase and its info line
    private static void PlanReinvocation(RestRun run)
    {
        run.State.NextPhase = [];

        if (IsUnaddressed(run))
        {
            run.Info(
                run.PullRequestText(
                    ": unchanged but has an unaddressed trusted comment, so the agent handles that first"
                )
            );

            return;
        }

        // discover_or_create_workflow_project: the project is cached for REPO_FULL (the child checked before asking)
        RestBoard.FetchListing(run);
        byte[] board = RestBoard.Substatus(run);
        byte[]? phase = NextPhase(run: run, board: board);

        if (phase is not null)
        {
            run.State.NextPhase = phase;
            byte[] next = run.PullRequestLine(
                ": board status '"u8.ToArray(),
                board,
                "', next phase is "u8.ToArray(),
                phase
            );
            run.Info(next);

            return;
        }

        run.State.NextPhase = [];
        byte[] none = run.PullRequestLine(
            ": board status '"u8.ToArray(),
            board,
            "' names no phase, invoking without one"u8.ToArray()
        );
        run.Info(none);
    }

    // pr_next_phase=$(pr_next_phase_for_board_status "${board_status}" "${pr_json}"
    // "${pr_required_checks_lookup_failed:-false}"): the phase as kept, or null when it returned 2
    private static byte[]? NextPhase(RestRun run, byte[] board)
    {
        byte[] lookupFailed = run.State.LookupFailed.Length > 0 ? run.State.LookupFailed : "false"u8.ToArray();
        IReadOnlyList<ReadOnlyMemory<byte>> options =
        [
            RestRun.Ascii("--board-status"),
            board,
            RestRun.Ascii("--required-checks-unknown"),
            lookupFailed,
        ];
        (byte[] Output, int Status)? answer = run.ChecksText(
            query: "next-phase",
            input: run.State.Json,
            options: options
        );

        return answer is { Status: 0 } answered ? CommandSubstitution.Text(answered.Output) : null;
    }

    // The counters warning: the item skipped this tick
    private static string CountersUnknown(RestRun run)
    {
        byte[] line = run.PullRequestLine(": could not read its invocation counters - retrying next tick"u8.ToArray());
        byte[] warning = [.. "Skipping "u8, .. line];
        run.Warn(warning);

        return PullRequestRest.CountersUnknown;
    }

    private static bool IsUnaddressed(RestRun run)
    {
        return run.State.Unaddressed.AsSpan().SequenceEqual("true"u8);
    }

    private static bool IsMergeState(RestRun run, ReadOnlySpan<byte> state)
    {
        return run.State.MergeState.AsSpan().SequenceEqual(state);
    }
}
