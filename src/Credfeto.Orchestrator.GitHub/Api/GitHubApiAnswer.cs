using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Credfeto.Orchestrator.GitHub.Api;

// What a github-api call prints on stdout, the message it prints on stderr (empty for none) and its exit status
[DebuggerDisplay("Status={Status}")]
[StructLayout(LayoutKind.Auto)]
public readonly record struct GitHubApiAnswer(int Status, ReadOnlyMemory<byte> Output, string Error);
