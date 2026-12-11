using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Git.Tests;

// What glibc 2.44's mbrtowc said of each sequence in C.UTF-8 and en_US.UTF-8 (probed with python ctypes): the length
// it took and the code point, or 0 for a sequence it refused (-1, or -2 for one cut short by the end of the text)
public sealed class GlibcUtf8Tests : TestBase
{
    [Theory]
    [InlineData("41", 1, 0x41)]
    [InlineData("7F", 1, 0x7F)]
    [InlineData("C280", 2, 0x80)]
    [InlineData("C3A9", 2, 0xE9)]
    [InlineData("DFBF", 2, 0x7FF)]
    [InlineData("E0A080", 3, 0x800)]
    [InlineData("ED9FBF", 3, 0xD7FF)]
    [InlineData("EE8080", 3, 0xE000)]
    [InlineData("EFBFBF", 3, 0xFFFF)]
    [InlineData("F0908080", 4, 0x10000)]
    [InlineData("F48FBFBF", 4, 0x10FFFF)]
    [InlineData("F4908080", 4, 0x110000)]
    [InlineData("F5808080", 4, 0x140000)]
    [InlineData("F7BFBFBF", 4, 0x1FFFFF)]
    [InlineData("F888808080", 5, 0x200000)]
    [InlineData("FBBFBFBFBF", 5, 0x3FFFFFF)]
    [InlineData("FC8480808080", 6, 0x4000000)]
    [InlineData("FDBFBFBFBFBF", 6, 0x7FFFFFFF)]
    [InlineData("C3A978", 2, 0xE9)]
    [InlineData("F888808080BF", 5, 0x200000)]
    public static void ASequenceGlibcTakesIsOneCharacter(string hex, int length, int codePoint)
    {
        Assert.Equal(
            expected: (length, codePoint),
            actual: (GlibcUtf8.Decode(text: Convert.FromHexString(hex), codePoint: out int value), value)
        );
    }

    [Theory]
    [InlineData("")]
    [InlineData("80")]
    [InlineData("BF")]
    [InlineData("C0")]
    [InlineData("C080")]
    [InlineData("C1BF")]
    [InlineData("C3")]
    [InlineData("C341")]
    [InlineData("C3C3")]
    [InlineData("E08080")]
    [InlineData("E09FBF")]
    [InlineData("E282")]
    [InlineData("E28278")]
    [InlineData("EDA080")]
    [InlineData("EDBFBF")]
    [InlineData("F0808080")]
    [InlineData("F08FBFBF")]
    [InlineData("F09F98")]
    [InlineData("F880808080")]
    [InlineData("F887BFBFBF")]
    [InlineData("FC80808080BF")]
    [InlineData("FC83BFBFBFBF")]
    [InlineData("FE")]
    [InlineData("FF")]
    [InlineData("FEBFBFBFBFBF")]
    public static void ASequenceGlibcRefusesIsNoCharacter(string hex)
    {
        Assert.Equal(expected: 0, actual: GlibcUtf8.Decode(text: Convert.FromHexString(hex), codePoint: out _));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("6361C3A9", true)]
    [InlineData("F4908080F888808080", true)]
    [InlineData("61FF", false)]
    [InlineData("61C3", false)]
    [InlineData("EDA08061", false)]
    public static void TextIsValidWhenEveryCharacterIs(string hex, bool expected)
    {
        Assert.Equal(expected: expected, actual: GlibcUtf8.IsValid(Convert.FromHexString(hex)));
    }

    // Every 2- and 3-byte sequence: 1,920 and 61,440 are what glibc's mbrtowc takes (the rest are overlong or
    // surrogates), and every taken one decodes to its code point
    [Fact]
    public static void TheTwoAndThreeByteSequencesGlibcTakesAreCountedAsItCountsThem()
    {
        int two = 0;
        int three = 0;

        for (int lead = 0xC0; lead <= 0xFF; lead++)
        {
            for (int second = 0x80; second <= 0xBF; second++)
            {
                two += GlibcUtf8.Decode(text: [(byte)lead, (byte)second], codePoint: out _) == 2 ? 1 : 0;

                for (int third = 0x80; third <= 0xBF; third++)
                {
                    three +=
                        GlibcUtf8.Decode(text: [(byte)lead, (byte)second, (byte)third], codePoint: out _) == 3 ? 1 : 0;
                }
            }
        }

        Assert.Equal(expected: (1920, 61440), actual: (two, three));
    }
}
