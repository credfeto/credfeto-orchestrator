using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The whole of run tick, end to end: the built tool run in a child process with a clean environment (no variable of
// this test host's) and no gh on its PATH, stand-ins for podman and gpg, a local server for the priorities feed, the
// GitHub status page and the GitHub API the tool's github-api calls (#2348), and a checkout of one commit. Nothing
// reaches the network: the cfwf MCP URL is not https, so every read through it fails at once, and the fake GitHub API
// answers every call with GitHub's 404, which takes each item down its error path.
[SupportedOSPlatform("linux")]
public sealed class WholeTickTests : TestBase
{
    private const string GITHUB = "/github";

    private static readonly TimeSpan Limit = TimeSpan.FromMinutes(2);

    private const string PRIORITIES = """
        {"asOf":"2026-12-28T00:00:00Z","lagSeconds":0,"priorities":[
        {"id":"x1","itemType":"PullRequest","repository":"smoke-owner/repo-a",
        "priority":1,"status":"Open","isOnHold":false},
        {"id":5,"itemType":"PullRequest","repository":"smoke-owner/skipme",
        "priority":2,"status":"Open","isOnHold":false},
        {"id":7,"itemType":"PullRequest","repository":"smoke-owner/repo-b",
        "priority":3,"status":"Open","isOnHold":false},
        {"id":9,"itemType":"Issue","repository":"smoke-owner/repo-c",
        "priority":4,"status":"Open","isOnHold":false}
        ]}
        """;

    [Fact]
    public async Task ATickReadsTheWorkQueueAndTakesEachItemDownItsPathAsync()
    {
        CancellationToken cancellationToken = this.CancellationToken();
        (string Host, string Assembly) tool = Prerequisites();
        string? work = WholeTickSandbox.WorkWithRoom();
        Assert.SkipWhen(condition: work is null, reason: "No directory here has the 11 GiB free the tick asks for");
        using WholeTickSandbox sandbox = new(work ?? string.Empty);
        await using LocalFeedServer feed = new(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["/priorities"] = PRIORITIES,
                ["/status"] = "{\"components\":[],\"incidents\":[]}",
            }
        );
        await sandbox.WriteAsync(
            feedUrl: feed.BaseUrl + "/priorities",
            tool: tool,
            cancellationToken: cancellationToken
        );
        string head = await sandbox.ShortHeadAsync(cancellationToken);
        Assert.False(condition: sandbox.OnPath("gh"), userMessage: "gh is on the tick's PATH");

        (int status, string output, string error) = await RunTickAsync(
            sandbox: sandbox,
            tool: tool,
            statusUrl: feed.BaseUrl + "/status",
            gitHubUrl: feed.BaseUrl + GITHUB,
            cancellationToken: cancellationToken
        );

        Assert.True(
            condition: status == 0,
            userMessage: "exit " + status.ToString(CultureInfo.InvariantCulture) + "\n" + output + "\n" + error
        );
        string transcript = output + "\n" + error;
        AssertTheLog(output: Lines(output), head: head, transcript: transcript);
        AssertTheWarnings(error: Lines(error), transcript: transcript);

        // The feed and status page were read from the local server, the work queue through the tool itself
        Assert.Contains(expected: "/priorities", collection: feed.Requested, comparer: StringComparer.Ordinal);
        Assert.Contains(expected: "/status", collection: feed.Requested, comparer: StringComparer.Ordinal);
        Assert.Contains(
            collection: await sandbox.CallsAsync(name: "tool", cancellationToken: cancellationToken),
            filter: static call => call.StartsWith(value: "discovery work-queue --url ", StringComparison.Ordinal)
        );
        AssertTheGitHubCalls(
            tool: await sandbox.CallsAsync(name: "tool", cancellationToken: cancellationToken),
            requests: [.. feed.Requests]
        );
    }

    private static void AssertTheLog(IReadOnlyList<string> output, string head, string transcript)
    {
        string[] expected =
        [
            "oneshot version: " + head,
            "Fetching priorities from https://git-workflow.markridgwell.com/priorities...",
            "Found 4 open work item(s) - scanning for actionable work...",
            "Skipping PullRequest #5 in smoke-owner/skipme - repository listed in ORCHESTRATOR_SKIP_REPOS",
            "Checking PullRequest #7 in smoke-owner/repo-b (priority 3)...",
            "Checking Issue #9 in smoke-owner/repo-c (priority 4)...",
        ];

        foreach (string line in expected)
        {
            Assert.True(
                condition: output.Contains(value: line, comparer: StringComparer.Ordinal),
                userMessage: "no \"" + line + "\" in:\n" + transcript
            );
        }

        Assert.Equal(
            expected: "No actionable work items found across all priorities (blocked: 0, unchanged: 0, "
                + "repo-active: 0, not-open: 0, errors: 3, human-driven: 0)",
            actual: output[^1]
        );
    }

    // The unusable item, then each item's own error path: the PR's state, the Issue's open pull requests
    private static void AssertTheWarnings(IReadOnlyList<string> error, string transcript)
    {
        string[] expected =
        [
            "Non-numeric id from priorities API: x1 - skipping this item",
            "Failed to fetch state for PR #7 in smoke-owner/repo-b - skipping this item for now",
            "Failed to query open PRs for smoke-owner/repo-c - skipping this item for now",
        ];

        foreach (string line in expected)
        {
            Assert.True(
                condition: error.Contains(value: line, comparer: StringComparer.Ordinal),
                userMessage: "no \"" + line + "\" in:\n" + transcript
            );
        }
    }

    // The PR path asked the tool's github-api for PR 7's state (a GraphQL query), the Issue path for repo-c's board
    // (a REST read of the repository); the skipped and unusable items reached GitHub not at all
    private static void AssertTheGitHubCalls(IReadOnlyList<string> tool, IReadOnlyList<string> requests)
    {
        Assert.Contains(collection: tool, filter: static call =>
            call.StartsWith(value: "github-api pr view 7 --repo smoke-owner/repo-b ", StringComparison.Ordinal)
        );
        Assert.Contains(collection: tool, filter: static call =>
            call.StartsWith(value: "github-api repo view smoke-owner/repo-c ", StringComparison.Ordinal)
        );
        Assert.Contains(collection: requests, filter: static request =>
            request.StartsWith(value: "POST " + GITHUB + "/graphql ", StringComparison.Ordinal)
            && request.Contains(value: "\"repo\":\"repo-b\"", StringComparison.Ordinal)
            && request.Contains(value: "\"number\":7", StringComparison.Ordinal)
        );
        Assert.Contains(
            expected: "GET " + GITHUB + "/repos/smoke-owner/repo-c ",
            collection: requests,
            comparer: StringComparer.Ordinal
        );
        IEnumerable<string> gitHub = tool.Where(static call =>
            call.StartsWith(value: "github-api ", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(collection: [.. gitHub, .. requests], filter: static call =>
            call.Contains(value: "skipme", StringComparison.Ordinal)
            || call.Contains(value: "repo-a", StringComparison.Ordinal)
        );
    }

    private static (string Host, string Assembly) Prerequisites()
    {
        foreach (string program in new[] { "bash", "git" })
        {
            Assert.SkipWhen(condition: WholeTickSandbox.Find(program) is null, reason: "This host has no " + program);
        }

        (string Host, string Assembly)? tool = WholeTickSandbox.BuiltTool();
        Assert.SkipWhen(condition: tool is null, reason: "The tool (Credfeto.Orchestrator.Cmd) has not been built");

        return tool ?? default;
    }

    private static async ValueTask<(int Status, string Output, string Error)> RunTickAsync(
        WholeTickSandbox sandbox,
        (string Host, string Assembly) tool,
        string statusUrl,
        string gitHubUrl,
        CancellationToken cancellationToken
    )
    {
        ProcessStartInfo info = new(tool.Host)
        {
            UseShellExecute = false,
            WorkingDirectory = sandbox.Root,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        info.Environment.Clear();
        info.Environment["HOME"] = sandbox.Home;
        info.Environment["PATH"] = sandbox.Bin + ":" + sandbox.Programs;
        info.Environment["LANG"] = "C.UTF-8";
        info.Environment["XDG_PROJECTS_DIR"] = sandbox.Work;
        info.Environment["GH_TOKEN"] = "fake-token";
        info.Environment["ORCHESTRATOR_CMD"] = sandbox.Tool;
        info.Environment["ORCHESTRATOR_CFWF_MCP_URL"] = "http://127.0.0.1:1/mcp";
        info.Environment["GITHUB_STATUS_URL"] = statusUrl;
        info.Environment["ORCHESTRATOR_GITHUB_API_URL"] = gitHubUrl;

        foreach (string retry in new[] { "GH_USER", "PRIORITIES_FETCH", "GH_ITEM_FETCH", "GH_COLLABORATORS" })
        {
            info.Environment[retry + "_RETRY_DELAY_SECS"] = "0";
        }

        foreach (string argument in new[] { tool.Assembly, "run", "tick", "--owner", WholeTickSandbox.OWNER })
        {
            info.ArgumentList.Add(argument);
        }

        info.ArgumentList.Add("--checkout-dir");
        info.ArgumentList.Add(sandbox.Checkout);

        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Limit);
        using Process process = Process.Start(info) ?? throw new InvalidOperationException("the tool did not start");
        process.StandardInput.Close();

        try
        {
            Task<string> output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            Task<string> error = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);

            return (process.ExitCode, await output, await error);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);

            throw;
        }
    }

    // The lines of a log, each without the one-character mark and space the log puts before it
    private static string[] Lines(string text)
    {
        return
        [
            .. text.Split('\n')
                .Where(static line => line.Length != 0)
                .Select(static line => line.Length > 2 && line[1] == ' ' ? line[2..] : line),
        ];
    }
}
