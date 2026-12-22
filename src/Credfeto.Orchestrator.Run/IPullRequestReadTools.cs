using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// What PullRequestRead runs, as the child oneshot's bash ran it: each command by the path it was found at, with its
// arguments (the first its name) and its environment, as bytes
public interface IPullRequestReadTools
{
    // Whether this process works in the same directory as the child oneshot (pid), so the commands run where bash ran
    // them
    bool SameWorkingDirectory(int child);

    // The path bash runs name from, searching directories as it does, or null when it finds none
    byte[]? Find(IReadOnlyList<string> directories, string name);

    // Whether bash could run a command named by a path (one holding a "/"): an executable file
    bool CanRun(ReadOnlySpan<byte> path);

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
