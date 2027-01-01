using System.Diagnostics;

namespace Credfeto.Orchestrator.GitHub;

// An item's own card on its repository's Workflow board: whether it is on the board, and its Status name (empty when
// the card has none)
[DebuggerDisplay("OnBoard={OnBoard}, State={State}")]
public sealed record BoardItemStatus(bool OnBoard, string State);
