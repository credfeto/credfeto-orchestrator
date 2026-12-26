using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Credfeto.Orchestrator.Fingerprints;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The loop's protocol (slice 118 of ~123): "next" and an index, NUL-ended, answered with the next item's index in
// queue order, then "end"; anything else stops the answers for good
public sealed class LoopSkeletonTests : TestBase
{
    [Fact]
    public static void EachRequestGetsTheNextItemThenTheEnd()
    {
        LoopSkeleton skeleton = new(2);

        Assert.Equal(expected: @"item\00\0", actual: Escaped(skeleton.Take("next\00\0"u8)));
        Assert.Equal(expected: @"item\01\0", actual: Escaped(skeleton.Take("next\01\0"u8)));
        Assert.Equal(expected: @"end\0", actual: Escaped(skeleton.Take("next\02\0"u8)));
        Assert.Equal(expected: @"end\0", actual: Escaped(skeleton.Take("next\02\0"u8)));
        Assert.Equal(expected: 2, actual: skeleton.Given);
    }

    [Fact]
    public static void NoItemsIsTheEndAtOnce()
    {
        Assert.Equal(expected: @"end\0", actual: Escaped(new LoopSkeleton(0).Take("next\00\0"u8)));
    }

    // The run owns the order: the index asked with is the child's own, which the child checks against the answer
    [Fact]
    public static void TheAnswerIsTheRunsNextItemWhateverIndexWasAskedFor()
    {
        LoopSkeleton skeleton = new(3);

        Assert.Equal(expected: @"item\00\0", actual: Escaped(skeleton.Take("next\07\0"u8)));
    }

    [Fact]
    public static void ARequestInPiecesIsAnsweredOnceWhole()
    {
        LoopSkeleton skeleton = new(1);

        Assert.Equal(expected: string.Empty, actual: Escaped(skeleton.Take("ne"u8)));
        Assert.Equal(expected: string.Empty, actual: Escaped(skeleton.Take("xt\0"u8)));
        Assert.Equal(expected: string.Empty, actual: Escaped(skeleton.Take("12"u8)));
        Assert.Equal(expected: @"item\00\0", actual: Escaped(skeleton.Take("3\0"u8)));
    }

    [Fact]
    public static void RequestsTogetherAreAnsweredTogether()
    {
        Assert.Equal(expected: @"item\00\0end\0", actual: Escaped(new LoopSkeleton(1).Take("next\00\0next\01\0"u8)));
    }

    [Theory]
    [InlineData("nexx\00\0")]
    [InlineData("next\0\0")]
    [InlineData("next\0x\0")]
    [InlineData("next\0-1\0")]
    [InlineData("next\01234567890\0")]
    [InlineData("Next\00\0")]
    [InlineData("next0\0")]
    [InlineData("\0")]
    [InlineData("next \00\0")]
    [InlineData("next\0 0\0")]
    [InlineData("next\0١\0")]
    public static void AnythingElseStopsTheAnswersForGood(string written)
    {
        LoopSkeleton skeleton = new(5);

        Assert.Null(skeleton.Take(Encoding.UTF8.GetBytes(written)));
        Assert.Null(skeleton.Take("next\00\0"u8));
        Assert.Equal(expected: 0, actual: skeleton.Given);
    }

    // Too long to be a request even before its end comes
    [Theory]
    [InlineData("nextx")]
    [InlineData("next\01234567890")]
    public static void AnOverlongStartStopsTheAnswers(string written)
    {
        Assert.Null(new LoopSkeleton(5).Take(Encoding.UTF8.GetBytes(written)));
    }

    [Fact]
    public static void AGoodRequestBeforeABadOneIsNotAnswered()
    {
        LoopSkeleton skeleton = new(5);

        Assert.Null(skeleton.Take("next\00\0junk\0"u8));
    }

    // A pull request read (slice 119 of ~126): "pr", the index, twelve values and the environment's entries
    [Fact]
    public static void APullRequestReadOfTheItemGivenLastIsAnswered()
    {
        (LoopSkeleton skeleton, FakePullRequestReadTools tools) = WithReader(2);

        Assert.Equal(expected: @"item\00\0", actual: Escaped(skeleton.Take("next\00\0"u8)));
        Assert.Equal(expected: @"read\0open\0\042\0", actual: Escaped(skeleton.Take(ReadRequest("0"))));
        Assert.Equal(expected: @"item\01\0", actual: Escaped(skeleton.Take("next\01\0"u8)));
        Assert.StartsWith(
            expectedStartString: "capture /bin/gh gh pr view 5 --repo acme/r1 --json ",
            actualString: tools.Calls[0],
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(
            expected: ["A=1", "_=/bin/gh", "B="],
            actual: tools.Environments[0].Select(static e => Encoding.UTF8.GetString(e.Span)).ToArray()
        );
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(1, "1")]
    [InlineData(2, "0")]
    public static void AReadOfAnyOtherItemIsRefused(int given, string index)
    {
        (LoopSkeleton skeleton, FakePullRequestReadTools tools) = WithReader(3);

        for (int i = 0; i < given; ++i)
        {
            _ = skeleton.Take("next\00\0"u8);
        }

        Assert.Equal(expected: @"read\0refused\0\0\0", actual: Escaped(skeleton.Take(ReadRequest(index))));
        Assert.Empty(tools.Calls);
        Assert.Equal(
            expected: @"item\0" + given.ToString(System.Globalization.CultureInfo.InvariantCulture) + @"\0",
            actual: Escaped(skeleton.Take("next\00\0"u8))
        );
    }

    [Fact]
    public static void WithoutAReaderAReadStopsTheAnswers()
    {
        LoopSkeleton skeleton = new(2);
        _ = skeleton.Take("next\00\0"u8);

        Assert.Null(skeleton.Take(ReadRequest("0")));
        Assert.Null(skeleton.Take("next\01\0"u8));
    }

    [Fact]
    public static void AReadInPiecesIsAnsweredOnceWhole()
    {
        (LoopSkeleton skeleton, _) = WithReader(1);
        _ = skeleton.Take("next\00\0"u8);
        byte[] request = ReadRequest("0");

        for (int i = 0; i < request.Length - 1; ++i)
        {
            Assert.Equal(expected: string.Empty, actual: Escaped(skeleton.Take(request.AsSpan(start: i, length: 1))));
        }

        Assert.Equal(
            expected: @"read\0open\0\042\0",
            actual: Escaped(skeleton.Take(request.AsSpan(request.Length - 1)))
        );
    }

    // PATH and HOME unset reach the read as unset (null), not empty
    [Fact]
    public static void UnsetMarksAreUnset()
    {
        (LoopSkeleton skeleton, FakePullRequestReadTools tools) = WithReader(1);
        _ = skeleton.Take("next\00\0"u8);

        Assert.Equal(
            expected: @"read\0refused\0\0\0",
            actual: Escaped(skeleton.Take(ReadRequest(index: "0", pathSet: string.Empty)))
        );
        Assert.Empty(tools.Calls);
    }

    [Theory]
    [InlineData("", "set", "set", "3")]
    [InlineData("x", "set", "set", "3")]
    [InlineData("0", "yes", "set", "3")]
    [InlineData("0", "set", "SET", "3")]
    [InlineData("0", "set", "set", "")]
    [InlineData("0", "set", "set", "x")]
    [InlineData("0", "set", "set", "1234567")]
    public static void AMalformedReadStopsTheAnswersForGood(string index, string pathSet, string homeSet, string count)
    {
        (LoopSkeleton skeleton, FakePullRequestReadTools tools) = WithReader(2);
        _ = skeleton.Take("next\00\0"u8);

        Assert.Null(skeleton.Take(ReadRequest(index: index, pathSet: pathSet, homeSet: homeSet, count: count)));
        Assert.Null(skeleton.Take("next\01\0"u8));
        Assert.Empty(tools.Calls);
    }

    // The Blocked step (slice 120 of ~127): "blocked", the index, nine values and the environment's entries, answered
    // for the item given last whose pull request was read last, open, with the same number and repository
    [Fact]
    public static void TheBlockedStepOfThePullRequestReadLastIsAnswered()
    {
        (LoopSkeleton skeleton, FakePullRequestBlockedTools blocked) = WithBlocked(count: 2, carriesBlocked: false);

        Assert.Equal(expected: @"item\00\0", actual: Escaped(skeleton.Take("next\00\0"u8)));
        Assert.Equal(expected: @"read\0open\0\042\0", actual: Escaped(skeleton.Take(ReadRequest("0"))));
        Assert.Equal(expected: @"blocked\0unblocked\0", actual: Escaped(skeleton.Take(BlockedRequest("0"))));
        Assert.StartsWith(
            expectedStartString: "read /opt/tool /opt/tool state marker --session-dir /s --type PullRequest --id 5 ",
            actualString: blocked.Calls[0],
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(
            expected: ["A=1", "_=/opt/tool", "B="],
            actual: blocked.Environments[0].Select(static e => Encoding.UTF8.GetString(e.Span)).ToArray()
        );
        Assert.Equal(expected: @"item\01\0", actual: Escaped(skeleton.Take("next\01\0"u8)));
    }

    // From the read's own fields, never the request: nothing run
    [Fact]
    public static void APullRequestReadAsBlockedIsBlocked()
    {
        (LoopSkeleton skeleton, FakePullRequestBlockedTools blocked) = WithBlocked(count: 1, carriesBlocked: true);
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));

        Assert.Equal(expected: @"blocked\0blocked\0", actual: Escaped(skeleton.Take(BlockedRequest("0"))));
        Assert.Empty(blocked.Calls);
    }

