using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

// The expected bytes were printed by bash 5.3 (${x,,}) over glibc 2.44 in en_US.UTF-8 and C.UTF-8
public sealed class ShellTextTests : TestBase
{
    [Theory]
    [InlineData("41", "61")]
    [InlineData("80", "80")]
    [InlineData("C0", "C0")]
    [InlineData("C3", "C3")]
    [InlineData("41C3", "61C3")]
    [InlineData("C358", "C378")]
    [InlineData("E282", "E2E28282")]
    [InlineData("E28258", "E28278")]
    [InlineData("F09F98", "F0F09F989F98")]
    [InlineData("41F09F98", "61F0F09F989F98")]
    [InlineData("C3C389", "C3C3A9")]
    [InlineData("EDA080", "EDA080")]
    [InlineData("F4908080", "F4908080")]
    [InlineData("F888808080", "F888808080")]
    [InlineData("FC8480808080", "FC8480808080")]
    [InlineData("C080", "C080")]
    [InlineData("FF", "FF")]
    [InlineData("C8BA", "E2B1A5")]
    [InlineData("C4B0", "69")]
    [InlineData("E284AA", "6B")]
    [InlineData("E1BA9E", "C39F")]
    [InlineData("C5BF", "C5BF")]
    [InlineData("CEA9", "CF89")]
    [InlineData("C38980C389", "C3A980C3A9")]
    [InlineData("4162E94364", "6162E96364")]
    public static void ToLowerIsBashsLowerCasingInAUtf8Locale(string text, string expected)
    {
        foreach (SessionTextLocale locale in new[] { SessionTextLocale.UTF8, SessionTextLocale.UTF8_ENGLISH })
        {
            Assert.Equal(
                expected: expected,
                actual: Convert.ToHexString(ShellText.ToLower(text: Convert.FromHexString(text), locale: locale))
            );
        }
    }

    [Theory]
    [InlineData("41C38980", "61C38980")]
    [InlineData("C4B0", "C4B0")]
    public static void ToLowerChangesOnlyAToZWithLcCtypeC(string text, string expected)
    {
        Assert.Equal(
            expected: expected,
            actual: Convert.ToHexString(
                ShellText.ToLower(text: Convert.FromHexString(text), locale: SessionTextLocale.BYTES)
            )
        );
    }

    [Theory]
    [InlineData("E380807820C2A0", "7820C2A0")]
    [InlineData("09E2808378E2808A0D", "78")]
    [InlineData("E19A80", "")]
    [InlineData("C28578C285", "C28578C285")]
    [InlineData("E2808B78", "E2808B78")]
    [InlineData("2078", "78")]
    public static void TrimTakesOffIswspaceCharactersInAUtf8Locale(string text, string expected)
    {
        byte[]? trimmed = ShellText.Trim(text: Convert.FromHexString(text), locale: SessionTextLocale.UTF8);

        Assert.NotNull(trimmed);
        Assert.Equal(expected: expected, actual: Convert.ToHexString(trimmed));
    }

    [Theory]
    [InlineData("20FF78")]
    [InlineData("78E282")]
    public static void TrimGivesNullForALineThatDoesNotDecode(string text)
    {
        Assert.Null(ShellText.Trim(text: Convert.FromHexString(text), locale: SessionTextLocale.UTF8_ENGLISH));
    }

    [Fact]
    public static void TrimTakesOffOnlyAsciiSpacesWithLcCtypeC()
    {
        Assert.Equal(
            expected: "E3808078",
            actual: Convert.ToHexString(
                ShellText.Trim(text: Convert.FromHexString("09E380807820"), locale: SessionTextLocale.BYTES)!
            )
        );
    }
}
