using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// An item notice's title and the item its link names
[DebuggerDisplay("Title={Title}")]
internal sealed record TickItemNotice(string Title, TickRepository Repository, string ItemType, string ItemId);
