using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Cmd;

// One of the tool's verbs: whether a command is it, and its runner
[DebuggerDisplay("{Run.Method.Name}")]
internal sealed record ToolVerb(
    Func<IReadOnlyList<string>, bool> Matches,
    Func<string[], ToolIo, CancellationToken, Task<int>> Run
);
