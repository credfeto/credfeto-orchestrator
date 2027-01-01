using System;

namespace Credfeto.Orchestrator.Agents;

// Decodes base64 as OpenSSH's sshbuf_b64tod does with b64_pton: the text is a C string, so it ends at its first NUL;
// whitespace (space, tab, newline, vertical tab, form feed, carriage return) is skipped anywhere; any other byte outside
// the alphabet fails; a text that ends part way through a group fails unless the group is padded (one byte of data and
// "==", or two bytes and "=", with only whitespace between and after the pads), and the bits a padded group leaves over
// must be zero. An empty text decodes to nothing.
public static class SshBase64
{
    private const byte PAD = (byte)'=';

    private const int SEXTET_BITS = 6;

    public static byte[]? Decode(ReadOnlySpan<byte> text)
    {
        int nul = text.IndexOf((byte)0);

        if (nul >= 0)
        {
            text = text[..nul];
        }

        byte[] target = new byte[text.Length + 1];
        int index = 0;
        int state = 0;
        int position = 0;

        while (position < text.Length)
        {
            byte ch = text[position++];

            if (IsSpace(ch))
            {
                continue;
            }

            if (ch == PAD)
            {
                return IsPaddingGood(text: text[position..], state: state) && target[index] == 0
                    ? target[..index]
                    : null;
            }

            int value = Value(ch);

            if (value < 0)
            {
                return null;
            }

            Put(target: target, index: ref index, state: ref state, value: value);
        }

        return state == 0 ? target[..index] : null;
    }

    // One sextet into the output, as b64_pton's four states place it
    private static void Put(byte[] target, ref int index, ref int state, int value)
    {
        switch (state)
        {
            case 0:
                target[index] = (byte)(value << 2);
                state = 1;

                break;
            case 1:
                target[index] |= (byte)(value >> 4);
                target[index + 1] = (byte)((value & 0x0f) << 4);
                index++;
                state = 2;

                break;
            case 2:
                target[index] |= (byte)(value >> 2);
                target[index + 1] = (byte)((value & 0x03) << SEXTET_BITS);
                index++;
                state = 3;

                break;
            default:
                target[index] |= (byte)value;
                index++;
                state = 0;

                break;
        }
    }

    // After the first pad: for one byte of data ("xx=") a second pad must follow, whitespace allowed before it; then only
    // whitespace may follow
    private static bool IsPaddingGood(ReadOnlySpan<byte> text, int state)
    {
        if (state is 0 or 1)
        {
            return false;
        }

        if (state == 2)
        {
            int next = IndexOfNonSpace(text);

            if (next < 0 || text[next] != PAD)
            {
                return false;
            }

            text = text[(next + 1)..];
        }

        return IndexOfNonSpace(text) < 0;
    }

    private static int IndexOfNonSpace(ReadOnlySpan<byte> text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (!IsSpace(text[i]))
            {
                return i;
            }
        }

        return -1;
    }

    // isspace in the C locale
    private static bool IsSpace(byte ch)
    {
        return ch is (byte)' ' or >= 0x09 and <= 0x0d;
    }

    private static int Value(byte ch)
    {
        return ch switch
        {
            >= (byte)'A' and <= (byte)'Z' => ch - 'A',
            >= (byte)'a' and <= (byte)'z' => ch - 'a' + 26,
            >= (byte)'0' and <= (byte)'9' => ch - '0' + 52,
            (byte)'+' => 62,
            (byte)'/' => 63,
            _ => -1,
        };
    }
}
