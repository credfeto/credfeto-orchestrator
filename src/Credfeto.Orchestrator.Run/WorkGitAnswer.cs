using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Credfeto.Orchestrator.Run;

// The tool's answer to a git read (slice 127 of 128 of #252): git's status and what $(...) kept of its output
[DebuggerDisplay("Status={Status}")]
[StructLayout(LayoutKind.Auto)]
public readonly record struct WorkGitAnswer(int Status, string Output);
