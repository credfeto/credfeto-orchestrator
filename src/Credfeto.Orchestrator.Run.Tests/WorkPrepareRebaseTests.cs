using System;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// run work-prepare's non-agentic rebase of a BEHIND or DIRTY pull request (slice 127 of 128 of #252): pushed only when
// the push keeps origin's commits, then its fingerprint saved, its idle budget reset and the repository unmarked
public sealed class WorkPrepareRebaseTests : TestBase
{
    private const string SAVE_INVOCATIONS =
        "save-invocations --session-dir /s --type PullRequest --id 5 --total 4 --idle 0";

    private readonly FakeWorkTools _tools = new();

    public WorkPrepareRebaseTests()
    {
        this._tools.Directories.Add(WorkRequests.CHECKOUT + "/.git");
        this._tools.Git["current-branch"] = new(Status: 0, Output: "main");
        this._tools.Git["uncommitted-changes"] = new(Status: 1, Output: string.Empty);
        this._tools.Git["origin-branch-exists"] = new(Status: 0, Output: string.Empty);
        this._tools.State["invocations"] = new(Status: 0, Output: "4 2");
    }

    [Fact]
    public async Task ABehindPullRequestIsRebasedPushedAndItsIdleBudgetResetAsync()
    {
        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST, "merge-state=BEHIND"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.SKIP, actual: answer.Verdict);
        Assert.Equal(expected: WorkTally.UNMARK_ALWAYS, actual: answer.Tally.Unmark);
        Assert.Equal(expected: 0, actual: answer.Tally.Errors);
        Assert.Contains(expected: "push", collection: this._tools.Calls, comparer: StringComparer.Ordinal);
        Assert.Contains(expected: SAVE_INVOCATIONS, collection: this._tools.Calls, comparer: StringComparer.Ordinal);
        Assert.Equal(
            expected: Fingerprint("""["owner"]""") + "\n",
            actual: this._tools.Files["/s/PullRequest_5.fingerprint"]
        );
        Assert.Equal(expected: """["owner"]""", actual: answer.Values[8]);
        Assert.Contains(
            expected: "info: PR #5 in acme/r1 rebased non-agentically - idle budget reset",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(
            expected: "checkout " + WorkRequests.CHECKOUT + " main",
            actual: this._tools.Calls[this._tools.Calls.IndexOf("push") + 1]
        );
    }

