using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The pull-request path's grep and sed in this process (slice 131 of 141), each answer what GNU grep 3.12 and sed 4.10
// printed for the same input (probed on the hosts' tools)
public sealed class RunGrepMatchesTests : TestBase
{
    // grep -q '^<word>$': a NUL ends a line as a newline does; nothing else does
    [Theory]
    [InlineData("false\n", true)]
    [InlineData("false", true)]
    [InlineData("true\nfalse", true)]
    [InlineData("\0false", true)]
    [InlineData("x\nfalse\0y\n", true)]
    [InlineData("\u0080\0false\n", true)]
    [InlineData("", false)]
    [InlineData("\n", false)]
    [InlineData("fa\0lse\n", false)]
    [InlineData("false\r\n", false)]
    [InlineData(" false\n", false)]
    [InlineData("fals\n", false)]
    [InlineData("falsefalse\n", false)]
    [InlineData("\u00fffalse\n", false)]
    public static void ALineThatIsTheWordMatches(string text, bool matches)
    {
        Assert.Equal(expected: matches, actual: RunGrepMatches.HasLine(text: Latin1(text), word: "false"u8));
    }

    // Each line's leftmost matches in turn, "<label> <percentage>"
    [Theory]
    [InlineData("**Overall (Line)** | **91.5%**", "Line 91.5%")]
    [InlineData("| **Overall (Line)** | **91.5%** |\n| **Overall (Branch)** | **80%** |\n", "Line 91.5%|Branch 80%")]
    [InlineData("**Overall (a)** | **1%** **Overall (b)** | **2%**", "a 1%|b 2%")]
    [InlineData("**Overall (**Overall (x)** | **1%**", "**Overall (x 1%")]
    [InlineData("**Overall ()** | **1%** **Overall (()** | **2%**", "( 2%")]
    [InlineData("**Overall (x)** | **4.%**", "")]
    [InlineData("**Overall (x)** | **5.5.5%**", "")]
    [InlineData("**Overall (x)** | **0012%**", "x 0012%")]
    [InlineData("**Overall (x)** | **%**", "")]
    [InlineData("**Overall (x)** | **.5%**", "")]
    [InlineData("**Overall (x)** | **1%*", "")]
    [InlineData("**Overall (x)** | **1%**\r\n", "x 1%")]
    [InlineData("**Overall (x\r)** | **1%**", "x\r 1%")]
    [InlineData("**Overall (x\n)** | **1%**", "")]
    [InlineData("***Overall (x)** | **1%***", "x 1%")]
    [InlineData("**Overall (x)**  | **1%**", "")]
    [InlineData("**overall (x)** | **1%**", "")]
    [InlineData("", "")]
    public static void TheCoverageSummariesAreTheMatchesSedRewrote(string content, string summaries)
    {
        Assert.Equal(expected: summaries, actual: Coverage(content: Latin1(content), utf8: true));
        Assert.Equal(expected: summaries, actual: Coverage(content: Latin1(content), utf8: false));
    }

    // A label holding a sequence (in hex) glibc's UTF-8 decoder does not take matches only in C; one it takes matches in both
    [Theory]
    [InlineData("C3A9", true)]
    [InlineData("EFBFBE", true)]
    [InlineData("ED9FBF", true)]
    [InlineData("EE8080", true)]
    [InlineData("C280", true)]
    [InlineData("F48FBFBF", true)]
    [InlineData("F4908080", true)]
    [InlineData("F7BFBFBF", true)]
    [InlineData("F888808080", true)]
    [InlineData("FDBFBFBFBFBF", true)]
    [InlineData("EDA080", false)]
    [InlineData("C080", false)]
    [InlineData("C1BF", false)]
    [InlineData("E08080", false)]
    [InlineData("F08FBFBF", false)]
    [InlineData("F880808080", false)]
    [InlineData("F49080", false)]
    [InlineData("C3", false)]
    [InlineData("80", false)]
    [InlineData("FE", false)]
    [InlineData("FF", false)]
    public static void ALabelMatchesInUtf8OnlyWhenGlibcDecodesIt(string sequence, bool decoded)
    {
        byte[] label = [(byte)'a', .. Convert.FromHexString(sequence), (byte)'b'];
        byte[] content = [.. "**Overall ("u8, .. label, .. ")** | **1%**\n"u8];
        string expected = Encoding.Latin1.GetString([.. label, .. " 1%"u8]);

        Assert.Equal(expected: decoded ? expected : string.Empty, actual: Coverage(content: content, utf8: true));
        Assert.Equal(expected: expected, actual: Coverage(content: content, utf8: false));
    }

    // A byte the locale cannot take stops only the match whose label holds it
    [Fact]
    public static void ABadByteElsewhereLeavesTheMatchesAlone()
    {
        byte[] content =
        [
            0xFF,
            .. " **Overall (x)** | **1%** "u8,
            0xFF,
            .. "\n**Overall ("u8,
            0xFF,
            .. ")** | **2%**"u8,
        ];

        Assert.Equal(expected: "x 1%", actual: Coverage(content: content, utf8: true));
        Assert.Equal(expected: "x 1%|\u00ff 2%", actual: Coverage(content: content, utf8: false));
    }

    // [0-9] is the ASCII digits alone, in UTF-8 too: a superscript or Arabic-Indic digit is not one
    [Theory]
    [InlineData("C2B9")]
    [InlineData("D9A3")]
    [InlineData("C2BD")]
    public static void OnlyAsciiDigitsAreDigits(string digit)
    {
        byte[] content = [.. "**Overall (x)** | **"u8, .. Convert.FromHexString(digit), .. "%**"u8];

        Assert.Equal(expected: string.Empty, actual: Coverage(content: content, utf8: true));
        Assert.Equal(expected: string.Empty, actual: Coverage(content: content, utf8: false));
    }

    private static string Coverage(byte[] content, bool utf8)
    {
        IReadOnlyList<byte[]> summaries = RunGrepMatches.Coverage(content: content, utf8: utf8);

        return string.Join(separator: '|', values: summaries.Select(static s => Encoding.Latin1.GetString(s)));
    }

    // Each char of the text as one byte
    private static byte[] Latin1(string text)
    {
        return Encoding.Latin1.GetBytes(text);
    }
}
