using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Podman.Tests;

// Records the timeout arguments of each run it is asked for and returns Status, or throws Failure when set, as
// InProcessTimeoutRunner throws when the run cannot be set up or waited for
internal sealed class FakePodmanSessionRunner : IPodmanSessionRunner
{
    private readonly List<IReadOnlyList<string>> _ran = [];

    public IReadOnlyList<IReadOnlyList<string>> Ran => this._ran;

    public int Status { get; init; }

    public Exception? Failure { get; init; }

    public ValueTask<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        this._ran.Add(arguments);

        return this.Failure is null ? ValueTask.FromResult(this.Status) : ValueTask.FromException<int>(this.Failure);
    }
}
