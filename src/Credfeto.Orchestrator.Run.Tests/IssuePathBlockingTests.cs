using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The Blocked writes of an unchanged Issue (slice 126 of 128 of #252): a spent idle budget, approved or never planned,
// and the self-heal of a plan awaiting sign-off that was never marked Blocked. Each is counted as unchanged and hands
// its reason back for oneshot's Discord blocked notice
public sealed class IssuePathBlockingTests : TestBase
{
    private readonly FakeIssuePathTools _tools = new();

    [Fact]
    public void AnApprovedIssueWithASpentBudgetIsBlockedWithTheLastDiagnosticFenced()
    {
        IssuePathRequest request = this.Unchanged(json: IssuePaths.WITH_PLAN, approved: true, orLater: true);
        this._tools.Counts = (4, 3);
        this._tools.Diagnostic = "ran `rm -rf /`";

        IssuePathDecision decision = this.Decide(request);

        Assert.Equal(expected: IssuePath.Skip, actual: decision.Verdict);
        Assert.Equal(expected: IssuePath.UnchangedCounter, actual: decision.Counter);
        Assert.Equal(
            expected: "idle budget exhausted with plan approved but no progress - blocking",
            actual: decision.Status
        );
        string reason =
            "This issue's plan is approved but no further progress (e.g. a Pull Request) has been observed, and the"
            + " automation's idle-invocation budget (3) is exhausted. Blocking this issue until a human investigates."
            + "\n\nLast session's diagnostic:\n```\nran 'rm -rf /'\n```";
        Assert.Equal(expected: [reason], actual: this._tools.Comments);
        Assert.Equal(expected: reason, actual: decision.Notice);
        Assert.Contains(
            expected: "mark runaway-blocked",
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public void AnIssueNeverPlannedWithASpentBudgetIsBlocked()
    {
        IssuePathRequest request = this.Unchanged(json: IssuePaths.NO_PLAN, approved: false, orLater: false);
        this._tools.Counts = (1, 3);

        IssuePathDecision decision = this.Decide(request);

        Assert.Equal(expected: "idle budget exhausted with no plan ever posted - blocking", actual: decision.Status);
        Assert.StartsWith(
            expectedStartString: "This issue was re-invoked 3 times to produce an implementation plan, but none was posted.",
            actualString: decision.Notice,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expected: "info: Issue #7 in acme/r1: idle budget exhausted with no plan ever posted, blocking",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public void ASelfHealBelowBothCapsWritesNoRunawayMarker()
    {
        IssuePathRequest request = this.Unchanged(json: IssuePaths.WITH_PLAN, approved: false, orLater: false);
        this._tools.PlanBlock = false;
        this._tools.Counts = (1, 0);

        _ = this.Decide(request);

        Assert.DoesNotContain(
            expected: "mark runaway-blocked",
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public void CountersThatCannotBeReadAfterTheLabelLeaveTheRunawayMarkerUnwritten()
    {
        IssuePathRequest request = this.Unchanged(json: IssuePaths.WITH_PLAN, approved: false, orLater: false);
        this._tools.PlanBlock = false;
        this._tools.Counts = null;

        _ = this.Decide(request);

        Assert.Contains(
            expected: "warn: Could not read the invocation counters of Issue #7 in acme/r1: the runaway-blocked marker is"
                + " not written this time",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public void APlanAwaitingSignOffIsSelfHealedOnceWithTheBoardInstruction()
    {
        IssuePathRequest request = this.Unchanged(json: IssuePaths.WITH_PLAN, approved: false, orLater: false);
        this._tools.PlanBlock = false;

        IssuePathDecision decision = this.Decide(request);

        Assert.Equal(expected: "plan posted but never marked Blocked - self-healing", actual: decision.Status);
        Assert.Equal(expected: IssuePath.UnchangedCounter, actual: decision.Counter);
        Assert.EndsWith(
            expectedEndString: "set the Workflow board status to \"Approved\", and remove the Blocked label to approve it.",
            actualString: this._tools.Comments[0],
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(expected: "mark plan-block", collection: this._tools.Calls, comparer: StringComparer.Ordinal);
        Assert.Equal(expected: this._tools.Comments[0], actual: decision.Notice);
    }

    [Fact]
    public void WithoutABoardTheSelfHealAsksForASignOffComment()
    {
        IssuePathRequest request = this.Unchanged(json: IssuePaths.WITH_PLAN, approved: false, orLater: false) with
        {
            HasBoard = false,
        };
        this._tools.PlanBlock = false;

        _ = this.Decide(request);

        Assert.Contains(
            expectedSubstring: "post an approval comment after it",
            actualString: this._tools.Comments[0],
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public void ASignOffByATrustedPersonMeansNoSelfHeal()
    {
        IssuePathRequest request = this.Unchanged(
            json: IssuePaths.WITH_SIGNED_OFF_PLAN,
            approved: false,
            orLater: false
        );
        this._tools.PlanBlock = false;

        IssuePathDecision decision = this.Decide(request);

        Assert.Equal(expected: "unchanged - skipping", actual: decision.Status);
        Assert.Empty(this._tools.Comments);
    }

    [Fact]
    public void ASignOffByATrustedAppIsNoSignOffSoTheIssueIsSelfHealed()
    {
        IssuePathRequest request = this.Unchanged(
            json: IssuePaths.WITH_SIGNED_OFF_PLAN,
            approved: false,
            orLater: false
        ) with
        {
            TrustedUsers = """["someone-else"]""",
        };
        this._tools.PlanBlock = false;

        IssuePathDecision decision = this.Decide(request);

        Assert.Equal(expected: "plan posted but never marked Blocked - self-healing", actual: decision.Status);
    }

    [Fact]
    public void ALabelThatNeverLandsIsWarnedOfAndNeitherCommentedNorMarked()
    {
        IssuePathRequest request = this.Unchanged(json: IssuePaths.WITH_PLAN, approved: false, orLater: false);
        this._tools.PlanBlock = false;
        this._tools.LabelMisses = 2;

        IssuePathDecision decision = this.Decide(request);

        Assert.Equal(
            expected: ["add Blocked", "Blocked live?", "create Blocked", "add Blocked", "Blocked live?"],
            actual: this._tools.Calls.FindAll(call => call.Contains("Blocked", StringComparison.Ordinal)),
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expected: "warn: Failed to verify Blocked label on Issue #7 in acme/r1 after retry",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.Empty(this._tools.Comments);
        Assert.DoesNotContain(
            expected: "mark plan-block",
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
        Assert.NotEmpty(decision.Notice);
    }

    [Fact]
    public void ALabelThatLandsOnTheSecondTryIsCommentedOn()
    {
        IssuePathRequest request = this.Unchanged(json: IssuePaths.WITH_PLAN, approved: false, orLater: false);
        this._tools.PlanBlock = false;
        this._tools.LabelMisses = 1;

        _ = this.Decide(request);

        Assert.Single(this._tools.Comments);
    }

    [Fact]
    public void AMarkerThatCannotBeWrittenIsWarnedOf()
    {
        IssuePathRequest request = this.Unchanged(json: IssuePaths.WITH_PLAN, approved: false, orLater: false);
        this._tools.PlanBlock = false;
        this._tools.Marks = false;

        _ = this.Decide(request);

        Assert.Contains(
            expected: "warn: Failed to write plan-block self-heal marker for Issue #7 - a human clearing Blocked without"
                + " approving may see it re-applied once more than intended",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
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
