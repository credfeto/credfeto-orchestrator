using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The entry to an Issue's path (slice 127 of 128 of #252): the fetch, the fields and the state, a closed Issue's
// takeover check, the markers re-armed, the assignee stand-off and the trusted logins. Every read that cannot be told
// skips the Issue as an error, and nothing after it is read
public sealed class IssueEntryTests : TestBase
{
    private readonly FakeIssuePathTools _tools = new();

    [Fact]
    public void AnIssueThatCannotBeFetchedIsSkippedBeforeAnythingElse()
    {
        this._tools.Json = null;

        IssueEntryDecision decision = this.Enter();

        this.AssertError(decision: decision, status: "failed to fetch issue state - skipping this item for now");
        Assert.Equal(
            expected: ["warn: Failed to fetch state for Issue #7 in acme/r1 - skipping this item for now"],
            actual: this._tools.Lines
        );
        Assert.Equal(expected: ["issue-view"], actual: this._tools.Calls);
    }

    [Fact]
    public void FieldsOrAStateThatCannotBeReadSkipTheIssue()
    {
        this._tools.Fields = null;
        this.AssertError(decision: this.Enter(), status: "failed to read issue fields - skipping this item for now");

        FakeIssuePathTools tools = new() { Fields = new(State: string.Empty, Title: "T", Blocked: false) };
        IssueEntryDecision decision = IssuePaths.Path(tools).Enter(IssueEntries.Request());

        this.AssertError(decision: decision, status: "failed to read issue state - skipping this item for now");
        Assert.Equal(expected: ["issue-view", "issue-fields"], actual: tools.Calls);
    }

    [Fact]
    public void AClosedIssueIsCheckedForATakeoverOnceAndSkippedAsNotOpen()
    {
        this._tools.Fields = new(State: "CLOSED", Title: "T", Blocked: false);
        this._tools.Candidates = "12";

        IssueEntryDecision decision = this.Enter();

        Assert.Equal(expected: IssuePath.NotOpenCounter, actual: decision.Path.Counter);
        Assert.Equal(expected: "no longer open - skipping", actual: decision.Path.Status);
        Assert.Equal(expected: IssueEntries.TRUSTED, actual: decision.FetchedTrustedLogins);
        Assert.Equal(
            expected:
            [
                "issue-view",
                "issue-fields",
                "closed-takeover-checked?",
                "trusted-logins",
                "standoff-candidates",
                "owner 12",
                "tag 12",
                "touch closed-takeover-checked",
            ],
            actual: this._tools.Calls
        );
        Assert.Equal(
            expected: "info: Issue #7 in acme/r1 is closed but PR #12, which another user owns, is still open - tagging for investigation",
            actual: this._tools.Lines[0]
        );
    }

    [Fact]
    public void ATakeoverThatCannotBeToldOrTaggedLeavesTheMarkerUnwritten()
    {
        FakeIssuePathTools[] cases =
        [
            new() { Candidates = null },
            new() { Logins = null },
            new() { Candidates = "12", Tags = false },
            new() { Candidates = "12", BotOwned = null },
        ];

        foreach (FakeIssuePathTools tools in cases)
        {
            tools.Fields = new(State: "CLOSED", Title: "T", Blocked: false);

            IssueEntryDecision decision = IssuePaths.Path(tools).Enter(IssueEntries.Request());

            Assert.Equal(expected: IssuePath.NotOpenCounter, actual: decision.Path.Counter);
            Assert.DoesNotContain(
                expected: "touch closed-takeover-checked",
                collection: tools.Calls,
                comparer: StringComparer.Ordinal
            );
        }
    }

    [Fact]
    public void AClosedIssueAlreadyCheckedReadsNothingMore()
    {
        this._tools.Fields = new(State: "CLOSED", Title: "T", Blocked: false);
        this._tools.TakeoverChecked = true;

        IssueEntryDecision decision = this.Enter();

        Assert.Equal(expected: IssuePath.Skip, actual: decision.Path.Verdict);
        Assert.Equal(expected: ["issue-view", "issue-fields", "closed-takeover-checked?"], actual: this._tools.Calls);
        Assert.Equal(expected: ["info: Issue #7 in acme/r1 is no longer open - skipping"], actual: this._tools.Lines);
    }

