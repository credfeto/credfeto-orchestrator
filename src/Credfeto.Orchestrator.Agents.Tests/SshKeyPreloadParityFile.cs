using System.Diagnostics;

namespace Credfeto.Orchestrator.Agents.Tests;

// One file of a preload fixture case: its name under home/.ssh, its bytes and its mode
[DebuggerDisplay("Name={Name}, Mode={Mode}")]
internal sealed record SshKeyPreloadParityFile(string Name, byte[] Content, int Mode);
