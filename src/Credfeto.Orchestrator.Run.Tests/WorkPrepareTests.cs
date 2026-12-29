using System;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// run work-prepare (slice 127 of 128 of #252): the registry gate, the label sync, the checkout brought up to date and
// the item's branch checked out
public sealed class WorkPrepareTests : TestBase
{
    private const string MAIN_SHA = "0123abc";

    private readonly FakeWorkTools _tools = new();

    public WorkPrepareTests()
    {
        this._tools.Directories.Add(WorkRequests.CHECKOUT + "/.git");
        this._tools.Git["current-branch"] = new(Status: 0, Output: "main");
        this._tools.Git["uncommitted-changes"] = new(Status: 1, Output: string.Empty);
        this._tools.Git["origin-branch-exists"] = new(Status: 0, Output: string.Empty);
        this._tools.Git["head-sha"] = new(Status: 0, Output: MAIN_SHA);
    }

    [Fact]
    public async Task ACleanPullRequestIsPreparedOnItsBranchAndItsPendingCiRecordRemovedAsync()
    {
        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.Equal(
            expected:
            [
                "CLEAN",
                "feat/5-x",
                string.Empty,
                "feat/5-x",
                MAIN_SHA,
                "clear",
                string.Empty,
                "1",
                string.Empty,
            ],
            actual: answer.Values
        );
        Assert.Contains(
            expected: "rm /s/PullRequest_5.pending_ci",
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expected: "checkout-tracking feat/5-x",
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(
            expected: "info: Found actionable PullRequest #5 in acme/r1 - preparing...",
            actual: this._tools.Lines[0]
        );
        Assert.Empty(answer.Tally.Statuses);
    }

    [Fact]
    public async Task AnIssueIsPreparedOnMainWithoutCheckingItOutAgainAsync()
    {
        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.ISSUE),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.Equal(expected: "main", actual: answer.Values[3]);
        Assert.Equal(expected: string.Empty, actual: answer.Values[0]);
        Assert.DoesNotContain(
            expected: "checkout " + WorkRequests.CHECKOUT + " main",
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
        Assert.DoesNotContain(
            expected: "closing-labels",
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task AMissingMergeStateIsUnknownAndAForkIsWorkedOnMainAsync()
    {
        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST, "merge-state=", "cross-repository=true"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: "UNKNOWN", actual: answer.Values[0]);
        Assert.Equal(expected: "main", actual: answer.Values[3]);
    }

    [Fact]
    public async Task APullRequestInAContainerRepositoryWaitsOutAGitHubPackagesIncidentAsync()
    {
        this._tools.Incident = "Packages degraded\tmajor\tinvestigating";

        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.SKIP, actual: answer.Verdict);
        Assert.Equal(expected: "open", actual: answer.Values[5]);
        Assert.Equal(expected: "Packages degraded", actual: answer.Values[6]);
        Assert.Equal(expected: "1", actual: answer.Values[7]);
        Assert.Equal(
            expected:
            [
                "warn: GitHub Packages incident open (Packages degraded) - skipping PR #5 in acme/r1 (container repository)",
            ],
            actual: this._tools.Lines
        );
        Assert.Equal(
            expected: ["GitHub Packages incident - container repository PR skipped"],
            actual: answer.Tally.Statuses
        );
        Assert.Equal(expected: 0, actual: answer.Tally.Errors);
    }

    [Fact]
    public async Task TheRegistryGateUsesWhatTheRunHasFoundAlreadyAsync()
    {
        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST, "container=1", "incident-state=clear", "incident-name="),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.DoesNotContain(expected: "ls-files", collection: this._tools.Calls, comparer: StringComparer.Ordinal);
        Assert.DoesNotContain(expected: "incident", collection: this._tools.Calls, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public async Task AnOwnerNotOnTheRegistryListIsNeverGatedAsync()
    {
        this._tools.Incident = "Packages degraded";

        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST, "registry-owner=other"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.Equal(expected: string.Empty, actual: answer.Values[7]);
        Assert.DoesNotContain(expected: "incident", collection: this._tools.Calls, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public async Task ARepositoryWithNoContainerFilesIsNotGatedAndNoIncidentIsReadAsync()
    {
        this._tools.ContainerFiles = false;

        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.Equal(expected: "0", actual: answer.Values[7]);
        Assert.DoesNotContain(expected: "incident", collection: this._tools.Calls, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public async Task ALinkedIssueLabelThePullRequestLacksIsAddedAsync()
    {
        this._tools.ClosingLabels = "enhancement\npriority";

        _ = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST, "label-names=priority"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Contains(
            expected: "add-label enhancement",
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
        Assert.DoesNotContain(
            expected: "add-label priority",
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expected: "info: PR #5: adding label 'enhancement' from a linked issue",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task LabelsThatCannotBeReadAreNotSyncedAsync()
    {
        this._tools.ClosingLabels = "enhancement";
        this._tools.Labels = null;

        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST, "labels-known=false"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.DoesNotContain(
            expected: "add-label enhancement",
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expected: "warn: PR #5: could not read its labels - not syncing labels from its linked issues this time",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task ACloneThatFailsDiesAsync()
    {
        this._tools.Directories.Clear();
        this._tools.Failing.Add("clone git@github.com:acme/r1.git " + WorkRequests.CHECKOUT);

        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.ISSUE),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.DIED, actual: answer.Verdict);
        Assert.Equal(expected: "Failed to clone acme/r1 to " + WorkRequests.CHECKOUT, actual: answer.Message);
        Assert.Equal(expected: WorkPrepare.ValueCount, actual: answer.Values.Count);
    }

    [Fact]
    public async Task ARemoteThatCannotBeFetchedSkipsTheItemWithAnErrorAsync()
    {
        this._tools.Failing.Add("fetch-prune");

        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.ISSUE),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.SKIP, actual: answer.Verdict);
        Assert.Equal(expected: 1, actual: answer.Tally.Errors);
        Assert.Equal(
            expected: ["failed to bring the repo up to date - skipping this item for now"],
            actual: answer.Tally.Statuses
        );
        Assert.Contains(
            expected: "warn: Failed to fetch from origin for acme/r1",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task ACheckoutWhoseBranchCannotBeReadSkipsTheItemAsync()
    {
        this._tools.Git["current-branch"] = null;

        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.ISSUE),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.SKIP, actual: answer.Verdict);
        Assert.Equal(
            expected: ["checkout could not be returned to main - skipping this item for now"],
            actual: answer.Tally.Statuses
        );
        Assert.Contains(
            expected: "warn: Skipping Issue #7 in acme/r1: the checkout could not be returned to main and rebased - retrying next tick",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task ACheckoutLeftOnAGoneBranchIsReturnedToMainAndRebasedAsync()
    {
        this._tools.GitQueue["current-branch"] = new([
            new WorkGitAnswer(Status: 0, Output: "feat/9-old"),
            new WorkGitAnswer(Status: 0, Output: "main"),
        ]);
        this._tools.Git["origin-branch-exists"] = new(Status: 1, Output: string.Empty);

        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.ISSUE),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.Contains(
            expected: "warn: Branch 'feat/9-old' no longer exists on origin for acme/r1 - returning to main",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.Single(collection: this._tools.Calls, predicate: call =>
            StringComparer.Ordinal.Equals(x: call, y: "checkout " + WorkRequests.CHECKOUT + " main")
        );
        Assert.Contains(expected: "rebase", collection: this._tools.Calls, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public async Task AMainThatCannotBeRebasedSkipsTheItemAsync()
    {
        this._tools.Failing.Add("rebase");

        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.ISSUE),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.SKIP, actual: answer.Verdict);
        Assert.Contains(
            expected: "warn: Failed to rebase main with origin/main for acme/r1",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(
            expected: ["checkout could not be returned to main - skipping this item for now"],
            actual: answer.Tally.Statuses
        );
    }

    [Fact]
    public async Task ADirtyCheckoutOnThePullRequestsBranchIsHandedToTheAgentAsync()
    {
        this._tools.Git["current-branch"] = new(Status: 0, Output: "feat/5-x");
        this._tools.Git["uncommitted-changes"] = new(Status: 0, Output: string.Empty);

        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST, "merge-state=BEHIND"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.Equal(expected: "feat/5-x", actual: answer.Values[2]);
        Assert.Contains(
            expected: "info: Repo not clean for acme/r1 - handing off to agent to recover",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.DoesNotContain(expected: "push", collection: this._tools.Calls, comparer: StringComparer.Ordinal);
        Assert.DoesNotContain(
            expected: "checkout-tracking feat/5-x",
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task AnItemBranchThatCannotBeCheckedOutSkipsTheItemAsync()
    {
        this._tools.Failing.Add("checkout-tracking feat/5-x");

        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.SKIP, actual: answer.Verdict);
        Assert.Equal(expected: 1, actual: answer.Tally.Errors);
        Assert.Contains(
            expected: "warn: Skipping PullRequest #5 in acme/r1: could not check out its branch 'feat/5-x' - retrying next tick",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task AnUnreadableHeadIsEmptyAsync()
    {
        this._tools.Git["head-sha"] = null;

        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.ISSUE),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.Equal(expected: string.Empty, actual: answer.Values[4]);
    }

    private ValueTask<WorkAnswer> DecideAsync(WorkPrepareRequest request, CancellationToken cancellationToken)
    {
        return new WorkPrepare(tools: this._tools, fingerprints: WorkRequests.Fingerprints).DecideAsync(
            request,
            cancellationToken: cancellationToken
        );
    }
}
