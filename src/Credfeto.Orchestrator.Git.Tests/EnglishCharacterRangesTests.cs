using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Git.Tests;

public sealed class EnglishCharacterRangesTests : TestBase
{
    [Fact]
    public static void TheTablesHoldTheRangesGlibcGave()
    {
        Assert.Equal(
            expected: (139, 2226, 135, 1040),
            actual: (
                EnglishCharacterRanges.LetterRangeCount,
                Size(Ranges(letters: true)),
                EnglishCharacterRanges.DigitRangeCount,
                Size(Ranges(letters: false))
            )
        );
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void EachTableIsSortedApartAndAboveAscii(bool letters)
    {
        IReadOnlyList<(int First, int Last)> ranges = Ranges(letters);

        Assert.True(ranges[0].First >= 0x80, "the first range starts above ASCII");
        Assert.True(ranges[^1].Last <= 0x10FFFF, "the last range ends within Unicode");
        Assert.All(ranges, range => Assert.True(range.First <= range.Last, $"{range} is not empty"));
        Assert.All(ranges.Zip(ranges.Skip(1)), pair =>
            Assert.True(pair.First.Last + 1 < pair.Second.First, $"{pair.First} then {pair.Second}")
        );
    }

    // Every range boundary: its first and last code points are in the class, and the ones just outside are not
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void EveryRangeBoundaryIsWhereTheClassStartsAndEnds(bool letters)
    {
        Func<int, bool> isIn = letters ? EnglishCharacterRanges.IsLetter : EnglishCharacterRanges.IsDigit;

        Assert.All(Ranges(letters), range =>
            Assert.Equal(
                expected: (false, true, true, false),
                actual: (isIn(range.First - 1), isIn(range.First), isIn(range.Last), isIn(range.Last + 1))
            )
        );
    }

    [Fact]
    public static void AsciiLettersAndDigitsAreInTheirClassesAndNothingElseAsciiIs()
    {
        for (int codePoint = 0; codePoint < 0x80; codePoint++)
        {
            Assert.Equal(
                expected: (char.IsAsciiLetter((char)codePoint), char.IsAsciiDigit((char)codePoint)),
                actual: (EnglishCharacterRanges.IsLetter(codePoint), EnglishCharacterRanges.IsDigit(codePoint))
            );
        }
    }

    [Theory]
    [InlineData(0x110000)]
    [InlineData(0x1FFFFF)]
    [InlineData(0x200000)]
    [InlineData(0x7FFFFFFF)]
    public static void NothingAboveUnicodeIsALetterOrADigit(int codePoint)
    {
        Assert.Equal(
            expected: (false, false),
            actual: (EnglishCharacterRanges.IsLetter(codePoint), EnglishCharacterRanges.IsDigit(codePoint))
        );
    }

    // The tables against real bash in each English locale the host has (CI runners may have neither): every
    // boundary code point, and the ones just outside, through [[ c =~ ^[A-Za-z]$ ]] and [[ c =~ ^[0-9]$ ]]
    [Theory]
    [InlineData("en_US.UTF-8")]
    [InlineData("en_GB.UTF-8")]
    public static async Task BashInTheLocaleAgreesWithTheTablesAtEveryBoundaryAsync(string locale)
    {
        await SkipWithoutLocaleAsync(locale);

        int[] codePoints =
        [
            .. Ranges(letters: true)
                .Concat(Ranges(letters: false))
                .SelectMany(range => new[] { range.First - 1, range.First, range.Last, range.Last + 1 })
                .Where(codePoint => codePoint is < 0xD800 or > 0xDFFF)
                .Distinct()
                .Order(),
        ];
        BashResult result = await BashScript.RunAsync(
            directory: AppContext.BaseDirectory,
            script: "for c in \"$@\"; do l=0 d=0; [[ $c =~ ^[A-Za-z]$ ]] && l=1; [[ $c =~ ^[0-9]$ ]] && d=1; "
                + "printf '%s%s\\n' \"$l\" \"$d\"; done",
            environment: new Dictionary<string, string?>(StringComparer.Ordinal) { ["LC_ALL"] = locale },
            arguments: [.. codePoints.Select(char.ConvertFromUtf32)]
        );

        Assert.Equal(expected: 0, actual: result.ExitCode);
        Assert.Equal(
            expected: string.Concat(codePoints.Select(codePoint => Expected(codePoint) + "\n")),
            actual: result.Output
        );
    }

    private static string Expected(int codePoint)
    {
        return (EnglishCharacterRanges.IsLetter(codePoint) ? "1" : "0")
            + (EnglishCharacterRanges.IsDigit(codePoint) ? "1" : "0");
    }

    private static async Task SkipWithoutLocaleAsync(string locale)
    {
        BashResult available = await BashScript.RunAsync(
            directory: AppContext.BaseDirectory,
            script: "locale -a",
            environment: new Dictionary<string, string?>(StringComparer.Ordinal),
            arguments: []
        );
        string wanted = Normalise(locale);

        if (!available.Output.Split('\n').Any(name => StringComparer.Ordinal.Equals(x: Normalise(name), y: wanted)))
        {
            Assert.Skip($"This host has no {locale} locale");
        }
    }

    // locale -a lists en_US.UTF-8 as en_US.utf8
    private static string Normalise(string name)
    {
        return name.Trim()
            .Replace(oldValue: "-", newValue: string.Empty, comparisonType: StringComparison.Ordinal)
            .ToLowerInvariant();
    }

    private static IReadOnlyList<(int First, int Last)> Ranges(bool letters)
    {
        int count = letters ? EnglishCharacterRanges.LetterRangeCount : EnglishCharacterRanges.DigitRangeCount;

        return
        [
            .. Enumerable
                .Range(start: 0, count: count)
                .Select(index =>
                    letters ? EnglishCharacterRanges.LetterRange(index) : EnglishCharacterRanges.DigitRange(index)
                ),
        ];
    }

    private static int Size(IReadOnlyList<(int First, int Last)> ranges)
    {
        return ranges.Sum(range => range.Last - range.First + 1);
    }
}
