using System.Collections.Generic;
using Credfeto.Orchestrator.Discovery;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// discovery item-gates: the refusals and splits the parity cases do not reach, and the problem text the shell's stderr shows
public sealed class DiscoveryItemGatesTests : TestBase
{
    [Theory]
    [InlineData("", "", "the list is not JSON")]
    [InlineData("{\"id\":1}", "", "the list is object, not an array")]
    [InlineData("[1]", "", "an item is number, which jq cannot index")]
    [InlineData("[{\"id\":\"\uFFFD\"}]", "", "the list holds U+FFFD")]
    [InlineData("[{\"id\":\"\\udc00\"}]", "", "id holds U+FFFD")]
    [InlineData(
        "[{\"id\":1,\"itemType\":\"Issue\",\"repository\":\"o/r\\u00e9\"}]",
        "",
        "an item's id, itemType or repository holds a character that is not ASCII"
    )]
    [InlineData(
        "[{\"id\":\"\\u0661\",\"itemType\":\"Issue\",\"repository\":\"o/r\"}]",
        "",
        "an item's id, itemType or repository holds a character that is not ASCII"
    )]
    [InlineData(
        "[{\"id\":1,\"itemType\":\"Issue\",\"repository\":\"o/r\"}]",
        "o/r\u00e9",
        "ORCHESTRATOR_SKIP_REPOS holds a character that is not ASCII"
    )]
    public static void AListTheShellMustCheckIsRefused(string items, string skipRepos, string problem)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.ItemGates(items: items, skipRepos: skipRepos);

        Assert.Equal(expected: ExitCodes.Unparseable, actual: outcome.ExitCode);
        Assert.Equal(expected: string.Empty, actual: outcome.Printed);
        Assert.NotNull(outcome.Problem);
        Assert.StartsWith(
            expectedStartString: "refusing the item gates, which the shell checks itself: " + problem,
            actualString: outcome.Problem,
            comparisonType: System.StringComparison.Ordinal
        );
    }

    [Fact]
    public static void APriorityThatIsNotAsciiIsNotChecked()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.ItemGates(
            items: "[{\"id\":1,\"itemType\":\"Issue\",\"repository\":\"o/r\",\"priority\":\"h\\u00f6ch\"}]",
            skipRepos: ""
        );

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: "0\0ok\0", actual: outcome.Printed);
    }

    [Fact]
    public static void EachItemGetsItsGateAfterTheIgnoredEntries()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.ItemGates(
            items: "[{\"id\":1,\"itemType\":\"Issue\",\"repository\":\"O/R\"},{\"id\":\"x\"},null,"
                + "{\"id\":2,\"itemType\":\"Pr\"},{\"id\":3,\"itemType\":\"PullRequest\",\"repository\":\"o/\"},"
                + "{\"id\":4,\"itemType\":\"PullRequest\",\"repository\":\"a/b\"}]",
            skipRepos: "bad, o/r,,x"
        );

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(
            expected: "3\0bad\0\0x\0skip-setting\0bad-id\0bad-id\0bad-type\0bad-repo\0ok\0",
            actual: outcome.Printed
        );
        Assert.Null(outcome.Problem);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("a/b", "a/b")]
    [InlineData("  a/b \t c/d\n", "a/b|c/d")]
    [InlineData("a/b,,c/d", "a/b||c/d")]
    [InlineData(",a/b", "|a/b")]
    [InlineData("a/b,", "a/b")]
    [InlineData("a/b , , c/d", "a/b||c/d")]
    [InlineData("a\\b,c/d", "a\\b|c/d")]
    public static void TheSettingSplitsAsTheShellsReadDoes(string setting, string expected)
    {
        IReadOnlyList<string> entries = ItemGates.SplitSetting(setting);

        Assert.Equal(expected: expected, actual: string.Join(separator: '|', values: entries));
    }
}
