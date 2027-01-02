using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Credfeto.Orchestrator.GitHub.Api;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.GitHub.Tests;

// The tool's github-api calls (#2348) against a fake cfwf MCP server (slice 139 of 140: no other GitHub call is left):
// what each prints, its exit status and stderr as gh's, and the tool calls that answered it
public sealed class GitHubApiCommandRunnerTests : TestBase
{
    private const string CREATED = "{\"url\":\"https://github.com/o/r/issues/43\",\"note\":null}";

    private const string LIVE = "[.labels[].name] | index(\"Blocked\") != null";

    // A label added through the cfwf MCP server in the repository's spelling, once label_list has it; the URL printed
    [Fact]
    public async Task ALabelTheRepositoryHasIsAddedThroughMcpAsync()
    {
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller()
            .Answer(tool: "label_list", result: "{\"labels\":[\"AI-Work\",\"blocked\"]}")
            .Answer(tool: "label_add", result: "{}");

        (int status, string output, _) = await this.RunAsync(
            mcp: mcp,
            args: ["pr", "edit", "5", "--repo", "o/r", "--add-label", "Blocked"]
        );

        Assert.Equal(expected: (0, "https://github.com/o/r/pull/5\n"), actual: (status, output));
        Assert.Equal(
            expected: ["label_list repo=o/r", "label_add repo=o/r pr=5 labels=[\"blocked\"]"],
            actual: mcp.Calls
        );
    }

    [Fact]
    public async Task ALabelTheRepositoryLacksIsNotAddedAsync()
    {
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller().Answer(tool: "label_list", result: "{\"labels\":[]}");

        (int status, _, string error) = await this.RunAsync(
            mcp: mcp,
            args: ["issue", "edit", "9", "--repo", "o/r", "--add-label", "Blocked"]
        );

        Assert.Equal(expected: (1, "'Blocked' not found\n"), actual: (status, error));
        Assert.Equal(expected: ["label_list repo=o/r"], actual: mcp.Calls);
    }

    [Fact]
    public async Task ALabelIsRemovedThroughMcpAsync()
    {
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller().Answer(tool: "label_remove", result: "{}");

        (int status, string output, _) = await this.RunAsync(
            mcp: mcp,
            args: ["issue", "edit", "9", "--repo", "o/r", "--remove-label", "Blocked"]
        );

        Assert.Equal(expected: (0, "https://github.com/o/r/issues/9\n"), actual: (status, output));
        Assert.Equal(expected: ["label_remove repo=o/r issue=9 labels=[\"Blocked\"]"], actual: mcp.Calls);
    }

    [Theory]
    [InlineData(
        "{\"outcome\":\"Posted\",\"url\":\"https://github.com/o/r/issues/9#c1\"}",
        0,
        "https://github.com/o/r/issues/9#c1\n"
    )]
    [InlineData("{\"outcome\":\"Refused\",\"message\":\"approval keyword\"}", 1, "")]
    public async Task ACommentIsPostedThroughMcpAsync(string result, int expectedStatus, string expectedOutput)
    {
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller().Answer(tool: "comment_add", result: result);

        (int status, string output, _) = await this.RunAsync(
            mcp: mcp,
            args: ["issue", "comment", "9", "--repo", "o/r", "--body", "a note"]
        );

        Assert.Equal(expected: (expectedStatus, expectedOutput), actual: (status, output));
        Assert.Equal(expected: ["comment_add repo=o/r issue=9 body=a note"], actual: mcp.Calls);
    }

    [Theory]
    [InlineData("[\"Blocked\"]", "true\n")]
    [InlineData("[\"blocked\",\"AI-Work\"]", "false\n")]
    public async Task TheLiveLabelCheckReadsTheLabelsThroughMcpAsync(string labels, string expected)
    {
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller().Answer(
            tool: "issue_view",
            result: "{\"labels\":" + labels + "}"
        );

        (int status, string output, _) = await this.RunAsync(
            mcp: mcp,
            args: ["pr", "view", "5", "--repo", "o/r", "--json", "labels", "--jq", LIVE]
        );

        Assert.Equal(expected: (0, expected), actual: (status, output));
        Assert.Equal(expected: ["issue_view repo=o/r issue=5"], actual: mcp.Calls);
    }

