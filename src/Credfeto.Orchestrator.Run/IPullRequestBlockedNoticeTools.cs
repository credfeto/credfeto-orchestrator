using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// What PullRequestBlockedNotice runs and checks, as the child oneshot's bash ran it (slice 122 of ~128 of #252): each
// command by the path it was found at, with its arguments (the first its name) and its environment, as bytes
public interface IPullRequestBlockedNoticeTools : ICommandLookup
{
    // Whether the child oneshot's stdin, stdout and stderr are the same open files as this process's
    bool SameStandardFiles(int child);

    // Whether the child oneshot has this process's file mode creation mask and cgroup
    bool SameSettings(int child);

    // "$(command 2>/dev/null)": stdout read, stdin this process's, stderr /dev/null
    ChildOutput Capture(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    );

    // "$(command <<< text 2>/dev/null)": stdin the here-string holding the text and its newline, as bash makes it,
    // stdout read, stderr /dev/null
    ChildOutput ReadHereString(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> text
    );

    // "$(printf '%s' input | command 2>/dev/null)": stdin a pipe the input is written to, stdout read, stderr /dev/null
    ChildOutput ReadFromInput(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> input
    );

    // ReadFromInput in a process substitution, an asynchronous list: started with SIGINT and SIGQUIT ignored
    ChildOutput ReadFromInputAsynchronously(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlyMemory<byte> input
    );

    // "$(command < /dev/null)": stdout read, stdin /dev/null, stderr this process's
    ChildOutput ReadFromNull(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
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

    // Whether anything is at path, a link not followed
    bool Exists(ReadOnlySpan<byte> path);

    // Whether path is a directory, following links, this process may create a file in
    bool IsWritableDirectory(ReadOnlySpan<byte> path);

    // printf '%s\n' "blocked" > path, its errors ignored: opened write-only, created with mode 0666 less the umask,
    // truncated
    void WriteMarker(ReadOnlySpan<byte> path);

    // mkdir -p <directory> 2>/dev/null || true, in this process
    void MakeDirectoryParents(ReadOnlySpan<byte> directory);

    // lib/core's warn of the message, on this process's stderr, coloured when it is a terminal ([ -t 2 ])
    void Warn(ReadOnlySpan<byte> message);
}
