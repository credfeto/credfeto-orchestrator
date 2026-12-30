using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Cmd;

// A command's stdout run in this process, as the runner sees it: writes go to the collected output, and disposing it
// leaves that open, as closing a child's stdout leaves its parent's pipe for the parent to read. It holds the output's
// write and flush methods, not the output, so closing it cannot close the output
internal sealed class KeptOpen : Stream
{
    private readonly Action _flush;
    private readonly Func<CancellationToken, Task> _flushAsync;
    private readonly Writer _write;
    private readonly Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> _writeAsync;

    public KeptOpen(Stream output)
    {
        this._write = output.Write;
        this._writeAsync = output.WriteAsync;
        this._flush = output.Flush;
        this._flushAsync = output.FlushAsync;
    }

    private delegate void Writer(ReadOnlySpan<byte> buffer);

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
        this._flush();
    }

    public override Task FlushAsync(CancellationToken cancellationToken)
    {
        return this._flushAsync(cancellationToken);
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        throw new NotSupportedException();
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        throw new NotSupportedException();
    }

    public override void SetLength(long value)
    {
        throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        ReadOnlySpan<byte> bytes = buffer.AsSpan(start: offset, length: count);
        this._write(bytes);
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        this._write(buffer);
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        return this._writeAsync(buffer, cancellationToken);
    }

    public override async Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ReadOnlyMemory<byte> bytes = buffer.AsMemory(start: offset, length: count);
        await this._writeAsync(bytes, cancellationToken);
    }
}
