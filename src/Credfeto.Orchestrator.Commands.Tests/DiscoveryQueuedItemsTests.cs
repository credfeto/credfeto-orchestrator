using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// discovery queued-items: the refusals the parity cases do not reach, and the problem text the shell's stderr shows
public sealed class DiscoveryQueuedItemsTests : TestBase
{
    [Theory]
    [InlineData("", "the list is not JSON")]
    [InlineData("{}", "the list is object, not an array")]
    [InlineData("[1]", "an item is number, not an object")]
    [InlineData("[{\"repository\":\"o/r\",\"itemType\":\"Issue\",\"id\":\"\uFFFD\"}]", "the list holds U+FFFD")]
    [InlineData(
        "[{\"repository\":\"o/r\",\"itemType\":\"Issue\",\"id\":1,\"title\":\"\\udc00\"}]",
        "the list holds U+FFFD from an escape or a lone surrogate"
    )]
    [InlineData(
        "[{\"repository\":null,\"itemType\":\"Issue\",\"id\":1}]",
        "an item's repository is null, not a string"
    )]
    [InlineData("[{\"repository\":\"o/r\",\"id\":1}]", "an item's itemType is null, not a string")]
    [InlineData("[{\"repository\":\"o/r\",\"itemType\":\"Issue\",\"id\":1.5}]", "an item's id is number that is not")]
    [InlineData(
        "[{\"repository\":\"o/r\",\"itemType\":\"Issue\",\"id\":\"a\\\\b\"}]",
        "an item's id holds a character @tsv escapes"
    )]
    [InlineData(
        "[{\"repository\":\"o/r\",\"itemType\":\"Issue\",\"id\":1,\"isOnHold\":\"no\"}]",
        "an item's isOnHold is string, not a boolean"
    )]
    public static void AListTheShellMustReadIsRefused(string items, string problem)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.QueuedItems(items: items, repository: "o/r");

        Assert.Equal(expected: ExitCodes.Unparseable, actual: outcome.ExitCode);
        Assert.Equal(expected: string.Empty, actual: outcome.Printed);
        Assert.NotNull(outcome.Problem);
        Assert.StartsWith(
            expectedStartString: "refusing the queued items, which the shell reads itself: " + problem,
            actualString: outcome.Problem,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public static void EachItemOfTheRepositoryGetsALine()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.QueuedItems(
            items: "[{\"repository\":\"o/r\",\"itemType\":\"Issue\",\"id\":3},"
                + "{\"repository\":\"o/x\",\"itemType\":\"Issue\",\"id\":4},"
                + "{\"repository\":\"o/r\",\"itemType\":\"PullRequest\",\"id\":\"5\",\"isOnHold\":true}]",
            repository: "o/r"
        );

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: "Issue\t3\tfalse\nPullRequest\t5\ttrue\n", actual: outcome.Printed);
        Assert.Null(outcome.Problem);
    }
}