    [Fact]
    public async Task WhetherAutoMergeIsAllowedIsReadThroughMcpAsync()
    {
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller().Answer(
            tool: "repo_view",
            result: "{\"allowAutoMerge\":true}"
        );

        (int status, string output, _) = await this.RunAsync(
            mcp: mcp,
            args: ["repo", "view", "o/r", "--json", "autoMergeAllowed", "--jq", ".autoMergeAllowed"]
        );

        Assert.Equal(expected: (0, "true\n"), actual: (status, output));
    }

    [Fact]
    public async Task ProjectsAreReadAndEnabledThroughMcpAsync()
    {
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller()
            .Answer(tool: "repo_projects_status", result: "{\"repository\":\"o/r\",\"enabled\":false}")
            .Answer(tool: "repo_projects_enable", result: "{\"repository\":\"o/r\",\"enabled\":true,\"changed\":true}");

        (int viewed, string output, _) = await this.RunAsync(
            mcp: mcp,
            args: ["repo", "view", "o/r", "--json", "hasProjectsEnabled", "--jq", ".hasProjectsEnabled"]
        );
        (int edited, string printed, _) = await this.RunAsync(
            mcp: mcp,
            args: ["repo", "edit", "o/r", "--enable-projects"]
        );

        Assert.Equal(expected: (0, "false\n", 0, string.Empty), actual: (viewed, output, edited, printed));
        Assert.Equal(expected: ["repo_projects_status repo=o/r", "repo_projects_enable repo=o/r"], actual: mcp.Calls);
    }

    [Fact]
    public async Task ProjectsTheServerLeftOffFailTheEnableAsync()
    {
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller().Answer(
            tool: "repo_projects_enable",
            result: "{\"repository\":\"o/r\",\"enabled\":false,\"changed\":false}"
        );

        (int status, _, string error) = await this.RunAsync(
            mcp: mcp,
            args: ["repo", "edit", "o/r", "--enable-projects"]
        );

        Assert.Equal(expected: (1, "the cfwf MCP server did not turn Projects on for o/r\n"), actual: (status, error));
    }

    // gh label create without --force: an existing label (in any case) is a failure, nothing written
    [Theory]
    [InlineData("[\"blocked\"]", 1, "")]
    [InlineData("[\"AI-Work\"]", 0, "label_create repo=o/r name=Blocked description=Needs help color=d73a4a")]
    public async Task ALabelIsCreatedOnlyWhereItIsMissingAsync(string labels, int expectedStatus, string created)
    {
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller()
            .Answer(tool: "label_list", result: "{\"labels\":" + labels + "}")
            .Answer(tool: "label_create", result: "{}");

        (int status, _, _) = await this.RunAsync(
            mcp: mcp,
            args: ["label", "create", "Blocked", "--repo", "o/r", "--color", "d73a4a", "--description", "Needs help"]
        );

        Assert.Equal(expected: expectedStatus, actual: status);
        Assert.Equal(
            expected: created.Length == 0 ? ["label_list repo=o/r"] : ["label_list repo=o/r", created],
            actual: mcp.Calls
        );
    }

    [Theory]
    [InlineData("{\"outcome\":\"Accepted\"}", 0)]
    [InlineData("{\"outcome\":\"NotFound\",\"message\":\"gone\"}", 1)]
    public async Task AnInvitationIsAcceptedThroughMcpAsync(string result, int expected)
    {
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller().Answer(tool: "repo_invitation_accept", result: result);

        (int status, _, _) = await this.RunAsync(mcp: mcp, args: ["invitation", "accept", "11", "--owner", "acme"]);

        Assert.Equal(expected: expected, actual: status);
        Assert.Equal(expected: ["repo_invitation_accept owner=acme id=11"], actual: mcp.Calls);
    }

    // gh pr merge --auto: the cfwf MCP server merges, queues or arms the pull request pinned to the head; any other
    // outcome fails with the server's message, and no GraphQL is sent
    [Theory]
    [InlineData("{\"outcome\":\"Merged\"}", 0)]
    [InlineData("{\"outcome\":\"Queued\"}", 0)]
    [InlineData("{\"outcome\":\"AutoMergeOn\"}", 0)]
    [InlineData("{\"outcome\":\"Refused\",\"message\":\"o/r#5 has a Blocked label\"}", 1)]
    [InlineData("{\"outcome\":\"NotArmed\",\"message\":\"o/r#5 was not armed\"}", 1)]
    [InlineData("{\"outcome\":\"MayHaveBeenWritten\",\"message\":\"o/r#5 may have been written\"}", 1)]
    [InlineData("{\"outcome\":\"NotFound\"}", 1)]
    public async Task AMergeGoesThroughTheMcpAutoMergeToolAsync(string result, int expected)
    {
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller().Answer(tool: "pr_auto_merge", result: result);

        (int status, _, string error) = await this.RunAsync(
            mcp: mcp,
            args: ["pr", "merge", "5", "--repo", "o/r", "--auto", "--merge", "--match-head-commit", "abc123"]
        );

        Assert.Equal(expected: expected, actual: status);
        Assert.Equal(expected: ["pr_auto_merge repo=o/r pr=5 headSha=abc123"], actual: mcp.Calls);
        Assert.Equal(
            expected: expected != 0,
            actual: error.Contains(value: "not merged or armed", comparisonType: StringComparison.Ordinal)
        );
    }

