using System;
using System.Buffers;
using System.IO;
using System.Text;

namespace Credfeto.Orchestrator.Prompts;

// Text as bash holds it: bytes, which need not be UTF-8. Decode reads UTF-8 and keeps each byte that is not part of a
// UTF-8 character as a lone low surrogate, U+DC80 to U+DCFF for the bytes 0x80 to 0xFF (no UTF-8 decodes to a lone
// surrogate, so the two cannot meet); Encode writes those back as the bytes they stand for. So Encode(Decode(b)) is b
// for any bytes, and a prompt holding text that is not UTF-8 is printed exactly as bash's heredocs print it
public static class RawText
{
    private const int FIRST_ESCAPE = 0xDC80;
    private const int LAST_ESCAPE = 0xDCFF;

    public static string Decode(ReadOnlySpan<byte> bytes)
    {
        StringBuilder text = new(bytes.Length);
        int index = 0;

        while (index < bytes.Length)
        {
            OperationStatus status = Rune.DecodeFromUtf8(
                source: bytes[index..],
                result: out Rune rune,
                bytesConsumed: out int consumed
            );

            if (status == OperationStatus.Done)
            {
                text.Append(rune);
                index += consumed;
            }
            else
            {
                text.Append((char)(FIRST_ESCAPE + bytes[index] - 0x80));
                index++;
            }
        }

        return text.ToString();
    }

    public static byte[] Encode(string text)
    {
        using MemoryStream bytes = new(text.Length);
        Span<byte> buffer = stackalloc byte[4];
        int index = 0;

        while (index < text.Length)
        {
            char current = text[index];

            if (current is >= (char)FIRST_ESCAPE and <= (char)LAST_ESCAPE)
            {
                bytes.WriteByte((byte)(current - FIRST_ESCAPE + 0x80));
                index++;

                continue;
            }

            Rune rune = Rune.GetRuneAt(input: text, index: index);
            int length = rune.EncodeToUtf8(buffer);
            bytes.Write(buffer[..length]);
            index += rune.Utf16SequenceLength;
        }

        return bytes.ToArray();
    }
}
