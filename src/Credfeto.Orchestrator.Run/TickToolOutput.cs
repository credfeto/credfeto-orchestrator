using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What a command ITickTools ran printed on stdout and its exit status
[DebuggerDisplay("Status={Status}")]
public sealed record TickToolOutput(int Status, string Output)
{
    // The output as $(...) keeps it: the trailing newlines removed
    public string Trimmed => this.Output.TrimEnd('\n');
}
