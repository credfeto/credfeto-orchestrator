using System;
using Credfeto.Orchestrator.Discovery;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// discovery standoff-candidates: the refusals the parity cases do not reach, and the problem text the shell's stderr shows
public sealed class DiscoveryStandOffCandidatesTests : TestBase
{
    private const string OWN_PR =
        "[{\"number\":5,\"author\":{\"login\":\"bot\"},\"closingIssuesReferences\":[{\"number\":12}]}]";

    [Theory]
    [InlineData(OWN_PR, "", "[]", "the Issue number is not a whole number")]
    [InlineData(OWN_PR, "1a", "[]", "the Issue number is not a whole number")]
    [InlineData(OWN_PR, "\u0661", "[]", "the Issue number is not a whole number")]
    [InlineData(OWN_PR, "12", "{}", "the open pull requests and the trusted logins must both be JSON arrays")]
    [InlineData(OWN_PR, "12", "[", "jq would fail on the list")]
    [InlineData(
        "[{\"number\":1.5,\"author\":{\"login\":\"bot\"},\"closingIssuesReferences\":[{\"number\":12}]}]",
        "12",
        "[]",
        "a candidate's number is not a whole number"
    )]
    [InlineData(
        "[{\"number\":null,\"author\":{\"login\":\"bot\"},\"closingIssuesReferences\":[{\"number\":12}]}]",
        "12",
        "[]",
        "a candidate's number is not a whole number"
    )]
    [InlineData(
        "[{\"number\":5,\"author\":{\"login\":\"bot\"},\"closingIssuesReferences\":[5]}]",
        "12",
        "[]",
        "jq would fail on the list"
    )]
    [InlineData("[{\"number\":5,\"author\":{\"login\":7}}]", "12", "[]", "jq would fail on the list")]
    [InlineData("[{\"number\":5,\"author\":{\"login\":\"\\ud800\"}}]", "12", "[]", "jq would fail on the list")]
    public static void AListTheShellMustReadIsRefused(string prs, string issue, string trusted, string problem)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.StandOffCandidates(
            prs: prs,
            request: new(Issue: issue, Me: "bot", Creator: "maker", Trusted: trusted)
        );

        Assert.Equal(expected: ExitCodes.Unparseable, actual: outcome.ExitCode);
        Assert.Equal(expected: string.Empty, actual: outcome.Printed);
        Assert.NotNull(outcome.Problem);
        Assert.StartsWith(
            expectedStartString: "refusing the stand-off candidates, which the shell picks itself: " + problem,
            actualString: outcome.Problem,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public static void UFffdInAnArgumentIsRefused()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.StandOffCandidates(
            prs: OWN_PR,
            request: new(Issue: "12", Me: "bot", Creator: "mak\uFFFDer", Trusted: "[]")
        );

        Assert.Equal(expected: ExitCodes.Unparseable, actual: outcome.ExitCode);
    }

    [Fact]
    public static void EachCandidateIsPrintedOnItsOwnLine()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.StandOffCandidates(
            prs: "[{\"number\":5,\"author\":{\"login\":\"BOT\"},\"closingIssuesReferences\":[{\"number\":12}]},"
                + "{\"number\":6,\"author\":{\"login\":\"friend\"},\"headRefName\":\"fix/12\"},"
                + "{\"number\":7,\"author\":{\"login\":\"stranger\"},\"headRefName\":\"fix/12\"}]",
            request: new(Issue: "12", Me: "bot", Creator: "maker", Trusted: "[\"friend\"]")
        );

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: "5\n6\n", actual: outcome.Printed);
    }

    [Fact]
    public static void NoCandidatesPrintsNothing()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.StandOffCandidates(
            prs: "[]",
            request: new(Issue: "12", Me: "bot", Creator: "maker", Trusted: "[]")
        );

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: string.Empty, actual: outcome.Printed);
    }
}
