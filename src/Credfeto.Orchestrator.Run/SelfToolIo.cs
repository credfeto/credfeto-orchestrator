using System;
using System.Diagnostics;
using System.IO;

namespace Credfeto.Orchestrator.Run;

// A command run in this process's standard files and environment: stdin's bytes, stdout, stderr and the variables, as
// the child's getenv would have read them
[DebuggerDisplay("Input={Input.Length}")]
public sealed record SelfToolIo(
    ReadOnlyMemory<byte> Input,
    Stream Output,
    TextWriter Error,
    Func<string, string?> Variable
);
