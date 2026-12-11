using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// discovery queued-items: what jq fails on and what it answers that the parity cases do not reach, and the problem text
// the shell's stderr shows
public sealed class DiscoveryQueuedItemsTests : TestBase
{
    [Theory]
    [InlineData("1", "jq fails on the list: Cannot iterate over number")]
    [InlineData("null", "jq fails on the list: Cannot iterate over null")]
    [InlineData("[1]", "jq fails on the list: Cannot index number")]
    [InlineData("[{\"repository\":\"o/r\",\"itemType\":[1],\"id\":1}]", "jq fails on the list: array")]
    [InlineData("[{\"repository\":\"o/r\",\"itemType\":\"Issue\",\"id\":1}] [", "the list holds text that is not JSON")]
    [InlineData("[{\"repository\":\"o/r\",\"itemType\":\"\\ud800\",\"id\":1}]", "the list holds text that is not JSON")]
    public static void AListJqFailsOnFails(string items, string problem)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.QueuedItems(items: items, repository: "o/r");

        Assert.Equal(expected: ExitCodes.Unparseable, actual: outcome.ExitCode);
        Assert.Equal(expected: string.Empty, actual: outcome.Printed);
        Assert.NotNull(outcome.Problem);
        Assert.StartsWith(
            expectedStartString: "cannot read the queued items: " + problem,
            actualString: outcome.Problem,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("{}", "")]
    [InlineData("[] []", "")]
    [InlineData("[null,{\"repository\":\"o/r\",\"itemType\":\"Issue\",\"id\":1}]", "Issue\t1\tfalse\n")]
    [InlineData("[{\"repository\":\"o/r\",\"itemType\":\"Issue\",\"id\":\"\uFFFD\"}]", "Issue\t\uFFFD\tfalse\n")]
    [InlineData(
        "[{\"repository\":\"o/r\",\"itemType\":\"Issue\",\"id\":1,\"title\":\"\\udc00\"}]",
        "Issue\t1\tfalse\n"
    )]
    [InlineData("[{\"repository\":null,\"itemType\":\"Issue\",\"id\":1}]", "")]
    [InlineData("[{\"repository\":\"o/x\",\"itemType\":[1],\"id\":1}]", "")]
    [InlineData("[{\"repository\":\"o/r\",\"id\":1}]", "\t1\tfalse\n")]
    [InlineData("[{\"repository\":\"o/r\",\"itemType\":5,\"id\":1.50}]", "5\t1.50\tfalse\n")]
    [InlineData("[{\"repository\":\"o/r\",\"itemType\":\"Issue\",\"id\":1e3}]", "Issue\t1E+3\tfalse\n")]
    [InlineData("[{\"repository\":\"o/r\",\"itemType\":\"Issue\",\"id\":{\"a\":[1]}}]", "Issue\t{\"a\":[1]}\tfalse\n")]
    [InlineData(
        "[{\"repository\":\"o/r\",\"itemType\":\"I\\ts\\\\\",\"id\":\"1\\r\\n\\u0000\"}]",
        "I\\ts\\\\\t1\\r\\n\\0\tfalse\n"
    )]
    [InlineData("[{\"repository\":\"o/r\",\"itemType\":\"Issue\",\"id\":1,\"isOnHold\":\"no\"}]", "Issue\t1\tno\n")]
    [InlineData("[{\"repository\":\"o/r\",\"itemType\":\"Issue\",\"id\":1,\"isOnHold\":0}]", "Issue\t1\t0\n")]
    public static void TheRepositorysItemsArePrintedAsJqPrintsThem(string items, string expected)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.QueuedItems(items: items, repository: "o/r");

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: expected, actual: outcome.Printed);
        Assert.Null(outcome.Problem);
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
