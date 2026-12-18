using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// discovery issue-standoff: each answer and what it refuses, and the problem text the shell's stderr shows
public sealed class DiscoveryIssueStandOffTests : TestBase
{
    [Theory]
    [InlineData("{\"assignees\":[{\"login\":\"alice\"}]}", "assigned")]
    [InlineData("{\"assignees\":[{\"login\":\"alice\"},{\"login\":\"bot\"}]}", "none")]
    [InlineData("{\"assignees\":[{\"login\":\"BOT\"}]}", "assigned")]
    [InlineData("{\"assignees\":[{\"login\":null}]}", "assigned")]
    [InlineData("{\"assignees\":[5]}", "none")]
    [InlineData("{\"assignees\":\"bot\"}", "none")]
    [InlineData("{\"assignees\":{\"login\":\"alice\"}}", "none")]
    [InlineData("{\"assignees\":[]}", "none")]
    [InlineData("{\"assignees\":null}", "none")]
    [InlineData("{}", "none")]
    [InlineData("null", "none")]
    public static void AnIssueGetsTheShellsAnswer(string issue, string expected)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.IssueStandOff(issue: issue, me: "bot");

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: expected + "\n", actual: outcome.Printed);
        Assert.Null(outcome.Problem);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("5")]
    [InlineData("{} {}")]
    public static void AnIssueTheFieldsReadRefusesIsRefused(string issue)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.IssueStandOff(issue: issue, me: "bot");

        Assert.Equal(expected: ExitCodes.Unparseable, actual: outcome.ExitCode);
        Assert.Equal(expected: string.Empty, actual: outcome.Printed);
        Assert.StartsWith(
            expectedStartString: "cannot decide the Issue stand-off: ",
            actualString: outcome.Problem,
            comparisonType: StringComparison.Ordinal
        );
    }
}
