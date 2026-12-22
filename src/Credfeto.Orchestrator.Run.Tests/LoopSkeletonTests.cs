using System;
using System.Linq;
using System.Text;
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
}
