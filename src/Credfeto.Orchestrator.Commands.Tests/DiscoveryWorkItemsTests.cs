using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// discovery work-items: what jq fails on and what it answers that the parity cases do not reach, and the problem text
// the shell's stderr shows
public sealed class DiscoveryWorkItemsTests : TestBase
{
    [Theory]
    [InlineData("", "the list holds 0 JSON texts, not one")]
    [InlineData("[1] [2]", "the list holds 2 JSON texts, not one")]
    [InlineData("[1", "the list is not JSON")]
    [InlineData("[{\"repository\":\"\\ud800\"}]", "the list is not JSON")]
    [InlineData("5", "the list is number")]
    [InlineData("true", "the list is boolean")]
    public static void AListTheLoopNeverReadsFails(string items, string problem)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.WorkItems(items);

        Assert.Equal(expected: ExitCodes.Unparseable, actual: outcome.ExitCode);
        Assert.Equal(expected: string.Empty, actual: outcome.Printed);
        Assert.NotNull(outcome.Problem);
        Assert.StartsWith(
            expectedStartString: "cannot read the work list: " + problem,
            actualString: outcome.Problem,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("[[1]]", "\0\0\0\0")]
    [InlineData("[\"text\",4]", "\0\0\0\0\0\0\0\0")]
    [InlineData("[{\"priority\":\"a\\u0000b\"}]", "null\0null\0null\0ab\0")]
    [InlineData("[{\"id\":\"\uFFFD\"}]", "\uFFFD\0null\0null\0null\0")]
    [InlineData("[{\"id\":\"\\udc00\"}]", "\uFFFD\0null\0null\0null\0")]
    [InlineData("[{\"id\":\"1\\n\\n\",\"itemType\":[1]}]", "1\0[\n  1\n]\0null\0null\0")]
    [InlineData("\uFEFF[{\"id\":1}]", "1\0null\0null\0null\0")]
    [InlineData("{\"a\":1,\"b\":2}", "\0\0\0\0\0\0\0\0")]
    [InlineData("\"ab\"", "\0\0\0\0\0\0\0\0")]
    [InlineData("null", "")]
    public static void ItemsAreReadAsTheLoopsJqCallsReadThem(string items, string expected)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.WorkItems(items);

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: expected, actual: outcome.Printed);
        Assert.Null(outcome.Problem);
    }

    [Fact]
    public static void EachFieldIsEndedByANul()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.WorkItems(
            "[{\"id\":3,\"itemType\":\"Issue\",\"repository\":\"o/r\",\"priority\":\"Low\"},null]"
        );

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: "3\0Issue\0o/r\0Low\0null\0null\0null\0null\0", actual: outcome.Printed);
        Assert.Null(outcome.Problem);
    }
}
