using System;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// oneshot's pivot (slice 127 of 128): the open pull request the bot drives, the Issue's checks, then the pull request's
// path less the stand-off check, its unchanged branch asking whether the Issue changed
public sealed class PullRequestPathPivotTests : TestBase
{
    [Fact]
    public static void AnOpenIssueWithTheBotsPullRequestPivotsToIt()
    {
        FakePullRequestPathSteps steps = new();

        PullRequestPathDecision decision = Decide(steps);

        Assert.Equal(expected: PullRequestPathDecision.Work, actual: decision.Verdict);
        Assert.Equal(expected: "7", actual: decision.OpenPullRequest);
        Assert.Equal(expected: "PullRequest", actual: decision.LogType);
        Assert.True(condition: decision.Serialise, userMessage: "the pivot's pull request is active work");
        Assert.Equal(
            expected: "own-open-prs as bot|commits 7|issue 42|issue-fields|issue-blocked false|read 7 as bot|blocked 7"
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
    public static void NoPullRequestTheBotDrivesIsNoPivot()
    {
        FakePullRequestPathSteps steps = new() { Candidates = [] };

        PullRequestPathDecision decision = Decide(steps);

        Assert.Equal(expected: PullRequestPathDecision.NoPullRequest, actual: decision.Verdict);
        Assert.Equal(expected: "own-open-prs as bot", actual: Taken(steps));
    }

    [Fact]
    public static void ACandidateWithoutABotCommitIsPassedWithAWarning()
    {
        FakePullRequestPathSteps steps = new() { Candidates = ["6", "7"] };
        steps.Authored["6"] = false;

        PullRequestPathDecision decision = Decide(steps);

        Assert.Equal(expected: "7", actual: decision.OpenPullRequest);
        Assert.Contains(
            expected: "! PR #6 in acme/r1: created by the bot but has no bot-authored commits"
                + " - treating as human-driven",
            collection: steps.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public static void ALookupThatCannotTellSkipsTheIssueUnserialised(bool listFails)
    {
        FakePullRequestPathSteps steps = new() { Candidates = listFails ? null : ["6"] };
        steps.Authored["6"] = null;

        PullRequestPathDecision decision = Decide(steps);

        Assert.Equal(expected: "error", actual: decision.Counter);
        Assert.Equal(expected: "Issue", actual: decision.LogType);
        Assert.Equal(expected: "failed to query open PRs - skipping this item for now", actual: decision.Status);
        Assert.False(condition: decision.Serialise, userMessage: "no pull request is known yet");
    }

    [Fact]
    public static void NoLoginIsAFailedLookup()
    {
        FakePullRequestPathSteps steps = new() { Login = null };

        PullRequestPathDecision decision = new PullRequestPath(steps).Decide(
            PullRequestPaths.Request(mode: "pivot", login: "")
        );

        Assert.Equal(expected: "failed to query open PRs - skipping this item for now", actual: decision.Status);
        Assert.Equal(expected: "login", actual: Taken(steps));
    }

    [Fact]
    public static void AResolvedLoginIsHandedBackAndThePullRequestReadWithoutIt()
    {
        FakePullRequestPathSteps steps = new();

        PullRequestPathDecision decision = new PullRequestPath(steps).Decide(
            PullRequestPaths.Request(mode: "pivot", login: "")
        );

        Assert.Equal(expected: "bot", actual: Encoding.ASCII.GetString(decision.Login));
        Assert.Contains(expected: "read 7 as ", collection: steps.Taken, comparer: StringComparer.Ordinal);
        Assert.Contains(expected: "rest 7 as bot", collection: steps.Taken, comparer: StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("fetch", "failed to fetch issue state - skipping this item for now")]
    [InlineData("fields", "failed to read issue fields - skipping this item for now")]
    [InlineData("state", "failed to read issue state - skipping this item for now")]
    public static void AnIssueThatCannotBeReadIsSkipped(string failure, string status)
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

        PullRequestPathDecision decision = Decide(steps);

        Assert.Equal(expected: status, actual: decision.Status);
        Assert.Equal(expected: "error", actual: decision.Counter);
        Assert.False(condition: decision.Serialise, userMessage: "the pull request is not reached");
        Assert.DoesNotContain(expected: "read 7 as bot", collection: steps.Taken, comparer: StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(false, true, true, "tag 7|mark-tagged")]
    [InlineData(false, false, true, "tag 7")]
    [InlineData(true, true, true, "")]
    public static void AClosedIssueTagsItsPullRequestOnce(bool tagged, bool tags, bool marks, string writes)
    {
        FakePullRequestPathSteps steps = new()
        {
            Fields = ("CLOSED", false),
            AlreadyTagged = tagged,
            Tags = tags,
            MarksTagged = marks,
        };

        PullRequestPathDecision decision = Decide(steps);

        Assert.Equal(expected: "not-open", actual: decision.Counter);
        Assert.Equal(expected: "no longer open - tagging linked PR #7 for investigation", actual: decision.Status);
        string expected =
            "own-open-prs as bot|commits 7|issue 42|issue-fields" + (writes.Length > 0 ? "|" + writes : "");
        Assert.Equal(expected: expected, actual: Taken(steps));
    }

    [Theory]
    [InlineData(PullRequestBlocked.Blocked)]
    [InlineData(PullRequestBlocked.StillBlocked)]
    public static void ABlockedIssueIsForgivenNoticedAndSkipped(string verdict)
    {
        FakePullRequestPathSteps steps = new() { IssueBlockedVerdict = verdict, Fields = ("OPEN", true) };

        PullRequestPathDecision decision = Decide(steps);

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
    public static void AnIssueMarkerThatCannotBeReadSerialises()
    {
        FakePullRequestPathSteps steps = new() { IssueBlockedVerdict = PullRequestBlocked.Unknown };

        PullRequestPathDecision decision = Decide(steps);

        Assert.Equal(expected: "error", actual: decision.Counter);
        Assert.True(condition: decision.Serialise, userMessage: "its bot-driven pull request exists");
    }

    [Fact]
    public static void AnIssueCounterNotWrittenDies()
    {
        PullRequestPathDecision decision = Decide(new() { IssueBlockedVerdict = PullRequestBlocked.Died });

        Assert.Equal(expected: PullRequestPathDecision.Died, actual: decision.Verdict);
        Assert.Equal(expected: "issue-counters", actual: decision.Reason);
    }

    [Theory]
    [InlineData(PullRequestRead.FetchFailed, true)]
    [InlineData(PullRequestRead.FieldsFailed, true)]
    [InlineData(PullRequestRead.Closed, false)]
    public static void APullRequestThatCannotBeWorkedIsLoggedUnderIt(string read, bool serialise)
    {
        PullRequestPathDecision decision = Decide(new() { ReadVerdict = read });

        Assert.Equal(expected: "PullRequest", actual: decision.LogType);
        Assert.Equal(expected: "7", actual: decision.LogNumber);
        Assert.Equal(expected: serialise, actual: decision.Serialise);
    }

    [Fact]
    public static void ABlockedPivotPullRequestTakesTheSideAndTheNotice()
    {
        FakePullRequestPathSteps steps = new() { BlockedVerdict = PullRequestBlocked.Blocked };

        PullRequestPathDecision decision = Decide(steps);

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
    public static void TrustedLoginsThatCannotBeReadSkipSerialised(bool refused, string counter, string status)
    {
        FakePullRequestPathSteps steps = new() { TrustedLoginsAnswer = null, TrustedLoginsRefused = refused };

        PullRequestPathDecision decision = Decide(steps);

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
    public static void AnUnchangedIssueLeavesTheUnchangedPullRequestToItsIdleBudget()
    {
        FakePullRequestPathSteps steps = new() { RestChecksIssue = true, RestVerdict = PullRequestRest.IdleExhausted };

        PullRequestPathDecision decision = Decide(steps);

        Assert.False(condition: steps.IssueChangedAnswer, userMessage: "the Issue's fingerprint is the saved one");
        Assert.Equal(
            expected: "idle budget exhausted with no known blocking reason - blocking",
            actual: decision.Status
        );
    }

    [Theory]
    [InlineData("other-fp")]
    [InlineData("")]
    public static void AChangedIssueReRunsAgainstThePullRequest(string saved)
    {
        FakePullRequestPathSteps steps = new()
        {
            RestChecksIssue = true,
            RestVerdict = PullRequestRest.IdleExhausted,
            SavedIssue = saved,
        };

        PullRequestPathDecision decision = Decide(steps);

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
    public static void AnIssueFingerprintThatCannotBeComputedDies()
    {
        FakePullRequestPathSteps steps = new() { RestChecksIssue = true, IssueFingerprintAnswer = null };

        PullRequestPathDecision decision = Decide(steps);

        Assert.Equal(expected: PullRequestPathDecision.Died, actual: decision.Verdict);
        Assert.Equal(expected: PullRequestPath.ISSUE_FINGERPRINT, actual: decision.Reason);
    }

    private static PullRequestPathDecision Decide(FakePullRequestPathSteps steps)
    {
        return new PullRequestPath(steps).Decide(PullRequestPaths.Request(mode: "pivot"));
    }

    private static string Taken(FakePullRequestPathSteps steps)
    {
        return string.Join(separator: '|', values: steps.Taken);
    }
}
