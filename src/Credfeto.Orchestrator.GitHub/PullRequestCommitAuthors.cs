using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.GitHub;

// The authors and co-authors of every commit on a pull request, and the logins of its assignees (#1745)
[DebuggerDisplay("Commits={Commits.Count}, Assignees={Assignees.Count}")]
public sealed record PullRequestCommitAuthors(
    IReadOnlyList<PullRequestCommit> Commits,
    IReadOnlyList<string> Assignees
);
