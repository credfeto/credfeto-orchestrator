using System;
using System.Text;
using Credfeto.Orchestrator.Fingerprints;
using Credfeto.Orchestrator.Predicates;

namespace Credfeto.Orchestrator.Run;

// An Issue's path from its fingerprint on (slice 125 of 128 of #252), as oneshot's Issue block took it after the board
// read: the fingerprint against the saved one, then for an unchanged Issue the plan comment, the checkout's branch, a
// resumable branch, the idle budget and the plan gate. The board's two answers come from bash's own read, so the gate is
// exactly as strict as before: an Issue whose card is not at or past Approved and which has a plan posted is never
// worked while unchanged, whatever its idle budget. The path only reads; every branch that would write (an orphaned
// branch's recovery, a resumable branch, the idle-exhausted and self-heal Blocked writes) is refused, so bash takes
// those as it did
public sealed class IssuePath
{
    public const string Work = "work";

    public const string Unchanged = "unchanged";

    public const string PlanUnknown = "plan-unknown";

    public const string CountersUnknown = "counters-unknown";

    public const string Died = "died";

    public const string Refused = "refused";

    private const string SKIPPING = " - skipping this item for now";

    private readonly IFingerprintCalculator _fingerprints;
    private readonly IIssuePathTools _tools;

    public IssuePath(IIssuePathTools tools, IFingerprintCalculator fingerprints)
    {
        this._tools = tools;
        this._fingerprints = fingerprints;
    }

    public static byte[] RefusedAnswer => Answer(IssuePathDecision.Refuse);

    // The answer to the request: "issue", the verdict, the fingerprint, 1 for an idle advance (else 0), the line to log
    // and the item's status, each NUL-terminated; refused for a tool bash does not run by its path
    public byte[] Take(IssuePathRequest request)
    {
        return request.Command.Length > 0 && request.Command[0] == '/' ? Answer(this.Decide(request)) : RefusedAnswer;
    }

    public IssuePathDecision Decide(IssuePathRequest request)
    {
        string fingerprint;
        string planApproved = request.PlanApproved ? "true" : "false";

        try
        {
            fingerprint = this._fingerprints.Issue(
                issueJson: request.IssueJson,
                trustedLoginsJson: request.TrustedLogins,
                planApproved: planApproved,
                schemaVersion: request.SchemaVersion
            );
        }
        catch (FingerprintException)
        {
            return new(
                Verdict: Died,
                Fingerprint: string.Empty,
                IdleAdvance: false,
                Message: string.Empty,
                Status: string.Empty
            );
        }

        string saved = this._tools.SavedFingerprint(request);

        return saved.Length == 0 || !StringComparer.Ordinal.Equals(x: fingerprint, y: saved)
            ? new(
                Verdict: Work,
                Fingerprint: fingerprint,
                IdleAdvance: false,
                Message: string.Empty,
                Status: string.Empty
            )
            : this.DecideUnchanged(request: request, fingerprint: fingerprint);
    }

    // oneshot's unchanged-fingerprint tree
    private IssuePathDecision DecideUnchanged(IssuePathRequest request, string fingerprint)
    {
        PredicateAnswer plan = IssuePredicates.HasPlanComment(request.IssueJson);

        if (plan.Problem is not null)
        {
            return Skip(
                request: request,
                verdict: PlanUnknown,
                message: "could not tell whether it has a plan - retrying next tick",
                status: "could not tell whether it has a plan" + SKIPPING
            );
        }

        if (this.MayRecoverOrResume(request))
        {
            return IssuePathDecision.Refuse;
        }

        bool hasPlan = plan.Holds;

        if (request.PlanApprovedOrLater || !hasPlan)
        {
            return this.DecideAdvance(request: request, fingerprint: fingerprint);
        }

        // The plan gate: a plan posted and the card not at or past Approved. The Issue is never worked here; only the
        // self-heal (a plan awaiting sign-off that was never marked Blocked) differs, and it writes, so bash takes it
        return this.AwaitsSelfHeal(request)
            ? IssuePathDecision.Refuse
            : new(
                Verdict: Unchanged,
                Fingerprint: fingerprint,
                IdleAdvance: false,
                Message: Prefix(request) + " unchanged - skipping",
                Status: "unchanged - skipping"
            );
    }

    // Whether bash's recover_orphaned_branch could switch the checkout (it is not on main) or
    // resolve_resumable_issue_branch could find a branch to resume: both are bash's to take
    private bool MayRecoverOrResume(IssuePathRequest request)
    {
        if (!this._tools.HasGitDirectory(request))
        {
            return false;
        }

        string? branch = this._tools.CurrentBranch(request);

        return branch is not null && !StringComparer.Ordinal.Equals(x: branch, y: "main")
            || !string.IsNullOrEmpty(this._tools.StaleIssueBranch(request));
    }

    // issue_should_advance_unchanged for an Issue that is approved or has no plan: worked while the idle budget lasts;
    // past it bash blocks the Issue
    private IssuePathDecision DecideAdvance(IssuePathRequest request, string fingerprint)
    {
        (int Total, int Idle)? counts = this._tools.InvocationCounts(request);

        if (counts is not { } known)
        {
            return Skip(
                request: request,
                verdict: CountersUnknown,
                message: "could not read its invocation counters - retrying next tick",
                status: "could not read the invocation counters" + SKIPPING
            );
        }

        if (known.Idle >= request.MaxIdle)
        {
            return IssuePathDecision.Refuse;
        }

        string why = request.PlanApprovedOrLater
            ? ": fingerprint unchanged but plan approved - re-invoking to check progress"
            : ": fingerprint unchanged with no plan ever posted, re-invoking to plan";

        return new(
            Verdict: Work,
            Fingerprint: fingerprint,
            IdleAdvance: true,
            Message: Prefix(request) + why,
            Status: string.Empty
        );
    }

    // Whether the self-heal applies: the marker is definitely absent and the plan has no human sign-off after it
    private bool AwaitsSelfHeal(IssuePathRequest request)
    {
        if (this._tools.PlanBlockMarked(request) is not false)
        {
            return false;
        }

        string trustedLoginsJson = request.TrustedLogins.Length == 0 ? "null" : request.TrustedLogins;

        PredicateAnswer signedOff = IssuePredicates.HasHumanPlanApproval(
            issueJson: request.IssueJson,
            meLogin: request.Me,
            trustedLoginsJson: trustedLoginsJson
        );

        return signedOff.Problem is null && !signedOff.Holds;
    }

    private static IssuePathDecision Skip(IssuePathRequest request, string verdict, string message, string status)
    {
        return new(
            Verdict: verdict,
            Fingerprint: string.Empty,
            IdleAdvance: false,
            Message: "Skipping Issue #" + request.Number + " in " + request.Repository + ": " + message,
            Status: status
        );
    }

    private static string Prefix(IssuePathRequest request)
    {
        return "Issue #" + request.Number + " in " + request.Repository;
    }

    private static byte[] Answer(IssuePathDecision decision)
    {
        string idleAdvance = decision.IdleAdvance ? "1" : "0";

        return Encoding.UTF8.GetBytes(
            "issue\0"
                + decision.Verdict
                + "\0"
                + decision.Fingerprint
                + "\0"
                + idleAdvance
                + "\0"
                + decision.Message
                + "\0"
                + decision.Status
                + "\0"
        );
    }
}
