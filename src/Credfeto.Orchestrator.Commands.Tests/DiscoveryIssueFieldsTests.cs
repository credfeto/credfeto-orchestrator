using System;
using Credfeto.Orchestrator.Discovery;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// discovery issue-fields: the refusals the parity cases do not reach, and the problem text the shell's stderr shows
public sealed class DiscoveryIssueFieldsTests : TestBase
{
    [Theory]
    [InlineData("", "the Issue is not JSON")]
    [InlineData("{", "the Issue is not JSON")]
    [InlineData("[]", "the Issue is array, which jq cannot index")]
    [InlineData("\"OPEN\"", "the Issue is string, which jq cannot index")]
    [InlineData("true", "the Issue is boolean, which jq cannot index")]
    [InlineData("{\"state\":\"\ufffd\"}", "the Issue holds U+FFFD")]
    [InlineData("{\"title\":\"\\ufffd\"}", "title holds U+FFFD")]
    [InlineData("{\"state\":\"\\u0000\"}", "state holds a NUL")]
    [InlineData("{\"title\":\"\\ud800\"}", "the Issue is not JSON")]
    public static void AnIssueTheShellMustReadIsRefused(string issue, string problem)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.IssueFields(issue: issue, me: "bot");

        Assert.Equal(expected: ExitCodes.Unparseable, actual: outcome.ExitCode);
        Assert.Equal(expected: string.Empty, actual: outcome.Printed);
        Assert.NotNull(outcome.Problem);
        Assert.StartsWith(
            expectedStartString: "refusing the Issue, whose fields the shell reads itself: " + problem,
            actualString: outcome.Problem,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public static void ALoginTheShellMustReadIsRefused()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.IssueFields(issue: "{}", me: "b\ufffd");

        Assert.Equal(expected: ExitCodes.Unparseable, actual: outcome.ExitCode);
        Assert.Equal(
            expected: "refusing the Issue, whose fields the shell reads itself: the login holds U+FFFD, which may stand for bytes that are not UTF-8",
            actual: outcome.Problem
        );
    }

    [Fact]
    public static void TheFiveFieldsArePrintedNulEnded()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.IssueFields(
            issue: "{\"state\":\"OPEN\",\"title\":\"feat: x\",\"assignees\":[{\"login\":\"human\"}]}",
            me: "bot"
        );

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: "OPEN\0feat: x\0true\0false\0false\0", actual: outcome.Printed);
        Assert.Null(outcome.Problem);
    }

    [Fact]
    public static void WithoutALoginTheAssigneeAndClaimAnswersAreEmpty()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.IssueFields(
            issue: "{\"state\":\"OPEN\",\"assignees\":[{\"login\":\"human\"}]}",
            me: null
        );

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: "OPEN\0\0\0false\0\0", actual: outcome.Printed);
    }

    [Theory]
    [InlineData("{}", false)]
    [InlineData("{\"assignees\":[]}", false)]
    [InlineData("{\"assignees\":[{\"login\":\"bot\"}]}", false)]
    [InlineData("{\"assignees\":[{\"login\":\"bot\"},{\"login\":\"human\"}]}", false)]
    [InlineData("{\"assignees\":[{\"login\":\"human\"}]}", true)]
    [InlineData("{\"assignees\":[{\"login\":\"BOT\"}]}", true)]
    [InlineData("{\"assignees\":[null]}", true)]
    [InlineData("{\"assignees\":{\"x\":{\"login\":\"human\"}}}", true)]
    [InlineData("{\"assignees\":\"human\"}", false)]
    [InlineData("{\"assignees\":[\"human\"]}", false)]
    [InlineData("{\"assignees\":true}", false)]
    public static void TheAssigneeAnswerFollowsTheStandOffTest(string issue, bool expected)
    {
        Assert.Equal(
            expected: expected,
            actual: IssueFields.AssignedToAnother(issue: Jq.JqParser.Parse(issue), me: "bot")
        );
    }

    [Theory]
    [InlineData("{\"labels\":[{\"name\":\"Blocked\"}]}", "true")]
    [InlineData("{\"labels\":[{\"name\":\"AI-Work\"}]}", "false")]
    [InlineData("{\"labels\":[{\"name\":\"bl\\u0000ocked\"}]}", "")]
    public static void TheBlockedAnswerIsTheFourthField(string issue, string expected)
    {
        Assert.Equal(expected: expected, actual: IssueFields.Read(issue: issue, me: null, problem: out _)?[3]);
    }

    [Theory]
    [InlineData("{\"labels\":[{\"name\":\"claimed-by:alice\"}]}", "true")]
    [InlineData("{\"labels\":[{\"name\":\"CLAIMED-BY:Bot\"}]}", "false")]
    [InlineData("{\"labels\":[{\"name\":\"AI-Work\"}]}", "false")]
    public static void TheClaimAnswerIsTheFifthField(string issue, string expected)
    {
        Assert.Equal(expected: expected, actual: IssueFields.Read(issue: issue, me: "bot", problem: out _)?[4]);
    }

    [Fact]
    public static void AClaimedIssueIsNotReportedAsAssigned()
    {
        Assert.Equal(
            expected: ["OPEN", "t", "false", "false", "true"],
            actual: IssueFields.Read(
                issue: "{\"state\":\"OPEN\",\"title\":\"t\",\"labels\":[{\"name\":\"claimed-by:alice\"}]}",
                me: "bot",
                problem: out _
            )
        );
    }

    [Fact]
    public static void TheReadsAreAvailableAsAList()
    {
        Assert.Equal(
            expected: ["CLOSED", string.Empty, "false", "false", "false"],
            actual: IssueFields.Read(
                issue: "{\"state\":\"CLOSED\",\"title\":null}",
                me: "bot",
                problem: out string problem
            )
        );
        Assert.Equal(expected: string.Empty, actual: problem);
    }
}
