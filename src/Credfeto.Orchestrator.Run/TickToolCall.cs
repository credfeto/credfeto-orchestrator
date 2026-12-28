using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// One run of the tool for ITickTools: its arguments, its stdin (null for /dev/null), whether its stderr is thrown away
// (bash's 2>/dev/null) and whether ORCHESTRATOR_CFWF_MCP_URL is set for it, as lib/github set it before its discovery
// reads
[DebuggerDisplay("Arguments={Arguments.Count}")]
public sealed record TickToolCall(IReadOnlyList<string> Arguments)
{
    public string? Input { get; init; }

    public bool Quiet { get; init; }

    public bool WithMcp { get; init; }
}
