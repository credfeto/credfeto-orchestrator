using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What read_issue_fields read from an Issue (slice 127 of 128 of #252, discovery issue-fields): its state, its title,
// and whether it carries Blocked
[DebuggerDisplay("State={State} Blocked={Blocked}")]
public sealed record IssueFields(string State, string Title, bool Blocked);
