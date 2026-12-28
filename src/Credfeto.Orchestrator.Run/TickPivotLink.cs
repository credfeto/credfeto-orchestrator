using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// One link_pivot_pr_item_dir call's values
[DebuggerDisplay("{IssueDirectory}")]
internal sealed record TickPivotLink(
    string IssueDirectory,
    string PullRequestPath,
    string IssueId,
    string PullRequest,
    string Noun,
    string Adjective,
    string Activity
);
