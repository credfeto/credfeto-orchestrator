using System.Diagnostics;

namespace Credfeto.Orchestrator.Jq;

// What jq printed over its input, whether it exits 0, and the reason when it does not
[DebuggerDisplay("Succeeded={Succeeded}, Output={Output.Length} characters")]
public sealed record JqRunResult(string Output, bool Succeeded, string Problem);
