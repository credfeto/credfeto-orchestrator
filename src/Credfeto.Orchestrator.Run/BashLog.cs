using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// Writes oneshot's info, warn and die lines as lib/core prints them: a blank line, the coloured mark when the stream is
// a terminal (else the plain mark), a space, the message bytes and a newline, each line in one write
public sealed class BashLog : IBashLog
{
    private readonly Stream _error;
    private readonly bool _errorIsTerminal;
    private readonly Stream _output;
    private readonly bool _outputIsTerminal;

    public BashLog(Stream output, bool outputIsTerminal, Stream error, bool errorIsTerminal)
    {
        this._output = output;
        this._outputIsTerminal = outputIsTerminal;
        this._error = error;
        this._errorIsTerminal = errorIsTerminal;
    }

    public ValueTask InfoAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken)
    {
        return WriteAsync(
            stream: this._output,
            line: InfoLine(message: message.Span, terminal: this._outputIsTerminal),
            cancellationToken: cancellationToken
        );
    }

    public ValueTask WarnAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken)
    {
        return WriteAsync(
            stream: this._error,
            line: WarnLine(message: message.Span, terminal: this._errorIsTerminal),
            cancellationToken: cancellationToken
        );
    }

    // info's line, for a stream that is a terminal or not (slice 121 of ~128: the Blocked side writes it at once)
    public static byte[] InfoLine(ReadOnlySpan<byte> message, bool terminal)
    {
        return terminal
            ? Line(mark: "\n\u001b[32m\u2192\u001b[0m "u8, message: message)
            : Line(mark: "\n\u2192 "u8, message: message);
    }

    // warn's line, for a stream that is a terminal or not (slice 120 of ~127: the Blocked step writes it at once)
    public static byte[] WarnLine(ReadOnlySpan<byte> message, bool terminal)
    {
        return terminal
            ? Line(mark: "\n\u001b[33m!\u001b[0m "u8, message: message)
            : Line(mark: "\n! "u8, message: message);
    }

    public ValueTask ErrorTextAsync(ReadOnlyMemory<byte> text, CancellationToken cancellationToken)
    {
        return WriteAsync(stream: this._error, line: text.ToArray(), cancellationToken: cancellationToken);
    }

    public ValueTask OutputTextAsync(ReadOnlyMemory<byte> text, CancellationToken cancellationToken)
    {
        return WriteAsync(stream: this._output, line: text.ToArray(), cancellationToken: cancellationToken);
    }

    public ValueTask DieAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken)
    {
        return WriteAsync(
            stream: this._error,
            line: this._errorIsTerminal
                ? Line(mark: "\n\u001b[31m\u2717\u001b[0m "u8, message: message.Span)
                : Line(mark: "\n\u2717 "u8, message: message.Span),
            cancellationToken: cancellationToken
        );
    }

    private static byte[] Line(ReadOnlySpan<byte> mark, ReadOnlySpan<byte> message)
    {
        return [.. mark, .. message, (byte)'\n'];
    }

    private static async ValueTask WriteAsync(Stream stream, byte[] line, CancellationToken cancellationToken)
    {
        await stream.WriteAsync(buffer: line, cancellationToken: cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }
}
