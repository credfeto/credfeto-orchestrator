using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The direct pull-request path (slice 127 of 128): each step's verdict as main counted it, and every unusable answer
// failing closed (skipped, an error counted, the repository serialised, nothing taken after it)
public sealed class PullRequestPathTests : TestBase
{
    [Fact]
    public static void AnOpenUnblockedPullRequestNoOneStandsOffGoesToWork()
    {
        FakePullRequestPathSteps steps = new();

        PullRequestPathDecision decision = Decide(steps);

        Assert.Equal(expected: PullRequestPathDecision.Work, actual: decision.Verdict);
        Assert.True(condition: decision.Serialise, userMessage: "an open, un-blocked pull request is active work");
        Assert.Equal(expected: "read 5 as bot|blocked 5|standoff as bot|rest 5 as bot", actual: Taken(steps));
        Assert.Equal(expected: "r\0", actual: System.Text.Encoding.ASCII.GetString(decision.Records!));
        Assert.Equal(expected: 2, actual: decision.Fields.Count);
        Assert.Equal(expected: "[\"owner\"]", actual: System.Text.Encoding.ASCII.GetString(decision.TrustedLogins));
    }

    [Theory]
    [InlineData(PullRequestRead.FetchFailed, "failed to fetch PR state - skipping this item for now", "error", true)]
    [InlineData(PullRequestRead.FieldsFailed, "failed to read PR fields - skipping this item for now", "error", true)]
    [InlineData(PullRequestRead.Closed, "no longer open - skipping", "not-open", false)]
    [InlineData(PullRequestRead.Refused, "the tool gave no usable answer - skipping this item for now", "error", true)]
    [InlineData("garbage", "the tool gave no usable answer - skipping this item for now", "error", true)]
    public static void AReadThatIsNotOpenEndsTheItem(string verdict, string status, string counter, bool serialise)
    {
        FakePullRequestPathSteps steps = new() { ReadVerdict = verdict };

        PullRequestPathDecision decision = Decide(steps);

        Assert.Equal(expected: PullRequestPathDecision.Skip, actual: decision.Verdict);
        Assert.Equal(expected: status, actual: decision.Status);
        Assert.Equal(expected: counter, actual: decision.Counter);
        Assert.Equal(expected: serialise, actual: decision.Serialise);
        Assert.Equal(expected: "read 5 as bot", actual: Taken(steps));
    }

    [Fact]
    public static void AFailedFetchWarnsAsMainDid()
    {
        FakePullRequestPathSteps steps = new() { ReadVerdict = PullRequestRead.FetchFailed };

        _ = Decide(steps);

        Assert.Equal(
            expected: "! Failed to fetch state for PR #5 in acme/r1 - skipping this item for now",
            actual: string.Join(separator: '|', values: steps.Lines)
        );
    }

    [Theory]
    [InlineData(PullRequestBlockedSide.AutoUnblocked, "blocked - auto-unblock attempted this tick", "side")]
    [InlineData(PullRequestBlockedSide.Blocked, "blocked - skipping (not counting as active work)", "side|notice")]
    [InlineData(
        PullRequestBlockedSide.BlockedUnmarked,
        "blocked - skipping (not counting as active work)",
        "side|notice"
    )]
    public static void ABlockedPullRequestIsCountedBlockedAndNotSerialised(string side, string status, string taken)
    {
        FakePullRequestPathSteps steps = new() { BlockedVerdict = PullRequestBlocked.StillBlocked, SideVerdict = side };

        PullRequestPathDecision decision = Decide(steps);

        Assert.Equal(expected: "blocked", actual: decision.Counter);
        Assert.Equal(expected: status, actual: decision.Status);
        Assert.False(condition: decision.Serialise, userMessage: "a blocked pull request is not active work");
        Assert.Equal(expected: "read 5 as bot|blocked 5|" + taken, actual: Taken(steps));
    }

    [Theory]
    [InlineData(
        PullRequestBlocked.Unknown,
        "skip",
        "could not read or remove the runaway-blocked marker - skipping this item for now"
    )]
    [InlineData(PullRequestBlocked.Refused, "skip", "the tool gave no usable answer - skipping this item for now")]
    [InlineData(PullRequestBlocked.Died, "died", "")]
    public static void ABlockedStepThatCannotTellEndsTheItemSerialised(string verdict, string expected, string status)
    {
        FakePullRequestPathSteps steps = new() { BlockedVerdict = verdict };

        PullRequestPathDecision decision = Decide(steps);

        Assert.Equal(expected: expected, actual: decision.Verdict);
        Assert.Equal(expected: status, actual: decision.Status);
        Assert.Equal(expected: "read 5 as bot|blocked 5", actual: Taken(steps));
    }

