using System;
using Credfeto.Orchestrator.Discovery;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// discovery issue-fields: the inputs jq fails on, which fail the read (slice 74 of ~98: no jq fallback), the text jq
// reads that the tool used to refuse, and the problem text the shell's stderr shows
public sealed class DiscoveryIssueFieldsTests : TestBase
{
    [Theory]
    [InlineData("", "the Issue holds 0 JSON texts, not one")]
    [InlineData("{} {}", "the Issue holds 2 JSON texts, not one")]
    [InlineData("{", "the Issue is not JSON")]
    [InlineData("[]", "the Issue is array, which jq cannot index")]
    [InlineData("\"OPEN\"", "the Issue is string, which jq cannot index")]
    [InlineData("true", "the Issue is boolean, which jq cannot index")]
    [InlineData("{\"title\":\"\\ud800\"}", "the Issue is not JSON")]
    public static void AnIssueJqFailsOnFailsTheRead(string issue, string problem)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.IssueFields(issue: issue, me: "bot");

        Assert.Equal(expected: ExitCodes.Unparseable, actual: outcome.ExitCode);
        Assert.Equal(expected: string.Empty, actual: outcome.Printed);
        Assert.NotNull(outcome.Problem);
        Assert.StartsWith(
            expectedStartString: "cannot read the Issue's fields: " + problem,
            actualString: outcome.Problem,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("{\"state\":\"\ufffd\"}", "\ufffd\0\0false\0false\0")]
    [InlineData("{\"title\":\"\\ufffd\"}", "null\0\ufffd\0false\0false\0")]
    [InlineData("{\"state\":\"\\u0000\"}", "\0\0false\0false\0")]
    [InlineData("{\"state\":\"OPEN\\n\",\"title\":\"a\\u0000b\"}", "OPEN\0ab\0false\0false\0")]
    [InlineData("{\"assignees\":[{\"login\":\"x\"}]}", "null\0\0true\0false\0")]
    public static void TextJqReadsIsAnsweredAsTheShellGotIt(string issue, string expected)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.IssueFields(issue: issue, me: "b\ufffd");

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Null(outcome.Problem);
        Assert.Equal(expected: expected, actual: outcome.Printed);
    }

    [Fact]
    public static void TheFourFieldsArePrintedNulEnded()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.IssueFields(
            issue: "{\"state\":\"OPEN\",\"title\":\"feat: x\",\"assignees\":[{\"login\":\"human\"}]}",
            me: "bot"
        );

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: "OPEN\0feat: x\0true\0false\0", actual: outcome.Printed);
        Assert.Null(outcome.Problem);
    }

    [Fact]
    public static void WithoutALoginTheAssigneeAnswerIsEmpty()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.IssueFields(
            issue: "{\"state\":\"OPEN\",\"assignees\":[{\"login\":\"human\"}]}",
            me: null
        );

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(expected: "OPEN\0\0\0false\0", actual: outcome.Printed);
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

    [Fact]
    public static void TheReadsAreAvailableAsAList()
    {
        Assert.Equal(
            expected: ["CLOSED", string.Empty, "false", "false"],
            actual: IssueFields.Read(
                issue: "{\"state\":\"CLOSED\",\"title\":null}",
                me: "bot",
                problem: out string problem
            )
        );
        Assert.Equal(expected: string.Empty, actual: problem);
    }
}
