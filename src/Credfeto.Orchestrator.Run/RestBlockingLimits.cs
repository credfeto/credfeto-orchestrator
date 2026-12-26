using System;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// The child shell's values the blocking paths and the waiting notice read besides the request's (slice 124 of ~128 of
// #252, RestRun.RequireLimits), each as bash holds it: MAX_PR_TOTAL_INVOCATIONS (mark_capped_block_for_forgiveness),
// the round caps _round_marker_and_cap_for_substatus prints (MAX_SIMPLIFY_ITERATIONS, MAX_CODE_REVIEW_ITERATIONS,
// MAX_SECURITY_REVIEW_ITERATIONS, MAX_COVERAGE_ITERATIONS) and REPO_WORK_DIR (coverage_summary_for_branch)
[DebuggerDisplay("MaxTotal={MaxTotal}")]
internal sealed record RestBlockingLimits(
    ReadOnlyMemory<byte> MaxTotal,
    ReadOnlyMemory<byte> SimplifyCap,
    ReadOnlyMemory<byte> ReviewCap,
    ReadOnlyMemory<byte> SecurityCap,
    ReadOnlyMemory<byte> CoverageCap,
    ReadOnlyMemory<byte> WorkDirectory
);