    [Fact]
    public static void ADiedBlockedStepNamesItsReason()
    {
        PullRequestPathDecision decision = Decide(new() { BlockedVerdict = PullRequestBlocked.Died });

        Assert.Equal(expected: "pr-counters", actual: decision.Reason);
    }

    [Theory]
    [InlineData(PullRequestBlockedSide.Died, "died", "env-unblocks")]
    [InlineData(PullRequestBlockedSide.Refused, "skip", "")]
    public static void ASideThatCannotRunEndsTheItem(string side, string verdict, string reason)
    {
        FakePullRequestPathSteps steps = new() { BlockedVerdict = PullRequestBlocked.Blocked, SideVerdict = side };

        PullRequestPathDecision decision = Decide(steps);

        Assert.Equal(expected: verdict, actual: decision.Verdict);
        Assert.Equal(expected: reason, actual: decision.Reason);
        Assert.Equal(expected: "read 5 as bot|blocked 5|side", actual: Taken(steps));
    }

    [Fact]
    public static void ARefusedNoticeFailsClosed()
    {
        FakePullRequestPathSteps steps = new()
        {
            BlockedVerdict = PullRequestBlocked.Blocked,
            NoticeVerdict = PullRequestBlockedNotice.Refused,
        };

        PullRequestPathDecision decision = Decide(steps);

        Assert.Equal(expected: "error", actual: decision.Counter);
        Assert.True(condition: decision.Serialise, userMessage: "an unusable answer serialises the repository");
    }

    [Theory]
    [InlineData(PullRequestStandOff.HumanDriven, "human-driven", "being developed by a human - standing off", false)]
    [InlineData(PullRequestStandOff.Assigned, "human-driven", "assigned to another user - standing off", false)]
    [InlineData(
        PullRequestStandOff.AuthorshipUnknown,
        "error",
        "failed to determine commit authorship - skipping this item for now",
        true
    )]
    [InlineData(PullRequestStandOff.NoTrustedLogins, "error", "", true)]
    [InlineData(
        PullRequestStandOff.Refused,
        "error",
        "the tool gave no usable answer - skipping this item for now",
        true
    )]
    public static void AStandOffEndsTheItem(string verdict, string counter, string status, bool serialise)
    {
        FakePullRequestPathSteps steps = new() { StandOffVerdict = verdict };

        PullRequestPathDecision decision = Decide(steps);

        Assert.Equal(expected: PullRequestPathDecision.Skip, actual: decision.Verdict);
        Assert.Equal(expected: counter, actual: decision.Counter);
        Assert.Equal(expected: status, actual: decision.Status);
        Assert.Equal(expected: serialise, actual: decision.Serialise);
        Assert.Equal(expected: "read 5 as bot|blocked 5|standoff as bot", actual: Taken(steps));
    }

    [Fact]
    public static void WithNoLoginTheStandOffResolvesOneFirst()
    {
        FakePullRequestPathSteps steps = new();

        PullRequestPathDecision decision = new PullRequestPath(steps).Decide(PullRequestPaths.Request(login: ""));

        Assert.Equal(expected: "read 5 as |blocked 5|login|standoff as bot|rest 5 as bot", actual: Taken(steps));
        Assert.Equal(expected: "bot", actual: System.Text.Encoding.ASCII.GetString(decision.Login));
    }

    [Fact]
    public static void ALoginThatCannotBeResolvedIsAuthorshipUnknown()
    {
        FakePullRequestPathSteps steps = new() { Login = null };

        PullRequestPathDecision decision = new PullRequestPath(steps).Decide(PullRequestPaths.Request(login: ""));

        Assert.Equal(
            expected: "failed to determine commit authorship - skipping this item for now",
            actual: decision.Status
        );
        Assert.True(condition: decision.Serialise, userMessage: "authorship unknown serialises the repository");
        Assert.Equal(expected: "read 5 as |blocked 5|login", actual: Taken(steps));
    }

