using System.Diagnostics;

namespace Credfeto.Orchestrator.Podman.Tests;

// What a write's podman printed on stdout and stderr, and what it read on stdin (the stand-in keeps that for a secret
// create)
[DebuggerDisplay("Output={Output.Length}, Errors={Errors.Length}, StdinRead={StdinRead.Length}")]
internal sealed record PodmanWritesStreams(byte[] Output, byte[] Errors, byte[] StdinRead);
