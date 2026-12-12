using System;

namespace Credfeto.Orchestrator.Jq;

// found_string (jv_parse.c): the bytes between a string's quotes are unescaped into bytes, a \u escape as the UTF-8 of
// its code point (jvp_utf8_encode, so a lone low surrogate becomes ED B0 80), and only then is the whole string decoded
// as jq decodes bytes (JqUtf8.Decode). A sequence that is not UTF-8 can so take in bytes an escape produced: a lead
// byte cut short at the end of the string swallows what follows it, escaped newline included, as one U+FFFD.
internal static class JqStringToken
{
    private const byte LAST_CONTROL = 0x1F;

    public static string Decode(ReadOnlySpan<byte> token)
    {
        // Every escape is at least as long as the bytes it stands for
        byte[] bytes = new byte[token.Length];
        int length = 0;
        int index = 0;

        while (index < token.Length)
        {
            byte current = token[index++];

            if (current == '\\')
            {
                index = Unescape(token: token, index: index, bytes: bytes, length: ref length);
            }
            else if (current <= LAST_CONTROL)
            {
                throw new JqException("Invalid string: control characters from U+0000 through U+001F must be escaped");
            }
            else
            {
                bytes[length++] = current;
            }
        }

        return JqUtf8.Decode(bytes.AsSpan(start: 0, length: length));
    }

    // The escape whose backslash came just before index; returns the index after it
    private static int Unescape(ReadOnlySpan<byte> token, int index, byte[] bytes, ref int length)
    {
        if (index >= token.Length)
        {
            throw new JqException("Expected escape character at end of string");
        }

        byte escape = token[index];
        byte? simple = escape switch
        {
            (byte)'\\' or (byte)'"' or (byte)'/' => escape,
            (byte)'b' => (byte)'\b',
            (byte)'f' => (byte)'\f',
            (byte)'t' => (byte)'\t',
            (byte)'n' => (byte)'\n',
            (byte)'r' => (byte)'\r',
            (byte)'u' => null,
            _ => throw new JqException("Invalid escape"),
        };

        if (simple is not null)
        {
            bytes[length++] = simple.Value;

            return index + 1;
        }

        int end = CodePoint(token: token, index: index + 1, codePoint: out int codePoint);
        length += Encode(codePoint: codePoint, bytes: bytes.AsSpan(length));

        return end;
    }

    // The code point of \uXXXX (or of a \uXXXX\uXXXX surrogate pair) whose hex digits start at index; returns the
    // index after it
    private static int CodePoint(ReadOnlySpan<byte> token, int index, out int codePoint)
    {
        if (index + 4 > token.Length)
        {
            throw new JqException("Invalid \\uXXXX escape");
        }

        codePoint = Hex4(token[index..]);

        if (codePoint < 0)
        {
            throw new JqException("Invalid characters in \\uXXXX escape");
        }

        index += 4;

        if (codePoint is < 0xD800 or > 0xDBFF)
        {
            return index;
        }

        int low =
            index + 6 <= token.Length && token[index] == '\\' && token[index + 1] == 'u'
                ? Hex4(token[(index + 2)..])
                : -1;

        if (low is < 0xDC00 or > 0xDFFF)
        {
            throw new JqException("Invalid \\uXXXX\\uXXXX surrogate pair escape");
        }

        codePoint = 0x10000 + (((codePoint - 0xD800) << 10) | (low - 0xDC00));

        return index + 6;
    }

    // unhex4: four hex digits, or -1
    private static int Hex4(ReadOnlySpan<byte> hex)
    {
        int value = 0;

        foreach (byte digit in hex[..4])
        {
            int nibble = digit switch
            {
                >= (byte)'0' and <= (byte)'9' => digit - '0',
                >= (byte)'a' and <= (byte)'f' => digit - 'a' + 10,
                >= (byte)'A' and <= (byte)'F' => digit - 'A' + 10,
                _ => -1,
            };

            if (nibble < 0)
            {
                return -1;
            }

            value = (value << 4) | nibble;
        }

        return value;
    }

    // jvp_utf8_encode: surrogates are encoded like any other code point
    private static int Encode(int codePoint, Span<byte> bytes)
    {
        if (codePoint <= 0x7F)
        {
            bytes[0] = (byte)codePoint;

            return 1;
        }

        if (codePoint <= 0x7FF)
        {
            bytes[0] = (byte)(0xC0 | (codePoint >> 6));
            bytes[1] = Continuation(codePoint);

            return 2;
        }

        if (codePoint <= 0xFFFF)
        {
            bytes[0] = (byte)(0xE0 | (codePoint >> 12));
            bytes[1] = Continuation(codePoint >> 6);
            bytes[2] = Continuation(codePoint);

            return 3;
        }

        bytes[0] = (byte)(0xF0 | (codePoint >> 18));
        bytes[1] = Continuation(codePoint >> 12);
        bytes[2] = Continuation(codePoint >> 6);
        bytes[3] = Continuation(codePoint);

        return 4;
    }

    private static byte Continuation(int bits)
    {
        return (byte)(0x80 | (bits & 0x3F));
    }
}
