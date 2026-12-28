using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.GitHub.Tests;

// Answers each MCP tool call with the result registered for its tool (a GitHubReadException for one with none) and
// records each as "<tool> <name>=<value>..." in the arguments' order, a string argument as its text and any other as
// its JSON
internal sealed class ScriptedMcpToolCaller : IMcpToolCaller
{
    private readonly Dictionary<string, string> _results = [with(StringComparer.Ordinal)];

    public List<string> Calls { get; } = [];

    public ScriptedMcpToolCaller Answer(string tool, string result)
    {
        this._results[tool] = result;

        return this;
    }

    public ValueTask<string> CallAsync(
        string tool,
        IReadOnlyDictionary<string, JsonElement> arguments,
        CancellationToken cancellationToken
    )
    {
        IEnumerable<string> texts = arguments.Select(static argument =>
            argument.Key
            + "="
            + (
                argument.Value.ValueKind == JsonValueKind.String
                    ? argument.Value.GetString()
                    : argument.Value.GetRawText()
            )
        );
        this.Calls.Add(string.Join(separator: ' ', values: [tool, .. texts]));

        return this._results.TryGetValue(key: tool, value: out string? result)
            ? ValueTask.FromResult(result)
            : ValueTask.FromException<string>(new GitHubReadException("no answer for " + tool));
    }
}
