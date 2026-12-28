using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// The pre-check container's own files: the CLAUDE.md placeholder and the scratch directory
[DebuggerDisplay("ClaudeMd={ClaudeMd}")]
internal sealed record TickPrecheckFiles(string ClaudeMd, string Scratch);
