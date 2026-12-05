using System;
using System.Globalization;
using System.Text;

namespace Credfeto.Orchestrator.Discord;

// lib/discord's truncate_for_display and discord_text_slice: jq -Rsr cuts the text to max_len code points, the first
// appending the notice when it cut anything, then prints its newline
public static class DisplayTruncation
{
    public const string Notice = "\n... (truncated; see the run log for the full list)";

    public static string Truncate(string text, string maxLength)
    {
        int? cut = CutAt(text: text, limit: MaximumLength(maxLength));

        return cut is null ? text + "\n" : text[..cut.Value] + Notice + "\n";
    }

    // jq -Rsr '.[0:max_len]': the same cut, with no notice
    public static string Slice(string text, string maxLength)
    {
        int? cut = CutAt(text: text, limit: MaximumLength(maxLength));

        return (cut is null ? text : text[..cut.Value]) + "\n";
    }

    // The UTF-16 index where the text's code point number limit starts, or null when the text has no more than limit
    // code points
    private static int? CutAt(string text, long limit)
    {
        int length = 0;
        int index = 0;

        foreach (Rune rune in text.EnumerateRunes())
        {
            if (length == limit)
            {
                return index;
            }

            length++;
            index += rune.Utf16SequenceLength;
        }

        return null;
    }

    // The --argjson max_len: only a plain non-negative JSON integer, which jq reads as written; jq fails on some
    // other texts and reads the rest in its own way, so bash handles them
    private static long MaximumLength(string maxLength)
    {
        if (maxLength.Length == 0 || maxLength[0] == '-' || !DiscordTextInput.IsPlainInteger(maxLength))
        {
            throw new DiscordRefusedException($"--max-length {maxLength} is not a plain non-negative JSON integer");
        }

        return long.Parse(s: maxLength, style: NumberStyles.None, provider: CultureInfo.InvariantCulture);
    }
}
