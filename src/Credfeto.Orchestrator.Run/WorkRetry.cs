using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Credfeto.Orchestrator.Run;

// How many times a GitHub read is tried and the seconds between tries (slice 127 of 128 of #252)
[DebuggerDisplay("Attempts={Attempts} Delay={DelaySeconds}")]
[StructLayout(LayoutKind.Auto)]
public readonly record struct WorkRetry(int Attempts, int DelaySeconds);
