using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// state link-pivot-dir's exit status and the words it printed, one a line
[DebuggerDisplay("Status={Status}")]
public sealed record TickLinkOutcome(int Status, IReadOnlyList<string> Words);
