using System;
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
    public void ACleanPullRequestIsPreparedOnItsBranchAndItsPendingCiRecordRemoved()
    {
        WorkAnswer answer = this.Decide(WorkRequests.Prepare(WorkContext.PULL_REQUEST));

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
    public void AnIssueIsPreparedOnMainWithoutCheckingItOutAgain()
    {
        WorkAnswer answer = this.Decide(WorkRequests.Prepare(WorkContext.ISSUE));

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
    public void AMissingMergeStateIsUnknownAndAForkIsWorkedOnMain()
    {
        WorkAnswer answer = this.Decide(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST, "merge-state=", "cross-repository=true")
        );

        Assert.Equal(expected: "UNKNOWN", actual: answer.Values[0]);
        Assert.Equal(expected: "main", actual: answer.Values[3]);
    }

    [Fact]
    public void APullRequestInAContainerRepositoryWaitsOutAGitHubPackagesIncident()
    {
        this._tools.Incident = "Packages degraded\tmajor\tinvestigating";

        WorkAnswer answer = this.Decide(WorkRequests.Prepare(WorkContext.PULL_REQUEST));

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
    public void TheRegistryGateUsesWhatTheRunHasFoundAlready()
    {
        WorkAnswer answer = this.Decide(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST, "container=1", "incident-state=clear", "incident-name=")
        );

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.DoesNotContain(expected: "ls-files", collection: this._tools.Calls, comparer: StringComparer.Ordinal);
        Assert.DoesNotContain(expected: "incident", collection: this._tools.Calls, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public void AnOwnerNotOnTheRegistryListIsNeverGated()
    {
        this._tools.Incident = "Packages degraded";

        WorkAnswer answer = this.Decide(WorkRequests.Prepare(WorkContext.PULL_REQUEST, "registry-owner=other"));

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.Equal(expected: string.Empty, actual: answer.Values[7]);
        Assert.DoesNotContain(expected: "incident", collection: this._tools.Calls, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public void ARepositoryWithNoContainerFilesIsNotGatedAndNoIncidentIsRead()
    {
        this._tools.ContainerFiles = false;

        WorkAnswer answer = this.Decide(WorkRequests.Prepare(WorkContext.PULL_REQUEST));

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.Equal(expected: "0", actual: answer.Values[7]);
        Assert.DoesNotContain(expected: "incident", collection: this._tools.Calls, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public void ALinkedIssueLabelThePullRequestLacksIsAdded()
    {
        this._tools.ClosingLabels = "enhancement\npriority";

        _ = this.Decide(WorkRequests.Prepare(WorkContext.PULL_REQUEST, "label-names=priority"));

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
    public void LabelsThatCannotBeReadAreNotSynced()
    {
        this._tools.ClosingLabels = "enhancement";
        this._tools.Labels = null;

        WorkAnswer answer = this.Decide(WorkRequests.Prepare(WorkContext.PULL_REQUEST, "labels-known=false"));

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
    public void ACloneThatFailsDies()
    {
        this._tools.Directories.Clear();
        this._tools.Failing.Add("clone git@github.com:acme/r1.git " + WorkRequests.CHECKOUT);

        WorkAnswer answer = this.Decide(WorkRequests.Prepare(WorkContext.ISSUE));

        Assert.Equal(expected: WorkTally.DIED, actual: answer.Verdict);
        Assert.Equal(expected: "Failed to clone acme/r1 to " + WorkRequests.CHECKOUT, actual: answer.Message);
        Assert.Equal(expected: WorkPrepare.ValueCount, actual: answer.Values.Count);
    }

    [Fact]
    public void ARemoteThatCannotBeFetchedSkipsTheItemWithAnError()
    {
        this._tools.Failing.Add("fetch-prune");

        WorkAnswer answer = this.Decide(WorkRequests.Prepare(WorkContext.ISSUE));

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
    public void ACheckoutWhoseBranchCannotBeReadSkipsTheItem()
    {
        this._tools.Git["current-branch"] = null;

        WorkAnswer answer = this.Decide(WorkRequests.Prepare(WorkContext.ISSUE));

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
    public void ACheckoutLeftOnAGoneBranchIsReturnedToMainAndRebased()
    {
        this._tools.GitQueue["current-branch"] = new([
            new WorkGitAnswer(Status: 0, Output: "feat/9-old"),
            new WorkGitAnswer(Status: 0, Output: "main"),
        ]);
        this._tools.Git["origin-branch-exists"] = new(Status: 1, Output: string.Empty);

        WorkAnswer answer = this.Decide(WorkRequests.Prepare(WorkContext.ISSUE));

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
    public void AMainThatCannotBeRebasedSkipsTheItem()
    {
        this._tools.Failing.Add("rebase");

        WorkAnswer answer = this.Decide(WorkRequests.Prepare(WorkContext.ISSUE));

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
    public void ADirtyCheckoutOnThePullRequestsBranchIsHandedToTheAgent()
    {
        this._tools.Git["current-branch"] = new(Status: 0, Output: "feat/5-x");
        this._tools.Git["uncommitted-changes"] = new(Status: 0, Output: string.Empty);

        WorkAnswer answer = this.Decide(WorkRequests.Prepare(WorkContext.PULL_REQUEST, "merge-state=BEHIND"));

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
    public void AnItemBranchThatCannotBeCheckedOutSkipsTheItem()
    {
        this._tools.Failing.Add("checkout-tracking feat/5-x");

        WorkAnswer answer = this.Decide(WorkRequests.Prepare(WorkContext.PULL_REQUEST));

        Assert.Equal(expected: WorkTally.SKIP, actual: answer.Verdict);
        Assert.Equal(expected: 1, actual: answer.Tally.Errors);
        Assert.Contains(
            expected: "warn: Skipping PullRequest #5 in acme/r1: could not check out its branch 'feat/5-x' - retrying next tick",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public void AnUnreadableHeadIsEmpty()
    {
        this._tools.Git["head-sha"] = null;

        WorkAnswer answer = this.Decide(WorkRequests.Prepare(WorkContext.ISSUE));

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.Equal(expected: string.Empty, actual: answer.Values[4]);
    }

    private WorkAnswer Decide(WorkPrepareRequest request)
    {
        return new WorkPrepare(tools: this._tools, fingerprints: WorkRequests.Fingerprints).Decide(request);
    }
}