    [Theory]
    [InlineData("before any read")]
    [InlineData("another index")]
    [InlineData("another number")]
    [InlineData("another repository")]
    [InlineData("a read refused")]
    [InlineData("a later item")]
    [InlineData("asked twice")]
    public static void TheBlockedStepOfAnythingElseIsRefused(string situation)
    {
        (LoopSkeleton skeleton, FakePullRequestBlockedTools blocked) = WithBlocked(count: 3, carriesBlocked: false);
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take("next\01\0"u8);
        string index = "1";
        string number = "5";
        string repository = "acme/r1";

        switch (situation)
        {
            case "before any read":
                break;
            case "a read refused":
                _ = skeleton.Take(ReadRequest("0"));

                break;
            case "a later item":
                _ = skeleton.Take(ReadRequest("1"));
                _ = skeleton.Take("next\02\0"u8);

                break;
            case "asked twice":
                _ = skeleton.Take(ReadRequest("1"));
                Assert.Equal(expected: @"blocked\0unblocked\0", actual: Escaped(skeleton.Take(BlockedRequest("1"))));
                blocked.Calls.Clear();

                break;
            default:
                _ = skeleton.Take(ReadRequest("1"));
                index = Is(situation, "another index") ? "0" : index;
                number = Is(situation, "another number") ? "6" : number;
                repository = Is(situation, "another repository") ? "acme/r2" : repository;

                break;
        }

        Assert.Equal(
            expected: @"blocked\0refused\0",
            actual: Escaped(skeleton.Take(BlockedRequest(index: index, number: number, repository: repository)))
        );
        Assert.Empty(blocked.Calls);
    }

