using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// discovery pr-standoff: each answer and what it fails on that the parity cases do not reach, and the problem text the
// shell's stderr shows
public sealed class DiscoveryPrStandOffTests : TestBase
{
    private const string TRUSTED = "[\"alice\"]";

    [Theory]
    [InlineData("{\"author\":{\"login\":\"bot\"}}", "human-driven")]
    [InlineData(
        "{\"author\":{\"login\":\"MAKER\"},\"commits\":[{\"authors\":[{\"login\":\"alice\"}]}]}",
        "human-driven"
    )]
    [InlineData("{\"author\":{\"login\":\"bot\"},\"commits\":[{\"authors\":[{\"login\":\"Bot\"}]}]}", "none")]
    [InlineData("{\"author\":{\"login\":\"bot\"},\"commits\":[{\"authors\":[{\"login\":\"BOT\"}]}]}", "human-driven")]
    [InlineData("{\"author\":{\"login\":\"bot\"},\"headRefName\":\"depends/x\"}", "none")]
    [InlineData("{\"author\":{\"login\":\"bot\"},\"headRefName\":\"dependabot/nuget/x\"}", "none")]
    [InlineData(
        "{\"author\":{\"login\":\"bot\"},\"headRefName\":\"depends/x\",\"isCrossRepository\":true}",
        "human-driven"
    )]
    [InlineData("{\"author\":{\"login\":\"bot\"},\"labels\":[{\"name\":\"dependencies\"}]}", "human-driven")]
    [InlineData(
        "{\"author\":{\"login\":\"x\"},\"labels\":[{\"name\":\"NPM Dependencies\"}],\"commits\":[{\"authors\":[{\"login\":\"alice\"}]}]}",
        "none"
    )]
    [InlineData("{\"author\":{\"login\":\"x\"},\"commits\":[{\"authors\":[{\"login\":\"alice\"}]}]}", "human-driven")]
    [InlineData("{\"author\":{\"login\":\"x\"},\"commits\":[{\"authors\":[{\"login\":\"ALICE\"}]}]}", "none")]
    [InlineData("{\"author\":{\"login\":\"x\"},\"commits\":[{\"authors\":[{\"login\":\"mallory\"}]}]}", "none")]
    [InlineData("{\"author\":{\"login\":false},\"commits\":[{\"authors\":[{\"login\":null}]}]}", "none")]
    [InlineData("{\"author\":5}", "authorship-unknown")]
    [InlineData("{\"author\":{\"login\":5}}", "authorship-unknown")]
    [InlineData(
        "{\"author\":{\"login\":\"x\"},\"commits\":[{\"authors\":[{\"login\":\"alice\"}]},5]}",
        "authorship-unknown"
    )]
    [InlineData("{\"author\":{\"login\":\"x\"},\"commits\":[{\"authors\":[5]}]}", "authorship-unknown")]
    [InlineData("{\"assignees\":[{\"login\":\"human\"}]}", "assigned")]
    [InlineData("{\"assignees\":[{\"login\":\"BOT\"},{\"login\":\"human\"}]}", "none")]
    [InlineData("{\"assignees\":[{\"login\":5}]}", "none")]
    [InlineData("{\"headRefName\":\"depends/x\",\"assignees\":[{\"login\":\"ALICE\"},{\"login\":\"maker\"}]}", "none")]
    [InlineData(
        "{\"headRefName\":\"depends/x\",\"assignees\":[{\"login\":\"alice\"},{\"login\":\"mallory\"}]}",
        "assigned"
    )]
    [InlineData("{\"headRefName\":\"depends/x\",\"assignees\":[{\"login\":\"maker\"}]}", "assigned")]
    [InlineData("{\"headRefName\":\"feat/x\",\"assignees\":[{\"login\":\"alice\"}]}", "assigned")]
    [InlineData("{}", "none")]
    [InlineData("null", "none")]
    public static void APullRequestGetsTheShellsAnswer(string pr, string expected)
    {
        DiscoveryOutcome outcome = Decide(pr: pr, trustedUsers: TRUSTED);

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: expected + "\n", actual: outcome.Printed);
        Assert.Null(outcome.Problem);
    }

    [Theory]
    [InlineData(null, "{\"author\":{\"login\":\"x\"},\"commits\":[{\"authors\":[{\"login\":\"alice\"}]}]}", "none")]
    [InlineData(
        "",
        "{\"author\":{\"login\":\"x\"},\"commits\":[{\"authors\":[{\"login\":\"alice\"}]}]}",
        "authorship-unknown"
    )]
    [InlineData("[] []", "{\"author\":{\"login\":\"x\"}}", "authorship-unknown")]
    [InlineData(null, "{\"headRefName\":\"depends/x\",\"assignees\":[{\"login\":\"alice\"}]}", "assigned")]
    [InlineData(
        "",
        "{\"headRefName\":\"depends/x\",\"assignees\":[{\"login\":\"alice\"}],\"commits\":[{\"authors\":[{\"login\":\"Bot\"}]}]}",
        "assigned"
    )]
    [InlineData("5", "{\"author\":{\"login\":\"x\"},\"commits\":[{\"authors\":[{\"login\":\"Bot\"}]}]}", "none")]
    [InlineData(
        "5",
        "{\"author\":{\"login\":\"x\"},\"commits\":[{\"authors\":[{\"login\":\"alice\"}]}]}",
        "authorship-unknown"
    )]
    [InlineData(
        "\"xalicex\"",
        "{\"author\":{\"login\":\"x\"},\"commits\":[{\"authors\":[{\"login\":\"alice\"}]}]}",
        "human-driven"
    )]
    [InlineData(
        "[\"alice\",\"bot\",\"maker\",\"copilot-pull-request-reviewer\",\"alice[bot]\"]",
        "{\"headRefName\":\"depends/x\",\"assignees\":[{\"login\":\"alice[bot]\"}],\"commits\":[{\"authors\":[{\"login\":\"Bot\"}]}]}",
        "assigned"
    )]
    [InlineData(
        "{\"a\":\"alice\"}",
        "{\"headRefName\":\"depends/x\",\"assignees\":[{\"login\":\"alice\"}],\"commits\":[{\"authors\":[{\"login\":\"Bot\"}]}]}",
        "none"
    )]
    public static void TheTrustedUsersAreReadAsTheShellReadThem(string? trustedUsers, string pr, string expected)
    {
        DiscoveryOutcome outcome = Decide(pr: pr, trustedUsers: trustedUsers);

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: expected + "\n", actual: outcome.Printed);
    }

    [Theory]
    [InlineData("{\"author\":{\"login\":\"bot\"},\"assignees\":[{\"login\":\"BOT\"}]}", TRUSTED, "none")]
    [InlineData(
        "{\"author\":{\"login\":\"maker\"},\"commits\":[{\"authors\":[{\"login\":\"alice\"}]}],"
            + "\"assignees\":[{\"login\":\"Bot\"},{\"login\":\"maker\"}]}",
        TRUSTED,
        "none"
    )]
    [InlineData(
        "{\"author\":{\"login\":\"alice\"},\"commits\":[{\"authors\":[{\"login\":\"alice\"}]}],"
            + "\"assignees\":[{\"login\":\"bot\"}]}",
        TRUSTED,
        "none"
    )]
    [InlineData(
        "{\"author\":{\"login\":\"bot\"},\"assignees\":[{\"login\":\"bot\"},{\"login\":\"mallory\"}]}",
        TRUSTED,
        "none"
    )]
    [InlineData(
        "{\"author\":{\"login\":\"bot\"},\"assignees\":[{\"login\":\"bot\"},{\"login\":\"alice[bot]\"}]}",
        "[\"alice[bot]\"]",
        "none"
    )]
    [InlineData("{\"author\":{\"login\":\"bot\"},\"assignees\":[{\"login\":\"bot\"}]}", null, "none")]
    public static void APullRequestAssignedToTheBotAndNoTrustedHumanIsTheBots(
        string pr,
        string? trustedUsers,
        string expected
    )
    {
        DiscoveryOutcome outcome = Decide(pr: pr, trustedUsers: trustedUsers);

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: expected + "\n", actual: outcome.Printed);
        Assert.Equal(
            expected: "the pull request" + Credfeto.Orchestrator.Discovery.PrStandOff.HANDED_TO_BOT,
            actual: outcome.Problem
        );
    }

    [Theory]
    [InlineData("{\"author\":{\"login\":\"bot\"}}", TRUSTED)]
    [InlineData("{\"author\":{\"login\":\"bot\"},\"assignees\":[{\"login\":\"alice\"}]}", TRUSTED)]
    [InlineData("{\"author\":{\"login\":\"bot\"},\"assignees\":[{\"login\":\"bot\"},{\"login\":\"ALICE\"}]}", TRUSTED)]
    [InlineData(
        "{\"author\":{\"login\":\"alice\"},\"commits\":[{\"authors\":[{\"login\":\"alice\"}]}],"
            + "\"assignees\":[{\"login\":\"alice\"},{\"login\":\"bot\"}]}",
        TRUSTED
    )]
    [InlineData("{\"author\":{\"login\":\"bot\"},\"assignees\":[{\"login\":\"bot\"},{\"login\":\"alice\"}]}", null)]
    [InlineData(
        "{\"author\":{\"login\":\"bot\"},\"assignees\":[{\"login\":\"bot\"},{\"login\":\"mallory\"}]}",
        "not json"
    )]
    [InlineData("{\"author\":{\"login\":\"bot\"},\"assignees\":[{\"login\":\"bot\"},{\"login\":5}]}", TRUSTED)]
    public static void APullRequestAHumanIsAssignedToOrWhoseAssigneesCannotBeToldStaysHumanDriven(
        string pr,
        string? trustedUsers
    )
    {
        DiscoveryOutcome outcome = Decide(pr: pr, trustedUsers: trustedUsers);

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: "human-driven\n", actual: outcome.Printed);
        Assert.Null(outcome.Problem);
    }

    [Fact]
    public static void TheNoteNamesThePullRequestByItsHeadBranch()
    {
        DiscoveryOutcome outcome = Decide(
            pr: "{\"author\":{\"login\":\"bot\"},\"headRefName\":\"fix/9-x\",\"assignees\":[{\"login\":\"bot\"}]}",
            trustedUsers: TRUSTED
        );

        Assert.Equal(expected: "none\n", actual: outcome.Printed);
        Assert.Equal(
            expected: "the pull request on fix/9-x is assigned to the bot and to no trusted human, so the bot drives it"
                + " (adopted through assignment)",
            actual: outcome.Problem
        );
    }

    [Fact]
    public static void ACommitByTheBotsEmailCountsOnlyWhenNoLoginResolved()
    {
        const string BY_EMAIL =
            "{\"author\":{\"login\":\"bot\"},\"commits\":[{\"authors\":[{\"login\":null,\"email\":\"BOT@x.org\"}]}]}";
        const string RESOLVED =
            "{\"author\":{\"login\":\"bot\"},\"commits\":[{\"authors\":[{\"login\":\"someone\",\"email\":\"bot@x.org\"}]}]}";

        Assert.Equal(
            expected: "none\n",
            actual: Decide(pr: BY_EMAIL, trustedUsers: TRUSTED, email: "bot@x.org").Printed
        );
        Assert.Equal(
            expected: "human-driven\n",
            actual: Decide(pr: BY_EMAIL, trustedUsers: TRUSTED, email: "").Printed
        );
        Assert.Equal(
            expected: "human-driven\n",
            actual: Decide(pr: RESOLVED, trustedUsers: TRUSTED, email: "bot@x.org").Printed
        );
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

    private static DiscoveryOutcome Decide(string pr, string? trustedUsers, string email = "")
    {
        return DiscoveryCommandRunner.PrStandOff(
            pr: pr,
            commitsText: pr,
            request: new(Me: "Bot", Email: email, Creator: "maker", TrustedUsers: trustedUsers)
        );
    }
}
