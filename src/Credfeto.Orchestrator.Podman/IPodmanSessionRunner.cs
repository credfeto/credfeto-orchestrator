using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Podman;

public interface IPodmanSessionRunner
{
    // Runs <arguments> as timeout <arguments> ran them (timeout's own options, then podman and its arguments) with
    // /dev/null as podman's stdin and its stdout and stderr passed straight through, and returns the status timeout
    // exited with (128 + n when it ended on signal n). Cancelling is timeout being sent SIGTERM: podman's group gets it
    // and the grace starts, and the run is still waited for.
    ValueTask<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken);
}
