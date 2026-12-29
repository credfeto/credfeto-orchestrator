using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// What PullRequestRead runs, as the child oneshot's bash ran it: each command by the path it was found at, with its
// arguments (the first its name) and its environment, as bytes
public interface IPullRequestReadTools : ICommandLookup
{
    // "$(command 2>/dev/null)"
    ChildOutput Capture(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    );

    // "printf '%s' input | command > file": the status bash gave the command
    int RunPipedToFile(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> input,
        ReadOnlySpan<byte> file
    );

    // The file's bytes, or null when it cannot be read
    byte[]? ReadAll(ReadOnlySpan<byte> file);

    // sleep <seconds>, in this process; nothing for none
    ValueTask PauseAsync(int seconds, CancellationToken cancellationToken);

    // $(mktemp) with TMPDIR as the environment has it, made in this process: the new file, or null when none could be
    // made
    byte[]? MakeTemporaryFile(IReadOnlyList<ReadOnlyMemory<byte>> environment);

    // rm -f <path>, in this process
    void Remove(ReadOnlySpan<byte> path);

    // A descriptor of this process holding content, which the child opens through /proc/<this pid>/fd, the one the
    // last call gave closed first; -1 when it cannot be made
    int HandBack(ReadOnlySpan<byte> content);
}
