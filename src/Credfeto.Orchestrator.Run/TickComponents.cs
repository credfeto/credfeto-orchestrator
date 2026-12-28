using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// The contract pieces the composition wires into the tick (slice 128 of 128 of #252): agent B's board, agent C's
// notices, Blocked writes and per-item checks
[DebuggerDisplay("Board={Board}")]
public sealed record TickComponents(
    ITickBoard Board,
    ITickNotices Notices,
    ITickBlocked Blocked,
    ITickItemChecks Checks
);