    // A closed pull request's read leaves nothing for the step
    [Fact]
    public static void AfterAClosedReadTheStepIsRefused()
    {
        FakePullRequestReadTools tools = new()
        {
            ToolOutput = Encoding.ASCII.GetBytes(
                "CLOSED\0"
                    + string.Concat(
                        Enumerable.Range(start: 1, count: 20).Select(static i => i == 10 ? "false\0" : "f\0")
                    )
            ),
        };
        tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 0, output: "{}"));
        FakePullRequestBlockedTools blocked = new();
        LoopSkeleton skeleton = new(count: 1, reader: new(tools), blocked: new(blocked));
        _ = skeleton.Take("next\00\0"u8);

        Assert.Equal(expected: @"read\0closed\0\042\0", actual: Escaped(skeleton.Take(ReadRequest("0"))));
        Assert.Equal(expected: @"blocked\0refused\0", actual: Escaped(skeleton.Take(BlockedRequest("0"))));
        Assert.Empty(blocked.Calls);
    }

    [Fact]
    public static void WithoutTheStepABlockedRequestStopsTheAnswers()
    {
        (LoopSkeleton skeleton, _) = WithReader(2);
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));

        Assert.Null(skeleton.Take(BlockedRequest("0")));
        Assert.Null(skeleton.Take("next\01\0"u8));
    }

    [Fact]
    public static void ABlockedRequestInPiecesIsAnsweredOnceWhole()
    {
        (LoopSkeleton skeleton, _) = WithBlocked(count: 1, carriesBlocked: false);
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));
        byte[] request = BlockedRequest("0");

        for (int i = 0; i < request.Length - 1; ++i)
        {
            Assert.Equal(expected: string.Empty, actual: Escaped(skeleton.Take(request.AsSpan(start: i, length: 1))));
        }

        Assert.Equal(
            expected: @"blocked\0unblocked\0",
            actual: Escaped(skeleton.Take(request.AsSpan(request.Length - 1)))
        );
    }

    [Theory]
    [InlineData("", "set", "set", "3")]
    [InlineData("x", "set", "set", "3")]
    [InlineData("0", "yes", "set", "3")]
    [InlineData("0", "set", "SET", "3")]
    [InlineData("0", "set", "set", "")]
    [InlineData("0", "set", "set", "x")]
    [InlineData("0", "set", "set", "1234567")]
    public static void AMalformedBlockedRequestStopsTheAnswersForGood(
        string index,
        string pathSet,
        string homeSet,
        string count
    )
    {
        (LoopSkeleton skeleton, FakePullRequestBlockedTools blocked) = WithBlocked(count: 2, carriesBlocked: false);
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));

        Assert.Null(skeleton.Take(BlockedRequest(index: index, pathSet: pathSet, homeSet: homeSet, count: count)));
        Assert.Null(skeleton.Take("next\01\0"u8));
        Assert.Empty(blocked.Calls);
    }

    // A kind's start waits for the rest; a start no kind has stops the answers
    [Theory]
    [InlineData("b", false)]
    [InlineData("blocke", false)]
    [InlineData("p", false)]
    [InlineData("blockedx", true)]
    [InlineData("bx", true)]
    [InlineData("prx", true)]
    public static void OnlyAKindsStartWaits(string written, bool stops)
    {
        (LoopSkeleton skeleton, _) = WithBlocked(count: 1, carriesBlocked: false);

        Assert.Equal(expected: stops, actual: skeleton.Take(Encoding.ASCII.GetBytes(written)) is null);
    }

    // The Blocked side (slice 121 of ~128): "blocked-side", the index, thirteen values and the environment's entries,
    // answered from the read's own JSON for the item given last whose Blocked step was answered blocked or
    // still-blocked last, with the same number and repository
    [Theory]
    [InlineData(true, false, "blocked")]
    [InlineData(false, true, "still-blocked")]
    public static void TheBlockedSideOfAPullRequestFoundBlockedIsAnswered(bool carriesBlocked, bool marked, string step)
    {
        (LoopSkeleton skeleton, FakePullRequestBlockedSideTools side) = WithSide(
            count: 2,
            carriesBlocked: carriesBlocked,
            marked: marked
        );

        Assert.Equal(expected: @"item\00\0", actual: Escaped(skeleton.Take("next\00\0"u8)));
        Assert.Equal(expected: @"read\0open\0\042\0", actual: Escaped(skeleton.Take(ReadRequest("0"))));
        Assert.Equal(expected: @"blocked\0" + step + @"\0", actual: Escaped(skeleton.Take(BlockedRequest("0"))));
        Assert.Equal(expected: @"blocked-side\0auto-unblocked\0", actual: Escaped(skeleton.Take(SideRequest("0"))));
        Assert.Equal(expected: "input /opt/tool /opt/tool predicate pr-env-block-image-sha", actual: side.Calls[0]);
        Assert.Equal(expected: "{}", actual: side.Inputs[0]);
        Assert.Equal(
            expected: ["A=1", "_=/opt/tool", "B="],
            actual: side.Environments[0].Select(static e => Encoding.UTF8.GetString(e.Span)).ToArray()
        );
        Assert.Equal(expected: @"item\01\0", actual: Escaped(skeleton.Take("next\01\0"u8)));
    }

    [Theory]
    [InlineData("before any step")]
    [InlineData("after an unblocked step")]
    [InlineData("after a refused step")]
    [InlineData("another index")]
    [InlineData("another number")]
    [InlineData("another repository")]
    [InlineData("a later item")]
    [InlineData("after another read")]
    [InlineData("asked twice")]
    public static void TheBlockedSideOfAnythingElseIsRefused(string situation)
    {
        bool unblocked = Is(situation, "after an unblocked step");
        (LoopSkeleton skeleton, FakePullRequestBlockedSideTools side) = WithSide(
            count: 3,
            carriesBlocked: !unblocked,
            marked: false
        );
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));
        string index = "0";
        string number = "5";
        string repository = "acme/r1";

        switch (situation)
        {
            case "before any step":
                break;
            case "after a refused step":
                _ = skeleton.Take(BlockedRequest(index: "0", number: "6"));

                break;
            case "a later item":
                _ = skeleton.Take(BlockedRequest("0"));
                _ = skeleton.Take("next\01\0"u8);
                index = "1";

                break;
            case "after another read":
                _ = skeleton.Take(BlockedRequest("0"));
                _ = skeleton.Take(ReadRequest("0"));

                break;
            case "asked twice":
                _ = skeleton.Take(BlockedRequest("0"));
                Assert.Equal(
                    expected: @"blocked-side\0auto-unblocked\0",
                    actual: Escaped(skeleton.Take(SideRequest("0")))
                );
                side.Calls.Clear();

                break;
            default:
                _ = skeleton.Take(BlockedRequest("0"));
                _ = skeleton.Take("next\01\0"u8);
                _ = skeleton.Take(ReadRequest("1"));
                _ = skeleton.Take(BlockedRequest("1"));
                index = Is(situation, "another index") ? "0" : "1";
                number = Is(situation, "another number") ? "6" : number;
                repository = Is(situation, "another repository") ? "acme/r2" : repository;

                break;
        }

        Assert.Equal(
            expected: @"blocked-side\0refused\0",
            actual: Escaped(skeleton.Take(SideRequest(index: index, number: number, repository: repository)))
        );
        Assert.Empty(side.Calls);
    }

    private static (string Index, string Number, string Repository) StepTo(
        LoopSkeleton skeleton,
        FakePullRequestBlockedNoticeTools notice,
        string situation
    )
    {
        string index = "0";
        string number = "5";
        string repository = "acme/r1";

        switch (situation)
        {
            case "before any side":
                break;
            case "after a refused side":
                _ = skeleton.Take(SideRequest(index: "0", number: "6"));

                break;
            case "a later item":
                _ = skeleton.Take(SideRequest("0"));
                _ = skeleton.Take("next\01\0"u8);
                index = "1";

                break;
            case "after another read":
                _ = skeleton.Take(SideRequest("0"));
                _ = skeleton.Take(ReadRequest("0"));

                break;
            case "after another step":
                _ = skeleton.Take(SideRequest("0"));
                _ = skeleton.Take(BlockedRequest("0"));

                break;
            case "asked twice":
                _ = skeleton.Take(SideRequest("0"));
                Assert.Equal(expected: @"blocked-notice\0posted\0", actual: Escaped(skeleton.Take(NoticeRequest("0"))));
                notice.Calls.Clear();

                break;
            default:
                _ = skeleton.Take(SideRequest("0"));
                _ = skeleton.Take("next\01\0"u8);
                _ = skeleton.Take(ReadRequest("1"));
                _ = skeleton.Take(BlockedRequest("1"));
                _ = skeleton.Take(SideRequest("1"));
                index = Is(situation, "another index") ? "0" : "1";
                number = Is(situation, "another number") ? "6" : number;
                repository = Is(situation, "another repository") ? "acme/r2" : repository;

                break;
        }

        return (index, number, repository);
    }

    // The default case above with the same values is answered: only the one value differing refuses
    [Fact]
    public static void TheBlockedSideOfALaterItemFoundBlockedIsAnswered()
    {
        (LoopSkeleton skeleton, _) = WithSide(count: 3, carriesBlocked: true, marked: false);
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));
        _ = skeleton.Take(BlockedRequest("0"));
        _ = skeleton.Take("next\01\0"u8);
        _ = skeleton.Take(ReadRequest("1"));
        _ = skeleton.Take(BlockedRequest("1"));

        Assert.Equal(expected: @"blocked-side\0auto-unblocked\0", actual: Escaped(skeleton.Take(SideRequest("1"))));
    }

    // A next answered end does not move the item count on, so the item given last is still the one the Blocked step
    // was answered for: the side must be refused all the same, as nothing kept from before the next may be used
    [Fact]
    public static void TheBlockedSideAfterTheEndIsRefused()
    {
        (LoopSkeleton skeleton, FakePullRequestBlockedSideTools side) = WithSide(
            count: 1,
            carriesBlocked: true,
            marked: false
        );
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));
        _ = skeleton.Take(BlockedRequest("0"));

        Assert.Equal(expected: @"end\0", actual: Escaped(skeleton.Take("next\01\0"u8)));
        Assert.Equal(expected: @"blocked-side\0refused\0", actual: Escaped(skeleton.Take(SideRequest("0"))));
        Assert.Empty(side.Calls);
    }

    [Fact]
    public static void WithoutTheSideABlockedSideRequestStopsTheAnswers()
    {
        (LoopSkeleton skeleton, _) = WithBlocked(count: 2, carriesBlocked: true);
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));
        _ = skeleton.Take(BlockedRequest("0"));

        Assert.Null(skeleton.Take(SideRequest("0")));
        Assert.Null(skeleton.Take("next\01\0"u8));
    }

    // A side without the Blocked step is never asked: the skeleton keeps none
    [Fact]
    public static void ASideWithoutTheBlockedStepIsNotTaken()
    {
        FakePullRequestReadTools tools = new();
        LoopSkeleton skeleton = new(count: 1, reader: new(tools), side: new(new FakePullRequestBlockedSideTools()));

        Assert.Null(skeleton.Take(SideRequest("0")));
    }

    [Fact]
    public static void ABlockedSideRequestInPiecesIsAnsweredOnceWhole()
    {
        (LoopSkeleton skeleton, _) = WithSide(count: 1, carriesBlocked: true, marked: false);
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));
        _ = skeleton.Take(BlockedRequest("0"));
        byte[] request = SideRequest("0");

        for (int i = 0; i < request.Length - 1; ++i)
        {
            Assert.Equal(expected: string.Empty, actual: Escaped(skeleton.Take(request.AsSpan(start: i, length: 1))));
        }

        Assert.Equal(
            expected: @"blocked-side\0auto-unblocked\0",
            actual: Escaped(skeleton.Take(request.AsSpan(request.Length - 1)))
        );
    }

    [Theory]
    [InlineData("", "set", "set", "3")]
    [InlineData("x", "set", "set", "3")]
    [InlineData("0", "yes", "set", "3")]
    [InlineData("0", "set", "SET", "3")]
    [InlineData("0", "set", "set", "")]
    [InlineData("0", "set", "set", "x")]
    [InlineData("0", "set", "set", "1234567")]
    public static void AMalformedBlockedSideRequestStopsTheAnswersForGood(
        string index,
        string pathSet,
        string homeSet,
        string count
    )
    {
        (LoopSkeleton skeleton, FakePullRequestBlockedSideTools side) = WithSide(
            count: 2,
            carriesBlocked: true,
            marked: false
        );
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));
        _ = skeleton.Take(BlockedRequest("0"));

        Assert.Null(skeleton.Take(SideRequest(index: index, pathSet: pathSet, homeSet: homeSet, count: count)));
        Assert.Null(skeleton.Take("next\01\0"u8));
        Assert.Empty(side.Calls);
    }

    [Theory]
    [InlineData("blocked-", false)]
    [InlineData("blocked-sid", false)]
    [InlineData("blocked-side", false)]
    [InlineData("blocked-sidex", true)]
    [InlineData("blocked-x", true)]
    public static void OnlyTheSidesStartWaits(string written, bool stops)
    {
        (LoopSkeleton skeleton, _) = WithSide(count: 1, carriesBlocked: true, marked: false);

        Assert.Equal(expected: stops, actual: skeleton.Take(Encoding.ASCII.GetBytes(written)) is null);
    }

    // The Discord blocked notice (slice 122 of ~128): "blocked-notice", the index, seventeen values and the
    // environment's entries, answered for the item given last whose Blocked side was answered blocked or
    // blocked-unmarked last, with the same number and repository
    [Theory]
    [InlineData("0 0", "blocked")]
    [InlineData("x y", "blocked-unmarked")]
    public static void TheNoticeOfAPullRequestLeftBlockedIsAnswered(string counters, string verdict)
    {
        (LoopSkeleton skeleton, FakePullRequestBlockedNoticeTools notice) = WithNotice(count: 2, counters: counters);

        Assert.Equal(expected: @"item\00\0", actual: Escaped(skeleton.Take("next\00\0"u8)));
        _ = skeleton.Take(ReadRequest("0"));
        _ = skeleton.Take(BlockedRequest("0"));
        Assert.Equal(expected: @"blocked-side\0" + verdict + @"\0", actual: Escaped(skeleton.Take(SideRequest("0"))));
        Assert.Equal(expected: @"blocked-notice\0posted\0", actual: Escaped(skeleton.Take(NoticeRequest("0"))));
        Assert.Equal(expected: "test-f /s/PullRequest_5.blocked", actual: notice.Calls[0]);
        Assert.Equal(
            expected: "capture /bin/gh gh pr view 5 --repo acme/r1 --json title,labels,comments",
            actual: notice.Calls[3]
        );
        Assert.Equal(
            expected: ["A=1", "_=/bin/gh", "B="],
            actual: notice.Environments[0].Select(static e => Encoding.UTF8.GetString(e.Span)).ToArray()
        );
        Assert.Equal(expected: @"item\01\0", actual: Escaped(skeleton.Take("next\01\0"u8)));
    }

    [Theory]
    [InlineData("before any side")]
    [InlineData("after an auto-unblocked side")]
    [InlineData("after a refused side")]
    [InlineData("another index")]
    [InlineData("another number")]
    [InlineData("another repository")]
    [InlineData("a later item")]
    [InlineData("after another read")]
    [InlineData("after another step")]
    [InlineData("asked twice")]
    public static void TheNoticeOfAnythingElseIsRefused(string situation)
    {
        bool unblocked = Is(situation, "after an auto-unblocked side");
        (LoopSkeleton skeleton, FakePullRequestBlockedNoticeTools notice) = WithNotice(
            count: 3,
            counters: "0 0",
            unblocks: unblocked
        );
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));
        _ = skeleton.Take(BlockedRequest("0"));
        (string index, string number, string repository) = StepTo(
            skeleton: skeleton,
            notice: notice,
            situation: situation
        );

        Assert.Equal(
            expected: @"blocked-notice\0refused\0",
            actual: Escaped(skeleton.Take(NoticeRequest(index: index, number: number, repository: repository)))
        );
        Assert.Empty(notice.Calls);
    }

    // The default case above with the same values is answered: only the one value differing refuses
    [Fact]
    public static void TheNoticeOfALaterItemLeftBlockedIsAnswered()
    {
        (LoopSkeleton skeleton, _) = WithNotice(count: 3, counters: "0 0");
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));
        _ = skeleton.Take(BlockedRequest("0"));
        _ = skeleton.Take(SideRequest("0"));
        _ = skeleton.Take("next\01\0"u8);
        _ = skeleton.Take(ReadRequest("1"));
        _ = skeleton.Take(BlockedRequest("1"));
        _ = skeleton.Take(SideRequest("1"));

        Assert.Equal(expected: @"blocked-notice\0posted\0", actual: Escaped(skeleton.Take(NoticeRequest("1"))));
    }

    [Fact]
    public static void TheNoticeAfterTheEndIsRefused()
    {
        (LoopSkeleton skeleton, FakePullRequestBlockedNoticeTools notice) = WithNotice(count: 1, counters: "0 0");
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));
        _ = skeleton.Take(BlockedRequest("0"));
        _ = skeleton.Take(SideRequest("0"));

        Assert.Equal(expected: @"end\0", actual: Escaped(skeleton.Take("next\01\0"u8)));
        Assert.Equal(expected: @"blocked-notice\0refused\0", actual: Escaped(skeleton.Take(NoticeRequest("0"))));
        Assert.Empty(notice.Calls);
    }

    [Fact]
    public static void WithoutTheNoticeANoticeRequestStopsTheAnswers()
    {
        (LoopSkeleton skeleton, _) = WithSide(count: 2, carriesBlocked: true, marked: false);
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));
        _ = skeleton.Take(BlockedRequest("0"));
        _ = skeleton.Take(SideRequest("0"));

        Assert.Null(skeleton.Take(NoticeRequest("0")));
        Assert.Null(skeleton.Take("next\01\0"u8));
    }

    // A notice without the Blocked side is never asked: the skeleton keeps none
    [Fact]
    public static void ANoticeWithoutTheSideIsNotTaken()
    {
        FakePullRequestReadTools tools = new();
        LoopSkeleton skeleton = new(
            count: 1,
            reader: new(tools),
            blocked: new(new FakePullRequestBlockedTools()),
            notice: new(new FakePullRequestBlockedNoticeTools())
        );

        Assert.Null(skeleton.Take(NoticeRequest("0")));
    }

    [Fact]
    public static void ANoticeRequestInPiecesIsAnsweredOnceWhole()
    {
        (LoopSkeleton skeleton, _) = WithNotice(count: 1, counters: "0 0");
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));
        _ = skeleton.Take(BlockedRequest("0"));
        _ = skeleton.Take(SideRequest("0"));
        byte[] request = NoticeRequest("0");

        for (int i = 0; i < request.Length - 1; ++i)
        {
            Assert.Equal(expected: string.Empty, actual: Escaped(skeleton.Take(request.AsSpan(start: i, length: 1))));
        }

        Assert.Equal(
            expected: @"blocked-notice\0posted\0",
            actual: Escaped(skeleton.Take(request.AsSpan(request.Length - 1)))
        );
    }

    [Theory]
    [InlineData("", "set", "set", "3")]
    [InlineData("x", "set", "set", "3")]
    [InlineData("0", "yes", "set", "3")]
    [InlineData("0", "set", "SET", "3")]
    [InlineData("0", "set", "set", "")]
    [InlineData("0", "set", "set", "x")]
    [InlineData("0", "set", "set", "1234567")]
    public static void AMalformedNoticeRequestStopsTheAnswersForGood(
        string index,
        string pathSet,
        string homeSet,
        string count
    )
    {
        (LoopSkeleton skeleton, FakePullRequestBlockedNoticeTools notice) = WithNotice(count: 2, counters: "0 0");
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));
        _ = skeleton.Take(BlockedRequest("0"));
        _ = skeleton.Take(SideRequest("0"));

        Assert.Null(skeleton.Take(NoticeRequest(index: index, pathSet: pathSet, homeSet: homeSet, count: count)));
        Assert.Null(skeleton.Take("next\01\0"u8));
        Assert.Empty(notice.Calls);
    }

    [Theory]
    [InlineData("blocked-n", false)]
    [InlineData("blocked-notic", false)]
    [InlineData("blocked-notice", false)]
    [InlineData("blocked-noticex", true)]
    [InlineData("blocked-nx", true)]
    public static void OnlyTheNoticesStartWaits(string written, bool stops)
    {
        (LoopSkeleton skeleton, _) = WithNotice(count: 1, counters: "0 0");

        Assert.Equal(expected: stops, actual: skeleton.Take(Encoding.ASCII.GetBytes(written)) is null);
    }

    // A skeleton whose read finds Blocked and whose side is left blocked (no environment block; counters as given) or,
    // with unblocks, auto-unblocks
    private static (LoopSkeleton Skeleton, FakePullRequestBlockedNoticeTools Notice) WithNotice(
        int count,
        string counters,
        bool unblocks = false
    )
    {
        FakePullRequestReadTools tools = new()
        {
            ToolOutput = Encoding.ASCII.GetBytes(
                "OPEN\0" + string.Concat(Enumerable.Range(start: 1, count: 20).Select(i => i == 10 ? "true\0" : "f\0"))
            ),
        };

        for (int i = 0; i < 4; ++i)
        {
            tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 0, output: "{}"));
        }

        FakePullRequestBlockedSideTools side = new();

        if (!unblocks)
        {
            side.Predicate = FakePullRequestBlockedSideTools.Output(status: 1, text: string.Empty);
        }

        side.Reads["invocations"] = FakePullRequestBlockedSideTools.Output(status: 0, text: counters);
        FakePullRequestBlockedNoticeTools notice = new();
        notice.Directories.Add("/s");

        for (int i = 0; i < 4; ++i)
        {
            notice.GitHub.Enqueue(FakePullRequestBlockedNoticeTools.Output(status: 0, text: "{}"));
        }

        return (
            new(
                count: count,
                reader: new(tools),
                blocked: new(new FakePullRequestBlockedTools { Marker = 1 }),
                side: new(side),
                notice: new(notice)
            ),
            notice
        );
    }

    private static byte[] NoticeRequest(
        string index,
        string number = "5",
        string repository = "acme/r1",
        string pathSet = "set",
        string homeSet = "set",
        string count = "3"
    )
    {
        return Encoding.UTF8.GetBytes(
            "blocked-notice\0"
                + index
                + "\0"
                + number
                + "\0"
                + repository
                + "\0acme/r1\0/s\0/opt/tool\0https://h/1\0\0\0\0\0"
                + "1\0"
                + "Ready\u001fo1\u001e\0"
                + pathSet
                + "\0/bin\0"
                + homeSet
                + "\0/home/x\0"
                + count
                + "\0"
                + "A=1\0_=/usr/bin/cat\0B=\0"
        );
    }

    private static (LoopSkeleton Skeleton, FakePullRequestBlockedSideTools Side) WithSide(
        int count,
        bool carriesBlocked,
        bool marked
    )
    {
        string field = carriesBlocked ? "true\0" : "false\0";
        FakePullRequestReadTools tools = new()
        {
            ToolOutput = Encoding.ASCII.GetBytes(
                "OPEN\0" + string.Concat(Enumerable.Range(start: 1, count: 20).Select(i => i == 10 ? field : "f\0"))
            ),
        };

        for (int i = 0; i < 4; ++i)
        {
            tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 0, output: "{}"));
        }

        FakePullRequestBlockedTools blocked = new() { Marker = marked ? 0 : 1 };
        FakePullRequestBlockedSideTools side = new();

        return (new(count: count, reader: new(tools), blocked: new(blocked), side: new(side)), side);
    }

    private static byte[] SideRequest(
        string index,
        string number = "5",
        string repository = "acme/r1",
        string pathSet = "set",
        string homeSet = "set",
        string count = "3"
    )
    {
        return Encoding.UTF8.GetBytes(
            "blocked-side\0"
                + index
                + "\0"
                + number
                + "\0"
                + repository
                + "\0/s\0/opt/tool\0ghcr.io/x/agent\0"
                + "3\0"
                + "10\0"
                + "5\0"
                + pathSet
                + "\0/bin\0"
                + homeSet
                + "\0/home/x\0"
                + count
                + "\0"
                + "A=1\0_=/usr/bin/cat\0B=\0"
        );
    }

    private static bool Is(string situation, string name)
    {
        return StringComparer.Ordinal.Equals(x: situation, y: name);
    }

    private static (LoopSkeleton Skeleton, FakePullRequestBlockedTools Blocked) WithBlocked(
        int count,
        bool carriesBlocked
    )
    {
        string field = carriesBlocked ? "true\0" : "false\0";
        FakePullRequestReadTools tools = new()
        {
            ToolOutput = Encoding.ASCII.GetBytes(
                "OPEN\0" + string.Concat(Enumerable.Range(start: 1, count: 20).Select(i => i == 10 ? field : "f\0"))
            ),
        };
        tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 0, output: "{}"));
        tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 0, output: "{}"));
        FakePullRequestBlockedTools blocked = new();

        return (new(count: count, reader: new(tools), blocked: new(blocked)), blocked);
    }

    private static byte[] BlockedRequest(
        string index,
        string number = "5",
        string repository = "acme/r1",
        string pathSet = "set",
        string homeSet = "set",
        string count = "3"
    )
    {
        return Encoding.UTF8.GetBytes(
            "blocked\0"
                + index
                + "\0"
                + number
                + "\0"
                + repository
                + "\0/s\0/opt/tool\0"
                + pathSet
                + "\0/bin\0"
                + homeSet
                + "\0/home/x\0"
                + count
                + "\0"
                + "A=1\0_=/usr/bin/cat\0B=\0"
        );
    }

    private static (LoopSkeleton Skeleton, FakePullRequestReadTools Tools) WithReader(int count)
    {
        FakePullRequestReadTools tools = new()
        {
            ToolOutput = Encoding.ASCII.GetBytes(
                "OPEN\0"
                    + string.Concat(
                        Enumerable.Range(start: 1, count: 20).Select(static i => i == 10 ? "false\0" : "f\0")
                    )
            ),
        };
        tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 0, output: "{}"));

        return (new(count: count, reader: new(tools)), tools);
    }

    private static byte[] ReadRequest(string index, string pathSet = "set", string homeSet = "set", string count = "3")
    {
        return Encoding.UTF8.GetBytes(
            "pr\0"
                + index
                + "\0"
                + "5\0acme/r1\0bot\0"
                + "1\0"
                + "0\0/opt/tool\0https://mcp.example/mcp\0"
                + pathSet
                + "\0/bin\0"
                + homeSet
                + "\0/home/x\0"
                + count
                + "\0"
                + "A=1\0_=/usr/bin/cat\0B=\0"
        );
    }

    private static string Escaped(byte[]? bytes)
    {
        return bytes is null
            ? "(null)"
            : Encoding
                .ASCII.GetString(bytes)
                .Replace(oldValue: "\0", newValue: @"\0", comparisonType: StringComparison.Ordinal);
    }

    // The stand-off check (slice 123 of ~132): "standoff", the index, eighteen values and the environment's entries,
    // answered for the item given last whose Blocked step was answered unblocked last, from the read's JSON
    [Fact]
    public static void TheStandOffOfAPullRequestFoundUnblockedIsAnswered()
    {
        (LoopSkeleton skeleton, FakePullRequestStandOffTools standOff) = WithStandOff(count: 2, carriesBlocked: false);

        Assert.Equal(expected: @"item\00\0", actual: Escaped(skeleton.Take("next\00\0"u8)));
        _ = skeleton.Take(ReadRequest("0"));
        Assert.Equal(expected: @"blocked\0unblocked\0", actual: Escaped(skeleton.Take(BlockedRequest("0"))));
        Assert.Equal(
            expected: @"standoff\0none\0[""a"",""b""]\0",
            actual: Escaped(skeleton.Take(StandOffRequest("0")))
        );
        Assert.Equal(expected: "{}", actual: standOff.Inputs[^1]);
        Assert.Equal(expected: ["A=1", "B=", "_=/opt/tool"], actual: Texts(standOff.Environments[^1]));
        Assert.Equal(expected: @"standoff\0refused\0\0", actual: Escaped(skeleton.Take(StandOffRequest("0"))));
        Assert.Equal(expected: @"item\01\0", actual: Escaped(skeleton.Take("next\01\0"u8)));
    }

    [Theory]
    [InlineData("blocked")]
    [InlineData("before any step")]
    [InlineData("another index")]
    [InlineData("another number")]
    [InlineData("another repository")]
    [InlineData("after the next item")]
    [InlineData("after another read")]
    public static void TheStandOffOfAnythingElseIsRefused(string situation)
    {
        (LoopSkeleton skeleton, FakePullRequestStandOffTools standOff) = WithStandOff(
            count: 3,
            carriesBlocked: Is(situation, "blocked")
        );
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));

        if (!Is(situation, "before any step"))
        {
            _ = skeleton.Take(BlockedRequest("0"));
        }

        if (Is(situation, "after the next item"))
        {
            _ = skeleton.Take("next\01\0"u8);
        }

        if (Is(situation, "after another read"))
        {
            _ = skeleton.Take(ReadRequest("0"));
        }

        byte[] request = situation switch
        {
            "another index" => StandOffRequest("1"),
            "another number" => StandOffRequest(index: "0", number: "6"),
            "another repository" => StandOffRequest(index: "0", repository: "acme/r2"),
            "after the next item" => StandOffRequest("1"),
            _ => StandOffRequest("0"),
        };

        Assert.Equal(expected: @"standoff\0refused\0\0", actual: Escaped(skeleton.Take(request)));
        Assert.Empty(standOff.Calls);
    }

    // A Blocked step answered anything but unblocked leaves no stand-off check for the run to take
    [Theory]
    [InlineData("still-blocked")]
    [InlineData("unknown")]
    [InlineData("died")]
    [InlineData("refused")]
    public static void TheStandOffAfterABlockedStepNotAnsweredUnblockedIsRefused(string verdict)
    {
        FakePullRequestBlockedTools blocked = verdict switch
        {
            "still-blocked" => new() { Marker = 0 },
            "unknown" => new() { Marker = 2 },
            "died" => new()
            {
                Marker = 0,
                PipelineStatus = 0,
                Writes = { ["save-invocations"] = 1 },
            },
            _ => new() { SameDirectory = false },
        };
        (LoopSkeleton skeleton, FakePullRequestStandOffTools standOff) = WithStandOff(
            count: 2,
            carriesBlocked: false,
            blocked: blocked
        );
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));
        string expected = @"blocked\0" + verdict + @"\0";
        string answer = Escaped(skeleton.Take(BlockedRequest("0")));

        Assert.Equal(expected: expected, actual: answer);
        Assert.Equal(expected: @"standoff\0refused\0\0", actual: Escaped(skeleton.Take(StandOffRequest("0"))));
        Assert.Empty(standOff.Calls);
    }

    [Fact]
    public static void WithoutTheCheckAStandOffRequestStopsTheAnswers()
    {
        (LoopSkeleton skeleton, _) = WithBlocked(count: 1, carriesBlocked: false);
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));
        _ = skeleton.Take(BlockedRequest("0"));

        Assert.Equal(expected: "(null)", actual: Escaped(skeleton.Take(StandOffRequest("0"))));
    }

    [Fact]
    public static void ACheckWithoutTheBlockedStepIsNotTaken()
    {
        FakePullRequestReadTools tools = new();
        LoopSkeleton skeleton = new(count: 1, reader: new(tools), standOff: new(new FakePullRequestStandOffTools()));
        _ = skeleton.Take("next\00\0"u8);

        Assert.Equal(expected: "(null)", actual: Escaped(skeleton.Take(StandOffRequest("0"))));
    }

    [Fact]
    public static void AStandOffRequestInPiecesIsAnsweredOnceWhole()
    {
        (LoopSkeleton skeleton, _) = WithStandOff(count: 1, carriesBlocked: false);
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));
        _ = skeleton.Take(BlockedRequest("0"));
        byte[] request = StandOffRequest("0");

        Assert.Equal(expected: "", actual: Escaped(skeleton.Take(request.AsSpan(start: 0, length: 4))));
        Assert.Equal(expected: "", actual: Escaped(skeleton.Take(request.AsSpan(start: 4, length: 30))));
        Assert.StartsWith(
            expectedStartString: @"standoff\0none\0",
            actualString: Escaped(skeleton.Take(request.AsSpan(start: 34))),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("x", "set", "set", "2")]
    [InlineData("0", "yes", "set", "2")]
    [InlineData("0", "set", "1", "2")]
    [InlineData("0", "set", "set", "z")]
    public static void AMalformedStandOffRequestStopsTheAnswersForGood(
        string index,
        string pathSet,
        string homeSet,
        string count
    )
    {
        (LoopSkeleton skeleton, _) = WithStandOff(count: 2, carriesBlocked: false);
        _ = skeleton.Take("next\00\0"u8);

        Assert.Equal(
            expected: "(null)",
            actual: Escaped(
                skeleton.Take(StandOffRequest(index: index, pathSet: pathSet, homeSet: homeSet, count: count))
            )
        );
        Assert.Equal(expected: "(null)", actual: Escaped(skeleton.Take("next\01\0"u8)));
    }

    [Theory]
    [InlineData("stand", false)]
    [InlineData("standoff", false)]
    [InlineData("standoffx", true)]
    [InlineData("stando", false)]
    public static void OnlyAStandOffsStartWaits(string written, bool stops)
    {
        (LoopSkeleton skeleton, _) = WithStandOff(count: 1, carriesBlocked: false);

        Assert.Equal(expected: stops ? "(null)" : "", actual: Escaped(skeleton.Take(Encoding.ASCII.GetBytes(written))));
    }

    private static (LoopSkeleton Skeleton, FakePullRequestStandOffTools StandOff) WithStandOff(
        int count,
        bool carriesBlocked,
        FakePullRequestBlockedTools? blocked = null
    )
    {
        string field = carriesBlocked ? "true\0" : "false\0";
        FakePullRequestReadTools tools = new()
        {
            ToolOutput = Encoding.ASCII.GetBytes(
                "OPEN\0" + string.Concat(Enumerable.Range(start: 1, count: 20).Select(i => i == 10 ? field : "f\0"))
            ),
        };
        tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 0, output: "{}"));
        tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 0, output: "{}"));
        FakePullRequestStandOffTools standOff = new();
        LoopSkeleton skeleton = new(
            count: count,
            reader: new(tools),
            blocked: new(blocked ?? new FakePullRequestBlockedTools()),
            standOff: new(standOff)
        );

        return (skeleton, standOff);
    }

    private static byte[] StandOffRequest(
        string index,
        string number = "5",
        string repository = "acme/r1",
        string pathSet = "set",
        string homeSet = "set",
        string count = "2"
    )
    {
        return Encoding.UTF8.GetBytes(
            "standoff\0"
                + index
                + "\0"
                + number
                + "\0"
                + repository
                + "\0acme/r1\0acme\0/opt/tool\0https://mcp.example/mcp\0\0\0prpixie\03\02\0bot\0\0"
                + pathSet
                + "\0/bin\0"
                + homeSet
                + "\0/home/x\0"
                + count
                + "\0"
                + "A=1\0B=\0"
        );
    }

    // The rest of the path (slice 124 of ~128): "rest", the index, thirty-seven values and the environment's entries,
    // answered for the item given last whose stand-off check was answered none last, from the read's JSON and fields
    [Fact]
    public static void TheRestOfAPullRequestNoOneStandsOffIsAnswered()
    {
        (LoopSkeleton skeleton, FakePullRequestRestTools rest) = WithRest(count: 2, standOff: new());

        Assert.Equal(expected: @"rest\0died\0fingerprint\09\0", actual: Escaped(skeleton.Take(RestRequest("0"))));
        Assert.Equal(
            expected: "nci /opt/tool /opt/tool github pr-review-comments --repo acme/r1 --pr 5",
            actual: rest.Calls[0]
        );
        Assert.Equal(
            expected: ["ORCHESTRATOR_CFWF_MCP_URL=https://mcp.example/mcp", "A=1", "B=", "_=/opt/tool"],
            actual: Texts(rest.Environments[0])
        );
        Assert.Equal(expected: @"rest\0refused\0\0\0", actual: Escaped(skeleton.Take(RestRequest("0"))));
        Assert.Equal(expected: @"item\01\0", actual: Escaped(skeleton.Take("next\01\0"u8)));
    }

    [Theory]
    [InlineData("assigned")]
    [InlineData("another index")]
    [InlineData("another number")]
    [InlineData("another repository")]
    [InlineData("after the next item")]
    [InlineData("after another stand-off check")]
    public static void TheRestOfAnythingElseIsRefused(string situation)
    {
        FakePullRequestStandOffTools standOff = Is(situation, "assigned")
            ? new() { StandOff = FakePullRequestStandOffTools.Output(status: 0, text: "assigned\n") }
            : new();
        (LoopSkeleton skeleton, FakePullRequestRestTools rest) = WithRest(count: 3, standOff: standOff);

        if (Is(situation, "after the next item"))
        {
            _ = skeleton.Take("next\01\0"u8);
        }

        if (Is(situation, "after another stand-off check"))
        {
            _ = skeleton.Take(StandOffRequest("0"));
        }

        byte[] request = situation switch
        {
            "another index" => RestRequest("1"),
            "another number" => RestRequest(index: "0", number: "6"),
            "another repository" => RestRequest(index: "0", repository: "acme/r2"),
            "after the next item" => RestRequest("1"),
            _ => RestRequest("0"),
        };

        Assert.Equal(expected: @"rest\0refused\0\0\0", actual: Escaped(skeleton.Take(request)));
        Assert.Empty(rest.Calls);
    }

    [Fact]
    public static void WithoutTheRestARestRequestStopsTheAnswers()
    {
        (LoopSkeleton skeleton, _) = WithStandOff(count: 1, carriesBlocked: false);
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));
        _ = skeleton.Take(BlockedRequest("0"));
        _ = skeleton.Take(StandOffRequest("0"));

        Assert.Equal(expected: "(null)", actual: Escaped(skeleton.Take(RestRequest("0"))));
    }

    [Fact]
    public static void TheRestWithoutTheStandOffCheckIsNotTaken()
    {
        FakePullRequestReadTools tools = new();
        LoopSkeleton skeleton = new(count: 1, reader: new(tools), rest: new(RestCases.Tools()));
        _ = skeleton.Take("next\00\0"u8);

        Assert.Equal(expected: "(null)", actual: Escaped(skeleton.Take(RestRequest("0"))));
    }

    [Theory]
    [InlineData("x", "set", "set", "2")]
    [InlineData("0", "yes", "set", "2")]
    [InlineData("0", "set", "1", "2")]
    [InlineData("0", "set", "set", "z")]
    public static void AMalformedRestRequestStopsTheAnswersForGood(
        string index,
        string pathSet,
        string homeSet,
        string count
    )
    {
        (LoopSkeleton skeleton, FakePullRequestRestTools rest) = WithRest(count: 2, standOff: new());

        Assert.Null(skeleton.Take(RestRequest(index: index, pathSet: pathSet, homeSet: homeSet, count: count)));
        Assert.Null(skeleton.Take("next\01\0"u8));
        Assert.Empty(rest.Calls);
    }

    // Item 0 given, read, its Blocked step answered unblocked and its stand-off check asked of standOff
    // An Issue's path (slice 125 of 128): answered for the item given last, refused for any other, and not a request at
    // all with a flag that is not one
    [Fact]
    public static void AnIssuePathRequestIsAnsweredForTheItemGivenLast()
    {
        FakeIssuePathTools tools = new();
        LoopSkeleton skeleton = new(count: 2, issue: new(tools: tools, fingerprints: new FingerprintCalculator()));
        string request =
            "\0"
            + string.Join(
                separator: '\0',
                "/opt/tool",
                "/w",
                "/s",
                "C",
                "C",
                "{}",
                "3",
                "3",
                "bot",
                "false",
                "false",
                "[]",
                "0"
            )
            + "\0";

        _ = skeleton.Take("next\00\0"u8);

        Assert.StartsWith(
            expectedStartString: @"issue\0work\0",
            actualString: Escaped(skeleton.Take(Encoding.UTF8.GetBytes("issue\00\07\0acme/r1" + request))),
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(
            expected: @"issue\0refused\0\00\0\0\0",
            actual: Escaped(skeleton.Take(Encoding.UTF8.GetBytes("issue\01\07\0acme/r1" + request)))
        );
        Assert.Null(
            skeleton.Take(
                Encoding.UTF8.GetBytes(
                    "issue\00\07\0acme/r1" + request.Replace("false", "no", StringComparison.Ordinal)
                )
            )
        );
    }

    private static (LoopSkeleton Skeleton, FakePullRequestRestTools Path) WithRest(
        int count,
        FakePullRequestStandOffTools standOff
    )
    {
        FakePullRequestReadTools tools = new()
        {
            ToolOutput = Encoding.ASCII.GetBytes(
                "OPEN\0" + string.Concat(Enumerable.Range(start: 1, count: 20).Select(i => i == 10 ? "false\0" : "f\0"))
            ),
        };
        tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 0, output: "{}"));
        tools.GitHub.Enqueue(FakePullRequestReadTools.Output(status: 0, output: "{}"));
        FakePullRequestRestTools rest = RestCases.Tools();
        LoopSkeleton skeleton = new(
            count: count,
            reader: new(tools),
            blocked: new(new FakePullRequestBlockedTools()),
            standOff: new(standOff),
            rest: new(rest)
        );
        _ = skeleton.Take("next\00\0"u8);
        _ = skeleton.Take(ReadRequest("0"));
        _ = skeleton.Take(BlockedRequest("0"));
        _ = skeleton.Take(StandOffRequest("0"));

        return (skeleton, rest);
    }

    private static byte[] RestRequest(
        string index,
        string number = "5",
        string repository = "acme/r1",
        string pathSet = "set",
        string homeSet = "set",
        string count = "2"
    )
    {
        return Encoding.UTF8.GetBytes(
            "rest\0"
                + index
                + "\0"
                + number
                + "\0"
                + repository
                + "\0acme/r1\0/s\0/st\0/opt/tool\0https://mcp.example/mcp\0bot\02\03\02\04\060\030\03\0\0\0\0"
                + "C.UTF-8\0C.UTF-8\0PVT_1\0\0\0\00\0\0\010\03\015\05\04\0/w\0"
                + pathSet
                + "\0/bin\0"
                + homeSet
                + "\0/home/x\0"
                + count
                + "\0"
                + "A=1\0B=\0"
        );
    }

    private static IReadOnlyList<string> Texts(IReadOnlyList<ReadOnlyMemory<byte>> entries)
    {
        return [.. entries.Select(static e => Encoding.UTF8.GetString(e.Span))];
    }
}
