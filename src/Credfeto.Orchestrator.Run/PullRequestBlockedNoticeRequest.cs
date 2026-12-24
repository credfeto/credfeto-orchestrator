using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// A Discord blocked notice the child oneshot asks its run for (slice 122 of ~128 of #252, LoopSkeleton): the index of
// the item it is running (the one the run gave last), the pull request's number and repository (main's item_repo),
// REPO_FULL, SESSION_BASE_DIR, ORCHESTRATOR_CMD, the webhook list _discord_webhook_for resolved for a blocked pull
// request, bash's per-tick board caches (_WF_PROJECT_ID, _WF_ITEM_STATUS_FETCHED of REPO_FULL, the option id
// _WF_ITEM_STATUS_OPTION_ID and the presence _WF_ITEM_BOARD_PRESENCE hold for the pull request, and _WF_OPTION_IDS:
// its count and its names and ids in bash's order of the names, each name and id ended by a unit separator and a
// record separator), PATH and HOME (null when bash had none set), and the environment bash gives the commands it runs
// (what a child of it read from /proc/self/environ), every value as the child sent it
[DebuggerDisplay("Index={Index}")]
public sealed record PullRequestBlockedNoticeRequest(
    int Index,
    ReadOnlyMemory<byte> Number,
    ReadOnlyMemory<byte> Repository,
    ReadOnlyMemory<byte> RepositoryFull,
    ReadOnlyMemory<byte> SessionDirectory,
    ReadOnlyMemory<byte> Command,
    ReadOnlyMemory<byte> Webhooks,
    ReadOnlyMemory<byte> ProjectId,
    ReadOnlyMemory<byte> Fetched,
    ReadOnlyMemory<byte> CachedOption,
    ReadOnlyMemory<byte> CachedPresence,
    ReadOnlyMemory<byte> OptionCount,
    ReadOnlyMemory<byte> Options,
    ReadOnlyMemory<byte>? Path,
    ReadOnlyMemory<byte>? Home,
    IReadOnlyList<ReadOnlyMemory<byte>> Environment
);
