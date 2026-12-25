using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// What PullRequestStandOff runs and checks, as the child oneshot's bash ran it (slice 123 of ~132 of #252): each command
// by the path it was found at, with its arguments (the first its name) and its environment, as bytes
public interface IPullRequestStandOffTools : ICommandLookup
{
    // Whether the child oneshot's stdin, stdout and stderr are the same open files as this process's
    bool SameStandardFiles(int child);

    // Whether the child oneshot has this process's file mode creation mask and cgroup
    bool SameSettings(int child);

    // "$(command < /dev/null)": stdout read, stdin /dev/null, stderr this process's
    ChildOutput ReadFromNull(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    );

    // "$(printf '%s' input | command)": stdin a pipe the input is written to, stdout read, stderr this process's
    ChildOutput ReadFromInput(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> input
    );

    // "$(printf '%s' input | command 2>/dev/null)": stdin a pipe the input is written to, stdout read, stderr /dev/null
    ChildOutput ReadFromInputQuietly(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> input
    );

    // lib/core's warn of the message, on this process's stderr, coloured when it is a terminal ([ -t 2 ])
    void Warn(ReadOnlySpan<byte> message);
}
