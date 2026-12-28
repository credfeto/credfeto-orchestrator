using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.GitHub.Api;

// The GitHub REST and GraphQL calls the tool makes where the cfwf MCP server has no tool for them, sent as gh sent
// them: the token in an Authorization "token" header, JSON in and out. The token is never logged or put in a message
public sealed class GitHubApiClient : IGitHubApiClient
{
    private static readonly MediaTypeWithQualityHeaderValue Json = new("application/json");

    private static readonly ProductInfoHeaderValue Agent = new(
        productName: "credfeto-orchestrator",
        productVersion: "1"
    );

    private readonly HttpClient _httpClient;
    private readonly Func<GitHubApiSettings> _settings;

    public GitHubApiClient(HttpClient httpClient, Func<GitHubApiSettings> settings)
    {
        this._httpClient = httpClient;
        this._settings = settings;
    }

    public ValueTask<GitHubApiResponse> RestAsync(
        HttpMethod method,
        string path,
        ReadOnlyMemory<byte>? body,
        CancellationToken cancellationToken
    )
    {
        GitHubApiSettings settings = this._settings();

        return this.SendAsync(
            settings: settings,
            method: method,
            uri: new(baseUri: settings.Rest, relativeUri: path),
            body: body,
            cancellationToken: cancellationToken
        );
    }

    public ValueTask<GitHubApiResponse> GraphQlAsync(ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
    {
        GitHubApiSettings settings = this._settings();

        return this.SendAsync(
            settings: settings,
            method: HttpMethod.Post,
            uri: settings.GraphQl,
            body: body,
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<GitHubApiResponse> SendAsync(
        GitHubApiSettings settings,
        HttpMethod method,
        Uri uri,
        ReadOnlyMemory<byte>? body,
        CancellationToken cancellationToken
    )
    {
        using HttpRequestMessage request = new(method: method, requestUri: uri);
        request.Headers.Authorization = new(scheme: "token", parameter: settings.Token);
        request.Headers.Accept.Add(Json);
        request.Headers.UserAgent.Add(Agent);

        if (body is { } content)
        {
            request.Content = new ReadOnlyMemoryContent(content);
            request.Content.Headers.ContentType = new("application/json") { CharSet = "utf-8" };
        }

        try
        {
            using HttpResponseMessage response = await this._httpClient.SendAsync(
                request: request,
                cancellationToken: cancellationToken
            );
            byte[] answer = await response.Content.ReadAsByteArrayAsync(cancellationToken);

            return new(Status: (int)response.StatusCode, Body: answer);
        }
        catch (HttpRequestException exception)
        {
            throw new GitHubApiException(
                message: "GitHub could not be reached: " + exception.Message,
                innerException: exception
            );
        }
        catch (TaskCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new GitHubApiException(message: "GitHub did not answer in time", innerException: exception);
        }
    }
}
