using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Credfeto.Orchestrator.Discord;

namespace Credfeto.Orchestrator.Cmd;

// The standard files and environment a command runs with: this process's (Console), or those of a command the tick
// runs in this process (InProcessTool). Output and Input open the byte streams a command reads and writes untouched,
// Text is stdout for the commands that print through a TextWriter, Errors stderr as bytes, Arguments the command line's
// bytes (the program first), and Children what a program the command starts gets: null when it inherits this
// process's own standard files and environment
[DebuggerDisplay("Variable={Variable}")]
internal sealed record ToolIo(
    Func<Stream> Input,
    Func<Stream> Output,
    TextWriter Text,
    TextWriter Error,
    Func<Stream> Errors,
    Func<string, string?> Variable,
    Func<IReadOnlyList<ReadOnlyMemory<byte>>?> Arguments,
    ToolChildren? Children
)
{
    public static ToolIo Console { get; } =
        new(
            Input: System.Console.OpenStandardInput,
            Output: System.Console.OpenStandardOutput,
            Text: System.Console.Out,
            Error: System.Console.Error,
            Errors: System.Console.OpenStandardError,
            Variable: Environment.GetEnvironmentVariable,
            Arguments: ProcessArguments.ReadOwn,
            Children: null
        );
}
