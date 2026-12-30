using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Cmd;

// What a program a command starts (git, podman, timeout) gets when the tick runs the command in its own process
// (slice 133 of 140 of #252), as the command's own child would have had it: the command's stdin bytes, its environment
// (entries set, or removed when null, on top of this process's) and the program's path (SelfToolPrograms)
[DebuggerDisplay("Input={Input.Length}")]
internal sealed record ToolChildren(
    ReadOnlyMemory<byte> Input,
    IReadOnlyDictionary<string, string?> Environment,
    Func<string, string> Program
);
