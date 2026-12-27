using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// discovery pr-standoff: who owns a pull request, by its assignees alone (#1745), what it fails on that the parity
// cases do not reach, and the problem text the shell's stderr shows
public sealed class DiscoveryPrStandOffTests : TestBase
{
    private const string TRUSTED = "[\"alice\"]";

    [Theory]
    [InlineData("{\"author\":{\"login\":\"x\"},\"commits\":[{\"authors\":[{\"login\":\"alice\"}]}]}", "none")]
    [InlineData("{\"author\":{\"login\":\"bot\"},\"assignees\":[{\"login\":\"Bot\"}]}", "none")]
    [InlineData("{\"author\":{\"login\":\"alice\"},\"assignees\":[{\"login\":\"BOT\"}]}", "none")]
    [InlineData("{\"author\":5,\"commits\":5}", "none")]
    [InlineData("{\"assignees\":[{\"login\":\"human\"}]}", "assigned")]
    [InlineData("{\"author\":{\"login\":\"bot\"},\"assignees\":[{\"login\":\"alice\"}]}", "assigned")]
    [InlineData("{\"assignees\":[{\"login\":\"BOT\"},{\"login\":\"human\"}]}", "none")]
    [InlineData("{\"assignees\":[{\"login\":\"maker\"}]}", "assigned")]
    [InlineData("{\"assignees\":[{\"login\":5}]}", "none")]
    [InlineData("{\"headRefName\":\"depends/x\",\"assignees\":[{\"login\":\"ALICE\"},{\"login\":\"maker\"}]}", "none")]
    [InlineData(
        "{\"headRefName\":\"depends/x\",\"assignees\":[{\"login\":\"alice\"},{\"login\":\"mallory\"}]}",
        "assigned"
    )]
    [InlineData("{\"headRefName\":\"depends/x\",\"assignees\":[{\"login\":\"maker\"}]}", "assigned")]
    [InlineData(
        "{\"headRefName\":\"depends/x\",\"isCrossRepository\":true,\"assignees\":[{\"login\":\"alice\"}]}",
        "assigned"
    )]
    [InlineData("{\"headRefName\":\"feat/x\",\"assignees\":[{\"login\":\"alice\"}]}", "assigned")]
    [InlineData("{}", "none")]
    [InlineData("null", "none")]
    public static void APullRequestIsOwnedByItsAssignees(string pr, string expected)
    {
        DiscoveryOutcome outcome = Decide(pr: pr, trustedUsers: TRUSTED);

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: expected + "\n", actual: outcome.Printed);
        Assert.Null(outcome.Problem);
    }

    [Theory]
    [InlineData(null, "{\"headRefName\":\"depends/x\",\"assignees\":[{\"login\":\"alice\"}]}", "assigned")]
    [InlineData("", "{\"headRefName\":\"depends/x\",\"assignees\":[{\"login\":\"alice\"}]}", "assigned")]
    [InlineData(
        "[\"alice\",\"bot\",\"maker\",\"copilot-pull-request-reviewer\",\"alice[bot]\"]",
        "{\"headRefName\":\"depends/x\",\"assignees\":[{\"login\":\"alice[bot]\"}]}",
        "assigned"
    )]
    [InlineData("{\"a\":\"alice\"}", "{\"headRefName\":\"depends/x\",\"assignees\":[{\"login\":\"alice\"}]}", "none")]
    public static void TheTrustedUsersAreReadAsTheShellReadThem(string? trustedUsers, string pr, string expected)
    {
        DiscoveryOutcome outcome = Decide(pr: pr, trustedUsers: trustedUsers);

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: expected + "\n", actual: outcome.Printed);
    }

    [Theory]
    [InlineData("not json", "the pull request is not JSON")]
    [InlineData("{} {}", "the pull request holds 2 JSON texts")]
    [InlineData("[]", "the pull request is array")]
    [InlineData("5", "the pull request is number")]
    public static void APullRequestTheFieldsReadFailsOnIsRefused(string pr, string problem)
    {
        DiscoveryOutcome outcome = Decide(pr: pr, trustedUsers: TRUSTED);

        Assert.Equal(expected: ExitCodes.Unparseable, actual: outcome.ExitCode);
        Assert.Equal(expected: string.Empty, actual: outcome.Printed);
        Assert.NotNull(outcome.Problem);
        Assert.StartsWith(
            expectedStartString: "cannot decide the pull request stand-off: " + problem,
            actualString: outcome.Problem,
            comparisonType: StringComparison.Ordinal
        );
    }

    private static DiscoveryOutcome Decide(string pr, string? trustedUsers)
    {
        return DiscoveryCommandRunner.PrStandOff(
            pr: pr,
            request: new(Me: "Bot", Creator: "maker", TrustedUsers: trustedUsers)
        );
    }
}
