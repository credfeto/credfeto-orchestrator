using System;
using System.Collections.Generic;
using Credfeto.Orchestrator.Discovery;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// discovery pr-fields and pr-fields-for: the refusals the parity cases do not reach, and the problem text the shell's
// stderr shows
public sealed class DiscoveryPrFieldsTests : TestBase
{
    [Theory]
    [InlineData("", "the pull request is not JSON")]
    [InlineData("{", "the pull request is not JSON")]
    [InlineData("[]", "the pull request is array, which jq cannot index")]
    [InlineData("\"OPEN\"", "the pull request is string, which jq cannot index")]
    [InlineData("false", "the pull request is boolean, which jq cannot index")]
    [InlineData("{\"state\":\"\ufffd\"}", "the pull request holds U+FFFD")]
    [InlineData("{\"state\":\"\\ufffd\"}", "state holds U+FFFD")]
    [InlineData("{\"state\":\"\\u0000\"}", "state holds a NUL")]
    [InlineData("{\"headRefName\":\"\\ud800\"}", "the pull request is not JSON")]
    [InlineData("{\"title\":\"a\\u0000b\"}", "title holds a NUL")]
    [InlineData("{\"headRefOid\":\"\\ufffd\"}", "headRefOid holds U+FFFD")]
    [InlineData("{\"baseRefName\":\"ma\\u0000in\"}", "baseRefName holds a NUL")]
    [InlineData("{\"baseRefName\":\"\\ufffd\"}", "baseRefName holds U+FFFD")]
    public static void APullRequestTheShellMustReadIsRefused(string pr, string problem)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.PrFields(pr);

        Assert.Equal(expected: ExitCodes.Unparseable, actual: outcome.ExitCode);
        Assert.Equal(expected: string.Empty, actual: outcome.Printed);
        Assert.NotNull(outcome.Problem);
        Assert.StartsWith(
            expectedStartString: "refusing the pull request, whose fields the shell reads itself: " + problem,
            actualString: outcome.Problem,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public static void TheFieldsArePrintedNulEnded()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.PrFields(
            "{\"state\":\"OPEN\",\"isDraft\":true,\"mergeStateStatus\":\"BEHIND\",\"headRefName\":\"feat/1-x\","
                + "\"title\":\"feat: x\",\"headRefOid\":\"abc\",\"isCrossRepository\":true}"
        );

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(
            expected: "OPEN\0true\0BEHIND\0feat/1-x\0feat: x\0abc\0true\0[]\0false\0false\0false\0true\0false\0\0false\0false\0true\0false\0true\0\0",
            actual: outcome.Printed
        );
        Assert.Null(outcome.Problem);
    }

