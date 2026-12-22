using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.GitHub.Tests;

// The CI-check reads: a pull request's checks with GitHub's required flag, and the running check runs on a commit
public sealed class GitHubReaderChecksTests : TestBase
{
    private const string SHA = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public async Task TheChecksAreAskedOfPrViewWithExactNamesAsync()
    {
        FakeMcpToolCaller tools = new(
            result: """
            {"pr":"org/repo#7","checks":[
              {"kind":"check-run","name":"build\nline","status":"COMPLETED","conclusion":"SUCCESS","state":"","required":true},
              {"kind":"status","name":"ci/legacy","status":"","conclusion":"","state":"PENDING","required":false}
            ]}
            """,
            error: null
        );

        IReadOnlyList<PullRequestCheck> checks = await new GitHubReader(tools).PullRequestChecksAsync(
            repository: "org/repo",
            pullRequest: 7,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(
            expected: [new PullRequestCheck(Name: "build\nline", Required: true), new("ci/legacy", Required: false)],
            actual: checks
        );
        Assert.Equal(expected: "pr_view", actual: tools.Tool);
        Assert.Equal(
            expected: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["repo"] = "org/repo",
                ["pr"] = "7",
                ["fields"] = "[\"checks\"]",
                ["exactCheckNames"] = "true",
            },
            actual: tools.Arguments
        );
    }

    [Fact]
    public async Task ACheckWithoutARequiredFlagIsAnOutdatedServerAsync()
    {
        McpServerOutdatedException exception = await Assert.ThrowsAsync<McpServerOutdatedException>(() =>
            new GitHubReader(
                new FakeMcpToolCaller(
                    result: """{"checks":[{"name":"build","required":true},{"name":"lint"}]}""",
                    error: null
                )
            )
                .PullRequestChecksAsync(
                    repository: "org/repo",
                    pullRequest: 7,
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(
            expected: "the cfwf MCP server's pr_view checks carry no required flag",
            actual: exception.Message
        );
    }

    [Theory]
    [InlineData("""{"pr":"org/repo#7"}""")]
    [InlineData("""{"checks":[null]}""")]
    [InlineData("""{"checks":[{"required":true}]}""")]
    [InlineData("""{"checks":[{"name":null,"required":true}]}""")]
    public async Task ChecksInAnotherShapeAreAFailedReadAsync(string result)
    {
        GitHubReadException exception = await Assert.ThrowsAsync<GitHubReadException>(() =>
            new GitHubReader(new FakeMcpToolCaller(result: result, error: null))
                .PullRequestChecksAsync(
                    repository: "org/repo",
                    pullRequest: 7,
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(
            expected: "the cfwf MCP server's pr_view result is not in the expected shape",
            actual: exception.Message
        );
    }

    [Fact]
    public async Task TheRunningCountIsAskedOfCommitCheckRunsAsync()
    {
        FakeMcpToolCaller tools = new(
            result: "{\"repo\":\"org/repo\",\"sha\":\"" + SHA + "\",\"running\":2,\"checkRuns\":[]}",
            error: null
        );

        int running = await new GitHubReader(tools).CommitRunningCheckRunsAsync(
            repository: "org/repo",
            sha: SHA,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 2, actual: running);
        Assert.Equal(expected: "commit_check_runs", actual: tools.Tool);
        Assert.Equal(
            expected: new Dictionary<string, string>(StringComparer.Ordinal) { ["repo"] = "org/repo", ["sha"] = SHA },
            actual: tools.Arguments
        );
    }

    [Theory]
    [InlineData("""{"repo":"org/repo"}""")]
    [InlineData("""{"running":-1}""")]
    [InlineData("""{"running":null}""")]
    public async Task ARunningCountInAnotherShapeIsAFailedReadAsync(string result)
    {
        GitHubReadException exception = await Assert.ThrowsAsync<GitHubReadException>(() =>
            new GitHubReader(new FakeMcpToolCaller(result: result, error: null))
                .CommitRunningCheckRunsAsync(
                    repository: "org/repo",
                    sha: SHA,
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(
            expected: "the cfwf MCP server's commit_check_runs result is not in the expected shape",
            actual: exception.Message
        );
    }

    [Fact]
    public async Task TheRequiredCheckStateIsAskedOfPrChecksAsync()
    {
        FakeMcpToolCaller tools = new(
            result: """
            {"repo":"org/repo","sha":"abc","verdict":"Pending","passed":1,"failed":1,"pending":2,"notReported":2,
             "runningCheckRuns":0,"checks":[
              {"name":"build","verdict":"Passed","required":true,"reported":true},
              {"name":"test","verdict":"Failed","required":true,"reported":true},
              {"name":"lint-code-actionlint","verdict":"Pending","required":true,"reported":false},
              {"name":"lint-code-shellcheck","verdict":"Pending","required":true,"reported":false}
            ]}
            """,
            error: null
        );

        RequiredCheckState state = await new GitHubReader(tools).PullRequestRequiredCheckStateAsync(
            repository: "org/repo",
            pullRequest: 7,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: new RequiredCheckState(NotReported: 2, Reported: 2, Running: 0), actual: state);
        Assert.Equal(expected: "pr_checks", actual: tools.Tool);
        Assert.Equal(
            expected: new Dictionary<string, string>(StringComparer.Ordinal) { ["repo"] = "org/repo", ["pr"] = "7" },
            actual: tools.Arguments
        );
    }

    [Theory]
    [InlineData("""{"runningCheckRuns":0,"checks":[]}""")]
    [InlineData("""{"notReported":0,"checks":[]}""")]
    [InlineData("""{"notReported":0,"runningCheckRuns":0}""")]
    [InlineData("""{"notReported":-1,"runningCheckRuns":0,"checks":[]}""")]
    [InlineData("""{"notReported":0,"runningCheckRuns":-1,"checks":[]}""")]
    [InlineData("""{"notReported":0,"runningCheckRuns":0,"checks":[{"name":"build"}]}""")]
    [InlineData("""{"notReported":0,"runningCheckRuns":0,"checks":[null]}""")]
    public async Task ARequiredCheckStateInAnotherShapeIsAFailedReadAsync(string result)
    {
        GitHubReadException exception = await Assert.ThrowsAsync<GitHubReadException>(() =>
            new GitHubReader(new FakeMcpToolCaller(result: result, error: null))
                .PullRequestRequiredCheckStateAsync(
                    repository: "org/repo",
                    pullRequest: 7,
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(
            expected: "the cfwf MCP server's pr_checks result is not in the expected shape",
            actual: exception.Message
        );
    }
}
