using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Podman.Tests;

// Records each podman write it is asked for (its arguments joined by spaces, then " (hidden)" when its output is
// hidden) and returns Status, or throws Failure when set, as PodmanProcessRunner throws when podman cannot be started
internal sealed class FakePodmanWriteRunner : IPodmanWriteRunner
{
    private readonly List<string> _ran = [];

    public IReadOnlyList<string> Ran => this._ran;

    public int Status { get; init; }

    public Exception? Failure { get; init; }

    public ValueTask<int> WriteAsync(
        IReadOnlyList<string> arguments,
        bool hideOutput,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        string command = string.Join(separator: ' ', values: arguments);
        this._ran.Add(hideOutput ? command + " (hidden)" : command);

        return this.Failure is null ? ValueTask.FromResult(this.Status) : ValueTask.FromException<int>(this.Failure);
    }
}
