using System.Diagnostics;

namespace Credfeto.Orchestrator.Git.Tests;

// What the shell function printed on stdout and stderr, returned, and left behind (the fixture's state script's view
// of the checkout), each with the case's directory written as @ROOT@
[DebuggerDisplay("Status={Status}")]
public sealed record GitWritesParityOutcome(int Status, string Stdout, string Stderr, string State);
