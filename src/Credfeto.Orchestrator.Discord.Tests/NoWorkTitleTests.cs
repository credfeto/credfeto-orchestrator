using System;
using System.Collections.Generic;
using Credfeto.Orchestrator.State;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Discord.Tests;

public sealed class NoWorkTitleTests : TestBase
{
    [Theory]
    [InlineData("1", true)]
    [InlineData("007", true)]
    [InlineData("+2", true)]
    [InlineData(" \t\n\v\f\r5 \t ", true)]
    [InlineData("9223372036854775807", true)]
    [InlineData("0", false)]
    [InlineData("-1", false)]
    [InlineData("-9223372036854775808", false)]
    [InlineData("9223372036854775808", false)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData("+", false)]
    [InlineData("5\n", true)]
    [InlineData("5\r\v\f", true)]
    [InlineData("1 2", false)]
    [InlineData("0x10", false)]
    [InlineData("+ 5", false)]
    [InlineData(" 5", false)]
    [InlineData("٣", false)]
    public static void APositiveCountIsWhatBashTestTakesAsGreaterThanZero(string count, bool expected)
    {
        Assert.Equal(expected: expected, actual: BashTest.IsGreaterThanZero(count));
    }

    [Theory]
    [InlineData("-9223372036854775808", true, long.MinValue)]
    [InlineData("-9223372036854775809", false, 0L)]
    [InlineData("18446744073709551616", false, 0L)]
    [InlineData("-0", true, 0L)]
    public static void TheNumberIsReadWithinIntmax(string text, bool legal, long expected)
    {
        Assert.Equal(expected: legal, actual: BashTest.TryLegalNumber(text: text, value: out long value));
        Assert.Equal(expected: expected, actual: value);
    }

    [Theory]
    [InlineData("", "0", "0", "0", "0", "0", "0", "No actionable work items found.\n")]
    [InlineData("o", "0", "0", "0", "0", "0", "0", "[o] No actionable work items found.\n")]
    [InlineData(
        "o",
        "1",
        "2",
        "3",
        "4",
        "5",
        "6",
        "[o] No actionable work items found. (blocked: 1, unchanged: 2, repo-active: 3, not-open: 4, errors: 5,"
            + " human-driven: 6)\n"
    )]
    [InlineData(
        "",
        "0",
        " 07",
        "x",
        "0",
        "-3",
        "+1 ",
        "No actionable work items found. (unchanged:  07, human-driven: +1 )\n"
    )]
    public static void TheTitleListsTheCountsAboveZeroAsTheyWereGiven(
        string owner,
        string blocked,
        string unchanged,
        string activeRepo,
        string notOpen,
        string errors,
        string humanDriven,
        string expected
    )
    {
        Dictionary<string, string> options = new(StringComparer.Ordinal)
        {
            [DiscordTextCommandParser.Owner] = owner,
            [DiscordTextCommandParser.Blocked] = blocked,
            [DiscordTextCommandParser.Unchanged] = unchanged,
            [DiscordTextCommandParser.ActiveRepo] = activeRepo,
            [DiscordTextCommandParser.NotOpen] = notOpen,
            [DiscordTextCommandParser.Errors] = errors,
            [DiscordTextCommandParser.HumanDriven] = humanDriven,
        };

        Assert.Equal(expected: expected, actual: NoWorkTitle.Build(options));
    }

    [Fact]
    public static void AnOwnerThatWasNotUtf8IsRefused()
    {
        Dictionary<string, string> options = new(StringComparer.Ordinal)
        {
            [DiscordTextCommandParser.Owner] = "a�b",
            [DiscordTextCommandParser.Blocked] = "0",
            [DiscordTextCommandParser.Unchanged] = "0",
            [DiscordTextCommandParser.ActiveRepo] = "0",
            [DiscordTextCommandParser.NotOpen] = "0",
            [DiscordTextCommandParser.Errors] = "0",
            [DiscordTextCommandParser.HumanDriven] = "0",
        };

        Assert.Throws<DiscordRefusedException>(() => NoWorkTitle.Build(options));
    }
}
