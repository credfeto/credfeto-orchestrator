using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// A Blocked side the child oneshot asks its run for (slice 121 of ~128 of #252, LoopSkeleton): the index of the item it
// is running (the one the run gave last), the pull request's number and repository (main's item_repo),
// SESSION_BASE_DIR, ORCHESTRATOR_CMD, ORCHESTRATOR_IMAGE, MAX_PR_ENV_AUTO_UNBLOCKS, MAX_PR_TOTAL_INVOCATIONS and
// MAX_PR_IDLE_INVOCATIONS, PATH and HOME (null when bash had none set), and the environment bash gives the commands it
// runs (what a child of it read from /proc/self/environ), every value as the child sent it
[DebuggerDisplay("Index={Index}")]
public sealed record PullRequestBlockedSideRequest(
    int Index,
    ReadOnlyMemory<byte> Number,
    ReadOnlyMemory<byte> Repository,
    ReadOnlyMemory<byte> SessionDirectory,
    ReadOnlyMemory<byte> Command,
    ReadOnlyMemory<byte> Image,
    ReadOnlyMemory<byte> MaxEnvUnblocks,
    ReadOnlyMemory<byte> MaxTotal,
    ReadOnlyMemory<byte> MaxIdle,
    ReadOnlyMemory<byte>? Path,
    ReadOnlyMemory<byte>? Home,
    IReadOnlyList<ReadOnlyMemory<byte>> Environment
);
