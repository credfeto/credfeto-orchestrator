using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;

namespace Credfeto.Orchestrator.GitHub;

// The part of the cfwf MCP server's pr_view result the reads use; every other property is ignored. Each field is only
// present when it was asked for. Assignees is kept as the server gave it (the logins joined by commas), so a shape the
// reads do not expect reads as no assignee rather than failing the read
[DebuggerDisplay("Commits={Commits}, ClosingIssues={ClosingIssues}, Checks={Checks}")]
internal sealed record PullRequestViewResult(
    IReadOnlyList<PullRequestViewCommitResult?>? Commits,
    IReadOnlyList<ClosingIssueResult?>? ClosingIssues = null,
    IReadOnlyList<PullRequestCheckResult?>? Checks = null,
    JsonElement? Assignees = null
);
