using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Git;

public interface IGitRunner
{
    // Runs git -C <repository> <arguments> and returns its stdout and exit status; git's stderr is not captured
    ValueTask<GitResult> RunAsync(
        string repository,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    );

    // The same with input written to git's stdin (then closed), for a value an argument cannot carry: .NET passes
    // arguments as UTF-8 text, so a ref name that is not UTF-8 goes to git rev-list --stdin instead
    ValueTask<GitResult> RunWithInputAsync(
        string repository,
        IReadOnlyList<string> arguments,
        ReadOnlyMemory<byte> input,
        CancellationToken cancellationToken
    );
}