    [Theory]
    [InlineData(PullRequestRest.CiPending, "", "unchanged", "CI checks pending")]
    [InlineData(
        PullRequestRest.Settled,
        "",
        "unchanged",
        "settled (ready to merge, nothing failed/pending) - no agent needed"
    )]
    [InlineData(PullRequestRest.AutoMergeArmed, "", "unchanged", "auto-merge armed after missing auto-merge")]
    [InlineData(
        PullRequestRest.IdleExhaustedMergeState,
        "DIRTY",
        "unchanged",
        "idle budget exhausted while unchanged and DIRTY - blocking"
    )]
    [InlineData(
        PullRequestRest.IdleExhaustedFailure,
        "",
        "unchanged",
        "idle budget exhausted with a failed required check - blocking"
    )]
    [InlineData(
        PullRequestRest.IdleExhaustedReview,
        "",
        "unchanged",
        "idle budget exhausted with an unaddressed review request - blocking"
    )]
    [InlineData(
        PullRequestRest.IdleExhaustedComment,
        "",
        "unchanged",
        "idle budget exhausted with an unaddressed trusted comment - blocking"
    )]
    [InlineData(
        PullRequestRest.IdleExhausted,
        "",
        "unchanged",
        "idle budget exhausted with no known blocking reason - blocking"
    )]
    [InlineData(
        PullRequestRest.ReviewCommentsFailed,
        "",
        "error",
        "failed to fetch review comments - skipping this item for now"
    )]
    [InlineData(
        PullRequestRest.IssueCommentsFailed,
        "",
        "error",
        "failed to fetch issue comments - skipping this item for now"
    )]
    [InlineData(
        PullRequestRest.CiUnknown,
        "",
        "error",
        "failed to determine whether CI checks are pending - skipping this item for now"
    )]
    [InlineData(
        PullRequestRest.CountersUnknown,
        "",
        "error",
        "could not read the invocation counters - skipping this item for now"
    )]
    [InlineData("garbage", "", "error", "the tool gave no usable answer - skipping this item for now")]
    [InlineData(
        PullRequestRest.Died,
        "merge-state-arithmetic",
        "error",
        "the tool gave no usable answer - skipping this item for now"
    )]
    public static void TheRestsVerdictIsCountedAsMainCountedIt(
        string verdict,
        string detail,
        string counter,
        string status
    )
    {
        FakePullRequestPathSteps steps = new() { RestVerdict = verdict, RestDetail = detail };

        PullRequestPathDecision decision = Decide(steps);

        Assert.Equal(expected: PullRequestPathDecision.Skip, actual: decision.Verdict);
        Assert.Equal(expected: counter, actual: decision.Counter);
        Assert.Equal(expected: status, actual: decision.Status);
        Assert.True(condition: decision.Serialise, userMessage: "the rest of the path serialises the repository");
    }

    [Theory]
    [InlineData("fingerprint")]
    [InlineData("session-dir")]
    [InlineData("merge-state-file")]
    [InlineData("ci-state-file")]
    public static void ARestDeathIsOneshots(string reason)
    {
        PullRequestPathDecision decision = Decide(new() { RestVerdict = PullRequestRest.Died, RestDetail = reason });

        Assert.Equal(expected: PullRequestPathDecision.Died, actual: decision.Verdict);
        Assert.Equal(expected: reason, actual: decision.Reason);
    }

    [Fact]
    public static void ARefusedRestFailsClosedWithoutRecords()
    {
        PullRequestPathDecision decision = Decide(new() { RestRefused = true });

        Assert.Equal(expected: "error", actual: decision.Counter);
        Assert.True(condition: decision.Serialise, userMessage: "a refused rest serialises the repository");
        Assert.Null(decision.Records);
    }

    [Fact]
    public static void TheDirectPathNeverAsksTheIssueCheck()
    {
        FakePullRequestPathSteps steps = new() { RestChecksIssue = true };

        _ = Decide(steps);

        Assert.Null(steps.IssueChangedAnswer);
    }

    private static PullRequestPathDecision Decide(FakePullRequestPathSteps steps)
    {
        return new PullRequestPath(steps).Decide(PullRequestPaths.Request());
    }

    private static string Taken(FakePullRequestPathSteps steps)
    {
        return string.Join(separator: '|', values: steps.Taken);
    }
}
