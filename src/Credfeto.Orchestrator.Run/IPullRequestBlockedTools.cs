using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// What PullRequestBlocked runs and checks, as the child oneshot's bash ran it: each command by the path it was found
// at, with its arguments (the first its name) and its environment, as bytes
public interface IPullRequestBlockedTools : ICommandLookup
{
    // Whether the child oneshot's stdin, stdout and stderr are the same open files as this process's, so the commands'
    // output goes where bash's would and the warnings this process writes land between it as bash's would
    bool SameStandardFiles(int child);

    // Whether the child oneshot has this process's file mode creation mask and cgroup, which the commands inherit
    bool SameSettings(int child);

    // "$(command < /dev/null)": stderr this process's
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

    // "$(command 2>/dev/null)": stdin this process's
    ChildOutput ReadQuietly(
        ReadOnlySpan<byte> path,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment
    );

    // lib/core's warn of the message, on this process's stderr, coloured when it is a terminal ([ -t 2 ])
    void Warn(ReadOnlySpan<byte> message);
}
