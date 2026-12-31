using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace Credfeto.Orchestrator.Run;

// A command run in this process's standard files and environment: stdin's bytes, stdout, stderr as text and as bytes
// (the same file, for a program the command starts to write to), the variables as the child's getenv would have read
// them, and the environment block they came from (the environment a program the command starts gets)
[DebuggerDisplay("Input={Input.Length}")]
public sealed record SelfToolIo(
    ReadOnlyMemory<byte> Input,
    Stream Output,
    TextWriter Error,
    Stream Errors,
    Func<string, string?> Variable,
    IReadOnlyList<ReadOnlyMemory<byte>> Environment
)
{
    // stdin read as the child read it, when it is not a pipe of Input's bytes: this process's own stdin or a
    // descriptor already open (slice 134 of 140); null when stdin is Input
    public Func<Stream>? Reader { get; init; }
}
