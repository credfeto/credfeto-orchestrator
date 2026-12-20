using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// Records each line, "info <message>", "warn <message>", "text <text>", "out <text>" or "die <message>", the message as
// hex when
// it is not UTF-8
internal sealed class FakeBashLog : IBashLog
{
    public List<string> Lines { get; } = [];

    public ValueTask InfoAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken)
    {
        return this.AddAsync(kind: "info", message: message);
    }

    public ValueTask WarnAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken)
    {
        return this.AddAsync(kind: "warn", message: message);
    }

    public ValueTask ErrorTextAsync(ReadOnlyMemory<byte> text, CancellationToken cancellationToken)
    {
        return this.AddAsync(kind: "text", message: text);
    }

    public ValueTask OutputTextAsync(ReadOnlyMemory<byte> text, CancellationToken cancellationToken)
    {
        return this.AddAsync(kind: "out", message: text);
    }

    public ValueTask DieAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken)
    {
        return this.AddAsync(kind: "die", message: message);
    }

    private ValueTask AddAsync(string kind, ReadOnlyMemory<byte> message)
    {
        string text = System.Text.Unicode.Utf8.IsValid(message.Span)
            ? System.Text.Encoding.UTF8.GetString(message.Span)
            : "hex:" + Convert.ToHexStringLower(message.Span);
        this.Lines.Add(kind + " " + text);

        return ValueTask.CompletedTask;
    }
}
