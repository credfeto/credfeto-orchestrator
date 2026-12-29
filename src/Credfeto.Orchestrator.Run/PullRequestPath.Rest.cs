using System;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// The rest of the path's verdict as main counted it (slice 127 of 128 of #252): the repository is serialised from here
// on, as main marked it active before the rest; work goes on to the Work block, a death is oneshot's, with the
// message its reason names, and any other verdict is counted and recorded
public sealed partial class PullRequestPath
{
    private async ValueTask<PullRequestPathDecision> RestAsync(
        PullRequestPathRequest request,
        PullRequestOpenRead read,
        byte[] login,
        PullRequestPathDecision item,
        Func<bool>? issueChanged,
        CancellationToken cancellationToken
    )
    {
        item = item with { Serialise = true };
        PullRequestPathRest rest = await this._steps.RestAsync(
            request: request,
            read: read,
            login: login,
            trustedLogins: item.TrustedLogins,
            issueChanged: issueChanged,
            cancellationToken: cancellationToken
        );

        if (rest.Records is not { } records)
        {
            return this.Unusable(request: request, item: item, step: "rest of the path");
        }

        item = item with { Records = records.ToArray() };

        return rest.Verdict switch
        {
            PullRequestRest.Work => item with { Verdict = PullRequestPathDecision.Work },
            PullRequestRest.Died => this.RestDied(request: request, item: item, reason: rest.Detail),
            _ => this.RestSkipped(request: request, item: item, rest: rest),
        };
    }

    private PullRequestPathDecision RestDied(
        PullRequestPathRequest request,
        PullRequestPathDecision item,
        string reason
    )
    {
        // The deaths oneshot gives a message for; bash's own arithmetic errors on a saved record (merge state, notice
        // dedup) are not ported: the item is skipped instead
        string[] deaths =
        [
            RestDeaths.FINGERPRINT,
            RestDeaths.SESSION_DIRECTORY,
            RestDeaths.MERGE_STATE_FILE,
            RestDeaths.CI_STATE_FILE,
            ISSUE_FINGERPRINT,
        ];

        return Array.Exists(array: deaths, match: death => StringComparer.Ordinal.Equals(x: death, y: reason))
            ? item with
            {
                Verdict = PullRequestPathDecision.Died,
                Reason = reason,
            }
            : this.Unusable(request: request, item: item, step: "rest of the path");
    }

    private PullRequestPathDecision RestSkipped(
        PullRequestPathRequest request,
        PullRequestPathDecision item,
        PullRequestPathRest rest
    )
    {
        string? error = rest.Verdict switch
        {
            PullRequestRest.ReviewCommentsFailed => "failed to fetch review comments" + SKIPPING,
            PullRequestRest.IssueCommentsFailed => "failed to fetch issue comments" + SKIPPING,
            PullRequestRest.CiUnknown => "failed to determine whether CI checks are pending" + SKIPPING,
            PullRequestRest.CountersUnknown => "could not read the invocation counters" + SKIPPING,
            _ => null,
        };

        if (error is not null)
        {
            return Error(item: item, status: error);
        }

        string? outcome = Outcome(rest);

        return outcome is null
            ? this.Unusable(request: request, item: item, step: "rest of the path")
            : item with
            {
                Counter = UnchangedCounter,
                Status = outcome,
            };
    }

    private static string? Outcome(PullRequestPathRest rest)
    {
        const string idle = "idle budget exhausted ";

        return rest.Verdict switch
        {
            PullRequestRest.CiPending => "CI checks pending",
            PullRequestRest.AutoMergeArmed => "auto-merge armed after missing auto-merge",
            PullRequestRest.Settled => "settled (ready to merge, nothing failed/pending) - no agent needed",
            PullRequestRest.IdleExhaustedMergeState => idle + "while unchanged and " + rest.Detail + " - blocking",
            PullRequestRest.IdleExhaustedFailure => idle + "with a failed required check - blocking",
            PullRequestRest.IdleExhaustedReview => idle + "with an unaddressed review request - blocking",
            PullRequestRest.IdleExhaustedComment => idle + "with an unaddressed trusted comment - blocking",
            PullRequestRest.IdleExhausted => idle + "with no known blocking reason - blocking",
            _ => null,
        };
    }
}
