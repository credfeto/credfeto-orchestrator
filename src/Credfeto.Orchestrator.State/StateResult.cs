using System;
using System.Diagnostics;

namespace Credfeto.Orchestrator.State;

// What the lib/state function prints, byte for byte, and the status it returns; Warning, when set, is a line for
// stderr where bash would warn too (a NUL byte its command substitution dropped)
[DebuggerDisplay("ExitCode={ExitCode}")]
public readonly record struct StateResult(ReadOnlyMemory<byte> Output, int ExitCode, string? Warning = null);
