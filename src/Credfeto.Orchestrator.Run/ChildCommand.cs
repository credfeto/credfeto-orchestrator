using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// A command main ran (IStartUpTools.CommandAsync): its name, found in PATH as bash finds it (with HOME for a ~
// element), its arguments' bytes, whether its stdout went to /dev/null with its stderr (">/dev/null 2>&1") or only its
// stderr did ("2>/dev/null"), and the start-up values and .env settings its environment and signal mask come from
[DebuggerDisplay("Name={Name}")]
public sealed record ChildCommand(
    string Name,
    IReadOnlyList<ReadOnlyMemory<byte>> Arguments,
    bool DiscardOutput,
    StartUpValues Values,
    EnvSettings Settings
);
