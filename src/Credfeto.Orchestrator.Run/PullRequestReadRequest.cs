using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// A pull request read the child oneshot asks its run for (slice 119 of ~126 of #252, LoopSkeleton): the index of the
// item it is running (the one the run gave last), the pull request's number and repository (REPO_FULL), the login
// (_GH_ME, empty for none), GH_ITEM_FETCH_RETRY_ATTEMPTS and GH_ITEM_FETCH_RETRY_DELAY_SECS as bash had them,
// ORCHESTRATOR_CMD and ORCHESTRATOR_CFWF_MCP_URL, PATH and HOME (null when bash had none set), and the environment bash
// gives the commands it runs (what a child of it read from /proc/self/environ), every value as the child sent it
[DebuggerDisplay("Index={Index}")]
public sealed record PullRequestReadRequest(
    int Index,
    ReadOnlyMemory<byte> Number,
    ReadOnlyMemory<byte> Repository,
    ReadOnlyMemory<byte> Login,
    ReadOnlyMemory<byte> Attempts,
    ReadOnlyMemory<byte> Delay,
    ReadOnlyMemory<byte> Command,
    ReadOnlyMemory<byte> McpUrl,
    ReadOnlyMemory<byte>? Path,
    ReadOnlyMemory<byte>? Home,
    IReadOnlyList<ReadOnlyMemory<byte>> Environment
);
