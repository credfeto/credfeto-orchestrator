using System;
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

    // The pull-request kinds the loop's run once took (slices 119 to 124) are not requests since slice 127 of 128
    [Theory]
    [InlineData("pr\u00000\u0000")]
    [InlineData("blocked\u00000\u0000")]
    [InlineData("blocked-side\u00000\u0000")]
    [InlineData("blocked-notice\u00000\u0000")]
    [InlineData("standoff\u00000\u0000")]
    [InlineData("rest\u00000\u0000")]
    public static void APullRequestStepRequestStopsTheAnswers(string written)
    {
        LoopSkeleton skeleton = new(5);

        Assert.Null(skeleton.Take(Encoding.ASCII.GetBytes(written)));
        Assert.Equal(expected: 0, actual: skeleton.Given);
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
