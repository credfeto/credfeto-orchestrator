using System;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What a command ChildProcess.Capture ran printed on stdout and the status bash would give it; Started is false when
// it could not be started at all (its status then 127 or 126)
[DebuggerDisplay("Status={Status}, Started={Started}")]
public sealed record ChildOutput(int Status, bool Started, ReadOnlyMemory<byte> Output);
