using System.Globalization;

namespace Credfeto.Orchestrator.Run;

// The Blocked writes of an unchanged Issue (slice 126 of 128 of #252), as lib/github-status's
// block_issue_for_idle_exhausted_no_progress, block_issue_for_idle_exhausted_no_plan and
// block_issue_for_unapplied_plan_approval ran them through apply_blocked_label_with_reason: the label added and checked
// live (the label created after the first miss, a warning after the second), then once it is there the reason as a
// comment and the runaway-blocked marker for an Issue at a cap. The Discord blocked notice with the same reason is
// oneshot's, after the answer (the decision's Notice)
public sealed partial class IssuePath
{
    private const string RUNAWAY_BLOCKED = "runaway-blocked";

    public const string PlanApprovalBoardInstruction =
        "A human must review the plan, set the Workflow board status to \"Approved\", and remove the Blocked label to"
        + " approve it.";

    public const string PlanApprovalCommentInstruction =
        "A human collaborator must review the plan, post an approval comment after it (a line that says approved or"
        + " lgtm, with no \"not\", \"if\" or question mark on that line), and remove the Blocked label.";

    private IssuePathDecision BlockForNoProgress(IssuePathRequest request)
    {
        string reason =
            "This issue's plan is approved but no further progress (e.g. a Pull Request) has been observed, and the"
            + " automation's idle-invocation budget ("
            + request.MaxIdle.ToString(CultureInfo.InvariantCulture)
            + ") is exhausted. Blocking this issue until a human investigates.";
        string withDiagnostic = this.WithLastDiagnostic(request: request, reason: reason);

        return this.Block(
            request: request,
            reason: withDiagnostic,
            status: "idle budget exhausted with plan approved but no progress - blocking"
        );
    }

    private IssuePathDecision BlockForNoPlan(IssuePathRequest request)
    {
        string reason =
            "This issue was re-invoked "
            + request.MaxIdle.ToString(CultureInfo.InvariantCulture)
            + " times to produce an implementation plan, but none was posted. Check agent transcripts / orchestrator"
            + " logs for a session ending without output. Blocking this issue until a human investigates; removing"
            + " Blocked grants a fresh idle budget.";
        string withDiagnostic = this.WithLastDiagnostic(request: request, reason: reason);

        return this.Block(
            request: request,
            reason: withDiagnostic,
            status: "idle budget exhausted with no plan ever posted - blocking"
        );
    }

    // The self-heal: Blocked with the plan gate's instruction, and once it is there the marker that limits it to once
    // per drift episode
    private IssuePathDecision SelfHeal(IssuePathRequest request)
    {
        string reason =
            "This issue has a posted Implementation Plan with no human approval since, but the Blocked label was never"
            + " applied - self-healing by applying it now. "
            + (request.HasBoard ? PlanApprovalBoardInstruction : PlanApprovalCommentInstruction);

        bool applied = this.ApplyWithReason(request: request, reason: reason);

        if (applied && !this._tools.Mark(request: request, kind: PLAN_BLOCK))
        {
            string warning =
                "Failed to write plan-block self-heal marker for Issue #"
                + request.Number
                + " - a human clearing Blocked without approving may see it re-applied once more than intended";
            this._tools.Warn(warning);
        }

        return IssuePathDecision.Notified(
            counter: UnchangedCounter,
            status: "plan posted but never marked Blocked - self-healing",
            notice: reason
        );
    }

    private IssuePathDecision Block(IssuePathRequest request, string reason, string status)
    {
        _ = this.ApplyWithReason(request: request, reason: reason);

        return IssuePathDecision.Notified(counter: UnchangedCounter, status: status, notice: reason);
    }

    // apply_blocked_label_with_reason less the notice: whether the label was confirmed
    private bool ApplyWithReason(IssuePathRequest request, string reason)
    {
        if (!this.ApplyBlockedLabel(request))
        {
            return false;
        }

        this._tools.Comment(request: request, body: reason);
        this.MarkCappedForForgiveness(request);

        return true;
    }

    private bool ApplyBlockedLabel(IssuePathRequest request)
    {
        this._tools.AddBlockedLabel(request);

        if (this._tools.BlockedLabelIsLive(request))
        {
            return true;
        }

        this._tools.CreateBlockedLabel(request);
        this._tools.AddBlockedLabel(request);

        if (this._tools.BlockedLabelIsLive(request))
        {
            return true;
        }

        string warning = "Failed to verify Blocked label on " + Prefix(request) + " after retry";
        this._tools.Warn(warning);

        return false;
    }

    // mark_capped_block_for_forgiveness Issue: the runaway-blocked marker for an Issue at either cap, so a human
    // clearing Blocked hands it a fresh budget; counters that cannot be read leave it unwritten
    internal void MarkCappedForForgiveness(IssuePathRequest request)
    {
        (int Total, int Idle)? counts = this._tools.InvocationCounts(request);

        if (counts is not { } known)
        {
            string unread =
                "Could not read the invocation counters of "
                + Prefix(request)
                + ": the runaway-blocked marker is not written this time";
            this._tools.Warn(unread);

            return;
        }

        if (known.Total < request.MaxTotal && known.Idle < request.MaxIdle)
        {
            return;
        }

        if (!this._tools.Mark(request: request, kind: RUNAWAY_BLOCKED))
        {
            string unwritten =
                "Failed to write runaway-blocked marker for "
                + Prefix(request)
                + ": invocation budget will not auto-reset once a human clears the Blocked label";
            this._tools.Warn(unwritten);
        }
    }

    // append_last_diagnostic_to_reason Issue: the last session's diagnostic, cut for display and its backticks made
    // quotes so it cannot close the fence, under a heading in a code fence; the reason as it is without one
    private string WithLastDiagnostic(IssuePathRequest request, string reason)
    {
        string diagnostic = this._tools.LastDiagnostic(request);

        if (diagnostic.Length == 0)
        {
            return reason;
        }

        string shown = (this._tools.Truncate(request: request, text: diagnostic) ?? diagnostic).Replace(
            oldChar: '`',
            newChar: '\''
        );

        return reason + "\n\nLast session's diagnostic:\n```\n" + shown + "\n```";
    }
}
