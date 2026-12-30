using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What the notice runs: the tool as bash finds it and the board's Status options
// in bash's order
[DebuggerDisplay("Options={Options.Count}")]
internal sealed record BlockedNoticePlan(byte[] Command, IReadOnlyList<(byte[] Name, byte[] Id)> Options);
