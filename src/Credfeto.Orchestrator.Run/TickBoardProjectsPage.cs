using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// One page of the repository's projects as the discovery reads it: the first project titled Workflow (its JSON, null
// when the page has none) and whether another page follows, with its cursor
[DebuggerDisplay("HasNextPage={HasNextPage}, EndCursor={EndCursor}")]
internal sealed record TickBoardProjectsPage(string? Project, bool HasNextPage, string EndCursor);