    [Fact]
    public void AnOpenIssueReArmsItsMarkersBeforeTheStandOff()
    {
        IssueEntryDecision decision = this.Enter();

        Assert.Equal(expected: IssuePath.Work, actual: decision.Path.Verdict);
        Assert.Equal(
            expected:
            [
                "issue-view",
                "issue-fields",
                "marker runaway-blocked",
                "clear blocked",
                "clear blocked-replan",
                "clear closed-takeover-checked",
                "clear closed-pr-tagged",
                "issue-standoff",
                "trusted-logins",
            ],
            actual: this._tools.Calls[..9]
        );
        Assert.Equal(expected: "OPEN", actual: decision.State);
        Assert.Equal(expected: "T", actual: decision.Title);
        Assert.True(condition: decision.BoardReached, userMessage: "the board step is reached");
    }

    [Fact]
    public void AnIssueAssignedToSomeoneElseStandsOff()
    {
        this._tools.Assignees = "assigned";

        IssueEntryDecision decision = this.Enter();

        Assert.Equal(expected: IssuePath.HumanDrivenCounter, actual: decision.Path.Counter);
        Assert.Equal(expected: "assigned to another user - standing off", actual: decision.Path.Status);
        Assert.False(condition: decision.BoardReached, userMessage: "no board step");
    }

    [Fact]
    public void AssigneesOrALoginThatCannotBeToldSkipTheIssue()
    {
        this._tools.Assignees = null;
        this.AssertError(decision: this.Enter(), status: "failed to read issue assignees - skipping this item for now");

        FakeIssuePathTools tools = new();
        IssueEntryRequest request = IssueEntries.Request();
        IssueEntryRequest noLogin = request with { Path = request.Path with { Me = string.Empty } };

        IssueEntryDecision decision = IssuePaths.Path(tools).Enter(noLogin);

        Assert.Equal(expected: IssuePath.ErrorCounter, actual: decision.Path.Counter);
        Assert.Equal(
            expected: "failed to determine current GitHub user - skipping this item for now",
            actual: decision.Path.Status
        );
        Assert.DoesNotContain(expected: "issue-standoff", collection: tools.Calls, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public void TrustedLoginsThatCannotBeReadSkipTheIssueWithNoStatus()
    {
        this._tools.Logins = null;

        IssueEntryDecision decision = this.Enter();

        Assert.Equal(expected: IssuePath.ErrorCounter, actual: decision.Path.Counter);
        Assert.Equal(expected: string.Empty, actual: decision.Path.Status);
        Assert.Equal(
            expected: "warn: Failed to fetch trusted collaborators for acme/r1 - skipping this item for now",
            actual: this._tools.Lines[^1]
        );
    }

    [Fact]
    public void TrustedLoginsTheShellCachedAreNotFetchedAgain()
    {
        IssueEntryRequest request = IssueEntries.Request() with { CachedTrustedLogins = IssueEntries.TRUSTED };

        IssueEntryDecision decision = IssuePaths.Path(this._tools).Enter(request);

        Assert.Equal(expected: IssuePath.Work, actual: decision.Path.Verdict);
        Assert.Equal(expected: IssueEntries.TRUSTED, actual: decision.TrustedLogins);
        Assert.Equal(expected: string.Empty, actual: decision.FetchedTrustedLogins);
        Assert.DoesNotContain(
            expected: "trusted-logins",
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }

    private IssueEntryDecision Enter()
    {
        return IssuePaths.Path(this._tools).Enter(IssueEntries.Request());
    }

    private void AssertError(IssueEntryDecision decision, string status)
    {
        Assert.Equal(expected: IssuePath.Skip, actual: decision.Path.Verdict);
        Assert.Equal(expected: IssuePath.ErrorCounter, actual: decision.Path.Counter);
        Assert.Equal(expected: status, actual: decision.Path.Status);
        Assert.False(condition: decision.BoardReached, userMessage: "no board step");
        Assert.NotEmpty(this._tools.Calls);
    }
}
