using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// The rest of main's direct pull-request path the child oneshot asks its run for (slice 124 of ~128 of #252,
// LoopSkeleton, PullRequestRest), every value as the child sent it: the index of the item it is running, the pull
// request's number and repository (main's item_repo), REPO_FULL, SESSION_BASE_DIR, ORCHESTRATOR_STATE_DIR,
// ORCHESTRATOR_CMD, ORCHESTRATOR_CFWF_MCP_URL, _GH_ME, main's item_priority, GH_ITEM_FETCH_RETRY_ATTEMPTS,
// GH_ITEM_FETCH_RETRY_DELAY_SECS, FINGERPRINT_SCHEMA_VERSION, CI_CHECK_TIMEOUT_MINUTES,
// UNKNOWN_MERGE_STATE_TIMEOUT_MINUTES, MAX_PR_IDLE_INVOCATIONS, DISCORD_WEBHOOK_URL and the blocked pull-request and
// awaiting-approval webhook lists as _discord_webhook_for resolves them, the values _load_invocation_counts hands the
// tool as --ctype and --collate, the board: _WF_PROJECT_ID, whether the listing was fetched this tick for REPO_FULL
// (_WF_ITEM_STATUS_FETCHED, "1" or empty), this item's cached option id and card presence, and _WF_OPTION_IDS (its
// count, then name and id pairs in bash's own iteration order, each name and id joined by a unit separator and each
// pair ended by a record separator), the repository's cached auto-merge setting (_REPO_AUTO_MERGE_ALLOWED),
// MAX_PR_TOTAL_INVOCATIONS, MAX_SIMPLIFY_ITERATIONS, MAX_CODE_REVIEW_ITERATIONS, MAX_SECURITY_REVIEW_ITERATIONS,
// MAX_COVERAGE_ITERATIONS and REPO_WORK_DIR, PATH and HOME
// (null when bash had none set), and the environment bash gives the commands it runs (what a child of it read from
// /proc/self/environ)
[DebuggerDisplay("Index={Index}")]
public sealed record PullRequestRestRequest(
    int Index,
    ReadOnlyMemory<byte> Number,
    ReadOnlyMemory<byte> Repository,
    ReadOnlyMemory<byte> RepositoryFull,
    ReadOnlyMemory<byte> SessionDirectory,
    ReadOnlyMemory<byte> StateDirectory,
    ReadOnlyMemory<byte> Command,
    ReadOnlyMemory<byte> McpUrl,
    ReadOnlyMemory<byte> Login,
    ReadOnlyMemory<byte> Priority,
    ReadOnlyMemory<byte> Attempts,
    ReadOnlyMemory<byte> Delay,
    ReadOnlyMemory<byte> SchemaVersion,
    ReadOnlyMemory<byte> CiTimeoutMinutes,
    ReadOnlyMemory<byte> UnknownMergeStateMinutes,
    ReadOnlyMemory<byte> MaxIdle,
    ReadOnlyMemory<byte> WorkItemWebhooks,
    ReadOnlyMemory<byte> BlockedWebhooks,
    ReadOnlyMemory<byte> ApprovalWebhooks,
    ReadOnlyMemory<byte> CharacterType,
    ReadOnlyMemory<byte> Collation,
    ReadOnlyMemory<byte> ProjectId,
    ReadOnlyMemory<byte> Fetched,
    ReadOnlyMemory<byte> CachedOptionId,
    ReadOnlyMemory<byte> CachedPresence,
    ReadOnlyMemory<byte> OptionCount,
    ReadOnlyMemory<byte> Options,
    ReadOnlyMemory<byte> AutoMergeAllowed,
    ReadOnlyMemory<byte> MaxTotalInvocations,
    ReadOnlyMemory<byte> SimplifyCap,
    ReadOnlyMemory<byte> ReviewCap,
    ReadOnlyMemory<byte> SecurityCap,
    ReadOnlyMemory<byte> CoverageCap,
    ReadOnlyMemory<byte> WorkDirectory,
    ReadOnlyMemory<byte>? Path,
    ReadOnlyMemory<byte>? Home,
    IReadOnlyList<ReadOnlyMemory<byte>> Environment
);
