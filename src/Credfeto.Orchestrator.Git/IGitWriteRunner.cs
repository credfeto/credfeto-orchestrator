using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Git;

public interface IGitWriteRunner
{
    // Runs git -C <repository> <arguments> (git <arguments> when repository is null, as for a clone) with its stdout
    // and stderr passed straight through (stdout thrown away when hideOutput is set, as bash's > /dev/null does, and
    // stderr when hideErrors is, as 2> /dev/null does) and returns its exit status
    ValueTask<int> WriteAsync(
        string? repository,
        IReadOnlyList<string> arguments,
        bool hideOutput,
        bool hideErrors,
        CancellationToken cancellationToken
    );

    // Runs git -C <repository> <arguments> (git <arguments> when repository is null) and returns its stdout and exit
    // status, its stderr thrown away: the reads a write needs before it changes anything
    ValueTask<GitResult> ReadAsync(
        string? repository,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    );
}
