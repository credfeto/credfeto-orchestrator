using System;
using System.Collections.Generic;
using Credfeto.Orchestrator.Discovery;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// discovery item-gates: what it fails on, the gates and splits the parity cases do not reach, and the problem text the
// shell's stderr shows
public sealed class DiscoveryItemGatesTests : TestBase
{
    [Theory]
    [InlineData("", "the list holds 0 JSON texts, not one")]
    [InlineData("5", "the list is number")]
    [InlineData("[{\"id\":\"\\ud800\"}]", "the list is not JSON")]
    public static void AListWorkItemsFailsOnFails(string items, string problem)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.ItemGates(items: items, skipRepos: string.Empty);

        Assert.Equal(expected: ExitCodes.Unparseable, actual: outcome.ExitCode);
        Assert.Equal(expected: string.Empty, actual: outcome.Printed);
        Assert.NotNull(outcome.Problem);
        Assert.StartsWith(
            expectedStartString: "cannot check the work items: " + problem,
            actualString: outcome.Problem,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("{\"id\":1}", "", "0\0bad-id\0")]
    [InlineData("[1]", "", "0\0bad-id\0")]
    [InlineData("[{\"id\":\"\uFFFD\"}]", "", "0\0bad-id\0")]
    [InlineData("[{\"id\":\"\\udc00\"}]", "", "0\0bad-id\0")]
    [InlineData("[{\"id\":1,\"itemType\":\"Issue\",\"repository\":\"o/r\\u00e9\"}]", "", "0\0bad-repo\0")]
    [InlineData("[{\"id\":1,\"itemType\":\"Issue\",\"repository\":\"\\u00e9/r\"}]", "", "0\0bad-repo\0")]
    [InlineData("[{\"id\":\"\\u0661\",\"itemType\":\"Issue\",\"repository\":\"o/r\"}]", "", "0\0bad-id\0")]
    [InlineData("[{\"id\":\"\\u00b2\",\"itemType\":\"Issue\",\"repository\":\"o/r\"}]", "", "0\0bad-id\0")]
    [InlineData("[{\"id\":1,\"itemType\":\"Issu\\u00e9\",\"repository\":\"o/r\"}]", "", "0\0bad-type\0")]
    [InlineData("[{\"id\":1,\"itemType\":\"Issue\",\"repository\":\"o/r\"}]", "o/r\u00e9", "1\0o/r\u00e9\0ok\0")]
    [InlineData("[{\"id\":1,\"itemType\":\"Issue\",\"repository\":\"o/r\"}]", "o/r\u00a0", "1\0o/r\u00a0\0ok\0")]
    [InlineData("[{\"id\":1,\"itemType\":\"Issue\",\"repository\":\"o/k\"}]", "o/\u212a", "1\0o/\u212a\0ok\0")]
    public static void TextThatIsNotAsciiFailsTheChecks(string items, string skipRepos, string expected)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.ItemGates(items: items, skipRepos: skipRepos);

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: expected, actual: outcome.Printed);
        Assert.Null(outcome.Problem);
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
