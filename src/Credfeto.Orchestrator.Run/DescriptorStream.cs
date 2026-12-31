using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Credfeto.Orchestrator.Run;

// A descriptor written as a child wrote it, with write(2) at the descriptor's own offset (slice 134 of 140 of #252,
// SelfCommands): a file bash opened for a command's stdout, or one opened for a redirection. Closed on dispose only
// when this stream opened it
[SupportedOSPlatform("linux")]
internal sealed class DescriptorStream : Stream
{
    // EINTR
    private const int INTERRUPTED = 4;

    private readonly bool _owned;
    private int _descriptor;

    public DescriptorStream(int descriptor, bool owned)
    {
        this._descriptor = descriptor;
        this._owned = owned;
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
        // Every write goes straight to the descriptor
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        ReadOnlySpan<byte> span = buffer.AsSpan(start: offset, length: count);
        this.Write(span);
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        byte[] rest = buffer.ToArray();

        while (rest.Length > 0)
        {
            nint written = NativeMethods.Write(descriptor: this._descriptor, buffer: rest, count: rest.Length);

            if (written < 0)
            {
                if (Marshal.GetLastPInvokeError() == INTERRUPTED)
                {
                    continue;
                }

                throw new IOException("The command's output could not be written");
            }

            rest = rest[(int)written..];
        }
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        throw new NotSupportedException();
    }

    public override void SetLength(long value)
    {
        throw new NotSupportedException();
    }

    protected override void Dispose(bool disposing)
    {
        if (this._owned && this._descriptor >= 0)
        {
            _ = NativeMethods.Close(this._descriptor);
            this._descriptor = -1;
        }

        base.Dispose(disposing);
    }
}
