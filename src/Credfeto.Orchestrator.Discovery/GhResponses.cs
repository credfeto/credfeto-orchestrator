using System;
using System.Globalization;
using System.Text;

namespace Credfeto.Orchestrator.Discovery;

// What gh does to a GitHub response before its --jq filter reads it (#252, slice 72 of ~95), so the reads of gh's
// output (BoardWrites.ResponseField, BoardWrites.SetupIssueNumber, GitHubResponses.ResponseField) print what gh prints:
// - go-gh's ASCII sanitiser (pkg/asciisanitizer, JSON mode) rewrites the response text first: each C0 and C1 control
//   character, as itself or as a \u00XX escape, becomes its caret notation (^@ to ^_), except tab, newline, vertical
//   tab and carriage return; an escape that follows an unpaired backslash keeps a backslash before its caret text, so
//   the text stays JSON
// - Go's JSON decoder then reads every surrogate escape that is not a high one followed at once by an escaped low one
//   as U+FFFD
// gh fails on a response that is not UTF-8 (the sanitiser's error), so the caller refuses such a response.
public static class GhResponses
{
    private const char BACKSLASH = '\\';
    private const string JSON_CONTROL_PREFIX = "\\u00";
    private const int JSON_ESCAPE_LENGTH = 6;
    private const string REPLACEMENT_ESCAPE = "\\ufffd";

    // The response as gh's --jq filter sees it
    public static string Prepare(string response)
    {
        return ReplaceUnpairedSurrogates(Sanitize(response));
    }

    // go-gh's Sanitizer.Transform with JSON set, over the whole text at once
    public static string Sanitize(string text)
    {
        StringBuilder sanitized = new(text.Length);
        bool addEscape = false;
        int index = 0;

        while (index < text.Length)
        {
            Rune rune = Rune.GetRuneAt(input: text, index: index);
            int size = rune.Utf16SequenceLength;

            string? caret = ControlCaret(rune.Value);

            if (caret is not null)
            {
                // A control character as itself; the escape state is left as it was
                sanitized.Append(caret);
                index += size;

                continue;
            }

            string? escaped = JsonControlCaret(text: text, index: index);

            if (escaped is not null)
            {
                if (addEscape)
                {
                    sanitized.Append(BACKSLASH);
                    addEscape = false;
                }

                sanitized.Append(escaped);
                index += JSON_ESCAPE_LENGTH;

                continue;
            }

            sanitized.Append(text, startIndex: index, count: size);
            addEscape = rune.Value == BACKSLASH && !addEscape;
            index += size;
        }

        return sanitized.ToString();
    }

    // Go's encoding/json reading of \u escapes: a high surrogate escape followed at once by an escaped low one is the
    // pair; any other surrogate escape is U+FFFD. Escapes are read in order, so an escaped backslash is never taken for
    // the start of one
    public static string ReplaceUnpairedSurrogates(string text)
    {
        StringBuilder replaced = new(text.Length);
        int index = 0;

        while (index < text.Length)
        {
            char c = text[index];

            if (c != BACKSLASH || index + 1 >= text.Length)
            {
                replaced.Append(c);
                index++;

                continue;
            }

            if (text[index + 1] != 'u')
            {
                replaced.Append(text, startIndex: index, count: 2);
                index += 2;

                continue;
            }

            int? unit = EscapedUnit(text: text, index: index);

            if (unit is null || !char.IsSurrogate((char)unit.Value))
            {
                replaced.Append(text, startIndex: index, count: Math.Min(JSON_ESCAPE_LENGTH, text.Length - index));
                index += JSON_ESCAPE_LENGTH;

                continue;
            }

            int? next = EscapedUnit(text: text, index: index + JSON_ESCAPE_LENGTH);

            if (char.IsHighSurrogate((char)unit.Value) && next is not null && char.IsLowSurrogate((char)next.Value))
            {
                replaced.Append(text, startIndex: index, count: JSON_ESCAPE_LENGTH * 2);
                index += JSON_ESCAPE_LENGTH * 2;

                continue;
            }

            replaced.Append(REPLACEMENT_ESCAPE);
            index += JSON_ESCAPE_LENGTH;
        }

        return replaced.ToString();
    }

    // The code unit a \uXXXX escape at index stands for, or null when there is none there
    private static int? EscapedUnit(string text, int index)
    {
        if (
            index + JSON_ESCAPE_LENGTH > text.Length
            || text[index] != BACKSLASH
            || text[index + 1] != 'u'
            || !int.TryParse(
                s: text.AsSpan(start: index + 2, length: 4),
                style: NumberStyles.AllowHexSpecifier,
                provider: CultureInfo.InvariantCulture,
                result: out int unit
            )
        )
        {
            return null;
        }

        return unit;
    }

    // mapControlToCaret: C0 and C1 control characters but tab, newline, vertical tab and carriage return
    private static string? ControlCaret(int codePoint)
    {
        if (codePoint is 0x09 or 0x0A or 0x0B or 0x0D)
        {
            return null;
        }

        return codePoint switch
        {
            < 0x20 => Caret(codePoint),
            >= 0x80 and < 0xA0 => Caret(codePoint - 0x80),
            _ => null,
        };
    }

    // mapJSONControlToCaret: a six-character \u00XX escape (hex digits in either case) of a C0 or C1 control
    // character but tab, newline, vertical tab and carriage return
    private static string? JsonControlCaret(string text, int index)
    {
        if (
            index + JSON_ESCAPE_LENGTH > text.Length
            || text.AsSpan(start: index, length: 4) is not JSON_CONTROL_PREFIX
            || !IsHexDigit(text[index + 4])
            || !IsHexDigit(text[index + 5])
        )
        {
            return null;
        }

        int codePoint = int.Parse(
            s: text.AsSpan(start: index + 4, length: 2),
            style: NumberStyles.AllowHexSpecifier,
            provider: CultureInfo.InvariantCulture
        );

        return ControlCaret(codePoint);
    }

    private static bool IsHexDigit(char c)
    {
        return char.IsAsciiHexDigit(c);
    }

    // ^@ for 0 to ^_ for 31; the backslash one is written as an escaped backslash, as go-gh writes it
    private static string Caret(int offset)
    {
        return offset == 0x1C ? "^\\\\" : "^" + (char)('@' + offset);
    }
}
