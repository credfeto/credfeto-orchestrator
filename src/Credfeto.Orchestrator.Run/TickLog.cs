using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// The tick's lines as lib/core prints them: info, warn and die through BashLog, success on stdout as a blank line, the
// green check mark on a terminal (else the plain mark), a space and the message
public sealed class TickLog : ITickLog
{
    private readonly IBashLog _log;
    private readonly Stream _output;
    private readonly bool _outputIsTerminal;

    public TickLog(IBashLog log, Stream output, bool outputIsTerminal)
    {
        this._log = log;
        this._output = output;
        this._outputIsTerminal = outputIsTerminal;
    }

    public ValueTask InfoAsync(string message, CancellationToken cancellationToken)
    {
        return this._log.InfoAsync(message: Encoding.UTF8.GetBytes(message), cancellationToken: cancellationToken);
    }

    public ValueTask WarnAsync(string message, CancellationToken cancellationToken)
    {
        return this._log.WarnAsync(message: Encoding.UTF8.GetBytes(message), cancellationToken: cancellationToken);
    }

    public ValueTask DieAsync(string message, CancellationToken cancellationToken)
    {
        return this._log.DieAsync(message: Encoding.UTF8.GetBytes(message), cancellationToken: cancellationToken);
    }

    public async ValueTask SuccessAsync(string message, CancellationToken cancellationToken)
    {
        byte[] line = SuccessLine(message: message, terminal: this._outputIsTerminal);
        await this._output.WriteAsync(buffer: line, cancellationToken: cancellationToken);
        await this._output.FlushAsync(cancellationToken);
    }

    // success's line, for a stream that is a terminal or not
    public static byte[] SuccessLine(string message, bool terminal)
    {
        string mark = terminal ? "\n\u001b[32m\u2713\u001b[0m " : "\n\u2713 ";

        return Encoding.UTF8.GetBytes(mark + message + "\n");
    }
}
