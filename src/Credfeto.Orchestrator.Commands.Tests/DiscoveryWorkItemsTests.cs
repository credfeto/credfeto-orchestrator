using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// discovery work-items: the refusals the parity cases cannot reach, and the problem text the shell's stderr shows
public sealed class DiscoveryWorkItemsTests : TestBase
{
    [Theory]
    [InlineData("", "the list is not JSON")]
    [InlineData("{\"id\":1}", "the list is object, not an array")]
    [InlineData("[1] [2]", "the list is not JSON")]
    [InlineData("[[1]]", "an item is array, which jq cannot index")]
    [InlineData("[{\"priority\":\"a\\u0000\"}]", "priority holds a NUL, which the shell's command substitution drops")]
    [InlineData("[{\"repository\":\"\\ud800\"}]", "")]
    [InlineData("[{\"id\":\"\uFFFD\"}]", "the list holds U+FFFD")]
    public static void AListTheShellMustReadIsRefused(string items, string problem)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.WorkItems(items);

        Assert.Equal(expected: ExitCodes.Unparseable, actual: outcome.ExitCode);
        Assert.Equal(expected: string.Empty, actual: outcome.Printed);
        Assert.NotNull(outcome.Problem);
        Assert.StartsWith(
            expectedStartString: "refusing the work list, which the shell reads itself: " + problem,
            actualString: outcome.Problem,
            comparisonType: System.StringComparison.Ordinal
        );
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
