using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// The tool's own commands run in this process (slice 133 of 142 of #252) where the tick ran the tool as a child: Runs
// says whether a command can be (one that starts no process of its own), RunAsync runs it with the standard files and
// the environment the child would have had, and answers the status it would have exited with
public interface ISelfTool
{
    bool Runs(IReadOnlyList<string> arguments);

    ValueTask<int> RunAsync(IReadOnlyList<string> arguments, SelfToolIo io, CancellationToken cancellationToken);
}
