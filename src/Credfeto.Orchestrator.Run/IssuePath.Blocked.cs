using System;
using Credfeto.Orchestrator.Predicates;

namespace Credfeto.Orchestrator.Run;

// An open Issue's Blocked checks (slice 127 of 128 of #252), as oneshot's Issue block took them: a Blocked Issue with no
// plan, no recovery yet in this Blocked spell, budget left and a card still at Not Started or Planning is re-planned
// (its marker written first; one that cannot be written skips it); any other Blocked Issue is skipped as blocked, with
// the runaway-blocked marker for one at a cap and the blocked notice; an un-Blocked Issue blocked at a cap has its
// budget reset once a live read confirms Blocked is gone, else it too is skipped as blocked. A marker or counter that
// cannot be read is never a re-plan, and a runaway-blocked marker that cannot be read or removed skips the Issue
public sealed partial class IssuePath
{
    private const string BLOCKED = "blocked";

    private const string NOT_STARTED = "Not Started";

    private const string PLANNING = "Planning";

    // The decision so far (the re-plan notice set on it), and the verdict when the Issue goes no further this tick
    private (IssueEntryDecision Template, IssuePathDecision? Held) Blocking(
        IssueEntryDecision template,
        IssuePathRequest request,
        bool blocked,
        IssueBoardRead board
    )
    {
        if (blocked && this.NeedsReplan(request: request, board: board))
        {
            return this.Replan(template: template, request: request);
        }

        CappedReset reset = blocked ? CappedReset.Blocked : this.ResetIfCapped(request);

        return reset switch
        {
            CappedReset.None => (template, this.Rearmed(request)),
            CappedReset.Blocked => (template with { BlockedNotice = true }, this.SkipBlocked(request)),
            CappedReset.Died => (template, IssuePathDecision.Dies(GuardFileUnwritten(request))),
            _ => (
                template,
                this.SkipWithWarning(
                    request: request,
                    message: "could not read or remove its runaway-blocked marker - retrying next tick",
                    status: "could not read or remove the runaway-blocked marker" + SKIPPING
                )
            ),
        };
    }

    private (IssueEntryDecision Template, IssuePathDecision? Held) Replan(
        IssueEntryDecision template,
        IssuePathRequest request
    )
    {
        // The marker first, as it is what limits this to once per Blocked spell
        if (!this._tools.Mark(request: request, kind: BLOCKED_REPLAN))
        {
            string unwritten =
                "Failed to write blocked-replan marker for Issue #"
                + request.Number
                + ": it is not re-invoked to plan this tick";
            this._tools.Warn(unwritten);
            this._tools.Info(Prefix(request) + " is blocked - skipping");

            return (
                template,
                IssuePathDecision.Skipped(
                    counter: ErrorCounter,
                    status: "blocked with no plan, but the blocked-replan marker could not be written" + SKIPPING
                )
            );
        }

        this._tools.Info(Prefix(request) + " is blocked with no plan posted, re-invoking to plan");

        return (template with { Replanning = true }, null);
    }

    // issue_blocked_without_plan_needs_replan: every answer definite, the cheap local reads before the board's
    private bool NeedsReplan(IssuePathRequest request, IssueBoardRead board)
    {
        if (this._tools.Marked(request: request, kind: BLOCKED_REPLAN) is not false)
        {
            return false;
        }

        if (IssuePredicates.HasPlanComment(request.IssueJson) is not { Problem: null, Holds: false })
        {
            return false;
        }

        if (this._tools.Marked(request: request, kind: RUNAWAY_BLOCKED) is not false)
        {
            return false;
        }

        if (this._tools.InvocationCounts(request) is not { } counts)
        {
            return false;
        }

        if (counts.Total >= request.MaxTotal || counts.Idle >= request.MaxIdle)
        {
            return false;
        }

        string? status = board.Substatus();

        return StringComparer.Ordinal.Equals(x: status, y: NOT_STARTED)
            || StringComparer.Ordinal.Equals(x: status, y: PLANNING);
    }

    // reset_issue_invocation_counts_if_capped
    private CappedReset ResetIfCapped(IssuePathRequest request)
    {
        bool? marked = this._tools.Marked(request: request, kind: RUNAWAY_BLOCKED);

        if (marked is null)
        {
            return CappedReset.Unknown;
        }

        if (marked == false)
        {
            return CappedReset.None;
        }

        if (!this._tools.BlockedLabelIsGoneLive(request))
        {
            return CappedReset.Blocked;
        }

        if (!this._tools.Clear(request: request, kind: RUNAWAY_BLOCKED))
        {
            string kept =
                Prefix(request)
                + ": could not remove its runaway-blocked marker, so its invocation budget is not reset this tick";
            this._tools.Warn(kept);

            return CappedReset.Unknown;
        }

        return this._tools.SaveInvocationCounts(request: request, total: 0, idle: 0)
            ? CappedReset.None
            : CappedReset.Died;
    }

    // An Issue seen open and un-Blocked: its blocked notifier and its blocked re-plan re-armed
    private IssuePathDecision? Rearmed(IssuePathRequest request)
    {
        _ = this._tools.Clear(request: request, kind: BLOCKED);
        _ = this._tools.Clear(request: request, kind: BLOCKED_REPLAN);

        return null;
    }

    private IssuePathDecision SkipBlocked(IssuePathRequest request)
    {
        this._tools.Info(Prefix(request) + " is blocked - skipping");
        this.MarkCappedForForgiveness(request);

        return IssuePathDecision.Skipped(counter: BlockedCounter, status: "blocked - skipping");
    }

    private static string GuardFileUnwritten(IssuePathRequest request)
    {
        string path = request.SessionDirectory + "/Issue_" + request.Number + ".invocations";

        return "Failed to write invocation guard file: " + path;
    }
}