    // gh issue list --search: the open issues whose titles hold the words, through issue_search with titleOnly
    [Fact]
    public async Task AnIssueSearchListsTheOpenIssuesWhoseTitlesMatchAsync()
    {
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller().Answer(
            tool: "issue_search",
            result: "{\"repository\":\"o/r\",\"issues\":[{\"number\":42,\"state\":\"OPEN\",\"title\":\"Rate limit\","
                + "\"labels\":[\"AI-Work\"]},{}],\"truncated\":false}"
        );

        (int status, string output, _) = await this.RunAsync(
            mcp: mcp,
            args:
            [
                "issue",
                "list",
                "--repo",
                "o/r",
                "--state",
                "open",
                "--search",
                "Rate limit",
                "--limit",
                "100",
                "--json",
                "title,number",
            ]
        );

        Assert.Equal(expected: (0, "[{\"number\":42,\"title\":\"Rate limit\"}]\n"), actual: (status, output));
        Assert.Equal(
            expected: ["issue_search repo=o/r text=Rate limit state=open limit=100 titleOnly=true"],
            actual: mcp.Calls
        );
    }

    // gh issue create: an automation tracker (no priority, no board card) unless a priority is given
    [Theory]
    [InlineData("", "issue_create_tracker repo=o/r title=chore: T body=B labels=[\"AI-Work\"]")]
    [InlineData("Medium", "issue_create repo=o/r title=chore: T body=B labels=[\"AI-Work\"] priority=Medium")]
    public async Task AnIssueIsCreatedThroughMcpAsync(string priority, string expectedCall)
    {
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller()
            .Answer(tool: "issue_create_tracker", result: CREATED)
            .Answer(tool: "issue_create", result: CREATED);
        List<string> args = ["issue", "create", "--repo", "o/r", "--title", "chore: T", "--label", "AI-Work"];

        if (priority.Length > 0)
        {
            args.AddRange(["--priority", priority]);
        }

        args.AddRange(["--body", "B"]);

        (int status, string output, _) = await this.RunAsync(mcp: mcp, args: args);

        Assert.Equal(expected: (0, "https://github.com/o/r/issues/43\n"), actual: (status, output));
        Assert.Equal(expected: [expectedCall], actual: mcp.Calls);
    }

    // gh pr view / gh issue view --json: the server's export shapes printed as gh printed them, or the --jq program's
    [Fact]
    public async Task AnItemIsExportedThroughMcpAsync()
    {
        const string exported =
            "{\"headRefOid\":\"abc\",\"labels\":[{\"id\":\"L1\",\"name\":\"AI-Work\",\"description\":\"d\","
            + "\"color\":\"ffa500\"}],\"number\":5}";
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller()
            .Answer(tool: "pr_export_fields", result: exported)
            .Answer(tool: "issue_export_fields", result: "{\"title\":\"t\"}");

        (int pr, string prOutput, _) = await this.RunAsync(
            mcp: mcp,
            args: ["pr", "view", "5", "--repo", "o/r", "--json", "number,labels,headRefOid,number"]
        );
        (int issue, string issueOutput, _) = await this.RunAsync(
            mcp: mcp,
            args: ["issue", "view", "7", "--repo", "o/r", "--json", "title", "--jq", ".title"]
        );

        Assert.Equal(expected: (0, exported + "\n", 0, "t\n"), actual: (pr, prOutput, issue, issueOutput));
        Assert.Equal(
            expected:
            [
                "pr_export_fields repo=o/r pr=5 fields=[\"number\",\"labels\",\"headRefOid\"]",
                "issue_export_fields repo=o/r issue=7 fields=[\"title\"]",
            ],
            actual: mcp.Calls
        );
    }

