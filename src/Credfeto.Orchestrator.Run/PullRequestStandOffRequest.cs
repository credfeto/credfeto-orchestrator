using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// A stand-off check the child oneshot asks its run for (slice 123 of ~132 of #252, LoopSkeleton): the index of the item
// it is running (the one the run gave last), the pull request's number and repository (main's item_repo), REPO_FULL,
// OWNER, ORCHESTRATOR_CMD, ORCHESTRATOR_CFWF_MCP_URL, WHITELISTED_USERS, TRUSTED_APPS, PR_CREATOR_LOGIN,
// GH_COLLABORATORS_RETRY_ATTEMPTS, GH_COLLABORATORS_RETRY_DELAY_SECS, _GH_ME, GIT_USER_EMAIL as ${GIT_USER_EMAIL:-}
// gives it, PATH and HOME (null when bash had none set), and the environment bash gives the commands it runs (what a
// child of it read from /proc/self/environ), every value as the child sent it
[DebuggerDisplay("Index={Index}")]
public sealed record PullRequestStandOffRequest(
    int Index,
    ReadOnlyMemory<byte> Number,
    ReadOnlyMemory<byte> Repository,
    ReadOnlyMemory<byte> RepositoryFull,
    ReadOnlyMemory<byte> Owner,
    ReadOnlyMemory<byte> Command,
    ReadOnlyMemory<byte> McpUrl,
    ReadOnlyMemory<byte> Whitelist,
    ReadOnlyMemory<byte> Apps,
    ReadOnlyMemory<byte> Creator,
    ReadOnlyMemory<byte> Attempts,
    ReadOnlyMemory<byte> Delay,
    ReadOnlyMemory<byte> Login,
    ReadOnlyMemory<byte> Email,
    ReadOnlyMemory<byte>? Path,
    ReadOnlyMemory<byte>? Home,
    IReadOnlyList<ReadOnlyMemory<byte>> Environment
);
