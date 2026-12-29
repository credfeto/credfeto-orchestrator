using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Credfeto.Orchestrator.GitHub.Api;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.GitHub.Tests;

// The tool's github-api calls (#2348) against a fake GitHub API and a fake cfwf MCP server: what each prints, its exit
// status and stderr as gh's, and the requests and tool calls that answered it
public sealed class GitHubApiCommandRunnerTests : TestBase
{
    private const string LIVE = "[.labels[].name] | index(\"Blocked\") != null";

    [Fact]
    public async Task AGraphQlQueryPrintsWhatItsJqProgramPicksAsync()
    {
        FakeGitHubApiClient api = new FakeGitHubApiClient().GraphQl("{\"data\":{\"viewer\":{\"login\":\"bot\"}}}");

        (int status, string output, string error) = await this.RunAsync(
            api: api,
            mcp: new(),
            args: ["api", "graphql", "-f", "query=query{viewer{login}}", "-F", "n=3", "--jq", ".data.viewer.login"]
        );

        Assert.Equal(expected: (0, "bot\n", string.Empty), actual: (status, output, error));
        string request = Assert.Single(api.Requests);
        Assert.Contains(
            expectedSubstring: "\"query\":\"query{viewer{login}}\"",
            actualString: request,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(expectedSubstring: "\"n\":3", actualString: request, comparisonType: StringComparison.Ordinal);
    }

    [Fact]
    public async Task AGraphQlBodyCanComeFromStdinAsync()
    {
        FakeGitHubApiClient api = new FakeGitHubApiClient().GraphQl("{\"data\":{}}");

        (int status, string output, _) = await this.RunAsync(
            api: api,
            mcp: new(),
            args: ["api", "graphql", "--input", "-"],
            input: "{\"query\":\"q\"}"
        );

        Assert.Equal(expected: (0, "{\"data\":{}}"), actual: (status, output));
        Assert.Equal(expected: "GRAPHQL {\"query\":\"q\"}", actual: Assert.Single(api.Requests));
    }

    // gh api's failure: exit 1, the body printed as GitHub sent it, the message on stderr
    [Fact]
    public async Task GraphQlErrorsFailWithTheBodyPrintedAndTheMessageOnStderrAsync()
    {
        const string body = "{\"data\":null,\"errors\":[{\"message\":\"bad field\"}]}";
        FakeGitHubApiClient api = new FakeGitHubApiClient().GraphQl(body);

        (int status, string output, string error) = await this.RunAsync(
            api: api,
            mcp: new(),
            args: ["api", "graphql", "-f", "query=q"]
        );

        Assert.Equal(expected: (1, body), actual: (status, output));
        Assert.StartsWith(expectedStartString: "GraphQL: bad field", actualString: error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARestReadPrintsWhatItsJqProgramPicksAsync()
    {
        FakeGitHubApiClient api = new FakeGitHubApiClient().Answer(
            request: "GET repos/o/r/issues/5",
            status: 200,
            body: "{\"node_id\":\"I_kw5\"}"
        );

        (int status, string output, _) = await this.RunAsync(
            api: api,
            mcp: new(),
            args: ["api", "repos/o/r/issues/5", "--jq", ".node_id"]
        );

        Assert.Equal(expected: (0, "I_kw5\n"), actual: (status, output));
    }

    [Fact]
    public async Task ARestFailureStatusFailsWithGitHubsMessageAsync()
    {
        (int status, string output, string error) = await this.RunAsync(
            api: new(),
            mcp: new(),
            args: ["api", "repos/o/r/issues/5"]
        );

        Assert.Equal(expected: (1, "{\"message\":\"Not Found\"}"), actual: (status, output));
        Assert.StartsWith(expectedStartString: "Not Found (HTTP 404)", actualString: error, StringComparison.Ordinal);
    }

    // A label added through the cfwf MCP server in the repository's spelling, once label_list has it; the URL printed
    [Fact]
    public async Task ALabelTheRepositoryHasIsAddedThroughMcpAsync()
    {
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller()
            .Answer(tool: "label_list", result: "{\"labels\":[\"AI-Work\",\"blocked\"]}")
            .Answer(tool: "label_add", result: "{}");

        (int status, string output, _) = await this.RunAsync(
            api: new(),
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
            api: new(),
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
            api: new(),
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
            api: new(),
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
            api: new(),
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
            api: new(),
            mcp: mcp,
            args: ["repo", "view", "o/r", "--json", "autoMergeAllowed", "--jq", ".autoMergeAllowed"]
        );

        Assert.Equal(expected: (0, "true\n"), actual: (status, output));
    }

    [Fact]
    public async Task ProjectsAreReadAndEnabledThroughRestAsync()
    {
        FakeGitHubApiClient api = new FakeGitHubApiClient()
            .Answer(request: "GET repos/o/r", status: 200, body: "{\"has_projects\":false}")
            .Answer(request: "PATCH repos/o/r", status: 200, body: "{\"has_projects\":true}");

        (int viewed, string output, _) = await this.RunAsync(
            api: api,
            mcp: new(),
            args: ["repo", "view", "o/r", "--json", "hasProjectsEnabled", "--jq", ".hasProjectsEnabled"]
        );
        (int edited, string printed, _) = await this.RunAsync(
            api: api,
            mcp: new(),
            args: ["repo", "edit", "o/r", "--enable-projects"]
        );

        Assert.Equal(expected: (0, "false\n", 0, string.Empty), actual: (viewed, output, edited, printed));
        Assert.Equal(expected: ["GET repos/o/r ", "PATCH repos/o/r {\"has_projects\":true}"], actual: api.Requests);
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
            api: new(),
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

        (int status, _, _) = await this.RunAsync(
            api: new(),
            mcp: mcp,
            args: ["invitation", "accept", "11", "--owner", "acme"]
        );

        Assert.Equal(expected: expected, actual: status);
        Assert.Equal(expected: ["repo_invitation_accept owner=acme id=11"], actual: mcp.Calls);
    }

    // gh pr merge --auto: a pull request GitHub can merge now is merged, any other gets auto-merge, both pinned to the
    // head; a merged one is left alone
    [Theory]
    [InlineData("OPEN", "CLEAN", "mergePullRequest")]
    [InlineData("OPEN", "BLOCKED", "enablePullRequestAutoMerge")]
    [InlineData("MERGED", "CLEAN", "")]
    public async Task AMergeIsArmedOrDoneAsGhDidItAsync(string state, string mergeState, string mutation)
    {
        FakeGitHubApiClient api = new FakeGitHubApiClient()
            .GraphQl(
                "{\"data\":{\"repository\":{\"pullRequest\":{\"id\":\"PR_1\",\"state\":\""
                    + state
                    + "\",\"mergeStateStatus\":\""
                    + mergeState
                    + "\",\"isInMergeQueue\":false,\"isMergeQueueEnabled\":false}}}}"
            )
            .GraphQl("{\"data\":{}}");

        (int status, _, _) = await this.RunAsync(
            api: api,
            mcp: new(),
            args: ["pr", "merge", "5", "--repo", "o/r", "--auto", "--merge", "--match-head-commit", "abc123"]
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: mutation.Length == 0 ? 1 : 2, actual: api.Requests.Count);

        if (mutation.Length > 0)
        {
            Assert.Contains(
                expectedSubstring: mutation,
                actualString: api.Requests[1],
                comparisonType: StringComparison.Ordinal
            );
            Assert.Contains(
                expectedSubstring: "\"head\":\"abc123\"",
                actualString: api.Requests[1],
                comparisonType: StringComparison.Ordinal
            );
        }
    }

    [Fact]
    public async Task AnIssueSearchListsTheOpenIssuesItFindsAsync()
    {
        FakeGitHubApiClient api = new FakeGitHubApiClient().GraphQl(
            "{\"data\":{\"search\":{\"nodes\":[{\"number\":42,\"title\":\"Rate limit\"},{}]}}}"
        );

        (int status, string output, _) = await this.RunAsync(
            api: api,
            mcp: new(),
            args:
            [
                "issue",
                "list",
                "--state",
                "open",
                "--search",
                "repo:o/r Rate in:title",
                "--limit",
                "100",
                "--json",
                "number,title",
            ]
        );

        Assert.Equal(expected: (0, "[{\"number\":42,\"title\":\"Rate limit\"}]\n"), actual: (status, output));
        Assert.Contains(
            expectedSubstring: "repo:o/r Rate in:title type:issue state:open",
            actualString: Assert.Single(api.Requests),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AnIssueIsCreatedThroughRestWithTheRepositorysLabelsAsync()
    {
        FakeGitHubApiClient api = new FakeGitHubApiClient().Answer(
            request: "POST repos/o/r/issues",
            status: 201,
            body: "{\"html_url\":\"https://github.com/o/r/issues/43\"}"
        );
        ScriptedMcpToolCaller mcp = new ScriptedMcpToolCaller().Answer(
            tool: "label_list",
            result: "{\"labels\":[\"AI-Work\",\"Medium\"]}"
        );

        (int status, string output, _) = await this.RunAsync(
            api: api,
            mcp: mcp,
            args:
            [
                "issue",
                "create",
                "--repo",
                "o/r",
                "--title",
                "T",
                "--label",
                "ai-work",
                "--label",
                "Medium",
                "--body",
                "B",
            ]
        );

        Assert.Equal(expected: (0, "https://github.com/o/r/issues/43\n"), actual: (status, output));
        Assert.Equal(
            expected: "POST repos/o/r/issues {\"title\":\"T\",\"body\":\"B\",\"labels\":[\"AI-Work\",\"Medium\"]}",
            actual: Assert.Single(api.Requests)
        );
    }

    [Fact]
    public async Task AnMcpFailureIsAFailedCallAsync()
    {
        (int status, _, string error) = await this.RunAsync(
            api: new(),
            mcp: new(),
            args: ["pr", "edit", "5", "--repo", "o/r", "--remove-label", "Blocked"]
        );

        Assert.Equal(expected: (1, "no answer for label_remove\n"), actual: (status, error));
    }

    [Theory]
    [InlineData("pr close 5")]
    [InlineData("pr view 5 --repo o/r --json labels --jq .labels[0]")]
    [InlineData("api")]
    public async Task ACallItDoesNotTakeIsAUsageErrorAsync(string call)
    {
        FakeGitHubApiClient api = new();

        (int status, _, string error) = await this.RunAsync(api: api, mcp: new(), args: call.Split(' '));

        Assert.Equal(expected: 2, actual: status);
        Assert.StartsWith(expectedStartString: "github-api: ", actualString: error, StringComparison.Ordinal);
        Assert.Empty(api.Requests);
    }

    private async Task<(int Status, string Output, string Error)> RunAsync(
        FakeGitHubApiClient api,
        ScriptedMcpToolCaller mcp,
        IReadOnlyList<string> args,
        string input = ""
    )
    {
        await using MemoryStream stdin = new(Encoding.UTF8.GetBytes(input));
        await using MemoryStream stdout = new();
        await using StringWriter stderr = new();

        int status = await new GitHubApiCommandRunner(api: api, mcp: mcp).RunAsync(
            args: [GitHubApiCommandParser.Verb, .. args],
            input: stdin,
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
