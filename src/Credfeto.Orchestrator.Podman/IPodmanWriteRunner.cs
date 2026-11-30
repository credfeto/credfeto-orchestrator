using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Podman;

public interface IPodmanWriteRunner
{
    // Runs podman <arguments> with its stdout and stderr passed straight through (both thrown away when hideOutput is
    // set, as bash's > /dev/null 2>&1 does) and returns its exit status
    ValueTask<int> WriteAsync(IReadOnlyList<string> arguments, bool hideOutput, CancellationToken cancellationToken);
}