    [Fact]
    public async Task TheTrustedLoginsTheRunReadAreUsedForTheFingerprintAsync()
    {
        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST, "merge-state=DIRTY", "trusted=[\"someone\"]"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.SKIP, actual: answer.Verdict);
        Assert.DoesNotContain(expected: "trusted", collection: this._tools.Calls, comparer: StringComparer.Ordinal);
        Assert.Equal(
            expected: Fingerprint("""["someone"]""") + "\n",
            actual: this._tools.Files["/s/PullRequest_5.fingerprint"]
        );
        Assert.Equal(expected: string.Empty, actual: answer.Values[8]);
    }

    [Fact]
    public async Task AnUnaddressedTrustedCommentGoesToTheAgentInsteadOfARebaseAsync()
    {
        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST, "merge-state=BEHIND", "unaddressed=true"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.Single(collection: this._tools.Calls, predicate: call =>
            StringComparer.Ordinal.Equals(x: call, y: "reset-origin")
        );
        Assert.DoesNotContain(expected: "push", collection: this._tools.Calls, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public async Task ARebaseWithConflictsIsHandedToTheAgentAsync()
    {
        this._tools.Failing.Add("checkout " + WorkRequests.CHECKOUT + " feat/5-x");

        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST, "merge-state=BEHIND"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.Equal(expected: string.Empty, actual: answer.Tally.Unmark);
        Assert.Contains(
            expected: "info: Non-agentic rebase of PR #5 in acme/r1 had conflicts - handing off to agent",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expected: "checkout " + WorkRequests.CHECKOUT + " main",
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task OriginsCommitsTheLocalBranchNeverHeldAreNeverForcePushedAwayAsync()
    {
        this._tools.Heads = "0123456789abcdef0123 refs/heads/feat/5-x\nfeed refs/heads/other/feat/5-x";
        this._tools.Held = ["aaa", "bbb"];

        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST, "merge-state=BEHIND"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.DoesNotContain(expected: "push", collection: this._tools.Calls, comparer: StringComparer.Ordinal);
        Assert.Contains(
            expected: "warn: Not force-pushing 'feat/5-x' for acme/r1: origin has commits on it (0123456789ab) that the local branch has never held, so the push would throw them away",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task OriginsHeadTheLocalBranchHeldIsForcePushedAsync()
    {
        this._tools.Heads = "0123 refs/heads/feat/5-x";
        this._tools.Held = ["aaa", "bbb"];
        this._tools.Ancestors.Add("0123 bbb");

        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST, "merge-state=BEHIND"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.SKIP, actual: answer.Verdict);
        Assert.Contains(
            expected: "fetch-branch feat/5-x",
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(expected: "push", collection: this._tools.Calls, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public async Task ARemoteThatCannotBeReadIsNotForcePushedAsync()
    {
        this._tools.Heads = null;

        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST, "merge-state=BEHIND"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.DoesNotContain(expected: "push", collection: this._tools.Calls, comparer: StringComparer.Ordinal);
        Assert.Contains(
            expected: "warn: Could not read 'feat/5-x' on origin for acme/r1 - not force-pushing it",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task AFingerprintThatCannotBeWorkedOutIsAnErrorAndTheBudgetIsStillResetAsync()
    {
        this._tools.Json = null;

        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST, "merge-state=BEHIND"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.SKIP, actual: answer.Verdict);
        Assert.Equal(expected: 1, actual: answer.Tally.Errors);
        Assert.Equal(
            expected:
            [
                "rebased non-agentically but failed to compute post-rebase fingerprint - will re-evaluate next tick",
            ],
            actual: answer.Tally.Statuses
        );
        Assert.False(
            condition: this._tools.Files.ContainsKey("/s/PullRequest_5.fingerprint"),
            userMessage: "no fingerprint written"
        );
        Assert.Contains(expected: SAVE_INVOCATIONS, collection: this._tools.Calls, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public async Task AFingerprintThatCannotBeWrittenDiesAsync()
    {
        this._tools.WriteDeath = "Failed to write fingerprint file: /s/PullRequest_5.fingerprint";

        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST, "merge-state=BEHIND"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.DIED, actual: answer.Verdict);
        Assert.Equal(expected: this._tools.WriteDeath, actual: answer.Message);
    }

    [Fact]
    public async Task CountersThatCannotBeReadAreLeftAsTheyAreAsync()
    {
        this._tools.State["invocations"] = new(Status: 0, Output: "four 2");

        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST, "merge-state=BEHIND"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.SKIP, actual: answer.Verdict);
        Assert.Equal(
            expected: ["rebased non-agentically but could not read the invocation counters - idle budget not reset"],
            actual: answer.Tally.Statuses
        );
        Assert.DoesNotContain(
            expected: SAVE_INVOCATIONS,
            collection: this._tools.Calls,
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(expected: WorkTally.UNMARK_ALWAYS, actual: answer.Tally.Unmark);
    }

    [Fact]
    public async Task CountersThatCannotBeWrittenDieAsync()
    {
        this._tools.Failing.Add(SAVE_INVOCATIONS);

        WorkAnswer answer = await this.DecideAsync(
            WorkRequests.Prepare(WorkContext.PULL_REQUEST, "merge-state=BEHIND"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: WorkTally.DIED, actual: answer.Verdict);
        Assert.Equal(
            expected: "Failed to write invocation guard file: /s/PullRequest_5.invocations",
            actual: answer.Message
        );
    }

    private ValueTask<WorkAnswer> DecideAsync(WorkPrepareRequest request, CancellationToken cancellationToken)
    {
        return new WorkPrepare(tools: this._tools, fingerprints: WorkRequests.Fingerprints).DecideAsync(
            request,
            cancellationToken: cancellationToken
        );
    }

    private static string Fingerprint(string trusted)
    {
        return WorkRequests.Fingerprints.PullRequest(
            pullRequestJson: "{}",
            trustedLoginsJson: trusted,
            reviewCommentsJson: "[]",
            schemaVersion: 3
        );
    }
}
