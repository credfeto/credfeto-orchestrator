using System.Diagnostics;

namespace Credfeto.Orchestrator.Commands.Tests;

// The tool must print Length bytes whose SHA-256 is Sha256 (lower-case hex) for Records
[DebuggerDisplay("Kind={Kind}, Length={Length}")]
internal sealed record PromptRecordedParityCase(string Kind, byte[] Records, string Sha256, int Length);