    // gh read only the first 100 files (and assignees, commits, labels and review requests), every comment
    [Fact]
    public async Task TheListsGhReadOnePageOfAreCutToTheirFirstHundredAsync()
    {
        string files = string.Join(
            separator: ',',
            values: Enumerable
                .Range(0, 101)
                .Select(static n => "{\"path\":\"f" + n.ToString(CultureInfo.InvariantCulture) + "\"}")
        );
        string comments = string.Join(separator: ',', values: Enumerable.Repeat(element: "{}", count: 101));
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller().Answer(
            tool: "pr_export_fields",
            result: "{\"comments\":[" + comments + "],\"files\":[" + files + "]}"
        );

        (int status, string output, _) = await this.RunAsync(
            mcp: mcp,
            args: ["pr", "view", "5", "--repo", "o/r", "--json", "files,comments"]
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Contains(expectedSubstring: "{\"path\":\"f99\"}]", actualString: output, StringComparison.Ordinal);
        Assert.DoesNotContain(expectedSubstring: "f100", actualString: output, StringComparison.Ordinal);
        Assert.Contains(
            expectedSubstring: "\"comments\":[" + comments + "]",
            actualString: output,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AnExportMissingAFieldFailsAsync()
    {
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller().Answer(
            tool: "pr_export_fields",
            result: "{\"number\":5}"
        );

        (int status, string output, string error) = await this.RunAsync(
            mcp: mcp,
            args: ["pr", "view", "5", "--repo", "o/r", "--json", "number,state"]
        );

        Assert.Equal(
            expected: (1, string.Empty, "the cfwf MCP server's export did not give every field asked for\n"),
            actual: (status, output, error)
        );
    }

    // board projects: the linked projects without their cards
    [Fact]
    public async Task TheBoardProjectsAreListedWithoutTheirCardsAsync()
    {
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller().Answer(
            tool: "workflow_project_list",
            result: "{\"repository\":\"o/r\",\"projects\":[{\"id\":\"P1\",\"number\":3,\"title\":\"Workflow\","
                + "\"closed\":false,\"owner\":\"o\",\"cards\":[{\"itemId\":\"I1\"}]}]}"
        );

        (int status, string output, _) = await this.RunAsync(mcp: mcp, args: ["board", "projects", "--repo", "o/r"]);

        Assert.Equal(
            expected: (0, "[{\"closed\":false,\"id\":\"P1\",\"number\":3,\"title\":\"Workflow\"}]\n"),
            actual: (status, output)
        );
        Assert.Equal(expected: ["workflow_project_list repo=o/r"], actual: mcp.Calls);
    }

    [Theory]
    [InlineData(
        "{\"repository\":\"o/r\",\"owner\":\"o\",\"number\":4,\"nodeId\":\"P2\",\"created\":true}",
        0,
        "{\"created\":true,\"id\":\"P2\",\"number\":4}\n"
    )]
    [InlineData("{\"repository\":\"o/r\",\"owner\":\"o\",\"number\":4,\"created\":true}", 1, "")]
    public async Task ABoardIsMadeThroughTheProjectCreateToolAsync(string result, int expected, string printed)
    {
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller().Answer(tool: "workflow_project_create", result: result);

        (int status, string output, _) = await this.RunAsync(mcp: mcp, args: ["board", "create", "--repo", "o/r"]);

        Assert.Equal(expected: (expected, printed), actual: (status, output));
        Assert.Equal(expected: ["workflow_project_create repo=o/r"], actual: mcp.Calls);
    }

    [Fact]
    public async Task ATrustedUserIsAddedToTheBoardAsAWriterAsync()
    {
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller().Answer(
            tool: "workflow_project_invite_collaborator",
            result: "{\"repository\":\"o/r\",\"projectNumber\":4,\"login\":\"alice\",\"role\":\"Writer\"}"
        );

        (int status, string output, _) = await this.RunAsync(
            mcp: mcp,
            args: ["board", "invite", "--repo", "o/r", "--login", "alice"]
        );

        Assert.Equal(expected: (0, string.Empty), actual: (status, output));
        Assert.Equal(
            expected: ["workflow_project_invite_collaborator repo=o/r login=alice role=Writer"],
            actual: mcp.Calls
        );
    }

    [Theory]
    [InlineData("--pr", "pr")]
    [InlineData("--issue", "issue")]
    public async Task AnItemIsPutOnTheBoardAndItsStatusSetByNameAsync(string option, string argument)
    {
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller()
            .Answer(
                tool: "workflow_item_add",
                result: "{\"itemUrl\":\"https://github.com/o/r/pull/5\",\"projectNumber\":4,\"itemId\":\"PVTI_1\"}"
            )
            .Answer(
                tool: "workflow_status_set",
                result: "{\"itemUrl\":\"https://github.com/o/r/pull/5\",\"status\":\"Development\"}"
            );

        (int added, string item, _) = await this.RunAsync(
            mcp: mcp,
            args: ["board", "add", "--repo", "o/r", option, "5"]
        );
        (int set, string printed, _) = await this.RunAsync(
            mcp: mcp,
            args: ["board", "set", "--repo", "o/r", option, "5", "--status", "Development"]
        );

        Assert.Equal(expected: (0, "PVTI_1\n", 0, string.Empty), actual: (added, item, set, printed));
        Assert.Equal(
            expected:
            [
                "workflow_item_add repo=o/r " + argument + "=5",
                "workflow_status_set repo=o/r " + argument + "=5 status=Development",
            ],
            actual: mcp.Calls
        );
    }

    // The plan gate: the human-only state is refused before any call, in any case and with any white space
    [Theory]
    [InlineData("Approved")]
    [InlineData("approved")]
    [InlineData("APPROVED")]
    [InlineData(" Approved\t")]
    public async Task TheHumanOnlyStateIsNeverWrittenAsync(string state)
    {
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller().Answer(tool: "workflow_status_set", result: "{}");

        (int status, _, string error) = await this.RunAsync(
            mcp: mcp,
            args: ["board", "set", "--repo", "o/r", "--issue", "5", "--status", state]
        );

        Assert.Equal(expected: (2, "github-api: only a human moves an item to that state\n"), actual: (status, error));
        Assert.Empty(mcp.Calls);
    }

    [Fact]
    public async Task ABoardItemTheServerGaveNoIdForFailsAsync()
    {
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller().Answer(tool: "workflow_item_add", result: "{}");

        (int status, string output, _) = await this.RunAsync(
            mcp: mcp,
            args: ["board", "add", "--repo", "o/r", "--pr", "5"]
        );

        Assert.Equal(expected: (1, string.Empty), actual: (status, output));
    }

    [Fact]
    public async Task AnMcpFailureIsAFailedCallAsync()
    {
        (int status, _, string error) = await this.RunAsync(
            mcp: new(),
            args: ["pr", "edit", "5", "--repo", "o/r", "--remove-label", "Blocked"]
        );

        Assert.Equal(expected: (1, "no answer for label_remove\n"), actual: (status, error));
    }

    [Theory]
    [InlineData("pr close 5")]
    [InlineData("pr view 5 --repo o/r --json labels --jq .labels[0]")]
    [InlineData("pr view 5 --repo o/r --json potentialMergeCommit")]
    [InlineData("api")]
    [InlineData("api graphql -f query=query{viewer{login}}")]
    [InlineData("api repos/o/r/issues/5 --jq .node_id")]
    [InlineData("api -X PATCH repos/o/r")]
    [InlineData("issue list --state open --search T --limit 100 --json number,title")]
    [InlineData("board add --repo o/r --pr 5 --issue 6")]
    [InlineData("board add --repo o/r")]
    [InlineData("board set --repo o/r --pr 5")]
    [InlineData("board add --repo o/r --pr 5 --status Development")]
    [InlineData("board invite --repo o/r")]
    public async Task ACallItDoesNotTakeIsAUsageErrorAsync(string call)
    {
        ScriptedMcpToolCaller mcp = new();

        (int status, _, string error) = await this.RunAsync(mcp: mcp, args: call.Split(' '));

        Assert.Equal(expected: 2, actual: status);
        Assert.StartsWith(expectedStartString: "github-api: ", actualString: error, StringComparison.Ordinal);
        Assert.Empty(mcp.Calls);
    }

    private async Task<(int Status, string Output, string Error)> RunAsync(
        ScriptedMcpToolCaller mcp,
        IReadOnlyList<string> args
    )
    {
        await using MemoryStream stdout = new();
        await using StringWriter stderr = new();

        int status = await new GitHubApiCommandRunner(mcp: mcp).RunAsync(
            args: [GitHubApiCommandParser.Verb, .. args],
            output: stdout,
            error: stderr,
            cancellationToken: this.CancellationToken()
        );

        return (
            status,
            Encoding.UTF8.GetString(stdout.ToArray()),
            stderr.ToString().Replace("\r\n", "\n", StringComparison.Ordinal)
        );
    }
}
