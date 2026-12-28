using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// run work-start (slice 127 of 128 of #252): the invocation counters, the runaway backstop, the container path of the
// .ai-instructions file and the background-stall marker
public sealed class WorkStartTests : TestBase
{
    private readonly FakeWorkTools _tools = new();

    public WorkStartTests()
    {
        this._tools.State["invocations"] = new(Status: 0, Output: "3 1");
        this._tools.State["runaway-backstop"] = new(Status: 0, Output: "worked\n");
        this._tools.State["marker"] = new(Status: 1, Output: string.Empty);
        this._tools.State["last-diagnostic"] = new(Status: 0, Output: string.Empty);
    }

    [Fact]
    public void AWorkedItemStartsWithItsCountersAndTheContainersPath()
    {
        WorkAnswer answer = this.Decide(WorkRequests.Start(WorkContext.PULL_REQUEST));

        Assert.Equal(expected: WorkTally.CONTINUE, actual: answer.Verdict);
        Assert.Equal(
            expected: ["3", "1", "3 / 40", "/workspace/repo/.ai-instructions", "false", "false", string.Empty],
            actual: answer.Values
        );
        Assert.Equal(
            expected: ["info: Starting fresh single-phase session for PullRequest #5 in acme/r1"],
            actual: this._tools.Lines
        );
        Assert.Contains(
            expected: "state runaway-backstop --session-dir /s --type PullRequest --id 5 --total 3 --max 40",
            collection: this._tools.Calls,
            comparer: System.StringComparer.Ordinal
        );
    }

    [Fact]
    public void APullRequestsFirstTouchAndABackgroundStallAreAnswered()
    {
        this._tools.State["runaway-backstop"] = new(Status: 0, Output: "first-touch\n");
        this._tools.State["marker"] = new(Status: 0, Output: string.Empty);

        WorkAnswer answer = this.Decide(WorkRequests.Start(WorkContext.PULL_REQUEST));

        Assert.Equal(expected: "true", actual: answer.Values[4]);
        Assert.Equal(expected: "true", actual: answer.Values[5]);
    }

    [Fact]
    public void AnIssueIsNeverAPullRequestsFirstTouchAndUsesItsOwnCap()
    {
        this._tools.State["runaway-backstop"] = new(Status: 0, Output: "first-touch\n");

        WorkAnswer answer = this.Decide(WorkRequests.Start(WorkContext.ISSUE));

        Assert.Equal(expected: "3 / 30", actual: answer.Values[2]);
        Assert.Equal(expected: "false", actual: answer.Values[5]);
    }

    [Fact]
    public void CountersThatCannotBeReadSkipTheItemBeforeTheBackstop()
    {
        this._tools.State["invocations"] = null;

        WorkAnswer answer = this.Decide(WorkRequests.Start(WorkContext.ISSUE));

        Assert.Equal(expected: WorkTally.SKIP, actual: answer.Verdict);
        Assert.Equal(
            expected: ["could not read the invocation counters - skipping this item for now"],
            actual: answer.Tally.Statuses
        );
        Assert.Equal(
            expected:
            [
                "warn: Skipping Issue #7 in acme/r1: could not read its invocation counters - retrying next tick",
            ],
            actual: this._tools.Lines
        );
        Assert.Equal(expected: WorkStart.ValueCount, actual: answer.Values.Count);
    }

    [Theory]
    [InlineData("runaway")]
    [InlineData("maybe\n")]
    public void ABackstopAnswerThatCannotBeReadSkipsTheItem(string word)
    {
        this._tools.State["runaway-backstop"] = new(Status: 0, Output: word);

        WorkAnswer answer = this.Decide(WorkRequests.Start(WorkContext.PULL_REQUEST));

        Assert.Equal(expected: WorkTally.SKIP, actual: answer.Verdict);
        Assert.Equal(
            expected: ["could not decide the runaway backstop - skipping this item for now"],
            actual: answer.Tally.Statuses
        );
        Assert.Equal(
            expected: "warn: /opt/tool state runaway-backstop printed an answer the shell cannot read - cannot tell whether PullRequest #5 has used up its invocations",
            actual: this._tools.Lines[0]
        );
    }

    [Fact]
    public void ARunawayPullRequestIsBlockedWithItsReasonAndTheLastDiagnostic()
    {
        this._tools.State["runaway-backstop"] = new(Status: 0, Output: "runaway\n");
        this._tools.State["last-diagnostic"] = new(Status: 0, Output: "- Bash: `gh pr view 5`\n");
        this._tools.Cut = "- Bash: `gh pr view`";

        WorkAnswer answer = this.Decide(WorkRequests.Start(WorkContext.PULL_REQUEST));

        Assert.Equal(expected: WorkStart.RUNAWAY, actual: answer.Verdict);
        Assert.Equal(expected: 1, actual: answer.Tally.Blocked);
        Assert.Equal(
            expected: ["used 3 agent invocations without converging - marking Blocked"],
            actual: answer.Tally.Statuses
        );
        Assert.Equal(
            expected: "PR #5 in acme/r1 used 3 agent invocations without converging - marking Blocked",
            actual: answer.Message
        );
        Assert.Equal(
            expected: "This PR has been worked 3 times by the automation without reaching a mergeable state. Blocking for a human to investigate.\n\nLast session's diagnostic:\n```\n- Bash: 'gh pr view'\n```",
            actual: answer.Values[6]
        );
    }

    [Fact]
    public void ARunawayIssueWithNoDiagnosticHasItsReasonOnly()
    {
        this._tools.State["runaway-backstop"] = new(Status: 0, Output: "runaway\n");

        WorkAnswer answer = this.Decide(WorkRequests.Start(WorkContext.ISSUE));

        Assert.Equal(
            expected: "This issue has been worked 3 times by the automation without producing a mergeable pull request. Blocking for a human to investigate.",
            actual: answer.Values[6]
        );
        Assert.Equal(
            expected: "Issue #7 in acme/r1 used 3 agent invocations without converging - marking Blocked",
            actual: answer.Message
        );
    }

    [Theory]
    [InlineData(WorkRequests.CHECKOUT + "/.ai-instructions", "/workspace/repo/.ai-instructions")]
    [InlineData(WorkRequests.RULES + "/.ai-instructions", "/workspace/rules/.ai-instructions")]
    [InlineData(WorkRequests.CHECKOUT, "/workspace/repo")]
    [InlineData(
        WorkRequests.CHECKOUT + "-sibling/.ai-instructions",
        WorkRequests.CHECKOUT + "-sibling/.ai-instructions"
    )]
    public static void TheContainerPathIsMatchedOnADirectoryBoundary(string path, string expected)
    {
        WorkStartRequest request = WorkRequests.Start(WorkContext.ISSUE, "ai-instructions=" + path);

        Assert.Equal(expected: expected, actual: WorkStart.ContainerPath(request));
    }

    private WorkAnswer Decide(WorkStartRequest request)
    {
        return new WorkStart(this._tools).Decide(request);
    }
}
