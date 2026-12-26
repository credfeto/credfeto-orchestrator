using System;
using System.Text;
using Credfeto.Orchestrator.Fingerprints;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// An Issue's path from its fingerprint on (slice 125 of 128 of #252): the plan gate is exactly as strict as bash's, so
// an Issue with a plan posted and no board sign-off is never worked while unchanged, and every branch that would write is
// refused, leaving it to bash
public sealed class IssuePathTests : TestBase
{
    private const string NO_PLAN =
        """{"title":"T","body":"B","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}""";

    private const string WITH_PLAN =
        """{"title":"T","body":"B","state":"OPEN","labels":[],"comments":[{"author":{"login":"bot"},"authorAssociation":"NONE","body":"## Implementation Plan\nsteps"}],"assignees":[],"milestone":null}""";

    private const string TRUSTED = """["owner"]""";

    private readonly FingerprintCalculator _fingerprints = new();
    private readonly FakeIssuePathTools _tools = new();

    [Fact]
    public void AnUnapprovedUnchangedIssueWithAPlanIsNeverWorkedWhateverItsBudget()
    {
        IssuePathRequest request = Request(json: WITH_PLAN, approved: false, orLater: false);
        this._tools.Saved = this.Fingerprint(request);
        this._tools.Counts = (0, 0);

        IssuePathDecision decision = this.Path().Decide(request);

        Assert.Equal(expected: IssuePath.Unchanged, actual: decision.Verdict);
        Assert.False(condition: decision.IdleAdvance, userMessage: "no idle advance");
        Assert.DoesNotContain(expected: "invocations", collection: this._tools.Calls, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public void NoReadAnswerLetsAnUnapprovedUnchangedIssueWithAPlanBeWorked()
    {
        bool?[] markers = [true, false, null];
        (int Total, int Idle)?[] counts = [null, (0, 0), (9, 9)];
        string?[] stale = [null, string.Empty];

        foreach (bool? marked in markers)
        {
            foreach ((int Total, int Idle)? count in counts)
            {
                foreach (string? branch in stale)
                {
                    FakeIssuePathTools tools = new()
                    {
                        Marked = marked,
                        Counts = count,
                        Stale = branch,
                    };
                    IssuePathRequest request = Request(json: WITH_PLAN, approved: false, orLater: false);
                    tools.Saved = this.Fingerprint(request);

                    IssuePathDecision decision = new IssuePath(tools: tools, fingerprints: this._fingerprints).Decide(
                        request
                    );

                    Assert.NotEqual(
                        expected: IssuePath.Work,
                        actual: decision.Verdict,
                        comparer: StringComparer.Ordinal
                    );
                }
            }
        }
    }

    [Fact]
    public void AnUnapprovedUnchangedIssueAwaitingSignOffIsLeftToBashsSelfHeal()
    {
        IssuePathRequest request = Request(json: WITH_PLAN, approved: false, orLater: false);
        this._tools.Saved = this.Fingerprint(request);
        this._tools.Marked = false;

        IssuePathDecision decision = this.Path().Decide(request);

        Assert.Equal(expected: IssuePath.Refused, actual: decision.Verdict);
    }

    [Fact]
    public void AnUnapprovedUnchangedIssueWhoseMarkerCannotBeReadIsSkippedNotWorked()
    {
        IssuePathRequest request = Request(json: WITH_PLAN, approved: false, orLater: false);
        this._tools.Saved = this.Fingerprint(request);
        this._tools.Marked = null;

        IssuePathDecision decision = this.Path().Decide(request);

        Assert.Equal(expected: IssuePath.Unchanged, actual: decision.Verdict);
    }

    [Fact]
    public void AChangedUnapprovedIssueIsWorkedWithItsFingerprintTakenUnapproved()
    {
        IssuePathRequest request = Request(json: WITH_PLAN, approved: false, orLater: false);
        this._tools.Saved = "older";

        IssuePathDecision decision = this.Path().Decide(request);

        Assert.Equal(expected: IssuePath.Work, actual: decision.Verdict);
        Assert.Equal(expected: this.Fingerprint(request), actual: decision.Fingerprint);
        Assert.False(condition: decision.IdleAdvance, userMessage: "a change is not an idle advance");
    }

    [Fact]
    public void AnIssueWithNoSavedFingerprintIsWorked()
    {
        IssuePathDecision decision = this.Path().Decide(Request(json: NO_PLAN, approved: false, orLater: false));

        Assert.Equal(expected: IssuePath.Work, actual: decision.Verdict);
        Assert.Equal(expected: ["saved-fingerprint"], actual: this._tools.Calls);
    }

    [Fact]
    public void AnApprovedUnchangedIssueAdvancesWhileItsBudgetLasts()
    {
        IssuePathRequest request = Request(json: WITH_PLAN, approved: true, orLater: true);
        this._tools.Saved = this.Fingerprint(request);
        this._tools.Counts = (4, 2);

        IssuePathDecision decision = this.Path().Decide(request);

        Assert.Equal(expected: IssuePath.Work, actual: decision.Verdict);
        Assert.True(condition: decision.IdleAdvance, userMessage: "idle advance");
        Assert.Equal(
            expected: "Issue #7 in acme/r1: fingerprint unchanged but plan approved - re-invoking to check progress",
            actual: decision.Message
        );
    }

    [Fact]
    public void TheFingerprintTakesExactlyApprovedWhileTheAdvanceTakesAtOrPastApproved()
    {
        IssuePathRequest request = Request(json: WITH_PLAN, approved: false, orLater: true);
        this._tools.Saved = this.Fingerprint(request);

        IssuePathDecision decision = this.Path().Decide(request);

        Assert.Equal(expected: IssuePath.Work, actual: decision.Verdict);
        Assert.True(condition: decision.IdleAdvance, userMessage: "advanced past Approved");
        Assert.NotEqual(
            expected: this.Fingerprint(request with { PlanApproved = true }),
            actual: decision.Fingerprint,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public void AnUnchangedIssueWithNoPlanAdvancesToPlan()
    {
        IssuePathRequest request = Request(json: NO_PLAN, approved: false, orLater: false);
        this._tools.Saved = this.Fingerprint(request);

        IssuePathDecision decision = this.Path().Decide(request);

        Assert.Equal(expected: IssuePath.Work, actual: decision.Verdict);
        Assert.Equal(
            expected: "Issue #7 in acme/r1: fingerprint unchanged with no plan ever posted, re-invoking to plan",
            actual: decision.Message
        );
    }

    [Fact]
    public void AnExhaustedBudgetIsLeftToBashToBlock()
    {
        IssuePathRequest request = Request(json: WITH_PLAN, approved: true, orLater: true);
        this._tools.Saved = this.Fingerprint(request);
        this._tools.Counts = (9, 3);

        Assert.Equal(expected: IssuePath.Refused, actual: this.Path().Decide(request).Verdict);
    }

    [Fact]
    public void CountersThatCannotBeReadSkipTheIssue()
    {
        IssuePathRequest request = Request(json: WITH_PLAN, approved: true, orLater: true);
        this._tools.Saved = this.Fingerprint(request);
        this._tools.Counts = null;

        IssuePathDecision decision = this.Path().Decide(request);

        Assert.Equal(expected: IssuePath.CountersUnknown, actual: decision.Verdict);
        Assert.Equal(
            expected: "could not read the invocation counters - skipping this item for now",
            actual: decision.Status
        );
    }

    [Fact]
    public void ACheckoutOffMainIsLeftToBashsRecovery()
    {
        IssuePathRequest request = Request(json: WITH_PLAN, approved: false, orLater: false);
        this._tools.Saved = this.Fingerprint(request);
        this._tools.Branch = "feat/7-x";

        Assert.Equal(expected: IssuePath.Refused, actual: this.Path().Decide(request).Verdict);
    }

    [Fact]
    public void AResumableBranchIsLeftToBash()
    {
        IssuePathRequest request = Request(json: WITH_PLAN, approved: false, orLater: false);
        this._tools.Saved = this.Fingerprint(request);
        this._tools.Stale = "feat/7-x";

        Assert.Equal(expected: IssuePath.Refused, actual: this.Path().Decide(request).Verdict);
    }

    [Fact]
    public void JsonTheFingerprintCannotReadDiesAsBashDid()
    {
        IssuePathDecision decision = this.Path().Decide(Request(json: "{", approved: true, orLater: true));

        Assert.Equal(expected: IssuePath.Died, actual: decision.Verdict);
        Assert.Empty(this._tools.Calls);
    }

    [Fact]
    public void ATakeIsAnsweredAsNulTerminatedFields()
    {
        IssuePathRequest request = Request(json: WITH_PLAN, approved: false, orLater: false);
        this._tools.Saved = this.Fingerprint(request);

        string answer = Encoding.UTF8.GetString(this.Path().Take(request));

        Assert.Equal(
            expected: "issue\0unchanged\0"
                + this.Fingerprint(request)
                + "\00\0Issue #7 in acme/r1 unchanged - skipping\0unchanged - skipping\0",
            actual: answer
        );
    }

    [Fact]
    public void AToolNotRunByItsPathIsRefused()
    {
        IssuePathRequest request = Request(json: NO_PLAN, approved: false, orLater: false) with { Command = "tool" };

        Assert.Equal(expected: IssuePath.RefusedAnswer, actual: this.Path().Take(request));
        Assert.Empty(this._tools.Calls);
    }

    private IssuePath Path()
    {
        return new(tools: this._tools, fingerprints: this._fingerprints);
    }

    private string Fingerprint(IssuePathRequest request)
    {
        return this._fingerprints.Issue(
            issueJson: request.IssueJson,
            trustedLoginsJson: request.TrustedLogins,
            planApproved: request.PlanApproved ? "true" : "false",
            schemaVersion: request.SchemaVersion
        );
    }

    private static IssuePathRequest Request(string json, bool approved, bool orLater)
    {
        return new(
            Index: 0,
            Number: "7",
            Repository: "acme/r1",
            Command: "/opt/tool",
            CheckoutDirectory: "/w",
            SessionDirectory: "/s",
            CharacterType: "C.UTF-8",
            Collation: "C.UTF-8",
            SchemaVersion: 3,
            MaxIdle: 3,
            Me: "bot",
            PlanApproved: approved,
            PlanApprovedOrLater: orLater,
            TrustedLogins: TRUSTED,
            IssueJson: json
        );
    }
}
