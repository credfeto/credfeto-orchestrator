using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// read -r last_sent < file with the default IFS: each expected value is what bash 5.3.20 stored, in hex, under
// LC_ALL=C (bytes) and LC_ALL=C.UTF-8 (utf8)
public sealed class StateReadSplitTests : TestBase
{
    [Theory]
    [InlineData("20202032303236", "32303236")]
    [InlineData("2020323032362d31312d323520200a78", "323032362d31312d3235")]
    [InlineData("09323032362d31312d32350909780a", "323032362d31312d3235090978")]
    [InlineData("323032362d31312d32352001200a", "323032362d31312d32352001")]
    [InlineData("6101206220", "61012062")]
    [InlineData("612001200a", "612001")]
    [InlineData("617f20", "617f")]
    [InlineData("323032362d31312d32350d0a", "323032362d31312d32350d")]
    [InlineData("01", "01")]
    [InlineData("0120", "01")]
    [InlineData("2001012020", "0101")]
    [InlineData("61206201", "61206201")]
    [InlineData("0020323032362d31312d3235", "323032362d31312d3235")]
    [InlineData("612020092062200920", "612020092062")]
    [InlineData("c3200178", "c3200178")]
    [InlineData("", "")]
    [InlineData("0a323032362d31312d3235", "")]
    public static void TheBlanksAtEitherEndGoInEveryLocale(string content, string expected)
    {
        Assert.Equal(expected: expected, actual: Split(content: content, utf8: false));
        Assert.Equal(expected: expected, actual: Split(content: content, utf8: true));
    }

    [Theory]
    [InlineData("c301200a", "c301", "c30120")]
    [InlineData("7820c300a92079", "7820c3a92079", "7820c3")]
    [InlineData("e28201206320017f", "e28201206320017f", "e282206320017f")]
    [InlineData("c30120620a", "c3012062", "c3012062")]
    public static void AUtf8LocaleReadsAPartCharacterItsOwnWay(string content, string bytes, string utf8)
    {
        Assert.Equal(expected: bytes, actual: Split(content: content, utf8: false));
        Assert.Equal(expected: utf8, actual: Split(content: content, utf8: true));
    }

    private static string Split(string content, bool utf8)
    {
        byte[] value = StateRead.ReadFirstLineSplit(content: Convert.FromHexString(content), utf8: utf8);

        return Convert.ToHexStringLower(value);
    }
}
