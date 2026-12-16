using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Discovery.Tests;

public sealed class GitHubGateAnswerTests : TestBase
{
    private const string URL = "https://status.example/summary.json";

    [Theory]
    [InlineData("Git is down\tt1", "skip GitHub incident open (Git is down, since t1) — skipping work this tick\n")]
    [InlineData("No tab", "skip GitHub incident open (No tab, since No tab) — skipping work this tick\n")]
    [InlineData("a\tb\tc", "skip GitHub incident open (a, since b\tc) — skipping work this tick\n")]
    [InlineData("\t", "skip GitHub incident open (, since ) — skipping work this tick\n")]
    public static void ASeriousIncidentSkipsTheTick(string line, string expected)
    {
        Assert.Equal(
            expected: expected,
            actual: GitHubGateAnswer.Decide(incident: new(Kind: GitHubIncidentKind.SERIOUS, Line: line), url: URL)
        );
    }

    [Theory]
    [InlineData(
        "Slow\tt1\tIssues: degraded_performance",
        "warn GitHub incident open (Slow, since t1, Issues: degraded_performance) — minor, continuing\n"
    )]
    [InlineData("a\tb", "warn GitHub incident open (a, since b, b) — minor, continuing\n")]
    [InlineData("a", "warn GitHub incident open (a, since a, a) — minor, continuing\n")]
    [InlineData("a\tb\tc\td", "warn GitHub incident open (a, since b, c\td) — minor, continuing\n")]
    public static void AMinorIncidentIsAWarning(string line, string expected)
    {
        Assert.Equal(
            expected: expected,
            actual: GitHubGateAnswer.Decide(incident: new(Kind: GitHubIncidentKind.MINOR, Line: line), url: URL)
        );
    }

    [Fact]
    public static void NoIncidentIsNoAnswer()
    {
        Assert.Equal(
            expected: string.Empty,
            actual: GitHubGateAnswer.Decide(incident: new(Kind: GitHubIncidentKind.NONE, Line: string.Empty), url: URL)
        );
    }

    [Fact]
    public static void AStatusThatCannotBeReadIsAWarningNamingTheUrl()
    {
        Assert.Equal(
            expected: "warn Could not read GitHub status from " + URL + " — carrying on as if GitHub is healthy\n",
            actual: GitHubGateAnswer.Decide(
                incident: new(Kind: GitHubIncidentKind.UNREADABLE, Line: string.Empty, Problem: "down"),
                url: URL
            )
        );
    }
}
