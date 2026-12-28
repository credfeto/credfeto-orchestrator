using System;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// An Issue's path from its board read on (slices 125 and 126 of 128 of #252): the fingerprint, the plan gate (exactly as
// strict as bash's: an Issue with a plan posted and no board sign-off is never worked while unchanged), the idle budget
// and the counters
public sealed class IssuePathTests : TestBase
{
    private readonly FakeIssuePathTools _tools = new();

    [Fact]
    public void AChangedIssueIsWorkedWithItsFingerprintAfterTheStandOffCheck()
    {
        IssuePathRequest request = IssuePaths.Request(json: IssuePaths.WITH_PLAN, approved: false, orLater: false);
        this._tools.Saved = "older";

        IssuePathDecision decision = this.Decide(request);

        Assert.Equal(expected: IssuePath.Work, actual: decision.Verdict);
        Assert.Equal(expected: IssuePaths.Fingerprint(request), actual: decision.Fingerprint);
        Assert.False(condition: decision.IdleAdvance, userMessage: "a change is not an idle advance");
        Assert.Equal(expected: ["saved-fingerprint", "standoff-candidates"], actual: this._tools.Calls);
    }

    [Fact]
    public void AnIssueWithNoSavedFingerprintIsWorked()
    {
        IssuePathDecision decision = this.Decide(
            IssuePaths.Request(json: IssuePaths.NO_PLAN, approved: false, orLater: false)
        );

        Assert.Equal(expected: IssuePath.Work, actual: decision.Verdict);
    }

    [Fact]
    public void ACardAtOrPastApprovedClearsThePlanBlockMarkerFirst()
    {
        _ = this.Decide(IssuePaths.Request(json: IssuePaths.NO_PLAN, approved: false, orLater: true));

        Assert.Equal(expected: "clear plan-block", actual: this._tools.Calls[0]);
    }

    [Fact]
    public void AnUnapprovedUnchangedIssueWithAPlanIsSkippedWithoutReadingItsBudget()
    {
        IssuePathRequest request = this.Unchanged(json: IssuePaths.WITH_PLAN, approved: false, orLater: false);

        IssuePathDecision decision = this.Decide(request);

        Assert.Equal(expected: IssuePath.Skip, actual: decision.Verdict);
        Assert.Equal(expected: IssuePath.UnchangedCounter, actual: decision.Counter);
        Assert.Equal(expected: "unchanged - skipping", actual: decision.Status);
        Assert.Equal(expected: ["info: Issue #7 in acme/r1 unchanged - skipping"], actual: this._tools.Lines);
        Assert.DoesNotContain(expected: "invocations", collection: this._tools.Calls, comparer: StringComparer.Ordinal);
    }

    // The plan gate: with the checkout on main and no branch to resume, nothing any read answers lets an unchanged
    // Issue with a plan and no board sign-off be worked
    [Fact]
    public void NoReadAnswerLetsAnUnapprovedUnchangedIssueWithAPlanBeWorked()
    {
        bool?[] markers = [true, false, null];
        (int Total, int Idle)?[] counts = [null, (0, 0), (9, 9)];
        string[] plans = [IssuePaths.WITH_PLAN, IssuePaths.WITH_SIGNED_OFF_PLAN];

        foreach (bool? marked in markers)
        {
            foreach ((int Total, int Idle)? count in counts)
            {
                foreach (string plan in plans)
                {
                    FakeIssuePathTools tools = new() { PlanBlock = marked, Counts = count };
                    IssuePathRequest request = IssuePaths.Request(json: plan, approved: false, orLater: false);
                    tools.Saved = IssuePaths.Fingerprint(request);

                    IssuePathDecision decision = IssuePaths.Path(tools).Decide(request);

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
    public void AnApprovedUnchangedIssueAdvancesWhileItsBudgetLasts()
    {
        IssuePathRequest request = this.Unchanged(json: IssuePaths.WITH_PLAN, approved: true, orLater: true);
        this._tools.Counts = (4, 2);

        IssuePathDecision decision = this.Decide(request);

        Assert.Equal(expected: IssuePath.Work, actual: decision.Verdict);
        Assert.True(condition: decision.IdleAdvance, userMessage: "idle advance");
        Assert.Equal(expected: IssuePaths.Fingerprint(request), actual: decision.Fingerprint);
        Assert.Contains(
            expected: "info: Issue #7 in acme/r1: fingerprint unchanged but plan approved - re-invoking to check progress",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public void TheFingerprintTakesExactlyApprovedWhileTheAdvanceTakesAtOrPastApproved()
    {
        IssuePathRequest request = this.Unchanged(json: IssuePaths.WITH_PLAN, approved: false, orLater: true);

        IssuePathDecision decision = this.Decide(request);

        Assert.Equal(expected: IssuePath.Work, actual: decision.Verdict);
        Assert.True(condition: decision.IdleAdvance, userMessage: "advanced past Approved");
        Assert.NotEqual(
            expected: IssuePaths.Fingerprint(request with { PlanApproved = true }),
            actual: decision.Fingerprint,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public void AnUnchangedIssueWithNoPlanAdvancesToPlan()
    {
        this.Decide(this.Unchanged(json: IssuePaths.NO_PLAN, approved: false, orLater: false));

        Assert.Contains(
            expected: "info: Issue #7 in acme/r1: fingerprint unchanged with no plan ever posted, re-invoking to plan",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public void CountersThatCannotBeReadSkipTheIssueAsAnError()
    {
        IssuePathRequest request = this.Unchanged(json: IssuePaths.WITH_PLAN, approved: true, orLater: true);
        this._tools.Counts = null;

        IssuePathDecision decision = this.Decide(request);

        Assert.Equal(expected: IssuePath.ErrorCounter, actual: decision.Counter);
        Assert.Equal(
            expected: "could not read the invocation counters - skipping this item for now",
            actual: decision.Status
        );
        Assert.Equal(
            expected:
            [
                "warn: Skipping Issue #7 in acme/r1: could not read its invocation counters - retrying next tick",
            ],
            actual: this._tools.Lines
        );
    }

    [Fact]
    public void JsonTheFingerprintCannotReadDiesAsBashDid()
    {
        IssuePathDecision decision = this.Decide(IssuePaths.Request(json: "{", approved: false, orLater: false));

        Assert.Equal(expected: IssuePath.Died, actual: decision.Verdict);
        Assert.Equal(expected: "Failed to compute fingerprint for Issue #7 in acme/r1", actual: decision.Message);
        Assert.Empty(this._tools.Calls);
    }

    [Fact]
    public void TheAnswerIsNulEndedFields()
    {
        IssuePathDecision decision = IssuePathDecision.Notified(counter: "unchanged", status: "s", notice: "why");

        Assert.Equal(
            expected: "issue\0skip\0\00\0unchanged\0s\0why\0\0\0\0\0\0\00\00\00\0",
            actual: Encoding.UTF8.GetString(IssuePath.Answer(IssueEntryDecision.Early(decision)))
        );
    }

    private IssuePathRequest Unchanged(string json, bool approved, bool orLater)
    {
        IssuePathRequest request = IssuePaths.Request(json: json, approved: approved, orLater: orLater);
        this._tools.Saved = IssuePaths.Fingerprint(request);

        return request;
    }

    private IssuePathDecision Decide(IssuePathRequest request)
    {
        return IssuePaths.Path(this._tools).Decide(request);
    }
}
