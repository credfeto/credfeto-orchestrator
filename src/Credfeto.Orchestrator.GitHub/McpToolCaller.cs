using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Credfeto.Orchestrator.GitHub;

// One MCP session per call, over Streamable HTTP, with the Authorization header the agent's cfwf-mcp-headers helper
// sends. A call that could not reach the server (no connection, a gateway error, no answer to the initialisation) is
// made again, up to the policy's attempts; a tool error, a refusal or a malformed answer is not
public sealed class McpToolCaller : IMcpToolCaller
{
    private readonly McpClientOptions _clientOptions;
    private readonly HttpClient _httpClient;
    private readonly McpCallPolicy _policy;
    private readonly Func<CfwfMcpSettings> _settings;

    public McpToolCaller(HttpClient httpClient, Func<CfwfMcpSettings> settings)
        : this(httpClient: httpClient, settings: settings, policy: McpCallPolicy.Default) { }

    public McpToolCaller(HttpClient httpClient, Func<CfwfMcpSettings> settings, McpCallPolicy policy)
    {
        this._httpClient = httpClient;
        this._settings = settings;
        this._policy = policy;
        this._clientOptions = new()
        {
            ClientInfo = new() { Name = "credfeto-orchestrator", Version = "1.0.0" },
            InitializationTimeout = policy.InitializationTimeout,
        };
    }

    public async ValueTask<string> CallAsync(
        string tool,
        IReadOnlyDictionary<string, JsonElement> arguments,
        CancellationToken cancellationToken
    )
    {
        CallToolResult result = await this.WithSessionAsync(
            use: (client, token) =>
                client.CallToolAsync(
                    requestParams: new() { Name = tool, Arguments = Arguments(arguments) },
                    cancellationToken: token
                ),
            failure: $"the cfwf MCP server could not be asked for {tool}",
            cancellationToken: cancellationToken
        );

        return Text(tool: tool, result: result);
    }

    public async ValueTask<IReadOnlyList<string>> ListToolsAsync(CancellationToken cancellationToken)
    {
        IList<McpClientTool> tools = await this.WithSessionAsync(
            use: static (client, token) => client.ListToolsAsync(cancellationToken: token),
            failure: "the cfwf MCP server's tools could not be listed",
            cancellationToken: cancellationToken
        );

        return [.. tools.Select(tool => tool.Name)];
    }

    private async ValueTask<T> WithSessionAsync<T>(
        Func<McpClient, CancellationToken, ValueTask<T>> use,
        string failure,
        CancellationToken cancellationToken
    )
    {
        CfwfMcpSettings settings = this._settings();
        int attempts = Math.Max(val1: 1, val2: this._policy.Attempts);

        for (int attempt = 1; attempt <= attempts; ++attempt)
        {
            bool sessionOpen = false;

            try
            {
                await using HttpClientTransport transport = new(
                    transportOptions: TransportOptions(settings),
                    httpClient: this._httpClient,
                    loggerFactory: null,
                    ownsHttpClient: false
                );
                await using McpClient client = await McpClient.CreateAsync(
                    clientTransport: transport,
                    clientOptions: this._clientOptions,
                    loggerFactory: null,
                    cancellationToken: cancellationToken
                );
                sessionOpen = true;

                return await use(arg1: client, arg2: cancellationToken);
            }
            catch (Exception exception) when (IsCallFailure(exception: exception, cancellationToken: cancellationToken))
            {
                if (attempt == attempts || !IsUnreachable(exception: exception, sessionOpen: sessionOpen))
                {
                    throw new GitHubReadException(
                        message: $"{failure}: {exception.Message}"
                            + (attempt > 1 ? $" (after {attempt} attempts)" : ""),
                        innerException: exception
                    );
                }
            }

            await Task.Delay(delay: this._policy.RetryDelay * attempt, cancellationToken: cancellationToken);
        }

        // The last attempt either returns or throws
        throw new UnreachableException();
    }

    // A cancelled run is left to propagate; an HTTP timeout is a failed read
    private static bool IsCallFailure(Exception exception, CancellationToken cancellationToken)
    {
        return exception switch
        {
            OperationCanceledException => !cancellationToken.IsCancellationRequested,
            McpException or HttpRequestException or IOException or JsonException or TimeoutException => true,
            _ => false,
        };
    }

    // Whether the failure says the server could not be reached, so asking again may work. Until the session is open
    // that is anything but a status the server chose to answer with (the initialisation timing out included); once
    // it is open, only a lost or refused connection or a gateway status, never HttpClient's own timeout (the server
    // was reached but is slow) or the server's own error
    private static bool IsUnreachable(Exception exception, bool sessionOpen)
    {
        HttpRequestException? http = Find<HttpRequestException>(exception);

        if (http?.StatusCode is { } status)
        {
            return IsGatewayStatus(status);
        }

        if (!sessionOpen)
        {
            return true;
        }

        return exception is not OperationCanceledException
            && (
                http is not null
                || Find<SocketException>(exception) is not null
                || Find<IOException>(exception) is not null
            );
    }

    private static bool IsGatewayStatus(HttpStatusCode status)
    {
        return status
            is HttpStatusCode.RequestTimeout
                or HttpStatusCode.TooManyRequests
                or HttpStatusCode.BadGateway
                or HttpStatusCode.ServiceUnavailable
                or HttpStatusCode.GatewayTimeout;
    }

    private static TException? Find<TException>(Exception exception)
        where TException : Exception
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is TException found)
            {
                return found;
            }
        }

        return null;
    }

    private static HttpClientTransportOptions TransportOptions(CfwfMcpSettings settings)
    {
        return new()
        {
            Endpoint = settings.Endpoint,
            Name = "cfwf",
            TransportMode = HttpTransportMode.StreamableHttp,
            AdditionalHeaders = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Authorization"] = "Bearer " + settings.Token,
            },
        };
    }

    private static Dictionary<string, JsonElement> Arguments(IReadOnlyDictionary<string, JsonElement> arguments)
    {
        return arguments.ToDictionary(
            keySelector: argument => argument.Key,
            elementSelector: argument => argument.Value,
            comparer: StringComparer.Ordinal
        );
    }

    // The server's tool errors are fixed text that never echoes upstream detail, so the message is passed on
    private static string Text(string tool, CallToolResult result)
    {
        string? text = result.Content.OfType<TextContentBlock>().Select(block => block.Text).FirstOrDefault();

        if (result.IsError == true)
        {
            throw new GitHubReadException($"the cfwf MCP server's {tool} failed: {text ?? "no message"}");
        }

        return text ?? throw new GitHubReadException($"the cfwf MCP server's {tool} returned no text result");
    }
}
