using System;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Jq.Tests;

public sealed class JqUtf8Tests : TestBase
{
    // UTF-8, a U+FFFD and a byte order mark included, comes back as it is
    [Theory]
    [InlineData("")]
    [InlineData("plain text")]
    [InlineData("caf\u00e9 \u20ac \U0001F600")]
    [InlineData("a \uFFFD b")]
    [InlineData("\uFEFFstarts with a byte order mark")]
    public static void TextThatIsUtf8IsUnchanged(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);

        Assert.Equal(expected: text, actual: JqUtf8.Decode(bytes));
        Assert.Equal(expected: text, actual: JqUtf8.DecodeRawInput(bytes));
        Assert.True(condition: JqUtf8.IsValid(bytes), userMessage: "UTF-8 text is valid");
    }

    // One U+FFFD per sequence jq replaces: a lone byte, a cut sequence (taking every byte left when the text is
    // shorter than the sequence its first byte starts, else up to the first byte that does not continue it), and an
    // overlong, surrogate or out-of-range sequence as a whole
    [Theory]
    [InlineData("ff", "\uFFFD")]
    [InlineData("80bf", "\uFFFD\uFFFD")]
    [InlineData("c0af", "\uFFFD\uFFFD")]
    [InlineData("e28241", "\uFFFDA")]
    [InlineData("e282", "\uFFFD")]
    [InlineData("f041", "\uFFFD")]
    [InlineData("f04142", "\uFFFD")]
    [InlineData("f0414243", "\uFFFDABC")]
    [InlineData("e0808f", "\uFFFD")]
    [InlineData("eda080", "\uFFFD")]
    [InlineData("f4908080", "\uFFFD")]
    [InlineData("f5808080", "\uFFFD\uFFFD\uFFFD\uFFFD")]
    public static void SequencesThatAreNotUtf8BecomeTheReplacementCharacter(string hex, string expected)
    {
        byte[] bytes = Convert.FromHexString(hex);

        Assert.Equal(expected: expected, actual: JqUtf8.Decode(bytes));
        Assert.False(condition: JqUtf8.IsValid(bytes), userMessage: "not UTF-8");
    }

    // In raw input a newline ends jq's read, so a sequence cut by it takes the newline into its U+FFFD
    [Theory]
    [InlineData("41e241", "A\uFFFD")]
    [InlineData("e20a41", "\uFFFDA")]
    [InlineData("f09f0a41", "\uFFFDA")]
    [InlineData("410ae2", "A\n\uFFFD")]
    public static void RawInputIsReadALineAtATime(string hex, string expected)
    {
        Assert.Equal(expected: expected, actual: JqUtf8.DecodeRawInput(Convert.FromHexString(hex)));
    }

    // jq -R keeps NUL bytes (as U+0000), in a line and in a last line without a newline
    [Theory]
    [InlineData("00", "\0")]
    [InlineData("41000a4200", "A\0\nB\0")]
    [InlineData("e2000a", "\uFFFD\0\n")]
    public static void RawInputKeepsNul(string hex, string expected)
    {
        Assert.Equal(expected: expected, actual: JqUtf8.DecodeRawInput(Convert.FromHexString(hex)));
    }
}
