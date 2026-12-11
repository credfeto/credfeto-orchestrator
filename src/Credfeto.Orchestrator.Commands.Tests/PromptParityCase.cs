using System.Diagnostics;

namespace Credfeto.Orchestrator.Commands.Tests;

// The tool must print Expected, byte for byte, for Records
[DebuggerDisplay("Kind={Kind}")]
internal sealed record PromptParityCase(string Kind, byte[] Records, byte[] Expected);
