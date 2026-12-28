using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Credfeto.Orchestrator.Run;

// The tool's answer to a state read (slice 127 of 128 of #252): its status and what it printed, trailing newlines kept
[DebuggerDisplay("Status={Status}")]
[StructLayout(LayoutKind.Auto)]
public readonly record struct WorkStateAnswer(int Status, string Output);
