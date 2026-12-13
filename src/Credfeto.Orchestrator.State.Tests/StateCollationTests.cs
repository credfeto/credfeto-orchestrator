using System;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// [[ left < right ]] between date-shaped text: each expected order is what bash 5.3.20 gave under LC_ALL=en_US.UTF-8
// (english) and LC_ALL=C.UTF-8 (bytes)
public sealed class StateCollationTests : TestBase
{
    [Theory]
    [InlineData("٢٠٢٦-١١-٢٥", "2026-11-28", -1, 1)]
    [InlineData("٢٠٢٨-١١-٢٨", "2026-11-28", 1, 1)]
    [InlineData("2026-11-28", "٢٠٢٨-١١-٢٨", -1, -1)]
    [InlineData("½00-01-01", "2026-01-01", -1, 1)]
    [InlineData("²³¹²-11-28", "2026-11-28", 1, 1)]
    [InlineData("2026-11-28", "2026-11-28", 0, 0)]
    [InlineData("2026-11-27", "2026-11-28", -1, -1)]
    [InlineData("２０２６-１１-２８", "2026-11-28", 1, 1)]
    [InlineData("¼¾-01-01", "2026-01-01", -1, 1)]
    [InlineData("0999-12-31", "-711-01-01", -1, 1)]
    public static void EnglishCollationOrdersDigitsByTheirValue(string left, string right, int english, int bytes)
    {
        Assert.Equal(expected: english, actual: Order(left: left, right: right, english: true));
        Assert.Equal(expected: bytes, actual: Order(left: left, right: right, english: false));
    }

    [Fact]
    public static void EqualDigitsOfOtherScriptsAreStillOrdered()
    {
        Assert.Equal(expected: 1, actual: Order(left: "٢٠٢٦-١١-٢٨", right: "2026-11-28", english: true));
    }

    private static int Order(string left, string right, bool english)
    {
        return Math.Sign(
            StateCollation.Compare(
                left: Encoding.UTF8.GetBytes(left),
                right: Encoding.UTF8.GetBytes(right),
                english: english
            )
        );
    }
}
