using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.GitHub.Api;

namespace Credfeto.Orchestrator.GitHub.Tests;

// Answers each GitHub API request with the responses registered for "<METHOD> <path>" (REST) or "GRAPHQL", in turn and
// the last again once they are used up (404 when none is registered), and records each as "<METHOD> <path> <body>"
internal sealed class FakeGitHubApiClient : IGitHubApiClient
{
    private const string GRAPHQL = "GRAPHQL";

    private readonly Dictionary<string, Queue<GitHubApiResponse>> _answers = [with(StringComparer.Ordinal)];

    public List<string> Requests { get; } = [];

    public FakeGitHubApiClient Answer(string request, int status, string body)
    {
        if (!this._answers.TryGetValue(key: request, value: out Queue<GitHubApiResponse>? answers))
        {
            answers = new();
            this._answers[request] = answers;
        }

        answers.Enqueue(new(Status: status, Body: Encoding.UTF8.GetBytes(body)));

        return this;
    }

    public FakeGitHubApiClient GraphQl(string body)
    {
        return this.Answer(request: GRAPHQL, status: 200, body: body);
    }

    public ValueTask<GitHubApiResponse> RestAsync(
        HttpMethod method,
        string path,
        ReadOnlyMemory<byte>? body,
        CancellationToken cancellationToken
    )
    {
        return ValueTask.FromResult(this.Answered(request: method.Method + " " + path, body: body));
    }

    public ValueTask<GitHubApiResponse> GraphQlAsync(ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
    {
        return ValueTask.FromResult(this.Answered(request: GRAPHQL, body: body));
    }

    private GitHubApiResponse Answered(string request, ReadOnlyMemory<byte>? body)
    {
        this.Requests.Add(request + " " + (body is { } sent ? Encoding.UTF8.GetString(sent.Span) : string.Empty));

        if (
            !this._answers.TryGetValue(key: request, value: out Queue<GitHubApiResponse>? answers)
            || answers.Count == 0
        )
        {
            return new(Status: 404, Body: "{\"message\":\"Not Found\"}"u8.ToArray());
        }

        return answers.Count > 1 ? answers.Dequeue() : answers.Peek();
    }
}
