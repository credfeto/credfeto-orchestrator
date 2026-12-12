using System.Globalization;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

public sealed class GlibcCaseMappingTests : TestBase
{
    [Theory]
    [InlineData(0x41, 0x61)]
    [InlineData(0x61, 0x61)]
    [InlineData(0xC9, 0xE9)]
    [InlineData(0xD7, 0xD7)]
    [InlineData(0x130, 0x69)]
    [InlineData(0x17F, 0x17F)]
    [InlineData(0x131, 0x131)]
    [InlineData(0x212A, 0x6B)]
    [InlineData(0x2126, 0x3C9)]
    [InlineData(0x1E9E, 0xDF)]
    [InlineData(0x23A, 0x2C65)]
    [InlineData(0x2C6F, 0x250)]
    [InlineData(0x1C4, 0x1C6)]
    [InlineData(0x1C5, 0x1C6)]
    [InlineData(0x1F88, 0x1F80)]
    [InlineData(0x100, 0x101)]
    [InlineData(0x101, 0x101)]
    [InlineData(0x12E, 0x12F)]
    [InlineData(0xFF21, 0xFF41)]
    [InlineData(0x10400, 0x10428)]
    [InlineData(0x1E921, 0x1E943)]
    [InlineData(0x1E922, 0x1E922)]
    [InlineData(0x2019, 0x2019)]
    [InlineData(0x10FFFF, 0x10FFFF)]
    [InlineData(0x1FFFFF, 0x1FFFFF)]
    public static void ToLowerIsGlibcsTowlower(int codePoint, int expected)
    {
        Assert.Equal(expected: expected, actual: GlibcCaseMapping.ToLower(codePoint));
    }

    [Fact]
    public static void EveryRunMapsItsFirstAndLastAndLeavesTheGapsOfAStepOfTwo()
    {
        Assert.Equal(expected: 186, actual: GlibcCaseMapping.RunCount);

        for (int index = 0; index < GlibcCaseMapping.RunCount; index++)
        {
            (int first, int last, int delta, int step) = GlibcCaseMapping.Run(index);

            Assert.True(step is 1 or 2, userMessage: "run " + index.ToString(CultureInfo.InvariantCulture));
            Assert.Equal(expected: first + delta, actual: GlibcCaseMapping.ToLower(first));
            Assert.Equal(expected: last + delta, actual: GlibcCaseMapping.ToLower(last));

            if (step == 2 && last > first)
            {
                Assert.Equal(expected: first + 1, actual: GlibcCaseMapping.ToLower(first + 1));
            }
        }
    }

    [Theory]
    [InlineData(0x09, true)]
    [InlineData(0x0D, true)]
    [InlineData(0x20, true)]
    [InlineData(0x1680, true)]
    [InlineData(0x2000, true)]
    [InlineData(0x2006, true)]
    [InlineData(0x2008, true)]
    [InlineData(0x200A, true)]
    [InlineData(0x2028, true)]
    [InlineData(0x2029, true)]
    [InlineData(0x205F, true)]
    [InlineData(0x3000, true)]
    [InlineData(0x08, false)]
    [InlineData(0x1C, false)]
    [InlineData(0x85, false)]
    [InlineData(0xA0, false)]
    [InlineData(0x180E, false)]
    [InlineData(0x2007, false)]
    [InlineData(0x200B, false)]
    [InlineData(0x202F, false)]
    [InlineData(0xFEFF, false)]
    public static void IsSpaceIsGlibcsIswspace(int codePoint, bool expected)
    {
        Assert.Equal(expected: expected, actual: GlibcCaseMapping.IsSpace(codePoint));
    }

    [Theory]
    [InlineData(0x17F, true)]
    [InlineData(0x131, true)]
    [InlineData(0x250, true)]
    [InlineData(0x252, true)]
    [InlineData(0x2C65, true)]
    [InlineData(0x1C80, true)]
    [InlineData(0x1FBE, true)]
    [InlineData(0x130, false)]
    [InlineData(0x212A, false)]
    [InlineData(0x23A, false)]
    [InlineData(0x253, false)]
    [InlineData(0x73, false)]
    [InlineData(0xE9, false)]
    public static void UpperCaseChangesLengthForTheThirtyThreeCharacters(int codePoint, bool expected)
    {
        Assert.Equal(expected: expected, actual: GlibcCaseMapping.UpperCaseChangesLength(codePoint));
    }
}
