using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// discovery work-list: the refusals the parity cases cannot reach, and the problem text the shell's stderr shows
public sealed class DiscoveryWorkListTests : TestBase
{
    [Theory]
    [InlineData("", null, "the list is not JSON")]
    [InlineData("{\"repository\":\"o/r\"}", null, "the list is object, not an array")]
    [InlineData("[1] [2]", "o", "the list is not JSON")]
    [InlineData("[null]", "o", "an item is null, whose repository jq cannot test")]
    [InlineData("[[1]]", "o", "an item is array, whose repository jq cannot test")]
    [InlineData("[{\"repository\":7}]", "o", "an item's repository is number, which startswith refuses")]
    [InlineData("[{\"repository\":\"x/r\",\"title\":\"\\ud800\"}]", "o", "the list is not JSON")]
    [InlineData("[\"\\udc00\"]", null, "the list holds U+FFFD from an escape")]
    [InlineData("[{\"repository\":\"o/\uFFFD\"}]", "o", "the list holds U+FFFD")]
    public static void AListTheShellMustFilterIsRefused(string items, string? owner, string problem)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.WorkList(items: items, owner: owner);

        Assert.Equal(expected: ExitCodes.Unparseable, actual: outcome.ExitCode);
        Assert.Equal(expected: string.Empty, actual: outcome.Printed);
        Assert.NotNull(outcome.Problem);
        Assert.StartsWith(
            expectedStartString: "refusing the work list, which the shell filters and counts itself: " + problem,
            actualString: outcome.Problem,
            comparisonType: System.StringComparison.Ordinal
        );
    }

    [Fact]
    public static void WithoutAnOwnerOnlyTheCountIsPrinted()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.WorkList(items: "[1,\"two\",null]", owner: null);

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: "3\n", actual: outcome.Printed);
        Assert.Null(outcome.Problem);
    }

    [Fact]
    public static void WithAnOwnerTheCountAndTheFilteredListArePrinted()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.WorkList(
            items: "[{\"repository\":\"o/r\",\"id\":1},{\"repository\":\"other/r\"},{\"repository\":\"o\"}]",
            owner: "o"
        );

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: "1\n[{\"repository\":\"o/r\",\"id\":1}]\n", actual: outcome.Printed);
        Assert.Null(outcome.Problem);
    }
}
