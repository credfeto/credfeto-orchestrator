using System;
using System.Threading;
using System.Threading.Tasks;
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
    public async Task AnIssueThatCannotBeFetchedIsSkippedBeforeAnythingElseAsync()
    {
        this._tools.Json = null;

        IssueEntryDecision decision = await this.EnterAsync(cancellationToken: this.CancellationToken());

        this.AssertError(decision: decision, status: "failed to fetch issue state - skipping this item for now");
        Assert.Equal(
            expected: ["warn: Failed to fetch state for Issue #7 in acme/r1 - skipping this item for now"],
            actual: this._tools.Lines
        );
        Assert.Equal(expected: ["issue-view"], actual: this._tools.Calls);
    }

    [Fact]
    public async Task FieldsOrAStateThatCannotBeReadSkipTheIssueAsync()
    {
        this._tools.Fields = null;
        this.AssertError(
            decision: await this.EnterAsync(cancellationToken: this.CancellationToken()),
            status: "failed to read issue fields - skipping this item for now"
        );

        FakeIssuePathTools tools = new() { Fields = new(State: string.Empty, Title: "T", Blocked: false) };
        IssueEntryDecision decision = await IssuePaths
            .Path(tools)
            .EnterAsync(IssueEntries.Request(), cancellationToken: this.CancellationToken());

        this.AssertError(decision: decision, status: "failed to read issue state - skipping this item for now");
        Assert.Equal(expected: ["issue-view", "issue-fields"], actual: tools.Calls);
    }

    [Fact]
    public async Task AClosedIssueIsCheckedForATakeoverOnceAndSkippedAsNotOpenAsync()
    {
        this._tools.Fields = new(State: "CLOSED", Title: "T", Blocked: false);
        this._tools.Candidates = "12";

        IssueEntryDecision decision = await this.EnterAsync(cancellationToken: this.CancellationToken());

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
    public async Task ATakeoverThatCannotBeToldOrTaggedLeavesTheMarkerUnwrittenAsync()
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

            IssueEntryDecision decision = await IssuePaths
                .Path(tools)
                .EnterAsync(IssueEntries.Request(), cancellationToken: this.CancellationToken());

            Assert.Equal(expected: IssuePath.NotOpenCounter, actual: decision.Path.Counter);
            Assert.DoesNotContain(
                expected: "touch closed-takeover-checked",
                collection: tools.Calls,
                comparer: StringComparer.Ordinal
            );
        }
    }

    [Fact]
    public async Task AClosedIssueAlreadyCheckedReadsNothingMoreAsync()
    {
        this._tools.Fields = new(State: "CLOSED", Title: "T", Blocked: false);
        this._tools.TakeoverChecked = true;

        IssueEntryDecision decision = await this.EnterAsync(cancellationToken: this.CancellationToken());

        Assert.Equal(expected: IssuePath.Skip, actual: decision.Path.Verdict);
        Assert.Equal(expected: ["issue-view", "issue-fields", "closed-takeover-checked?"], actual: this._tools.Calls);
        Assert.Equal(expected: ["info: Issue #7 in acme/r1 is no longer open - skipping"], actual: this._tools.Lines);
    }

    [Fact]
    public async Task AnOpenIssueReArmsItsMarkersBeforeTheStandOffAsync()
    {
        IssueEntryDecision decision = await this.EnterAsync(cancellationToken: this.CancellationToken());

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
    public async Task AnIssueAssignedToSomeoneElseStandsOffAsync()
    {
        this._tools.Assignees = "assigned";

        IssueEntryDecision decision = await this.EnterAsync(cancellationToken: this.CancellationToken());

        Assert.Equal(expected: IssuePath.HumanDrivenCounter, actual: decision.Path.Counter);
        Assert.Equal(expected: "assigned to another user - standing off", actual: decision.Path.Status);
        Assert.False(condition: decision.BoardReached, userMessage: "no board step");
    }

    [Fact]
    public async Task AssigneesOrALoginThatCannotBeToldSkipTheIssueAsync()
    {
        this._tools.Assignees = null;
        this.AssertError(
            decision: await this.EnterAsync(cancellationToken: this.CancellationToken()),
            status: "failed to read issue assignees - skipping this item for now"
        );

        FakeIssuePathTools tools = new();
        IssueEntryRequest request = IssueEntries.Request();
        IssueEntryRequest noLogin = request with { Path = request.Path with { Me = string.Empty } };

        IssueEntryDecision decision = await IssuePaths
            .Path(tools)
            .EnterAsync(noLogin, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: IssuePath.ErrorCounter, actual: decision.Path.Counter);
        Assert.Equal(
            expected: "failed to determine current GitHub user - skipping this item for now",
            actual: decision.Path.Status
        );
        Assert.DoesNotContain(expected: "issue-standoff", collection: tools.Calls, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public async Task TrustedLoginsThatCannotBeReadSkipTheIssueWithNoStatusAsync()
    {
        this._tools.Logins = null;

        IssueEntryDecision decision = await this.EnterAsync(cancellationToken: this.CancellationToken());

        Assert.Equal(expected: IssuePath.ErrorCounter, actual: decision.Path.Counter);
        Assert.Equal(expected: string.Empty, actual: decision.Path.Status);
        Assert.Equal(
            expected: "warn: Failed to fetch trusted collaborators for acme/r1 - skipping this item for now",
            actual: this._tools.Lines[^1]
        );
    }

    [Fact]
    public async Task TrustedLoginsTheShellCachedAreNotFetchedAgainAsync()
    {
        IssueEntryRequest request = IssueEntries.Request() with { CachedTrustedLogins = IssueEntries.TRUSTED };

        IssueEntryDecision decision = await IssuePaths
            .Path(this._tools)
            .EnterAsync(request, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: IssuePath.Work, actual: decision.Path.Verdict);
        Assert.Equal(expected: IssueEntries.TRUSTED, actual: decision.TrustedLogins);
        Assert.Equal(expected: string.Empty, actual: decision.FetchedTrustedLogins);
        Assert.DoesNotContain(
            expected: "trusted-logins",
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }

    private ValueTask<IssueEntryDecision> EnterAsync(CancellationToken cancellationToken)
    {
        return IssuePaths.Path(this._tools).EnterAsync(IssueEntries.Request(), cancellationToken: cancellationToken);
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
