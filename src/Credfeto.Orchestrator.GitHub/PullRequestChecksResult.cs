using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.GitHub;

// The part of the cfwf MCP server's pr_checks result (required checks only) the stale-workflow read uses; each is null
// when it is missing
[DebuggerDisplay("NotReported={NotReported}, RunningCheckRuns={RunningCheckRuns}")]
internal sealed record PullRequestChecksResult(
    int? NotReported,
    int? RunningCheckRuns,
    IReadOnlyList<PullRequestChecksResultEntry?>? Checks
);
