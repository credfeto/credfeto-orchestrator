using System.Diagnostics;

namespace Credfeto.Orchestrator.GitHub;

// One pr_checks entry: whether the required check has reported on the head commit; null when it is missing
[DebuggerDisplay("Reported={Reported}")]
internal sealed record PullRequestChecksResultEntry(bool? Reported);
