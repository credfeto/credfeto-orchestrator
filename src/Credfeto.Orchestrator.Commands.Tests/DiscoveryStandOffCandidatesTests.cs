using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// discovery standoff-candidates: what it fails on and what it answers that the parity cases do not reach, and the
// problem text the shell's stderr shows
public sealed class DiscoveryStandOffCandidatesTests : TestBase
{
    private const string OWN_PR =
        "[{\"number\":5,\"author\":{\"login\":\"bot\"},\"closingIssuesReferences\":[{\"number\":12}]}]";

    [Theory]
    [InlineData(OWN_PR, "", "[]", "the Issue number is not a whole number")]
    [InlineData(OWN_PR, "1a", "[]", "the Issue number is not a whole number")]
    [InlineData(OWN_PR, "\u0661", "[]", "the Issue number is not a whole number")]
    [InlineData(OWN_PR, "12", "{}", "the trusted logins must be one JSON array")]
    [InlineData(OWN_PR, "12", "[", "the trusted logins must be one JSON array")]
    [InlineData(OWN_PR, "12", "[] []", "the trusted logins must be one JSON array")]
    [InlineData(
        "[{\"number\":5,\"author\":{\"login\":\"bot\"},\"closingIssuesReferences\":[5]}]",
        "12",
        "[]",
        "jq would fail on the list"
    )]
    [InlineData("[{\"number\":5,\"author\":{\"login\":7}}]", "12", "[]", "jq would fail on the list")]
    [InlineData("null", "12", "[]", "jq would fail on the list")]
    [InlineData(
        "[{\"number\":5,\"author\":{\"login\":\"\\ud800\"}}]",
        "12",
        "[]",
        "the list holds text that is not JSON"
    )]
    [InlineData(OWN_PR + " [", "12", "[]", "the list holds text that is not JSON")]
    public static void AListTheCandidatesCannotBeToldFromFails(string prs, string issue, string trusted, string problem)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.StandOffCandidates(
            prs: prs,
            request: new(Issue: issue, Me: "bot", Creator: "maker", Trusted: trusted)
        );

        Assert.Equal(expected: ExitCodes.Unparseable, actual: outcome.ExitCode);
        Assert.Equal(expected: string.Empty, actual: outcome.Printed);
        Assert.NotNull(outcome.Problem);
        Assert.StartsWith(
            expectedStartString: "cannot pick the stand-off candidates: " + problem,
            actualString: outcome.Problem,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(
        "{\"a\":{\"number\":5,\"author\":{\"login\":\"bot\"},\"closingIssuesReferences\":[{\"number\":12}]}}",
        "5\n"
    )]
    [InlineData(OWN_PR + " " + OWN_PR, "5\n5\n")]
    [InlineData("[{\"number\":6,\"author\":{\"login\":\"m\uFFFDker\"},\"headRefName\":\"fix/12\"}]", "6\n")]
    [InlineData("[{\"number\":7,\"author\":{\"login\":\"\\udc00\"},\"headRefName\":\"fix/12\"}]", "")]
    [InlineData("[{\"number\":1.50,\"author\":{\"login\":\"bot\"},\"headRefName\":\"fix/12\"}]", "1.50\n")]
    [InlineData("[{\"number\":null,\"author\":{\"login\":\"bot\"},\"headRefName\":\"fix/12\"}]", "null\n")]
    [InlineData("[{\"number\":[1],\"author\":{\"login\":\"bot\"},\"headRefName\":\"fix/12\"}]", "[\n  1\n]\n")]
    public static void AListIsReadAsJqReadsIt(string prs, string expected)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.StandOffCandidates(
            prs: prs,
            request: new(Issue: "12", Me: "bot", Creator: "m\uFFFDker", Trusted: "[]")
        );

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: expected, actual: outcome.Printed);
        Assert.Null(outcome.Problem);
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
