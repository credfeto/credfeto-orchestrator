using System.Diagnostics;

namespace Credfeto.Orchestrator.GitHub;

// The part of the cfwf MCP server's pr_checks result the running check-run read uses: how many check runs on the commit
// have no conclusion and a queued, in_progress, waiting, pending or requested status; null when it is missing
[DebuggerDisplay("RunningCheckRuns={RunningCheckRuns}")]
internal sealed record PrChecksRunningResult(int? RunningCheckRuns);
