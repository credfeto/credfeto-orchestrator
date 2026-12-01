using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Podman;

public interface IPodmanSessionRunner
{
    // Runs timeout <arguments> (timeout's own options, then podman and its arguments) with /dev/null as its stdin and
    // its stdout and stderr passed straight through, and returns timeout's exit status (128 + n when it ended on signal
    // n). Cancelling sends timeout SIGTERM, which it passes on to podman, and still waits for it to end.
    ValueTask<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken);
}
