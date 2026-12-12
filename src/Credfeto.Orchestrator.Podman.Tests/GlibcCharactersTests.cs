using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

public sealed class GlibcCharactersTests : TestBase
{
    [Theory]
    [InlineData("41", 1, 0x41)]
    [InlineData("C3A9", 2, 0xE9)]
    [InlineData("E28094", 3, 0x2014)]
    [InlineData("F09F9880", 4, 0x1F600)]
    [InlineData("F4908080", 4, 0x110000)]
    [InlineData("F7BFBFBF", 4, 0x1FFFFF)]
    [InlineData("F888808080", 5, 0x200000)]
    [InlineData("FDBFBFBFBFBF", 6, 0x7FFFFFFF)]
    [InlineData("FF41", 1, GlibcCharacters.UNDECODED)]
    [InlineData("80", 1, GlibcCharacters.UNDECODED)]
    [InlineData("C080", 1, GlibcCharacters.UNDECODED)]
    [InlineData("EDA080", 1, GlibcCharacters.UNDECODED)]
    [InlineData("E282", 1, GlibcCharacters.UNDECODED)]
    [InlineData("C341", 1, GlibcCharacters.UNDECODED)]
    public static void NextReadsWhatGlibcDecodesInAUtf8Locale(string text, int length, int codePoint)
    {
        Assert.Equal(
            expected: (length, codePoint),
            actual: (
                GlibcCharacters.Next(
                    text: Convert.FromHexString(text),
                    locale: SessionTextLocale.UTF8,
                    codePoint: out int read
                ),
                read
            )
        );
    }

    [Fact]
    public static void NextReadsOneByteWithLcCtypeC()
    {
        Assert.Equal(
            expected: 1,
            actual: GlibcCharacters.Next(text: [0xC3, 0xA9], locale: SessionTextLocale.BYTES, codePoint: out int read)
        );
        Assert.Equal(expected: 0xC3, actual: read);
    }

    [Theory]
    [InlineData("", "E282", GlibcCharacters.INCOMPLETE)]
    [InlineData("", "F09F98", GlibcCharacters.INCOMPLETE)]
    [InlineData("", "E0", GlibcCharacters.INCOMPLETE)]
    [InlineData("", "E080", GlibcCharacters.INCOMPLETE)]
    [InlineData("", "EDA0", GlibcCharacters.INCOMPLETE)]
    [InlineData("", "E2824A", GlibcCharacters.INVALID)]
    [InlineData("", "E08080", GlibcCharacters.INVALID)]
    [InlineData("", "80", GlibcCharacters.INVALID)]
    [InlineData("", "C3A9", 2)]
    [InlineData("E282", "82", 1)]
    [InlineData("E282", "E282", GlibcCharacters.INVALID)]
    [InlineData("F09F98", "9F98", 1)]
    [InlineData("F09F", "9F", GlibcCharacters.INCOMPLETE)]
    [InlineData("EDA0", "A0", GlibcCharacters.INVALID)]
    public static void ConvertGoesOnFromThePendingBytesOfACharacterCutShort(string pending, string text, int expected)
    {
        Assert.Equal(
            expected: expected,
            actual: GlibcCharacters.Convert(
                pending: Convert.FromHexString(pending),
                text: Convert.FromHexString(text),
                codePoint: out _
            )
        );
    }

    [Theory]
    [InlineData(0x6B, "6B")]
    [InlineData(0xDF, "C39F")]
    [InlineData(0x2C65, "E2B1A5")]
    [InlineData(0x1F600, "F09F9880")]
    [InlineData(0x1FFFFF, "F7BFBFBF")]
    [InlineData(0x200000, "F888808080")]
    [InlineData(0x7FFFFFFF, "FDBFBFBFBFBF")]
    public static void EncodeWritesTheLongFormsAboveU10Ffff(int codePoint, string expected)
    {
        Span<byte> buffer = stackalloc byte[8];
        int length = GlibcCharacters.Encode(codePoint: codePoint, destination: buffer);

        Assert.Equal(expected: expected, actual: Convert.ToHexString(buffer[..length]));
    }
}
