using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.GitHub.Api;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.GitHub.Tests;

// The github-api reads slice 139 of 140 of #252 moved onto the cfwf MCP server, against what the tool printed before
// it: test/fixtures/github-api-mcp-parity.json holds live cases recorded on real pull requests and issues, each with
// what the tool printed and its status when it sent the GraphQL and REST requests itself, and the raw result the
// server's tool answered the same call with. The new runner, given that result, must print the same bytes with the
// same status
public sealed class GitHubApiMcpParityTests : TestBase
{
    private const string RESOURCE_NAME = "github-api-mcp-parity.json";

    public static async Task<TheoryData<int, string>> CasesAsync()
    {
        using JsonDocument document = await LoadAsync(global::System.Threading.CancellationToken.None);
        TheoryData<int, string> cases = [];
        int index = 0;

        foreach (JsonElement item in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            cases.Add(p1: index, p2: item.GetProperty("name").GetString() ?? string.Empty);
            ++index;
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(CasesAsync))]
    public async Task TheMcpAnswerPrintsWhatTheOldRequestsPrintedAsync(int index, string name)
    {
        using JsonDocument document = await LoadAsync(this.CancellationToken());
        JsonElement item = document.RootElement.GetProperty("cases")[index];
        Assert.Equal(expected: name, actual: item.GetProperty("name").GetString());
        string tool = item.GetProperty("tool").GetString() ?? string.Empty;
        int expectedStatus = item.GetProperty("status").GetInt32();
        ScriptedMcpToolCaller mcp = new();

        // A call GitHub refused was a tool error on the server too: it has no result
        if (expectedStatus == 0)
        {
            _ = mcp.Answer(tool: tool, result: item.GetProperty("mcp").GetString() ?? string.Empty);
        }

        string[] args =
        [
            .. item.GetProperty("args").EnumerateArray().Select(static arg => arg.GetString() ?? string.Empty),
        ];
        (int status, string output) = await this.RunAsync(mcp: mcp, args: args);

        Assert.Equal(expected: expectedStatus, actual: status);
        Assert.Equal(expected: item.GetProperty("expected").GetString(), actual: output);
        Assert.Equal(expected: tool, actual: Assert.Single(mcp.Calls).Split(' ')[0]);
    }

    private async Task<(int Status, string Output)> RunAsync(ScriptedMcpToolCaller mcp, IReadOnlyList<string> args)
    {
        await using MemoryStream stdout = new();
        await using StringWriter stderr = new();

        int status = await new GitHubApiCommandRunner(mcp: mcp).RunAsync(
            args: [GitHubApiCommandParser.Verb, .. args],
            output: stdout,
            error: stderr,
            cancellationToken: this.CancellationToken()
        );

        return (status, Encoding.UTF8.GetString(stdout.ToArray()));
    }

    private static async Task<JsonDocument> LoadAsync(CancellationToken cancellationToken)
    {
        await using Stream stream = typeof(GitHubApiMcpParityTests).Assembly.GetManifestResourceStream(RESOURCE_NAME)
            ?? throw new InvalidOperationException("Missing embedded resource " + RESOURCE_NAME);

        return await JsonDocument.ParseAsync(utf8Json: stream, cancellationToken: cancellationToken);
    }
}
