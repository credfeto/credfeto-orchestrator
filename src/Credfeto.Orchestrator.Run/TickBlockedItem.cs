using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// The item TickBlocked blocks: the repository context, its type and number, and the repository it is in
[DebuggerDisplay("Item={ItemType} #{ItemId}")]
internal sealed record TickBlockedItem(TickRepository Repository, string ItemType, string ItemId, string ItemRepo);
