using System.Diagnostics;

namespace Credfeto.Orchestrator.GitHub;

// One card of the cfwf MCP server's workflow_board_items result: its kind (Issue or PullRequest), repository, number
// and Status name, null when the card has none
[DebuggerDisplay("Kind={Kind}, Repository={Repository}, Number={Number}, State={State}")]
internal sealed record BoardItemsResultEntry(string? Kind, string? Repository, int? Number, string? State);
