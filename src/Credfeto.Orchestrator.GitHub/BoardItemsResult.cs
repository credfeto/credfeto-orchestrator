using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.GitHub;

// The part of the cfwf MCP server's workflow_board_items result the read uses; every other property is ignored
[DebuggerDisplay("Items={Items}")]
internal sealed record BoardItemsResult(IReadOnlyList<BoardItemsResultEntry?>? Items);
