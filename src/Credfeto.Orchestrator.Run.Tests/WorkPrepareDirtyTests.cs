using System;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// run work-prepare with a dirty checkout that is not the item's (slice 127 of 128 of #252): left for the queued item
// that owns its branch, else stashed (never dropped) and the checkout brought up to date again
public sealed class WorkPrepareDirtyTests : TestBase
{
    private const string SKIP_REASON =
        "checkout has uncommitted changes from another item - skipping this item for now";

    private readonly FakeWorkTools _tools = new();

    public WorkPrepareDirtyTests()
    {
        this._tools.Directories.Add(WorkRequests.CHECKOUT + "/.git");
        this._tools.Git["current-branch"] = new(Status: 0, Output: "feat/9-other");
        this._tools.Git["uncommitted-changes"] = new(Status: 0, Output: string.Empty);
        this._tools.Git["origin-branch-exists"] = new(Status: 0, Output: string.Empty);
        this._tools.Git["head-sha"] = new(Status: 0, Output: "abc");
    }

    [Fact]
    public async Task AQueuedIssueThatOwnsTheDirtyBranchKeepsItAndThisItemIsSkippedAsync()
    {
        this._tools.Queued = "Issue\t9\tfalse\nIssue\t7\tfalse";

        WorkAnswer answer = await this.DecideAsync(WorkContext.ISSUE, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: WorkTally.SKIP, actual: answer.Verdict);
        Assert.Equal(expected: WorkTally.UNMARK_NEW, actual: answer.Tally.Unmark);
        Assert.Equal(expected: [SKIP_REASON], actual: answer.Tally.Statuses);
        Assert.Contains(
            expected: "warn: Skipping Issue #7 in acme/r1: the checkout has uncommitted changes on 'feat/9-other', which is not this item's branch (Issue #9 in the queue owns it) - retrying next tick",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.DoesNotContain(
            expectedSubstring: "stash",
            actualString: string.Join(separator: '\n', values: this._tools.Calls),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AQueuedIssueWhoseOpenPullRequestIsBlockedLeavesItToAQueuedPullRequestOnTheBranchAsync()
    {
        this._tools.Queued = "Issue\t9\tfalse\nPullRequest\t12\tfalse";
        this._tools.OnHead = "12\n";
        this._tools.BlockedPullRequests.Add("12");

        WorkAnswer answer = await this.DecideAsync(WorkContext.ISSUE, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: WorkTally.SKIP, actual: answer.Verdict);
        Assert.Contains(
            expectedSubstring: "PullRequest #12 in the queue owns it",
            actualString: string.Join(separator: '\n', values: this._tools.Lines),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AnOwnerThatCannotBeToldLeavesTheWorkAloneAsync()
    {
        this._tools.Queued = null;

        WorkAnswer answer = await this.DecideAsync(WorkContext.ISSUE, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: WorkTally.SKIP, actual: answer.Verdict);
        Assert.Contains(
            expectedSubstring: "(it could not be told whether a queued item owns it)",
            actualString: string.Join(separator: '\n', values: this._tools.Lines),
            comparisonType: StringComparison.Ordinal
        );
        Assert.DoesNotContain(
            expectedSubstring: "stash",
            actualString: string.Join(separator: '\n', values: this._tools.Calls),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task WorkNoQueuedItemOwnsIsStashedAndTheCheckoutBroughtUpToDateAsync()
    {
        this._tools.GitQueue["current-branch"] = new([
            new WorkGitAnswer(Status: 0, Output: "feat/9-other"),
            new WorkGitAnswer(Status: 0, Output: "main"),
        ]);
        this._tools.GitQueue["uncommitted-changes"] = new([
            new WorkGitAnswer(Status: 0, Output: string.Empty),
            new WorkGitAnswer(Status: 1, Output: string.Empty),
        ]);
        this._tools.Git["changed-file-count"] = new(Status: 0, Output: "3");
        this._tools.GitQueue["stash-head"] = new([
            new WorkGitAnswer(Status: 1, Output: string.Empty),
            new WorkGitAnswer(Status: 0, Output: "s1"),
        ]);
        this._tools.Git["autostashes-beyond-keep"] = new(
            Status: 0,
            Output: "stash@{2}\tOn main: orchestrator-autostash old"
        );

        WorkAnswer answer = await this.DecideAsync(WorkContext.ISSUE, cancellationToken: this.CancellationToken());

        const string message = "orchestrator-autostash feat/9-other 2026-01-02T03:04:05Z: dirty tree on unowned branch";
        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.Equal(expected: string.Empty, actual: answer.Values[2]);
        Assert.Contains(
            expected: "stash-push " + message,
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expected: "stash-drop stash@{2}",
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expected: "warn: Stashed 3 uncommitted file(s) on 'feat/9-other', which no queued item owns, for acme/r1 as stash@{0} (s1): "
                + message,
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expected: "warn: Dropped old autostash stash@{2} for acme/r1 (keeping the newest 2): orchestrator-autostash old",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task AStashThatSavedNothingLeavesTheItemSkippedAsync()
    {
        this._tools.Git["stash-head"] = new(Status: 0, Output: "s1");

        WorkAnswer answer = await this.DecideAsync(WorkContext.ISSUE, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: WorkTally.SKIP, actual: answer.Verdict);
        Assert.Contains(
            expectedSubstring: "(no queued item owns it, but stashing it failed)",
            actualString: string.Join(separator: '\n', values: this._tools.Lines),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AStashHeadThatCannotBeReadStashesNothingAsync()
    {
        this._tools.Git["stash-head"] = null;

        WorkAnswer answer = await this.DecideAsync(WorkContext.ISSUE, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: WorkTally.SKIP, actual: answer.Verdict);
        Assert.DoesNotContain(
            expectedSubstring: "stash-push",
            actualString: string.Join(separator: '\n', values: this._tools.Calls),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(WorkContext.ISSUE, "main", "", true)]
    [InlineData(WorkContext.ISSUE, "feat/7-thing", "", true)]
    [InlineData(WorkContext.ISSUE, "feat/7", "", true)]
    [InlineData(WorkContext.ISSUE, "feat/77-thing", "", false)]
    [InlineData(WorkContext.ISSUE, "", "", false)]
    [InlineData(WorkContext.PULL_REQUEST, "feat/5-x", "feat/5-x", true)]
    [InlineData(WorkContext.PULL_REQUEST, "main", "feat/5-x", false)]
    [InlineData(WorkContext.PULL_REQUEST, "feat/5-x", "", false)]
    public static void ADirtyBranchBelongsToItsOwnItemOnly(string type, string dirty, string head, bool belongs)
    {
        Assert.Equal(
            expected: belongs,
            actual: WorkPrepare.BelongsToItem(context: WorkRequests.Context(type), dirty: dirty, headBranch: head)
        );
    }

    private ValueTask<WorkAnswer> DecideAsync(string type, CancellationToken cancellationToken)
    {
        return new WorkPrepare(tools: this._tools, fingerprints: WorkRequests.Fingerprints).DecideAsync(
            WorkRequests.Prepare(type),
            cancellationToken: cancellationToken
        );
    }
}
