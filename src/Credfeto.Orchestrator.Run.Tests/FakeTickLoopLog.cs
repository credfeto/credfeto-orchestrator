using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// Records each line as "info <message>", "warn <message>", "success <message>" or "die <message>"
internal sealed class FakeTickLoopLog : ITickLog
{
    public List<string> Lines { get; } = [];

    public ValueTask InfoAsync(string message, CancellationToken cancellationToken)
    {
        return this.AddAsync("info " + message);
    }

    public ValueTask WarnAsync(string message, CancellationToken cancellationToken)
    {
        return this.AddAsync("warn " + message);
    }

    public ValueTask SuccessAsync(string message, CancellationToken cancellationToken)
    {
        return this.AddAsync("success " + message);
    }

    public ValueTask DieAsync(string message, CancellationToken cancellationToken)
    {
        return this.AddAsync("die " + message);
    }

    private ValueTask AddAsync(string line)
    {
        this.Lines.Add(line);

        return ValueTask.CompletedTask;
    }
}
