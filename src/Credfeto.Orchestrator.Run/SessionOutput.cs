using System;
using System.Diagnostics;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// What a command Session ran gave (slice 127 of 128 of #252): its status (127 when it could not be started) and stdout
[DebuggerDisplay("Status={Status}")]
public sealed record SessionOutput(int Status, ReadOnlyMemory<byte> Output)
{
    // stderr, for a command whose stderr was kept
    public string Errors { get; init; } = string.Empty;

    // stdout as text, as it is
    public string Text => Encoding.UTF8.GetString(this.Output.Span);

    // stdout as $(...) keeps it: the trailing newlines dropped
    public string Trimmed => this.Text.TrimEnd('\n');

    public static SessionOutput Of(int status, string output)
    {
        return new(Status: status, Output: Encoding.UTF8.GetBytes(output));
    }
}
