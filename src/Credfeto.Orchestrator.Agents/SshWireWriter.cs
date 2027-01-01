using System;
using System.Buffers;
using System.Buffers.Binary;

namespace Credfeto.Orchestrator.Agents;

// Writes the ssh wire format as OpenSSH's sshbuf does: a u8 is one byte, a uint32 four big-endian bytes, a string a
// uint32 length then that many bytes, a C string a string of the value's bytes before its first NUL (sshbuf_put_cstring
// writes strlen bytes), and an mpint as sshbuf_put_bignum2_bytes writes one: the magnitude with its leading zero bytes
// dropped, a zero byte in front when its top bit is set, zero being the empty string
internal sealed class SshWireWriter
{
    private readonly ArrayBufferWriter<byte> _buffer = new();

    public SshWireWriter PutByte(byte value)
    {
        this._buffer.GetSpan(1)[0] = value;
        this._buffer.Advance(1);

        return this;
    }

    public SshWireWriter PutUInt32(uint value)
    {
        BinaryPrimitives.WriteUInt32BigEndian(destination: this._buffer.GetSpan(sizeof(uint)), value: value);
        this._buffer.Advance(sizeof(uint));

        return this;
    }

    public SshWireWriter PutRaw(ReadOnlySpan<byte> bytes)
    {
        this._buffer.Write(bytes);

        return this;
    }

    public SshWireWriter PutString(ReadOnlySpan<byte> value)
    {
        return this.PutUInt32((uint)value.Length).PutRaw(value);
    }

    public SshWireWriter PutCString(ReadOnlySpan<byte> value)
    {
        int nul = value.IndexOf((byte)0);

        ReadOnlySpan<byte> text = nul < 0 ? value : value[..nul];

        return this.PutString(text);
    }

    public SshWireWriter PutBignum(ReadOnlySpan<byte> magnitude)
    {
        int first = magnitude.IndexOfAnyExcept((byte)0);
        ReadOnlySpan<byte> value = first < 0 ? [] : magnitude[first..];

        return value.IsEmpty || (value[0] & 0x80) == 0
            ? this.PutString(value)
            : this.PutUInt32((uint)value.Length + 1).PutByte(0).PutRaw(value);
    }

    public byte[] ToArray()
    {
        return this._buffer.WrittenSpan.ToArray();
    }
}
