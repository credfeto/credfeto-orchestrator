using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// Answers the start-up checks' commands from tables and records each call, "config <args>", "git <dir> <args>" or
// "stop <socket> <user>"
internal sealed class FakeStartUpTools : IStartUpTools
{
    public ToolAnswer RequiredTools { get; init; } = new(Status: 0, Output: ReadOnlyMemory<byte>.Empty);

    public ToolAnswer Env { get; init; } = new(Status: 0, Output: ReadOnlyMemory<byte>.Empty);

    public Dictionary<string, ToolAnswer> Git { get; } = [with(StringComparer.Ordinal)];

    public int StopStatus { get; init; }

    public List<string> Calls { get; } = [];

    public ValueTask<ToolAnswer> ConfigAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        this.Calls.Add(string.Join(separator: ' ', values: arguments));

        return ValueTask.FromResult(
            StringComparer.Ordinal.Equals(x: arguments[1], y: "env") ? this.Env : this.RequiredTools
        );
    }

    public ValueTask<ToolAnswer> GitAsync(
        string repository,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        this.Calls.Add("git " + repository + " " + string.Join(separator: ' ', values: arguments));

        return ValueTask.FromResult(
            this.Git.TryGetValue(key: repository, out ToolAnswer? answer)
                ? answer
                : new(Status: 128, Output: ReadOnlyMemory<byte>.Empty)
        );
    }

    public ValueTask<int> StopSshAgentAsync(string socket, string user, CancellationToken cancellationToken)
    {
        this.Calls.Add("stop " + socket + " " + user);

        return ValueTask.FromResult(this.StopStatus);
    }

    public static ToolAnswer Answer(int status, string output)
    {
        return new(Status: status, Output: Encoding.UTF8.GetBytes(output));
    }
}
