using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// An ISelfTool that runs a command as the test says, recording what it was given
internal sealed class FakeSelfTool : ISelfTool
{
    private readonly Func<IReadOnlyList<string>, SelfToolIo, ValueTask<int>> _run;
    private readonly bool _runs;

    public FakeSelfTool(Func<IReadOnlyList<string>, SelfToolIo, ValueTask<int>> run, bool runs = true)
    {
        this._run = run;
        this._runs = runs;
    }

    public List<IReadOnlyList<string>> Calls { get; } = [];

    public bool Runs(IReadOnlyList<string> arguments)
    {
        return this._runs;
    }

    public ValueTask<int> RunAsync(IReadOnlyList<string> arguments, SelfToolIo io, CancellationToken cancellationToken)
    {
        this.Calls.Add(arguments);

        return this._run(arguments, io);
    }
}
