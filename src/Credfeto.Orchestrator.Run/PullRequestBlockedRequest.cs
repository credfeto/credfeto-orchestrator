using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// A Blocked step the child oneshot asks its run for (slice 120 of ~127 of #252, LoopSkeleton): the index of the item
// it is running (the one the run gave last), the pull request's number and repository (main's item_repo),
// SESSION_BASE_DIR and ORCHESTRATOR_CMD, PATH and HOME (null when bash had none set), and the environment bash gives
// the commands it runs (what a child of it read from /proc/self/environ), every value as the child sent it
[DebuggerDisplay("Index={Index}")]
public sealed record PullRequestBlockedRequest(
    int Index,
    ReadOnlyMemory<byte> Number,
    ReadOnlyMemory<byte> Repository,
    ReadOnlyMemory<byte> SessionDirectory,
    ReadOnlyMemory<byte> Command,
    ReadOnlyMemory<byte>? Path,
    ReadOnlyMemory<byte>? Home,
    IReadOnlyList<ReadOnlyMemory<byte>> Environment
);
