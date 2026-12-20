using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

public sealed class NoticeDedupTests : TestBase
{
    private const long NOW = 1_766_000_000;

    [Theory]
    [InlineData("1765999000", NoticeDecision.Suppressed)]
    [InlineData("1765996401", NoticeDecision.Suppressed)]
    [InlineData("1765996400", NoticeDecision.Send)]
    [InlineData(" \t1765999999\t ", NoticeDecision.Suppressed)]
    [InlineData("1766000000", NoticeDecision.Suppressed)]
    [InlineData("99999999999999999999", NoticeDecision.Suppressed)]
    [InlineData("0", NoticeDecision.Send)]
    [InlineData("0000", NoticeDecision.Send)]
    [InlineData("0123", NoticeDecision.Send)]
    [InlineData("08", NoticeDecision.Ended)]
    [InlineData("0019", NoticeDecision.Ended)]
    [InlineData("", NoticeDecision.Send)]
    [InlineData("   ", NoticeDecision.Send)]
    [InlineData("+1765999999", NoticeDecision.Send)]
    [InlineData("-1", NoticeDecision.Send)]
    [InlineData("1765999999\r", NoticeDecision.Send)]
    [InlineData("1 2", NoticeDecision.Send)]
    [InlineData("\u0661\u0662", NoticeDecision.Send)]
    [InlineData("\uff11", NoticeDecision.Send)]
    public static void TheRecordedTimeDecidesAsBashDid(string line, NoticeDecision expected)
    {
        Assert.Equal(
            expected: expected,
            actual: NoticeDedup.Decide(isRegularFile: true, firstLine: Encoding.UTF8.GetBytes(line), now: NOW)
        );
    }

    [Fact]
    public static void NulBytesAreDropped()
    {
        Assert.Equal(
            expected: NoticeDecision.Suppressed,
            actual: NoticeDedup.Decide(isRegularFile: true, firstLine: "17659\u000099999"u8, now: NOW)
        );
    }

    [Fact]
    public static void NoFileSends()
    {
        Assert.Equal(
            expected: NoticeDecision.Send,
            actual: NoticeDedup.Decide(isRegularFile: false, firstLine: "1765999999"u8, now: NOW)
        );
    }
}
