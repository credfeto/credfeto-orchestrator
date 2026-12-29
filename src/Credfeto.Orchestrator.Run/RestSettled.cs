using System;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// main's settled, auto-merge and idle-budget lines for PullRequestRest (slice 124 of ~128 of #252): from "A BEHIND PR
// is settled only when ..." to the fall-through to the Work block. A settled pull request (not a draft, a merge state
// that allows it, terminal) waits on a human with no agent session; a finished one with no auto-merge request on a
// repository that allows it has auto-merge armed instead; a settled BEHIND one falls through to the idle budget and the
// Work block's rebase (RestIdle)
internal static class RestSettled
{
    private const string WAITING_ON_REVIEW = "Waiting on human review";

    private const string SETTLED = ": settled (ready to merge, nothing failed/pending)";

    // The verdict (PullRequestRest's), Work to fall through
    public static async ValueTask<string> DecideAsync(RestRun run, CancellationToken cancellationToken)
    {
        bool draft = run.State.Draft.AsSpan().SequenceEqual("true"u8);

        string? verdict =
            !draft && RestSettledChecks.AllowsSettled(run)
                ? await SettledBlockAsync(run: run, cancellationToken: cancellationToken)
                : null;

        return verdict ?? RestIdle.Unchanged(run);
    }

    // The settled block: the verdict that ends the item there, or null to go on to the unchanged-fingerprint lines
    private static async ValueTask<string?> SettledBlockAsync(RestRun run, CancellationToken cancellationToken)
    {
        bool finished = PipelineFinished(run);
        run.State.PipelineFinished = Boolean(finished);
        bool unaddressed = run.State.Unaddressed.AsSpan().SequenceEqual("true"u8);

        if (finished && !unaddressed && RestAutoMerge.ShouldArm(run))
        {
            if (RestAutoMerge.Arm(run))
            {
                run.Info(run.PullRequestText(": auto-merge armed after missing auto-merge"));

                return PullRequestRest.AutoMergeArmed;
            }

            run.Warn(run.PullRequestText(": could not arm the missing auto-merge - not settled"));
            finished = false;
            run.State.PipelineFinished = Boolean(finished);
        }

        if (!RestSettledChecks.IsTerminal(run: run, pipelineFinished: finished))
        {
            return null;
        }

        if (RestSettledChecks.NeedsReviewApproval(run))
        {
            RestNotices.NeedsApproval(run);
        }

        return unaddressed ? null : await WaitingAsync(run, cancellationToken: cancellationToken);
    }

    // A settled pull request with no unaddressed comment: BEHIND falls through to the rebase, any other is settled
    private static async ValueTask<string?> WaitingAsync(RestRun run, CancellationToken cancellationToken)
    {
        bool behind = run.State.MergeState.AsSpan().SequenceEqual("BEHIND"u8);

        if (behind)
        {
            run.Info(run.PullRequestText(SETTLED + " but BEHIND - trying the non-agentic rebase"));
            await RestNotices.WaitingAsync(run: run, progress: WAITING_ON_REVIEW, cancellationToken: cancellationToken);

            return null;
        }

        run.Info(run.PullRequestText(SETTLED + " - no agent needed"));
        await RestNotices.WaitingAsync(run: run, progress: WAITING_ON_REVIEW, cancellationToken: cancellationToken);

        return PullRequestRest.Settled;
    }

    // pr_review_pipeline_finished_without_auto_merge "${item_id}": no auto-merge request and the board's substatus
    // "Human Review" ($(board_substatus_for_item ...), its fetch lost with the subshell)
    private static bool PipelineFinished(RestRun run)
    {
        if (RestSettledChecks.MergeAnswer(run: run, index: RestFields.AUTO_MERGE_UNSET) != 0)
        {
            return false;
        }

        byte[] substatus = RestBoard.Substatus(run);

        return substatus.AsSpan().SequenceEqual("Human Review"u8);
    }

    private static byte[] Boolean(bool value)
    {
        return value ? "true"u8.ToArray() : "false"u8.ToArray();
    }
}
