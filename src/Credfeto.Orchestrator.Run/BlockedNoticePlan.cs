using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What the notice runs: the tool, gh, curl and mkdir as bash finds them (null when it finds none) and the board's
// Status options in bash's order
[DebuggerDisplay("Options={Options.Count}")]
internal sealed record BlockedNoticePlan(
    byte[] Command,
    byte[]? GitHub,
    byte[]? Curl,
    byte[]? MakeDirectory,
    IReadOnlyList<(byte[] Name, byte[] Id)> Options
);
