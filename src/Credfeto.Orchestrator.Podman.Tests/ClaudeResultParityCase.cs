using System.Diagnostics;

namespace Credfeto.Orchestrator.Podman.Tests;

// One case of a test/fixtures/podman-result*-parity.json file: Result (the result file's content) and Stdout (what
// bash's $(...) captured of the shell function's output) are printf %b text, and Status is the function's status
[DebuggerDisplay("Function={Function}, Status={Status}")]
public sealed record ClaudeResultParityCase(string Function, string Result, string Stdout, int Status);
