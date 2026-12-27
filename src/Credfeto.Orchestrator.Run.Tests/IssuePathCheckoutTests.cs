using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// An unchanged Issue's checkout and the stand-off (slice 126 of 128 of #252): a branch origin no longer has is left for
// main and the Issue re-run; a stalled branch with no open pull request is resumed; an Issue whose pull request a human
// is developing is stood off
public sealed class IssuePathCheckoutTests : TestBase
{
    private readonly FakeIssuePathTools _tools = new();

    [Fact]
    public void AnOrphanedBranchIsLeftForMainAndTheIssueReRun()
    {
        IssuePathRequest request = this.Unchanged();
        this._tools.Branch = "feat/7-x";
        this._tools.OnOrigin = 1;

        IssuePathDecision decision = this.Decide(request);

        Assert.Equal(expected: IssuePath.Work, actual: decision.Verdict);
        Assert.False(condition: decision.IdleAdvance, userMessage: "a recovery is not an idle advance");
        Assert.Equal(
            expected:
            [
                "warn: Branch 'feat/7-x' no longer exists on origin for acme/r1 - returning to main",
                "info: Issue #7 in acme/r1: fingerprint unchanged but repo was on an orphaned branch - re-running",
            ],
            actual: this._tools.Lines
        );
        Assert.Contains(expected: "rebase", collection: this._tools.Calls, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public void TheChangesAnOrphanedBranchLosesAreListedFirst()
    {
        IssuePathRequest request = this.Unchanged();
        this._tools.Branch = "feat/7-x";
        this._tools.OnOrigin = 1;
        this._tools.Changes = string.Join(separator: '\n', values: Array.ConvertAll(new int[25], _ => " M f"));

        _ = this.Decide(request);

        Assert.EndsWith(
            expectedEndString: "Files affected:\n"
                + string.Join(separator: '\n', values: Array.ConvertAll(new int[20], _ => " M f")),
            actualString: this._tools.Lines[0],
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public void ABranchOriginStillHasOrOneItCannotTellAboutIsLeftAlone()
    {
        int?[] answers = [0, 128, null];

        foreach (int? answer in answers)
        {
            FakeIssuePathTools tools = new() { Branch = "feat/7-x", OnOrigin = answer };
            IssuePathRequest request = IssuePaths.Request(json: IssuePaths.WITH_PLAN, approved: false, orLater: false);
            tools.Saved = IssuePaths.Fingerprint(request);

            IssuePathDecision decision = IssuePaths.Path(tools).Decide(request);

            Assert.Equal(expected: IssuePath.Skip, actual: decision.Verdict);
            Assert.DoesNotContain(expected: "checkout main", collection: tools.Calls, comparer: StringComparer.Ordinal);
        }
    }

    [Fact]
    public void ChangesThatCannotBeListedLeaveTheCheckoutAlone()
    {
        IssuePathRequest request = this.Unchanged();
        this._tools.Branch = "feat/7-x";
        this._tools.OnOrigin = 1;
        this._tools.Changes = null;

        _ = this.Decide(request);

        Assert.DoesNotContain(
            expected: "checkout main",
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expected: "warn: Could not list the uncommitted changes on orphaned branch 'feat/7-x' for acme/r1 - leaving"
                + " the checkout as it is",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public void AReturnToMainThatFailsDiesAsBashDid()
    {
        IssuePathRequest request = this.Unchanged();
        this._tools.Branch = "feat/7-x";
        this._tools.OnOrigin = 1;
        this._tools.CheckedOut = false;

        IssuePathDecision decision = this.Decide(request);

        Assert.Equal(expected: IssuePath.Died, actual: decision.Verdict);
        Assert.Equal(
            expected: "Failed to switch to main after orphaned branch 'feat/7-x' for acme/r1",
            actual: decision.Message
        );

        this._tools.CheckedOut = true;
        this._tools.Rebased = false;

        Assert.Equal(
            expected: "Failed to rebase origin/main after orphaned branch recovery for acme/r1",
            actual: this.Decide(request).Message
        );
    }

    [Fact]
    public void AStalledBranchWithNoOpenPullRequestIsResumed()
    {
        IssuePathRequest request = this.Unchanged();
        this._tools.Stale = "feat/7-x";
        this._tools.OpenCount = 0;

        IssuePathDecision decision = this.Decide(request);

        Assert.Equal(expected: IssuePath.Work, actual: decision.Verdict);
        Assert.Contains(
            expected: "info: Issue #7 in acme/r1: fingerprint unchanged but branch 'feat/7-x' has commits ahead of main and"
                + " no open PR - resuming stalled work",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public void AStalledBranchWithAnOpenPullRequestOrNoCountIsNotResumed()
    {
        int?[] counts = [1, null];

        foreach (int? count in counts)
        {
            FakeIssuePathTools tools = new() { Stale = "feat/7-x", OpenCount = count };
            IssuePathRequest request = IssuePaths.Request(json: IssuePaths.WITH_PLAN, approved: false, orLater: false);
            tools.Saved = IssuePaths.Fingerprint(request);

            Assert.Equal(expected: IssuePath.Skip, actual: IssuePaths.Path(tools).Decide(request).Verdict);
        }
    }

    [Fact]
    public void AnIssueWhosePullRequestAHumanDevelopsIsStoodOff()
    {
        IssuePathRequest request = IssuePaths.Request(json: IssuePaths.NO_PLAN, approved: false, orLater: false);
        this._tools.Candidates = "12\n15";
        this._tools.BotPullRequests = [with(StringComparer.Ordinal), "12"];

        IssuePathDecision decision = this.Decide(request);

        Assert.Equal(expected: IssuePath.HumanDrivenCounter, actual: decision.Counter);
        Assert.Equal(expected: "linked PR #15 is being developed by a human - standing off", actual: decision.Status);
        Assert.Equal(
            expected: ["info: Issue #7 in acme/r1: PR #15 is being developed by a human - standing off"],
            actual: this._tools.Lines
        );
    }

    [Fact]
    public void PullRequestsTheBotDrivesAreNoStandOff()
    {
        IssuePathRequest request = IssuePaths.Request(json: IssuePaths.NO_PLAN, approved: false, orLater: false);
        this._tools.Candidates = "12";
        this._tools.BotPullRequests = [with(StringComparer.Ordinal), "12"];

        Assert.Equal(expected: IssuePath.Work, actual: this.Decide(request).Verdict);
    }

    [Fact]
    public void AStandOffThatCannotBeCheckedSkipsTheIssueAsAnError()
    {
        IssuePathRequest request = IssuePaths.Request(json: IssuePaths.NO_PLAN, approved: false, orLater: false);
        this._tools.Candidates = "12";
        this._tools.BotPullRequests = null;

        IssuePathDecision decision = this.Decide(request);

        Assert.Equal(expected: IssuePath.ErrorCounter, actual: decision.Counter);
        Assert.Equal(
            expected: "failed to check for a human-driven PR - skipping this item for now",
            actual: decision.Status
        );

        this._tools.Candidates = null;

        Assert.Equal(expected: IssuePath.ErrorCounter, actual: this.Decide(request).Counter);
    }

    private IssuePathRequest Unchanged()
    {
        IssuePathRequest request = IssuePaths.Request(json: IssuePaths.WITH_PLAN, approved: false, orLater: false);
        this._tools.Saved = IssuePaths.Fingerprint(request);

        return request;
    }

    private IssuePathDecision Decide(IssuePathRequest request)
    {
        return IssuePaths.Path(this._tools).Decide(request);
    }
}
