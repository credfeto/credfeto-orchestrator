using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// discovery work-list: what jq fails on and what it answers that the parity cases do not reach, and the problem text
// the shell's stderr shows
public sealed class DiscoveryWorkListTests : TestBase
{
    [Theory]
    [InlineData("", null, "the list holds 0 JSON texts, not one")]
    [InlineData("[1] [2]", "o", "the list holds 2 JSON texts, not one")]
    [InlineData("[null]", "o", "jq fails on the list: startswith() requires string inputs, not null")]
    [InlineData("[[1]]", "o", "jq fails on the list: Cannot index array")]
    [InlineData("[{\"repository\":7}]", "o", "jq fails on the list: startswith() requires string inputs, not number")]
    [InlineData("\"abc\"", "o", "jq fails on the list: Cannot iterate over string")]
    [InlineData("[{\"repository\":\"x/r\",\"title\":\"\\ud800\"}]", "o", "the list is not JSON")]
    [InlineData("true", null, "jq fails on the list: boolean has no length")]
    [InlineData("12.5", null, "the list's length is 12.5, not a whole number")]
    public static void AListJqCannotFilterOrCountFails(string items, string? owner, string problem)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.WorkList(items: items, owner: owner);

        Assert.Equal(expected: ExitCodes.Unparseable, actual: outcome.ExitCode);
        Assert.Equal(expected: string.Empty, actual: outcome.Printed);
        Assert.NotNull(outcome.Problem);
        Assert.StartsWith(
            expectedStartString: "cannot filter and count the work list: " + problem,
            actualString: outcome.Problem,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("{\"a\":1,\"b\":2}", null, "2\n")]
    [InlineData("\"abc\"", null, "3\n")]
    [InlineData("null", null, "0\n")]
    [InlineData("[\"\\udc00\"]", null, "1\n")]
    [InlineData("[{\"repository\":\"o/\uFFFD\"}]", "o", "1\n[{\"repository\":\"o/\uFFFD\"}]\n")]
    [InlineData(
        "{\"a\":{\"repository\":\"o/r\"},\"b\":{\"repository\":\"x/r\"}}",
        "o",
        "1\n[{\"repository\":\"o/r\"}]\n"
    )]
    [InlineData("\uFEFF[]", "o", "0\n[]\n")]
    public static void AListIsFilteredAndCountedAsJqDoes(string items, string? owner, string expected)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.WorkList(items: items, owner: owner);

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: expected, actual: outcome.Printed);
        Assert.Null(outcome.Problem);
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
