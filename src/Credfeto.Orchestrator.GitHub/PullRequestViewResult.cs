using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.GitHub;

// The part of the cfwf MCP server's pr_view result the reads use; every other property is ignored. Each field is only
// present when it was asked for. Author is the login ("-" when GitHub has none) and Assignees the assignees' logins
// joined by commas
[DebuggerDisplay("Author={Author}, Assignees={Assignees}")]
internal sealed record PullRequestViewResult(
    IReadOnlyList<ClosingIssueResult?>? ClosingIssues = null,
    IReadOnlyList<PullRequestCheckResult?>? Checks = null,
    string? Author = null,
    string? Assignees = null
);
