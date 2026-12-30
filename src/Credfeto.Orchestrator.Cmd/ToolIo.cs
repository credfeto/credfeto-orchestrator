using System;
using System.Diagnostics;
using System.IO;

namespace Credfeto.Orchestrator.Cmd;

// The standard files and environment a command runs with: this process's (Console), or those of a command the tick
// runs in this process (InProcessTool). Output and Input open the byte streams a command reads and writes untouched,
// Text is stdout for the commands that print through a TextWriter
[DebuggerDisplay("Variable={Variable}")]
internal sealed record ToolIo(
    Func<Stream> Input,
    Func<Stream> Output,
    TextWriter Text,
    TextWriter Error,
    Func<string, string?> Variable
)
{
    public static ToolIo Console { get; } =
        new(
            Input: System.Console.OpenStandardInput,
            Output: System.Console.OpenStandardOutput,
            Text: System.Console.Out,
            Error: System.Console.Error,
            Variable: Environment.GetEnvironmentVariable
        );
}
