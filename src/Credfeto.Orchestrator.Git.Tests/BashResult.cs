using System.Diagnostics;

namespace Credfeto.Orchestrator.Git.Tests;

[DebuggerDisplay("ExitCode={ExitCode}")]
public sealed record BashResult(int ExitCode, string Output, string Error);
