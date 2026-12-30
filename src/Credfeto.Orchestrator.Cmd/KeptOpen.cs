using System;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Cmd;

// A command's stdout run in this process, as the runner sees it: writes go to the collected output, and disposing it
// leaves that open, as closing a child's stdout leaves its parent's pipe for the parent to read
internal sealed class KeptOpen : Stream
{
    [SuppressMessage(
        category: "Microsoft.Usage",
        checkId: "CA2213: Disposable fields should be disposed",
        Justification = "The collected output belongs to the caller, which reads it after the command has closed this"
    )]
    private readonly Stream _inner;

    public KeptOpen(Stream inner)
    {
        this._inner = inner;
    }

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
        this._inner.Flush();
    }

    public override Task FlushAsync(CancellationToken cancellationToken)
    {
        return this._inner.FlushAsync(cancellationToken);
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
        this._inner.Write(buffer: buffer, offset: offset, count: count);
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        this._inner.Write(buffer);
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        return this._inner.WriteAsync(buffer: buffer, cancellationToken: cancellationToken);
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        return this._inner.WriteAsync(
            buffer: buffer,
            offset: offset,
            count: count,
            cancellationToken: cancellationToken
        );
    }
}
