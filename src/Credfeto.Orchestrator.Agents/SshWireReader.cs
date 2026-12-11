using System;
using System.Buffers.Binary;

namespace Credfeto.Orchestrator.Agents;

// Reads the ssh wire format as OpenSSH's sshbuf does: a u8 is one byte, a uint32 four big-endian bytes, a uint64
// eight, and a string a uint32 length then that many bytes. Each read takes what it read off the front of data; a read
// past the end fails and leaves data as it was. A C string, as OpenSSH reads it with sshbuf_get_cstring, is a string
// that may hold a NUL byte only as its last byte, and its value is the bytes before that NUL.
internal static class SshWireReader
{
    public static bool TryReadByte(ref ReadOnlySpan<byte> data, out byte value)
    {
        if (data.IsEmpty)
        {
            value = 0;

            return false;
        }

        value = data[0];
        data = data[1..];

        return true;
    }

    public static bool TryReadUInt32(ref ReadOnlySpan<byte> data, out uint value)
    {
        if (!BinaryPrimitives.TryReadUInt32BigEndian(source: data, value: out value))
        {
            return false;
        }

        data = data[sizeof(uint)..];

        return true;
    }

    public static bool TryReadUInt64(ref ReadOnlySpan<byte> data, out ulong value)
    {
        if (!BinaryPrimitives.TryReadUInt64BigEndian(source: data, value: out value))
        {
            return false;
        }

        data = data[sizeof(ulong)..];

        return true;
    }

    public static bool TryReadString(ref ReadOnlySpan<byte> data, out ReadOnlySpan<byte> value)
    {
        if (
            !BinaryPrimitives.TryReadUInt32BigEndian(source: data, value: out uint length)
            || length > (uint)(data.Length - sizeof(uint))
        )
        {
            value = default;

            return false;
        }

        value = data.Slice(start: sizeof(uint), length: (int)length);
        data = data[(sizeof(uint) + (int)length)..];

        return true;
    }

    public static bool TryReadCString(ref ReadOnlySpan<byte> data, out ReadOnlySpan<byte> value)
    {
        ReadOnlySpan<byte> start = data;

        if (!TryReadString(data: ref data, value: out value))
        {
            return false;
        }

        int nul = value.IndexOf((byte)0);

        if (nul < 0)
        {
            return true;
        }

        if (nul != value.Length - 1)
        {
            data = start;
            value = default;

            return false;
        }

        value = value[..nul];

        return true;
    }
}
