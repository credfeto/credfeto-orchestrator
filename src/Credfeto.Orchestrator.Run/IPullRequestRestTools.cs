using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// What PullRequestRest runs and checks, as the child oneshot's bash ran it (slice 124 of ~128 of #252): each command by
// the path it was found at, with its arguments (the first its name), its environment and its standard files as bash set
// them up, as bytes; the files bash's own redirections and tests read and write; and lib/core's info and warn lines
public interface IPullRequestRestTools : ICommandLookup
{
    // Whether the child oneshot's stdin, stdout and stderr are the same open files as this process's
    bool SameStandardFiles(int child);

    // Whether the child oneshot has this process's file mode creation mask and cgroup
    bool SameSettings(int child);

    // The command with the standard files io describes (ChildProcess.Shell)
    ChildOutput Shell(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ShellIo io
    );

    // "left 2>/dev/null | right" (ChildProcess.Pipeline): right's status; a null left is a command bash did not find
    int Pipeline(
        ReadOnlyMemory<byte>? left,
        IReadOnlyList<ReadOnlyMemory<byte>> leftArguments,
        IReadOnlyList<ReadOnlyMemory<byte>> leftEnvironment,
        ReadOnlySpan<byte> right,
        IReadOnlyList<ReadOnlyMemory<byte>> rightArguments,
        IReadOnlyList<ReadOnlyMemory<byte>> rightEnvironment
    );

    // A here-string holding content as bash makes it ("<<< text": the text and a newline, a pipe or a deleted file in
    // TMPDIR), open for reading: its descriptor, or -1 when it could not be made
    int OpenHereString(ReadOnlySpan<byte> content, IReadOnlyList<ReadOnlyMemory<byte>> environment);

    void Close(int descriptor);

    // bash's [ -f path ]: a regular file, following links
    bool IsRegularFile(ReadOnlySpan<byte> path);

    // Whether anything is at path, a link not followed
    bool Exists(ReadOnlySpan<byte> path);

    // Whether path is a directory, following links, this process may create a file in
    bool IsWritableDirectory(ReadOnlySpan<byte> path);

    // What "read -r line < path 2>/dev/null" reads before IFS splitting: the bytes up to the first newline (all of them
    // when there is none), NUL bytes left out; null when the file cannot be opened or holds nothing at all
    byte[]? ReadFirstLine(ReadOnlySpan<byte> path);

    // "printf ... > path": the content written to the file opened write-only, created with mode 0666 less the umask
    // and truncated; false when it could not be opened or written
    bool WriteFile(ReadOnlySpan<byte> path, ReadOnlySpan<byte> content);

    // date +%s
    long Now();

    // sleep <seconds> (a plain decimal number; anything else does not sleep)
    ValueTask PauseAsync(ReadOnlyMemory<byte> seconds, CancellationToken cancellationToken);

    // $(mktemp --suffix=.json) with TMPDIR as the environment has it: the new file, or null when none could be made
    byte[]? MakeTemporaryFile(IReadOnlyList<ReadOnlyMemory<byte>> environment);

    // rm -f <paths> 2>/dev/null
    void Remove(IReadOnlyList<ReadOnlyMemory<byte>> paths);

    // mkdir -p <directory>: whether it is there now
    bool MakeDirectoryParents(ReadOnlySpan<byte> directory);

    // $(cat <path> 2>/dev/null): NULs and trailing newlines dropped, empty when it cannot be read
    ValueTask<byte[]> ReadTextAsync(ReadOnlyMemory<byte> path, CancellationToken cancellationToken);

    // lib/core's info of the message, on this process's stdout, coloured when it is a terminal ([ -t 1 ])
    void Info(ReadOnlySpan<byte> message);

    // lib/core's warn of the message, on this process's stderr, coloured when it is a terminal ([ -t 2 ])
    void Warn(ReadOnlySpan<byte> message);

    // A memory file holding content, close-on-exec, which the child reads through /proc/<this pid>/fd: its descriptor,
    // or -1 when it could not be made (the one handed back before is closed)
    int HandBack(ReadOnlySpan<byte> content);
}
