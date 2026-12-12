using System.Globalization;
using Credfeto.Orchestrator.Git;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

public sealed class EnglishBracketRangesTests : TestBase
{
    [Theory]
    [InlineData(0x61, true)]
    [InlineData(0x5A, true)]
    [InlineData(0x40, false)]
    [InlineData(0x7B, false)]
    [InlineData(0xC0, true)]
    [InlineData(0xD7, false)]
    [InlineData(0xE9, true)]
    [InlineData(0xDF, false)]
    [InlineData(0x1E9E, true)]
    [InlineData(0x17F, true)]
    [InlineData(0x131, true)]
    [InlineData(0x130, true)]
    [InlineData(0x212A, true)]
    [InlineData(0xAA, false)]
    [InlineData(0x3B1, false)]
    [InlineData(0x391, false)]
    [InlineData(0xFF41, true)]
    [InlineData(0x1D400, true)]
    [InlineData(0x110000, false)]
    public static void LettersAreGlibcsAToZIgnoringCase(int codePoint, bool expected)
    {
        Assert.Equal(expected: expected, actual: EnglishBracketRanges.IsLetterIgnoringCase(codePoint));
    }

    [Theory]
    [InlineData(0x31, true)]
    [InlineData(0x39, true)]
    [InlineData(0x30, false)]
    [InlineData(0xB2, true)]
    [InlineData(0xB9, true)]
    [InlineData(0xBD, true)]
    [InlineData(0x660, false)]
    [InlineData(0x663, true)]
    [InlineData(0xFF10, false)]
    [InlineData(0xFF15, true)]
    [InlineData(0x2460, true)]
    [InlineData(0x1D7CF, true)]
    public static void NonZeroDigitsAreGlibcsOneToNine(int codePoint, bool expected)
    {
        Assert.Equal(expected: expected, actual: EnglishBracketRanges.IsNonZeroDigit(codePoint));
    }

    [Fact]
    public static void TheRangesAreSortedApartAndNotAscii()
    {
        Assert.Equal(expected: 105, actual: EnglishBracketRanges.LetterRangeCount);
        Assert.Equal(expected: 129, actual: EnglishBracketRanges.NonZeroDigitRangeCount);
        int previous = 0x7F;

        for (int index = 0; index < EnglishBracketRanges.LetterRangeCount; index++)
        {
            (int first, int last) = EnglishBracketRanges.LetterRange(index);
            string name = "letter range " + index.ToString(CultureInfo.InvariantCulture);
            Assert.True(first > previous + 1 && last >= first, userMessage: name);
            Assert.True(EnglishBracketRanges.IsLetterIgnoringCase(first), userMessage: name);
            Assert.True(EnglishBracketRanges.IsLetterIgnoringCase(last), userMessage: name);
            Assert.False(EnglishBracketRanges.IsLetterIgnoringCase(first - 1), userMessage: name);
            Assert.False(EnglishBracketRanges.IsLetterIgnoringCase(last + 1), userMessage: name);
            previous = last;
        }

        previous = 0x7F;

        for (int index = 0; index < EnglishBracketRanges.NonZeroDigitRangeCount; index++)
        {
            (int first, int last) = EnglishBracketRanges.NonZeroDigitRange(index);
            string name = "digit range " + index.ToString(CultureInfo.InvariantCulture);
            Assert.True(first > previous + 1 && last >= first, userMessage: name);
            Assert.True(EnglishCharacterRanges.IsDigit(first), userMessage: name);
            Assert.True(EnglishCharacterRanges.IsDigit(last), userMessage: name);
            Assert.False(EnglishBracketRanges.IsNonZeroDigit(first - 1), userMessage: name);
            Assert.False(EnglishBracketRanges.IsNonZeroDigit(last + 1), userMessage: name);
            previous = last;
        }
    }
}
