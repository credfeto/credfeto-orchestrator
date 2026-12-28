using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.GitHub.Tests;

// Answers every tool call with a fixed result, or fails it with a fixed message, and records the last call, with each
// string argument as its text and any other as its JSON. Given views, a pr_view call is answered with the view of its
// pull request instead, and fails for one with none
internal sealed class FakeMcpToolCaller : IMcpToolCaller
{
    private readonly string? _error;
    private readonly string? _result;
    private readonly List<string> _viewed = [];
    private readonly IReadOnlyDictionary<string, string>? _views;

    public FakeMcpToolCaller(string? result, string? error, IReadOnlyDictionary<string, string>? views = null)
    {
        this._result = result;
        this._error = error;
        this._views = views;
    }

    public string? Tool { get; private set; }

    public IReadOnlyList<string> Viewed => this._viewed;

    public IReadOnlyDictionary<string, string>? Arguments { get; private set; }

    public ValueTask<string> CallAsync(
        string tool,
        IReadOnlyDictionary<string, JsonElement> arguments,
        CancellationToken cancellationToken
    )
    {
        this.Tool = tool;
        this.Arguments = arguments.ToDictionary(
            keySelector: argument => argument.Key,
            elementSelector: argument =>
                argument.Value.ValueKind == JsonValueKind.String
                    ? argument.Value.GetString() ?? string.Empty
                    : argument.Value.GetRawText(),
            comparer: StringComparer.Ordinal
        );

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<string>(cancellationToken);
        }

        if (this._views is not null && StringComparer.Ordinal.Equals(x: tool, y: "pr_view"))
        {
            string pullRequest = this.Arguments["pr"];
            this._viewed.Add(pullRequest);

            return this._views.TryGetValue(key: pullRequest, value: out string? view)
                ? ValueTask.FromResult(view)
                : ValueTask.FromException<string>(new GitHubReadException("no view of " + pullRequest));
        }

        return this._error is null
            ? ValueTask.FromResult(this._result ?? string.Empty)
            : ValueTask.FromException<string>(new GitHubReadException(this._error));
    }
}