    [Fact]
    public static void MissingFieldsTakeTheShellsDefaults()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.PrFields("{}");

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(
            expected: "null\0false\0UNKNOWN\0\0\0\0false\0[]\0false\0false\0false\0true\0false\0\0false\0false\0false\0false\0true\0\0",
            actual: outcome.Printed
        );
    }

    [Fact]
    public static void FalseFieldsTakeTheShellsDefaults()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.PrFields(
            "{\"state\":false,\"isDraft\":false,\"mergeStateStatus\":false,\"headRefName\":false,"
                + "\"title\":false,\"headRefOid\":false,\"isCrossRepository\":false,\"comments\":false}"
        );

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(
            expected: "false\0false\0UNKNOWN\0\0\0\0false\0[]\0false\0false\0false\0true\0false\0\0false\0false\0false\0false\0true\0\0",
            actual: outcome.Printed
        );
    }

    [Fact]
    public static void TheCommentsArePrintedAsCompactJson()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.PrFields(
            "{\"comments\": [ {\"author\": {\"login\": \"a\"}, \"body\": \"line\\nnext \\u00e9\", \"n\": 1.50} ]}"
        );

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(
            expected: "null\0false\0UNKNOWN\0\0\0\0false\0[{\"author\":{\"login\":\"a\"},\"body\":\"line\\nnext \u00e9\",\"n\":1.50}]\0false\0false\0false\0true\0false\0\0false\0false\0false\0false\0true\0\0",
            actual: outcome.Printed
        );
    }

    [Fact]
    public static void NullIsReadLikeAnEmptyObject()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.PrFields("null");

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(
            expected: "null\0false\0UNKNOWN\0\0\0\0false\0[]\0false\0false\0false\0true\0false\0\0false\0false\0false\0false\0true\0\0",
            actual: outcome.Printed
        );
    }

    [Fact]
    public static void TheReadsAreAvailableAsAList()
    {
        Assert.Equal(
            expected:
            [
                "CLOSED",
                "false",
                "CLEAN",
                "main",
                "",
                "",
                "false",
                "[]",
                "false",
                "false",
                "false",
                "true",
                "false",
                "",
                "false",
                "false",
                "false",
                "false",
                "true",
                "",
            ],
            actual: PrFields.Read(
                pr: "{\"state\":\"CLOSED\",\"mergeStateStatus\":\"CLEAN\",\"headRefName\":\"main\"}",
                problem: out string problem
            )
        );
        Assert.Equal(expected: string.Empty, actual: problem);
    }

    [Theory]
    [InlineData("{\"headRefName\":\"depends/dotnet/10.0.1\"}", "true")]
    [InlineData("{\"headRefName\":\"dependabot/nuget/x\",\"isCrossRepository\":false}", "true")]
    [InlineData("{\"headRefName\":\"depends/x\",\"isCrossRepository\":null}", "true")]
    [InlineData("{\"headRefName\":\"depends/x\",\"isCrossRepository\":true}", "false")]
    [InlineData("{\"headRefName\":\"depends/x\",\"isCrossRepository\":0}", "false")]
    [InlineData("{\"headRefName\":\"Depends/x\"}", "false")]
    [InlineData("{\"headRefName\":\"a\\ndepends/x\"}", "false")]
    [InlineData("{\"headRefName\":\"depends\"}", "false")]
    [InlineData("{\"headRefName\":7}", "false")]
    [InlineData("{}", "false")]
    public static void TheDependencyBranchIsReadAsTheShellReadsIt(string pr, string expected)
    {
        Assert.Equal(expected: expected, actual: PrFields.Read(pr: pr, problem: out _)?[8]);
    }

    [Theory]
    [InlineData("{\"labels\":[{\"name\":\"dependencies\"}]}", "true")]
    [InlineData("{\"labels\":[{\"name\":\"bug\"},{\"name\":\"NPM Dependencies\"}]}", "true")]
    [InlineData("{\"labels\":{\"a\":{\"name\":\"update-dependencies-major\"}}}", "true")]
    [InlineData("{\"labels\":[{\"name\":\"dependency\"}]}", "false")]
    [InlineData("{\"labels\":[]}", "false")]
    [InlineData("{\"labels\":null}", "false")]
    [InlineData("{\"labels\":\"dependencies\"}", "false")]
    [InlineData("{\"labels\":[{\"name\":\"dependencies\"},{\"id\":1}]}", "false")]
    [InlineData("{\"labels\":[{\"name\":\"dependencies\"},null]}", "false")]
    [InlineData("{\"labels\":[\"dependencies\"]}", "false")]
    public static void TheDependencyLabelIsReadAsTheShellReadsIt(string pr, string expected)
    {
        Assert.Equal(expected: expected, actual: PrFields.Read(pr: pr, problem: out _)?[9]);
    }

    [Fact]
    public static void TheAssigneeAndClaimAnswersAreTheLastFieldsWhenALoginIsAskedAbout()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.PrFields(
            pr: "{\"state\":\"OPEN\",\"assignees\":[{\"login\":\"alice\"}]}",
            me: "bot"
        );

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(
            expected: "OPEN\0false\0UNKNOWN\0\0\0\0false\0[]\0false\0false\0false\0true\0false\0\0false\0false\0false\0false\0true\0\0true\0false\0",
            actual: outcome.Printed
        );
    }

    [Fact]
    public static void NoLoginLeavesTheAssigneeAndClaimAnswersOut()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.PrFields(
            pr: "{\"assignees\":[{\"login\":\"alice\"}]}",
            me: null
        );

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Equal(
            expected: "null\0false\0UNKNOWN\0\0\0\0false\0[]\0false\0false\0false\0true\0false\0\0false\0false\0false\0false\0true\0\0",
            actual: outcome.Printed
        );
    }

    [Fact]
    public static void ALoginHoldingTheReplacementCharacterIsRefused()
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.PrFields(pr: "{}", me: "b\ufffd");

        Assert.Equal(expected: ExitCodes.Unparseable, actual: outcome.ExitCode);
        Assert.Equal(expected: string.Empty, actual: outcome.Printed);
        Assert.Equal(
            expected: "refusing the pull request, whose fields the shell reads itself: "
                + "the login holds U+FFFD, which may stand for bytes that are not UTF-8",
            actual: outcome.Problem
        );
    }

    [Theory]
    [InlineData("{\"assignees\":[{\"login\":\"alice\"}]}", "bot", "true")]
    [InlineData("{\"assignees\":[{\"login\":\"alice\"},{\"login\":\"Bot\"}]}", "bot", "false")]
    [InlineData("{\"assignees\":[{\"login\":\"bot\"}]}", "BOT", "false")]
    [InlineData("{\"assignees\":[{\"login\":\"B\u00d6T\"}]}", "b\u00f6t", "true")]
    [InlineData("{\"assignees\":[]}", "bot", "false")]
    [InlineData("{\"assignees\":null}", "bot", "false")]
    [InlineData("{}", "bot", "false")]
    [InlineData("{\"assignees\":{\"a\":{\"login\":\"alice\"}}}", "bot", "true")]
    [InlineData("{\"assignees\":[{}]}", "bot", "true")]
    [InlineData("{\"assignees\":[null]}", "bot", "true")]
    [InlineData("{\"assignees\":[{\"login\":false}]}", "", "false")]
    [InlineData("{\"assignees\":[{\"login\":7}]}", "bot", "false")]
    [InlineData("{\"assignees\":[\"alice\"]}", "bot", "false")]
    [InlineData("{\"assignees\":\"alice\"}", "bot", "false")]
    [InlineData("{\"assignees\":true}", "bot", "false")]
    public static void TheAssigneeAnswerIsReadAsTheShellReadsIt(string pr, string me, string expected)
    {
        Assert.Equal(expected: expected, actual: PrFields.Read(pr: pr, me: me, problem: out _)?[20]);
    }

    [Theory]
    [InlineData("{\"labels\":[{\"name\":\"claimed-by:alice\"}]}", "true")]
    [InlineData("{\"labels\":[{\"name\":\"Claimed-By:BOT\"}],\"assignees\":[]}", "false")]
    [InlineData("{\"labels\":[{\"name\":\"claimed-by:alice\"}],\"assignees\":[{\"login\":\"bot\"}]}", "true")]
    [InlineData("{\"labels\":[{\"name\":\"dependencies\"}]}", "false")]
    public static void TheClaimAnswerFollowsTheAssigneeAnswer(string pr, string expected)
    {
        IReadOnlyList<string>? fields = PrFields.Read(pr: pr, me: "bot", problem: out _);

        Assert.NotNull(fields);
        Assert.Equal(expected: 22, actual: fields.Count);
        Assert.Equal(expected: expected, actual: fields[21]);
    }

    [Theory]
    [InlineData("{\"labels\":[{\"name\":\"Blocked\"}]}", "true")]
    [InlineData("{\"labels\":[{\"name\":\"AI-Work\"},{\"name\":\"bLoCkEd\"}]}", "true")]
    [InlineData("{\"labels\":[{\"name\":\"waiting\\nBlocked\"}]}", "true")]
    [InlineData("{\"labels\":{\"a\":{\"name\":\"blocked\"}}}", "true")]
    [InlineData("{\"labels\":[{\"name\":\"Blocked\"},\"x\"]}", "true")]
    [InlineData("{\"labels\":[\"x\",{\"name\":\"Blocked\"}]}", "false")]
    [InlineData("{\"labels\":[{\"name\":\"Not Blocked\"}]}", "false")]
    [InlineData("{\"labels\":[{\"name\":\"Blocked \"}]}", "false")]
    [InlineData("{\"labels\":[{\"name\":[\"blocked\"]}]}", "false")]
    [InlineData("{\"labels\":\"Blocked\"}", "false")]
    [InlineData("{\"labels\":null}", "false")]
    [InlineData("{}", "false")]
    [InlineData("{\"labels\":[{\"name\":\"bl\\u0000ocked\"}]}", "")]
    [InlineData("{\"labels\":[{\"name\":\"bloc\\u212aed\"}]}", "")]
    public static void TheBlockedAnswerIsReadAsTheShellReadsIt(string pr, string expected)
    {
        Assert.Equal(expected: expected, actual: PrFields.Read(pr: pr, problem: out _)?[10]);
        Assert.Equal(expected: expected, actual: PrFields.Read(pr: pr, me: "bot", problem: out _)?[10]);
    }

    [Theory]
    [InlineData("{}", "true")]
    [InlineData("{\"autoMergeRequest\":null}", "true")]
    [InlineData("{\"autoMergeRequest\":{\"mergeMethod\":\"MERGE\"}}", "false")]
    [InlineData("{\"autoMergeRequest\":false}", "false")]
    [InlineData("{\"autoMergeRequest\":0}", "false")]
    [InlineData("{\"autoMergeRequest\":\"\"}", "false")]
    [InlineData("{\"autoMergeRequest\":[]}", "false")]
    [InlineData("null", "true")]
    public static void TheAutoMergeAnswerIsReadAsTheShellReadsIt(string pr, string expected)
    {
        Assert.Equal(expected: expected, actual: PrFields.Read(pr: pr, problem: out _)?[11]);
        Assert.Equal(expected: expected, actual: PrFields.Read(pr: pr, me: "bot", problem: out _)?[11]);
    }

    [Theory]
    [InlineData("{\"reviewDecision\":\"REVIEW_REQUIRED\"}", "true")]
    [InlineData("{\"reviewDecision\":\"APPROVED\"}", "true")]
    [InlineData("{\"reviewDecision\":\"CHANGES_REQUESTED\"}", "false")]
    [InlineData("{\"reviewDecision\":\"approved\"}", "false")]
    [InlineData("{\"reviewDecision\":\"APPROVED \"}", "false")]
    [InlineData("{\"reviewDecision\":\"\"}", "false")]
    [InlineData("{\"reviewDecision\":null}", "false")]
    [InlineData("{\"reviewDecision\":[\"APPROVED\"]}", "false")]
    [InlineData("{\"reviewDecision\":\"\\u0041PPROVED\"}", "true")]
    [InlineData("{}", "false")]
    public static void TheReviewAnswerIsReadAsTheShellReadsIt(string pr, string expected)
    {
        Assert.Equal(expected: expected, actual: PrFields.Read(pr: pr, problem: out _)?[12]);
        Assert.Equal(expected: expected, actual: PrFields.Read(pr: pr, me: "bot", problem: out _)?[12]);
    }

    [Theory]
    [InlineData("{\"baseRefName\":\"main\"}", "main")]
    [InlineData("{\"baseRefName\":\"release/1.x\"}", "release/1.x")]
    [InlineData("{\"baseRefName\":\"main\\n\\n\"}", "main")]
    [InlineData("{\"baseRefName\":\"\"}", "")]
    [InlineData("{\"baseRefName\":null}", "")]
    [InlineData("{\"baseRefName\":false}", "")]
    [InlineData("{\"baseRefName\":0}", "0")]
    [InlineData("{\"baseRefName\":true}", "true")]
    [InlineData("{}", "")]
    public static void TheBaseBranchIsReadAsTheShellReadsIt(string pr, string expected)
    {
        Assert.Equal(expected: expected, actual: PrFields.Read(pr: pr, problem: out _)?[13]);
        Assert.Equal(expected: expected, actual: PrFields.Read(pr: pr, me: "bot", problem: out _)?[13]);
    }

    [Theory]
    [InlineData("{}", "false", "false")]
    [InlineData("{\"reviewDecision\":null}", "false", "false")]
    [InlineData("{\"reviewDecision\":\"CHANGES_REQUESTED\"}", "true", "false")]
    [InlineData("{\"reviewDecision\":\"REVIEW_REQUIRED\"}", "false", "true")]
    [InlineData("{\"reviewDecision\":\"changes_requested\"}", "false", "false")]
    [InlineData("{\"reviewDecision\":\"REVIEW_REQUIRED \"}", "false", "false")]
    [InlineData("{\"reviewDecision\":[\"CHANGES_REQUESTED\"]}", "false", "false")]
    [InlineData("{\"reviewDecision\":true}", "false", "false")]
    public static void TheReviewDecisionAnswersAreReadAsTheShellReadsThem(
        string pr,
        string changesRequested,
        string reviewRequired
    )
    {
        Assert.Equal(expected: changesRequested, actual: PrFields.Read(pr: pr, problem: out _)?[14]);
        Assert.Equal(expected: reviewRequired, actual: PrFields.Read(pr: pr, problem: out _)?[15]);
    }

    [Theory]
    [InlineData("{}", "false")]
    [InlineData("{\"mergeStateStatus\":\"DIRTY\"}", "true")]
    [InlineData("{\"mergeStateStatus\":\"BEHIND\"}", "true")]
    [InlineData("{\"mergeStateStatus\":\"CLEAN\"}", "false")]
    [InlineData("{\"mergeStateStatus\":\"behind\"}", "false")]
    [InlineData("{\"mergeStateStatus\":\"DIRTY\\n\"}", "false")]
    [InlineData("{\"mergeStateStatus\":null}", "false")]
    [InlineData("{\"mergeStateStatus\":[\"DIRTY\"]}", "false")]
    public static void TheDirtyOrBehindAnswerIsReadAsTheShellReadsIt(string pr, string expected)
    {
        Assert.Equal(expected: expected, actual: PrFields.Read(pr: pr, problem: out _)?[16]);
        Assert.Equal(expected: expected, actual: PrFields.Read(pr: pr, me: "bot", problem: out _)?[16]);
    }

    [Theory]
    [InlineData("{}", "false")]
    [InlineData("{\"files\":[{\"path\":\".deleteme.now\"}]}", "true")]
    [InlineData("{\"files\":[{\"path\":\"src/a.cs\"},{\"path\":\".deleteme.now\"}]}", "true")]
    [InlineData("{\"files\":[{\"path\":\"a/.deleteme.now\"}]}", "false")]
    [InlineData("{\"files\":null}", "false")]
    [InlineData("{\"files\":\"x\"}", "false")]
    [InlineData("{\"files\":[1,{\"path\":\".deleteme.now\"}]}", "false")]
    [InlineData("{\"files\":[{\"path\":\".deleteme.now\"},1]}", "true")]
    public static void ThePlaceholderAnswerIsReadAsTheShellReadsIt(string pr, string expected)
    {
        Assert.Equal(expected: expected, actual: PrFields.Read(pr: pr, problem: out _)?[17]);
    }

    [Theory]
    [InlineData("{}", "true", "")]
    [InlineData("{\"labels\":null}", "true", "")]
    [InlineData("{\"labels\":[]}", "true", "")]
    [InlineData("{\"labels\":[{\"name\":\"bug\"},{\"name\":\"AI-Work\"}]}", "true", "bug\nAI-Work")]
    [InlineData("{\"labels\":{\"a\":{\"name\":\"bug\"}}}", "true", "bug")]
    [InlineData("{\"labels\":[{\"name\":\"\"}]}", "true", "")]
    [InlineData("{\"labels\":[{\"name\":\"bug\\r\"}]}", "true", "bug\r")]
    [InlineData("{\"labels\":[{\"name\":\"a\\nb\"}]}", "", "")]
    [InlineData("{\"labels\":[{\"name\":null}]}", "", "")]
    [InlineData("{\"labels\":[{\"name\":5}]}", "", "")]
    [InlineData("{\"labels\":[{}]}", "", "")]
    [InlineData("{\"labels\":[null]}", "", "")]
    [InlineData("{\"labels\":[\"bug\"]}", "", "")]
    [InlineData("{\"labels\":\"bug\"}", "", "")]
    [InlineData("{\"labels\":[{\"name\":\"a\\u0000b\"}]}", "", "")]
    public static void TheLabelAnswersAreReadAsTheShellComparesThem(string pr, string known, string names)
    {
        Assert.Equal(expected: known, actual: PrFields.Read(pr: pr, problem: out _)?[18]);
        Assert.Equal(expected: names, actual: PrFields.Read(pr: pr, problem: out _)?[19]);
        Assert.Equal(expected: known, actual: PrFields.Read(pr: pr, me: "bot", problem: out _)?[18]);
        Assert.Equal(expected: names, actual: PrFields.Read(pr: pr, me: "bot", problem: out _)?[19]);
    }
}
