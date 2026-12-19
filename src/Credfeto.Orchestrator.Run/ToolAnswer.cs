using System;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What a command the start-up checks asked printed on stdout, byte for byte, and its exit status
[DebuggerDisplay("Status={Status}, Output={Output.Length} bytes")]
public sealed record ToolAnswer(int Status, ReadOnlyMemory<byte> Output);
