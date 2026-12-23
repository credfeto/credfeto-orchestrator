using System;
using System.Collections.Generic;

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

    // "$(command)"
    ChildOutput CaptureAsIs(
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

    // A command with no redirection
    int RunAsIs(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    );

    // A descriptor of this process holding content, which the child opens through /proc/<this pid>/fd, the one the
    // last call gave closed first; -1 when it cannot be made
    int HandBack(ReadOnlySpan<byte> content);
}
