using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Credfeto.Orchestrator.Run;

// A descriptor read or written as a child read or wrote it, with read(2) and write(2) at the descriptor's own offset
// (slice 134 of 140 of #252, SelfCommands): a here-string's stdin, a file bash opened for a command's stdout, or a file
// opened for one. Closed on dispose only when this stream opened it
[SupportedOSPlatform("linux")]
internal sealed class DescriptorStream : Stream
{
    // EINTR
    private const int INTERRUPTED = 4;

    private readonly bool _owned;
    private readonly bool _reads;
    private int _descriptor;

    public DescriptorStream(int descriptor, bool reads, bool owned)
    {
        this._descriptor = descriptor;
        this._reads = reads;
        this._owned = owned;
    }

    public override bool CanRead => this._reads;

    public override bool CanSeek => false;

    public override bool CanWrite => !this._reads;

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
        Span<byte> span = buffer.AsSpan(start: offset, length: count);

        return this.Read(span);
    }

    public override int Read(Span<byte> buffer)
    {
        if (!this._reads || buffer.IsEmpty)
        {
            return 0;
        }

        byte[] chunk = new byte[buffer.Length];

        while (true)
        {
            nint read = NativeMethods.Read(descriptor: this._descriptor, buffer: chunk, count: chunk.Length);

            if (read >= 0)
            {
                chunk.AsSpan(start: 0, length: (int)read).CopyTo(buffer);

                return (int)read;
            }

            if (Marshal.GetLastPInvokeError() != INTERRUPTED)
            {
                throw new IOException("The command's input could not be read");
            }
        }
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
