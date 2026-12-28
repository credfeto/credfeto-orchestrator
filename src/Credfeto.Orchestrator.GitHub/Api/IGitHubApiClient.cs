using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.GitHub.Api;

// One GitHub API request: the REST path under the API root, or the GraphQL endpoint (GraphQlAsync), with an optional
// JSON body. Any answer, a failure status included, is returned; GitHubApiException when no answer came back
public interface IGitHubApiClient
{
    ValueTask<GitHubApiResponse> RestAsync(
        HttpMethod method,
        string path,
        ReadOnlyMemory<byte>? body,
        CancellationToken cancellationToken
    );

    ValueTask<GitHubApiResponse> GraphQlAsync(ReadOnlyMemory<byte> body, CancellationToken cancellationToken);
}
