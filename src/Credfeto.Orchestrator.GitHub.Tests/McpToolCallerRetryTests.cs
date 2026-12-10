using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.GitHub.Tests;

// A read that could not reach the cfwf MCP server is made again; one the server answered, even with an error, is not
public sealed class McpToolCallerRetryTests : TestBase
{
    private const string INITIALIZE = "initialize";
    private const string TOOLS_CALL = "tools/call";
    private const string RESULT = "{\"pullRequests\":[]}";

    private static readonly McpCallPolicy NoWait = new(
        Attempts: 3,
        RetryDelay: TimeSpan.Zero,
        InitializationTimeout: TimeSpan.FromSeconds(30)
    );

    private static readonly Dictionary<string, JsonElement> PrListArguments = new(StringComparer.Ordinal)
    {
        ["repo"] = McpArgument.Of("org/repo"),
    };

    [Fact]
    public async Task AConnectionThatFailsOnceIsMadeAgainAsync()
    {
        int failures = 1;
        using FakeMcpServerHandler server = new(Answered)
        {
            Interrupt = (method, _) =>
                StringComparer.Ordinal.Equals(x: method, y: INITIALIZE) && Interlocked.Decrement(ref failures) >= 0
                    ? throw Unreachable()
                    : Task.FromResult<HttpResponseMessage?>(null),
        };

        string text = await CallAsync(server: server, policy: NoWait, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: RESULT, actual: text);
        Assert.Equal(expected: 2, actual: server.Count(INITIALIZE));
        Assert.Equal(expected: 1, actual: server.Count(TOOLS_CALL));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    public async Task AGatewayStatusOnTheInitialisationIsAskedAgainAsync(HttpStatusCode status)
    {
        int failures = 2;
        using FakeMcpServerHandler server = new(Answered)
        {
            Interrupt = (method, _) =>
                Task.FromResult(
                    StringComparer.Ordinal.Equals(x: method, y: INITIALIZE) && Interlocked.Decrement(ref failures) >= 0
                        ? new HttpResponseMessage(status)
                        : null
                ),
        };

        string text = await CallAsync(server: server, policy: NoWait, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: RESULT, actual: text);
        Assert.Equal(expected: 3, actual: server.Count(INITIALIZE));
    }

    [Fact]
    public async Task AnInitialisationTheServerNeverAnswersIsMadeAgainAsync()
    {
        int hangs = 1;
        using FakeMcpServerHandler server = new(Answered)
        {
            Interrupt = async (method, cancellationToken) =>
            {
                if (StringComparer.Ordinal.Equals(x: method, y: INITIALIZE) && Interlocked.Decrement(ref hangs) >= 0)
                {
                    await Task.Delay(delay: Timeout.InfiniteTimeSpan, cancellationToken: cancellationToken);
                }

                return null;
            },
        };

        string text = await CallAsync(
            server: server,
            policy: NoWait with
            {
                InitializationTimeout = TimeSpan.FromMilliseconds(200),
            },
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: RESULT, actual: text);
        Assert.Equal(expected: 2, actual: server.Count(INITIALIZE));
    }

    [Fact]
    public async Task AToolCallWhoseConnectionFailsIsMadeAgainAsync()
    {
        int failures = 1;
        using FakeMcpServerHandler server = new(Answered)
        {
            Interrupt = (method, _) =>
                StringComparer.Ordinal.Equals(x: method, y: TOOLS_CALL) && Interlocked.Decrement(ref failures) >= 0
                    ? throw Unreachable()
                    : Task.FromResult<HttpResponseMessage?>(null),
        };

        string text = await CallAsync(server: server, policy: NoWait, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: RESULT, actual: text);
        Assert.Equal(expected: 2, actual: server.Count(TOOLS_CALL));
    }

    [Fact]
    public async Task AServerThatStaysUnreachableFailsTheReadAfterEveryAttemptAsync()
    {
        using FakeMcpServerHandler server = new(Answered) { Interrupt = static (_, _) => throw Unreachable() };

        GitHubReadException exception = await Assert.ThrowsAsync<GitHubReadException>(() =>
            CallAsync(server: server, policy: NoWait, cancellationToken: this.CancellationToken())
        );

        Assert.StartsWith(
            expectedStartString: "the cfwf MCP server could not be asked for pr_list: ",
            actualString: exception.Message,
            comparisonType: StringComparison.Ordinal
        );
        Assert.EndsWith(
            expectedEndString: " (after 3 attempts)",
            actualString: exception.Message,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(expected: 3, actual: Posts(server));
    }

    [Fact]
    public async Task ThePolicysAttemptsAreTheMostMadeAsync()
    {
        using FakeMcpServerHandler server = new(Answered) { Interrupt = static (_, _) => throw Unreachable() };

        GitHubReadException exception = await Assert.ThrowsAsync<GitHubReadException>(() =>
            CallAsync(server: server, policy: NoWait with { Attempts = 1 }, cancellationToken: this.CancellationToken())
        );

        Assert.DoesNotContain(
            expectedSubstring: "attempts",
            actualString: exception.Message,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(expected: 1, actual: Posts(server));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task AStatusTheServerChoseIsNotAskedAgainAsync(HttpStatusCode status)
    {
        using FakeMcpServerHandler server = new(toolsCallResponse: Answered, initializeStatus: status);

        await Assert.ThrowsAsync<GitHubReadException>(() =>
            CallAsync(server: server, policy: NoWait, cancellationToken: this.CancellationToken())
        );

        Assert.Equal(expected: 1, actual: server.Count(INITIALIZE));
    }

    [Fact]
    public async Task AToolErrorIsNotAskedAgainAsync()
    {
        using FakeMcpServerHandler server = new(static id =>
            "{\"jsonrpc\":\"2.0\",\"id\":"
            + id
            + ",\"result\":{\"content\":[{\"type\":\"text\",\"text\":\"not found\"}],\"isError\":true}}"
        );

        await Assert.ThrowsAsync<GitHubReadException>(() =>
            CallAsync(server: server, policy: NoWait, cancellationToken: this.CancellationToken())
        );

        Assert.Equal(expected: 1, actual: server.Count(TOOLS_CALL));
    }

    [Fact]
    public async Task AProtocolErrorIsNotAskedAgainAsync()
    {
        using FakeMcpServerHandler server = new(static id =>
            "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"error\":{\"code\":-32602,\"message\":\"Unknown tool\"}}"
        );

        await Assert.ThrowsAsync<GitHubReadException>(() =>
            CallAsync(server: server, policy: NoWait, cancellationToken: this.CancellationToken())
        );

        Assert.Equal(expected: 1, actual: server.Count(TOOLS_CALL));
    }

    [Fact]
    public async Task AToolCallThatTimesOutIsNotAskedAgainAsync()
    {
        using FakeMcpServerHandler server = new(static _ => throw new TaskCanceledException("timed out"));

        await Assert.ThrowsAsync<GitHubReadException>(() =>
            CallAsync(server: server, policy: NoWait, cancellationToken: this.CancellationToken())
        );

        Assert.Equal(expected: 1, actual: server.Count(TOOLS_CALL));
    }

    [Fact]
    public async Task ACancelledRunStopsWaitingToRetryAsync()
    {
        using CancellationTokenSource cancelled = new();
        using FakeMcpServerHandler server = new(Answered)
        {
            Interrupt = async (_, _) =>
            {
                await cancelled.CancelAsync();

                throw Unreachable();
            },
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CallAsync(
                server: server,
                policy: NoWait with
                {
                    RetryDelay = TimeSpan.FromHours(1),
                },
                cancellationToken: cancelled.Token
            )
        );

        Assert.Equal(expected: 1, actual: Posts(server));
    }

    [Fact]
    public async Task TheToolListIsAskedAgainWhenTheConnectionFailsAsync()
    {
        int failures = 1;
        using FakeMcpServerHandler server = new(toolsCallResponse: Answered, tools: ["pr_view"])
        {
            Interrupt = (method, _) =>
                StringComparer.Ordinal.Equals(x: method, y: INITIALIZE) && Interlocked.Decrement(ref failures) >= 0
                    ? throw Unreachable()
                    : Task.FromResult<HttpResponseMessage?>(null),
        };
        using HttpClient httpClient = new(handler: server, disposeHandler: false);
        McpToolCaller caller = new(httpClient: httpClient, settings: Settings, policy: NoWait);

        IReadOnlyList<string> tools = await caller.ListToolsAsync(this.CancellationToken());

        Assert.Equal(expected: ["pr_view"], actual: tools, comparer: StringComparer.Ordinal);
        Assert.Equal(expected: 2, actual: server.Count(INITIALIZE));
    }

    [Fact]
    public void TheDefaultPolicyTriesThreeTimesWithinBoundedWaits()
    {
        Assert.Equal(expected: 3, actual: McpCallPolicy.Default.Attempts);
        Assert.Equal(expected: TimeSpan.FromSeconds(1), actual: McpCallPolicy.Default.RetryDelay);
        Assert.Equal(expected: TimeSpan.FromSeconds(30), actual: McpCallPolicy.Default.InitializationTimeout);
    }

    // Each attempt at an unreachable server ends at its first POST
    private static int Posts(FakeMcpServerHandler server)
    {
        return server.Requests.Count(request => request.Method == HttpMethod.Post);
    }

    private static CfwfMcpSettings Settings()
    {
        return new(endpoint: new("https://mcp.example.test/mcp"), token: "tok-123");
    }

    private static HttpRequestException Unreachable()
    {
        return new(
            message: "Connection refused (mcp.example.test:443)",
            inner: new SocketException((int)SocketError.ConnectionRefused)
        );
    }

    private static string Answered(string id)
    {
        return "{\"jsonrpc\":\"2.0\",\"id\":"
            + id
            + ",\"result\":{\"content\":[{\"type\":\"text\",\"text\":"
            + JsonSerializer.Serialize(value: RESULT, jsonTypeInfo: TestJsonContext.Default.String)
            + "}],\"isError\":false}}";
    }

    private static async Task<string> CallAsync(
        FakeMcpServerHandler server,
        McpCallPolicy policy,
        CancellationToken cancellationToken
    )
    {
        using HttpClient httpClient = new(handler: server, disposeHandler: false);
        McpToolCaller caller = new(httpClient: httpClient, settings: Settings, policy: policy);

        return await caller.CallAsync(
            tool: "pr_list",
            arguments: PrListArguments,
            cancellationToken: cancellationToken
        );
    }
}
