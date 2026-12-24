using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// What PullRequestBlockedSide runs and checks, as the child oneshot's bash ran it (slice 121 of ~128 of #252): each
// command by the path it was found at, with its arguments (the first its name) and its environment, as bytes
public interface IPullRequestBlockedSideTools : ICommandLookup
{
    // Whether the child oneshot's stdin, stdout and stderr are the same open files as this process's
    bool SameStandardFiles(int child);

    // Whether the child oneshot has this process's file mode creation mask and cgroup
    bool SameSettings(int child);

    // "$(printf '%s' input | command 2>/dev/null)": stdin a pipe the input is written to, stdout read, stderr /dev/null
    ChildOutput ReadFromInput(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> input
    );

    // "$(command < /dev/null 2> /dev/null)": stdout read, stdin and stderr /dev/null
    ChildOutput ReadQuietly(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    );

    // "$(command < /dev/null)": stdout read, stdin /dev/null, stderr this process's
    ChildOutput ReadFromNull(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    );

    // "command < /dev/null": stdout and stderr this process's
    int RunFromNull(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    );

    // "$(command <<EOF ... EOF)": stdin the here-document holding the body, as bash makes it, stdout read, stderr this
    // process's
    ChildOutput ReadHereDocument(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> body
    );

    // "command 2>/dev/null" (discardOutput false) or "command >/dev/null 2>&1" (true): stdin this process's
    int Run(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        bool discardOutput
    );

    // bash's [ -f path ]: a regular file, following links
    bool IsRegularFile(ReadOnlySpan<byte> path);

    // lib/core's info of the message, on this process's stdout, coloured when it is a terminal ([ -t 1 ])
    void Info(ReadOnlySpan<byte> message);

    // lib/core's warn of the message, on this process's stderr, coloured when it is a terminal ([ -t 2 ])
    void Warn(ReadOnlySpan<byte> message);
}
