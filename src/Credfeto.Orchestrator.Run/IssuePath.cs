using System;
using Credfeto.Orchestrator.Fingerprints;
using Credfeto.Orchestrator.Predicates;

namespace Credfeto.Orchestrator.Run;

// An Issue's path from its board read on (slices 125 and 126 of 128 of #252), as oneshot's Issue block took it: the
// plan-block marker cleared once the card is at or past Approved, the fingerprint against the saved one, then for an
// unchanged Issue the plan comment, an orphaned branch's recovery, a resumable branch, the idle budget and the plan gate
// with its Blocked writes and self-heal, and last the stand-off from a pull request a human is developing. The board's
// two answers come from bash's own read, so the gate is exactly as strict as before: an Issue whose card is not at or
// past Approved and which has a plan posted is never worked while unchanged, whatever its idle budget; the self-heal
// only adds Blocked
public sealed partial class IssuePath
{
    public const string Work = "work";

    public const string Skip = "skip";

    public const string Died = "died";

    // The counters oneshot adds one to for a skipped Issue
    public const string UnchangedCounter = "unchanged";

    public const string ErrorCounter = "error";

    public const string HumanDrivenCounter = "human-driven";

    private const string SKIPPING = " - skipping this item for now";

    private const string PLAN_BLOCK = "plan-block";

    private readonly IFingerprintCalculator _fingerprints;
    private readonly IIssuePathTools _tools;

    public IssuePath(IIssuePathTools tools, IFingerprintCalculator fingerprints)
    {
        this._tools = tools;
        this._fingerprints = fingerprints;
    }

    public IssuePathDecision Decide(IssuePathRequest request)
    {
        if (request.PlanApprovedOrLater)
        {
            // Best-effort, as clear_issue_plan_block_marker was: a marker kept only holds back a later self-heal
            _ = this._tools.Clear(request: request, kind: PLAN_BLOCK);
        }

        string? fingerprint = this.Fingerprint(request);

        if (fingerprint is null)
        {
            string died = "Failed to compute fingerprint for " + Prefix(request);

            return IssuePathDecision.Dies(died);
        }

        string saved = this._tools.SavedFingerprint(request);
        bool unchanged = saved.Length > 0 && StringComparer.Ordinal.Equals(x: fingerprint, y: saved);
        IssuePathDecision? decided = unchanged ? this.DecideUnchanged(request) : null;
        bool notWorked = decided is not null && !StringComparer.Ordinal.Equals(x: decided.Verdict, y: Work);
        IssuePathDecision? final = notWorked ? decided : null;
        bool idleAdvance = decided?.IdleAdvance ?? false;

        return final
            ?? this.StandOff(request)
            ?? IssuePathDecision.Worked(fingerprint: fingerprint, idleAdvance: idleAdvance);
    }

    internal string? Fingerprint(IssuePathRequest request)
    {
        string planApproved = request.PlanApproved ? "true" : "false";

        try
        {
            return this._fingerprints.Issue(
                issueJson: request.IssueJson,
                trustedLoginsJson: request.TrustedLogins,
                planApproved: planApproved,
                schemaVersion: request.SchemaVersion
            );
        }
        catch (FingerprintException)
        {
            return null;
        }
    }

    // oneshot's unchanged-fingerprint tree: a work verdict (its fingerprint left to Decide) falls through to the
    // stand-off check
    private IssuePathDecision DecideUnchanged(IssuePathRequest request)
    {
        PredicateAnswer plan = IssuePredicates.HasPlanComment(request.IssueJson);

        if (plan.Problem is not null)
        {
            return this.SkipWithWarning(
                request: request,
                message: "could not tell whether it has a plan - retrying next tick",
                status: "could not tell whether it has a plan" + SKIPPING
            );
        }

        IssuePathDecision? recovered = this.RecoverOrResume(request);

        if (recovered is not null)
        {
            return recovered;
        }

        bool hasPlan = plan.Holds;

        if (!request.PlanApprovedOrLater && hasPlan)
        {
            // The plan gate: a plan posted and the card not at or past Approved. The Issue is never worked here
            return this.Exhausted(request: request, hasPlan: true);
        }

        (int Total, int Idle)? counts = this._tools.InvocationCounts(request);

        if (counts is not { } known)
        {
            return this.SkipWithWarning(
                request: request,
                message: "could not read its invocation counters - retrying next tick",
                status: "could not read the invocation counters" + SKIPPING
            );
        }

        if (known.Idle >= request.MaxIdle)
        {
            return this.Exhausted(request: request, hasPlan: hasPlan);
        }

        string why = request.PlanApprovedOrLater
            ? ": fingerprint unchanged but plan approved - re-invoking to check progress"
            : ": fingerprint unchanged with no plan ever posted, re-invoking to plan";
        string line = Prefix(request) + why;
        this._tools.Info(line);

        return IssuePathDecision.Worked(fingerprint: string.Empty, idleAdvance: true);
    }

    // An unchanged Issue not worked: Blocked for a spent idle budget (approved, or never planned), the self-heal of a
    // plan awaiting sign-off that was never marked Blocked, or plainly unchanged; each counted as unchanged
    private IssuePathDecision Exhausted(IssuePathRequest request, bool hasPlan)
    {
        string prefix = Prefix(request);

        if (request.PlanApprovedOrLater)
        {
            this._tools.Info(prefix + ": idle budget exhausted with plan approved but no progress - blocking");

            return this.BlockForNoProgress(request);
        }

        if (hasPlan && this.AwaitsSelfHeal(request))
        {
            this._tools.Info(prefix + ": plan posted but never marked Blocked - self-healing");

            return this.SelfHeal(request);
        }

        if (!hasPlan)
        {
            this._tools.Info(prefix + ": idle budget exhausted with no plan ever posted, blocking");

            return this.BlockForNoPlan(request);
        }

        this._tools.Info(prefix + " unchanged - skipping");

        return IssuePathDecision.Skipped(counter: UnchangedCounter, status: "unchanged - skipping");
    }

    // Whether the self-heal applies: the marker is definitely absent and the plan has no human sign-off after it, as
    // the trusted people (not the trusted Apps) count it; an answer that could not be read is no self-heal
    private bool AwaitsSelfHeal(IssuePathRequest request)
    {
        if (this._tools.Marked(request: request, kind: PLAN_BLOCK) is not false)
        {
            return false;
        }

        string trustedUsersJson = request.TrustedUsers.Length == 0 ? "null" : request.TrustedUsers;

        PredicateAnswer signedOff = IssuePredicates.HasHumanPlanApproval(
            issueJson: request.IssueJson,
            meLogin: request.Me,
            trustedLoginsJson: trustedUsersJson
        );

        return signedOff.Problem is null && !signedOff.Holds;
    }

    private IssuePathDecision SkipWithWarning(IssuePathRequest request, string message, string status)
    {
        string line = "Skipping " + Prefix(request) + ": " + message;
        this._tools.Warn(line);

        return IssuePathDecision.Skipped(counter: ErrorCounter, status: status);
    }

    private static string Prefix(IssuePathRequest request)
    {
        return "Issue #" + request.Number + " in " + request.Repository;
    }
}
