using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Git;

public interface IGitWriteRunner
{
    // Runs git -C <repository> <arguments> with its stdout and stderr passed straight through (stderr thrown away when
    // hideErrors is set, as bash's 2> /dev/null does) and returns its exit status
    ValueTask<int> WriteAsync(
        string repository,
        IReadOnlyList<string> arguments,
        bool hideErrors,
        CancellationToken cancellationToken
    );

    // Runs git -C <repository> <arguments> and returns its stdout and exit status, its stderr thrown away: the reads a
    // write needs before it changes anything
    ValueTask<GitResult> ReadAsync(
        string repository,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    );
}
