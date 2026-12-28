using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// The pieces the tick's loop calls: the board (agent B), the notices, the Blocked writes and the per-item checks (agent
// C), the in-process steps and the log
[DebuggerDisplay("Board={Board}")]
public sealed record TickParts(
    ITickBoard Board,
    ITickNotices Notices,
    ITickBlocked Blocked,
    ITickItemChecks Checks,
    ITickSteps Steps,
    ITickLog Log
);
