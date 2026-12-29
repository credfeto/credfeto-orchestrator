using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// oneshot's pivot (slice 127 of 128): the open pull request the bot drives, the Issue's checks, then the pull request's
// path less the stand-off check, its unchanged branch asking whether the Issue changed
public sealed class PullRequestPathPivotTests : TestBase
{
    [Fact]
    public async Task AnOpenIssueWithTheBotsPullRequestPivotsToItAsync()
    {
        FakePullRequestPathSteps steps = new();

        PullRequestPathDecision decision = await DecideAsync(steps, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: PullRequestPathDecision.Work, actual: decision.Verdict);
        Assert.Equal(expected: "7", actual: decision.OpenPullRequest);
        Assert.Equal(expected: "PullRequest", actual: decision.LogType);
        Assert.True(condition: decision.Serialise, userMessage: "the pivot's pull request is active work");
        Assert.Equal(
            expected: "own-open-prs as bot|issue 42|issue-fields|issue-blocked false|read 7 as bot|blocked 7"
                + "|logins|rest 7 as bot",
            actual: Taken(steps)
        );
        Assert.Contains(
            expected: "-> Issue #42 in acme/r1: found open PR #7 - switching to PR workflow",
            collection: steps.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(expected: "{\"state\":\"OPEN\"}", actual: Encoding.UTF8.GetString(decision.IssueJson));
    }

    [Fact]
    public async Task NoPullRequestTheBotOwnsIsNoPivotAsync()
    {
        FakePullRequestPathSteps steps = new() { OwnPullRequest = string.Empty };

        PullRequestPathDecision decision = await DecideAsync(steps, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: PullRequestPathDecision.NoPullRequest, actual: decision.Verdict);
        Assert.Equal(expected: "own-open-prs as bot", actual: Taken(steps));
    }

    // Who owns the pull request is the tool's own-open-prs answer alone (#1745): it is pivoted to whoever opened it or
    // committed to it, with no commit read and no warning
    [Fact]
    public async Task ThePullRequestTheToolSaysTheBotOwnsIsPivotedToWithNoFurtherReadAsync()
    {
        FakePullRequestPathSteps steps = new() { OwnPullRequest = "6" };

        PullRequestPathDecision decision = await DecideAsync(steps, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: "6", actual: decision.OpenPullRequest);
        Assert.StartsWith(
            expectedStartString: "own-open-prs as bot|issue 42|",
            actualString: Taken(steps),
            comparisonType: StringComparison.Ordinal
        );
        Assert.DoesNotContain(steps.Lines, static line => line.StartsWith(value: "! ", StringComparison.Ordinal));
    }

    // The tool prints one number; anything else, two lines included, is skipped as oneshot's number check skips it
    [Theory]
    [InlineData("6\n7")]
    [InlineData("x")]
    public async Task AnAnswerThatIsNotOneNumberIsSkippedAsync(string answer)
    {
        FakePullRequestPathSteps steps = new() { OwnPullRequest = answer };

        PullRequestPathDecision decision = await DecideAsync(steps, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: "error", actual: decision.Counter);
        Assert.Equal(expected: "non-numeric open PR number from GitHub - skipping this item", actual: decision.Status);
        Assert.Contains(
            expected: "! Non-numeric open PR number from GitHub: " + answer + " - skipping this item",
            collection: steps.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(expected: "own-open-prs as bot", actual: Taken(steps));
    }

    [Fact]
    public async Task ALookupThatCannotTellSkipsTheIssueUnserialisedAsync()
    {
        FakePullRequestPathSteps steps = new() { OwnPullRequest = null };

        PullRequestPathDecision decision = await DecideAsync(steps, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: "error", actual: decision.Counter);
        Assert.Equal(expected: "Issue", actual: decision.LogType);
        Assert.Equal(expected: "failed to query open PRs - skipping this item for now", actual: decision.Status);
        Assert.False(condition: decision.Serialise, userMessage: "no pull request is known yet");
    }

    [Fact]
    public async Task NoLoginIsAFailedLookupAsync()
    {
        FakePullRequestPathSteps steps = new() { Login = null };

        PullRequestPathDecision decision = await new PullRequestPath(steps).DecideAsync(
            PullRequestPaths.Request(mode: "pivot", login: ""),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: "failed to query open PRs - skipping this item for now", actual: decision.Status);
        Assert.Equal(expected: "login", actual: Taken(steps));
    }

    [Fact]
    public async Task AResolvedLoginIsHandedBackAndThePullRequestReadWithoutItAsync()
    {
        FakePullRequestPathSteps steps = new();

        PullRequestPathDecision decision = await new PullRequestPath(steps).DecideAsync(
            PullRequestPaths.Request(mode: "pivot", login: ""),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: "bot", actual: Encoding.ASCII.GetString(decision.Login));
        Assert.Contains(expected: "read 7 as ", collection: steps.Taken, comparer: StringComparer.Ordinal);
        Assert.Contains(expected: "rest 7 as bot", collection: steps.Taken, comparer: StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("fetch", "failed to fetch issue state - skipping this item for now")]
    [InlineData("fields", "failed to read issue fields - skipping this item for now")]
    [InlineData("state", "failed to read issue state - skipping this item for now")]
    public async Task AnIssueThatCannotBeReadIsSkippedAsync(string failure, string status)
    {
        FakePullRequestPathSteps steps = new();

        if (StringComparer.Ordinal.Equals(x: failure, y: "fetch"))
        {
            steps.IssueJson = null;
        }
        else
        {
            steps.Fields = StringComparer.Ordinal.Equals(x: failure, y: "fields") ? null : (string.Empty, false);
        }

        PullRequestPathDecision decision = await DecideAsync(steps, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: status, actual: decision.Status);
        Assert.Equal(expected: "error", actual: decision.Counter);
        Assert.False(condition: decision.Serialise, userMessage: "the pull request is not reached");
        Assert.DoesNotContain(expected: "read 7 as bot", collection: steps.Taken, comparer: StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(false, true, true, "tag 7|mark-tagged")]
    [InlineData(false, false, true, "tag 7")]
    [InlineData(true, true, true, "")]
    public async Task AClosedIssueTagsItsPullRequestOnceAsync(bool tagged, bool tags, bool marks, string writes)
    {
        FakePullRequestPathSteps steps = new()
        {
            Fields = ("CLOSED", false),
            AlreadyTagged = tagged,
            Tags = tags,
            MarksTagged = marks,
        };

        PullRequestPathDecision decision = await DecideAsync(steps, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: "not-open", actual: decision.Counter);
        Assert.Equal(expected: "no longer open - tagging linked PR #7 for investigation", actual: decision.Status);
        string expected = "own-open-prs as bot|issue 42|issue-fields" + (writes.Length > 0 ? "|" + writes : "");
        Assert.Equal(expected: expected, actual: Taken(steps));
    }

    [Theory]
    [InlineData(PullRequestBlocked.Blocked)]
    [InlineData(PullRequestBlocked.StillBlocked)]
    public async Task ABlockedIssueIsForgivenNoticedAndSkippedAsync(string verdict)
    {
        FakePullRequestPathSteps steps = new() { IssueBlockedVerdict = verdict, Fields = ("OPEN", true) };

        PullRequestPathDecision decision = await DecideAsync(steps, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: "blocked", actual: decision.Counter);
        Assert.Equal(expected: "Issue", actual: decision.Notice);
        Assert.Equal(expected: "blocked - skipping", actual: decision.Status);
        Assert.False(condition: decision.Serialise, userMessage: "a blocked Issue is not active work");
        Assert.EndsWith(
            expectedEndString: "issue-blocked true|forgive",
            actualString: Taken(steps),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AnIssueMarkerThatCannotBeReadSerialisesAsync()
    {
        FakePullRequestPathSteps steps = new() { IssueBlockedVerdict = PullRequestBlocked.Unknown };

        PullRequestPathDecision decision = await DecideAsync(steps, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: "error", actual: decision.Counter);
        Assert.True(condition: decision.Serialise, userMessage: "its bot-driven pull request exists");
    }

    [Fact]
    public async Task AnIssueCounterNotWrittenDiesAsync()
    {
        PullRequestPathDecision decision = await DecideAsync(
            new() { IssueBlockedVerdict = PullRequestBlocked.Died },
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: PullRequestPathDecision.Died, actual: decision.Verdict);
        Assert.Equal(expected: "issue-counters", actual: decision.Reason);
    }

    [Theory]
    [InlineData(PullRequestRead.FetchFailed, true)]
    [InlineData(PullRequestRead.FieldsFailed, true)]
    [InlineData(PullRequestRead.Closed, false)]
    public async Task APullRequestThatCannotBeWorkedIsLoggedUnderItAsync(string read, bool serialise)
    {
        PullRequestPathDecision decision = await DecideAsync(
            new() { ReadVerdict = read },
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: "PullRequest", actual: decision.LogType);
        Assert.Equal(expected: "7", actual: decision.LogNumber);
        Assert.Equal(expected: serialise, actual: decision.Serialise);
    }

    [Fact]
    public async Task ABlockedPivotPullRequestTakesTheSideAndTheNoticeAsync()
    {
        FakePullRequestPathSteps steps = new() { BlockedVerdict = PullRequestBlocked.Blocked };

        PullRequestPathDecision decision = await DecideAsync(steps, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: "blocked", actual: decision.Counter);
        Assert.EndsWith(
            expectedEndString: "blocked 7|side|notice",
            actualString: Taken(steps),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(false, "error", "")]
    [InlineData(true, "error", "the tool gave no usable answer - skipping this item for now")]
    public async Task TrustedLoginsThatCannotBeReadSkipSerialisedAsync(bool refused, string counter, string status)
    {
        FakePullRequestPathSteps steps = new() { TrustedLoginsAnswer = null, TrustedLoginsRefused = refused };

        PullRequestPathDecision decision = await DecideAsync(steps, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: counter, actual: decision.Counter);
        Assert.Equal(expected: status, actual: decision.Status);
        Assert.True(condition: decision.Serialise, userMessage: "the pull request is active work");
        Assert.EndsWith(
            expectedEndString: "logins",
            actualString: Taken(steps),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AnUnchangedIssueLeavesTheUnchangedPullRequestToItsIdleBudgetAsync()
    {
        FakePullRequestPathSteps steps = new() { RestChecksIssue = true, RestVerdict = PullRequestRest.IdleExhausted };

        PullRequestPathDecision decision = await DecideAsync(steps, cancellationToken: this.CancellationToken());

        Assert.False(condition: steps.IssueChangedAnswer, userMessage: "the Issue's fingerprint is the saved one");
        Assert.Equal(
            expected: "idle budget exhausted with no known blocking reason - blocking",
            actual: decision.Status
        );
    }

    [Theory]
    [InlineData("other-fp")]
    [InlineData("")]
    public async Task AChangedIssueReRunsAgainstThePullRequestAsync(string saved)
    {
        FakePullRequestPathSteps steps = new()
        {
            RestChecksIssue = true,
            RestVerdict = PullRequestRest.IdleExhausted,
            SavedIssue = saved,
        };

        PullRequestPathDecision decision = await DecideAsync(steps, cancellationToken: this.CancellationToken());

        Assert.True(condition: steps.IssueChangedAnswer, userMessage: "the Issue's fingerprint is not the saved one");
        Assert.Equal(expected: PullRequestPathDecision.Work, actual: decision.Verdict);
        Assert.Contains(
            expected: "-> Issue #42 in acme/r1 changed - re-running against PR #7",
            collection: steps.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(expected: "issue-fp 42", collection: steps.Taken, comparer: StringComparer.Ordinal);
    }

    [Fact]
    public async Task AnIssueFingerprintThatCannotBeComputedDiesAsync()
    {
        FakePullRequestPathSteps steps = new() { RestChecksIssue = true, IssueFingerprintAnswer = null };

        PullRequestPathDecision decision = await DecideAsync(steps, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: PullRequestPathDecision.Died, actual: decision.Verdict);
        Assert.Equal(expected: PullRequestPath.ISSUE_FINGERPRINT, actual: decision.Reason);
    }

    private static ValueTask<PullRequestPathDecision> DecideAsync(
        FakePullRequestPathSteps steps,
        CancellationToken cancellationToken
    )
    {
        return new PullRequestPath(steps).DecideAsync(
            PullRequestPaths.Request(mode: "pivot"),
            cancellationToken: cancellationToken
        );
    }

    private static string Taken(FakePullRequestPathSteps steps)
    {
        return string.Join(separator: '|', values: steps.Taken);
    }
}
