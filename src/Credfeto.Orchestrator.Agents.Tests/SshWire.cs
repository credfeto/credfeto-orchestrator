using System;
using System.Buffers.Binary;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;

namespace Credfeto.Orchestrator.Agents.Tests;

// Builds ssh-agent replies for the tests: uint32s, strings, mpints and public key blobs in the ssh wire format
internal static class SshWire
{
    public const byte IdentitiesAnswer = 12;

    public static byte[] U32(uint value)
    {
        byte[] bytes = new byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32BigEndian(destination: bytes, value: value);

        return bytes;
    }

    public static byte[] U64(ulong value)
    {
        byte[] bytes = new byte[sizeof(ulong)];
        BinaryPrimitives.WriteUInt64BigEndian(destination: bytes, value: value);

        return bytes;
    }

    public static byte[] Str(byte[] value)
    {
        return [.. U32((uint)value.Length), .. value];
    }

    public static byte[] Str(string value)
    {
        return Str(Encoding.UTF8.GetBytes(value));
    }

    // The bytes of one key entry: its blob and its comment
    public static byte[] Entry(byte[] blob, byte[] comment)
    {
        return [.. Str(blob), .. Str(comment)];
    }

    public static byte[] Entry(byte[] blob)
    {
        return Entry(blob: blob, comment: "c"u8.ToArray());
    }

    // What a test's reply builder throws for a name it does not know
    public static ArgumentOutOfRangeException NoSuchReply(string name)
    {
        return new(paramName: nameof(name), actualValue: name, message: "No such reply");
    }

    // An identities answer holding one key, with the comment "c"
    public static byte[] One(byte[] blob)
    {
        return Answer(1, Entry(blob));
    }

    // An identities answer: the type, the count, then the entries as given (so a count can disagree with them)
    public static byte[] Answer(uint count, params byte[][] entries)
    {
        return [IdentitiesAnswer, .. U32(count), .. entries.SelectMany(entry => entry)];
    }

    public static byte[] Ed25519(int keyBytes = 32, string type = "ssh-ed25519")
    {
        return [.. Str(type), .. Str([.. Enumerable.Repeat(element: (byte)1, count: keyBytes)])];
    }

    // The generator point of each NIST curve, uncompressed: a point ssh-add accepts
    public static byte[] Generator(int bits)
    {
        return Convert.FromHexString(
            bits switch
            {
                256 => "046b17d1f2e12c4247f8bce6e563a440f277037d812deb33a0f4a13945d898c296"
                    + "4fe342e2fe1a7f9b8ee7eb4a7c0f9e162bce33576b315ececbb6406837bf51f5",
                384 => "04aa87ca22be8b05378eb1c71ef320ad746e1d3b628ba79b98"
                    + "59f741e082542a385502f25dbf55296c3a545e3872760ab7"
                    + "3617de4a96262c6f5d9e98bf9292dc29f8f41dbd289a147c"
                    + "e9da3113b5f0b8c00a60b1ce1d7e819d7a431d7c90ea0e5f",
                521 => "0400c6858e06b70404e9cd9e3ecb662395b4429c648139053fb521f828af606b4d"
                    + "3dbaa14b5e77efe75928fe1dc127a2ffa8de3348b3c1856a429bf97e7e31c2e5bd66"
                    + "011839296a789a3bc0045c8a5fb42c7d1bd998f54449579b446817afbd17273e66"
                    + "2c97ee72995ef42640c550b9013fad0761353c7086a272c24088be94769fd16650",
                _ => throw new ArgumentOutOfRangeException(nameof(bits), actualValue: bits, message: "No such curve"),
            }
        );
    }

    // An ECDSA key on the curve of the given bits, its generator point unless another point is given
    public static byte[] Ecdsa(int bits = 256, byte[]? point = null, string? curve = null, string? type = null)
    {
        string own = "nistp" + bits.ToString(CultureInfo.InvariantCulture);

        return [.. Str(type ?? "ecdsa-sha2-" + own), .. Str(curve ?? own), .. Str(point ?? Generator(bits))];
    }

    // An RSA key with the exponent and a modulus of the given bits, top and bottom bits set
    public static byte[] Rsa(uint exponent, int modulusBits)
    {
        return [.. Str("ssh-rsa"), .. Mpint(Number(exponent)), .. Mpint(Modulus(modulusBits))];
    }

    public static byte[] Modulus(int bits)
    {
        byte[] magnitude = new byte[(bits + 7) / 8];
        magnitude[0] = (byte)(1 << ((bits - 1) % 8));
        magnitude[^1] |= 1;

        return magnitude;
    }

    public static byte[] Number(uint value)
    {
        return Magnitude(U32(value));
    }

    // A number's big-endian bytes with no leading zero byte (none at all for 0)
    public static byte[] Magnitude(BigInteger value)
    {
        return value.IsZero ? [] : value.ToByteArray(isUnsigned: true, isBigEndian: true);
    }

    public static byte[] Magnitude(byte[] bytes)
    {
        int first = Array.FindIndex(array: bytes, match: b => b != 0);

        return first < 0 ? [] : bytes[first..];
    }

    // A positive mpint: the magnitude, with a zero byte in front when its top bit is set
    public static byte[] Mpint(byte[] magnitude)
    {
        return magnitude.Length > 0 && (magnitude[0] & 0x80) != 0 ? Str([0, .. magnitude]) : Str(magnitude);
    }
}
