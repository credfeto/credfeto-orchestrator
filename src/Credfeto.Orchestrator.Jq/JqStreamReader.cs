using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Jq;

// How jq 1.8.2 reads a stream of JSON texts (jv_parse.c, with decNumber for numbers), for input bash hands jq that
// may be any text: Values holds every text read before the first one that is not JSON, and Complete is false when
// there was such a text. The text must already be decoded as jq decodes bytes (JqUtf8.Decode), with no byte order mark.
// Where it differs from System.Text.Json (JqParser.ParseStream):
// - texts need nothing between them: 1["a"] and "a""b" are two texts each
// - a number is anything decNumber reads: a leading + or a bare point (+1, .5, 1.), inf or infinity and nan or snan
//   in any case (nan is a number that prints as null, an infinity the largest double), and one whose adjusted
//   exponent passes 999999999 is an infinity; a word starting with n is null or nan
// - \u escapes: a lone low surrogate reads as U+FFFD, a high one not followed by an escaped low one is an error
// - an object's repeated key keeps its first place and its last value
// - at most 10000 arrays and objects inside one another
// Only whitespace jq knows (space, tab, CR, LF) separates; a control character in a string must be escaped.
// One limit: a number whose last digit's exponent is below -1999999997 (where jq's decNumber arithmetic wraps) is
// taken as not JSON.
public static class JqStreamReader
{
    private const int MAXIMUM_DEPTH = 10000;
    private const long LARGEST_ADJUSTED_EXPONENT = 999_999_999;
    private const long SMALLEST_EXPONENT = -1_999_999_997;
    private const int LONGEST_EXPONENT_DIGITS = 15;
    private const string LARGEST_DOUBLE = "1.7976931348623157e+308";

    public static JqInput Read(string text)
    {
        List<JqValue> values = [];
        int index = 0;

        try
        {
            while (SkipWhitespace(text: text, index: ref index))
            {
                values.Add(ReadValue(text: text, index: ref index, depth: 0));
            }

            return new(Values: values, Complete: true);
        }
        catch (JqException)
        {
            return new(Values: values, Complete: false);
        }
    }

    // Moves past whitespace; false at the end of the text
    private static bool SkipWhitespace(string text, ref int index)
    {
        while (index < text.Length && text[index] is ' ' or '\t' or '\r' or '\n')
        {
            index++;
        }

        return index < text.Length;
    }

    private static JqValue ReadValue(string text, ref int index, int depth)
    {
        return text[index] switch
        {
            '[' => ReadArray(text: text, index: ref index, depth: Deeper(depth)),
            '{' => ReadObject(text: text, index: ref index, depth: Deeper(depth)),
            '"' => JqValue.FromString(ReadString(text: text, index: ref index)),
            ']' or '}' or ':' or ',' => throw new JqException("Unexpected " + text[index]),
            _ => ReadLiteral(text: text, index: ref index),
        };
    }

    private static int Deeper(int depth)
    {
        return depth < MAXIMUM_DEPTH ? depth + 1 : throw new JqException("Exceeds depth limit for parsing");
    }

    private static JqValue ReadArray(string text, ref int index, int depth)
    {
        List<JqValue> items = [];
        index++;

        if (Next(text: text, index: ref index) == ']')
        {
            index++;

            return JqValue.FromArray(items);
        }

        while (true)
        {
            items.Add(ReadValue(text: text, index: ref index, depth: depth));

            if (!MoreItems(text: text, index: ref index, close: ']'))
            {
                return JqValue.FromArray(items);
            }

            Next(text: text, index: ref index);
        }
    }

    private static JqValue ReadObject(string text, ref int index, int depth)
    {
        List<JqProperty> properties = [];
        Dictionary<string, int> places = [with(StringComparer.Ordinal)];
        index++;

        if (Next(text: text, index: ref index) == '}')
        {
            index++;

            return JqValue.FromObject(properties);
        }

        while (true)
        {
            string name =
                text[index] == '"'
                    ? ReadString(text: text, index: ref index)
                    : throw new JqException("Object keys must be strings");

            if (Next(text: text, index: ref index) != ':')
            {
                throw new JqException("Objects must consist of key:value pairs");
            }

            index++;
            Next(text: text, index: ref index);
            JqProperty property = new(Name: name, Value: ReadValue(text: text, index: ref index, depth: depth));

            if (places.TryGetValue(key: name, value: out int place))
            {
                properties[place] = property;
            }
            else
            {
                places.Add(key: name, value: properties.Count);
                properties.Add(property);
            }

            if (!MoreItems(text: text, index: ref index, close: '}'))
            {
                return JqValue.FromObject(properties);
            }

            Next(text: text, index: ref index);
        }
    }

    // After an item: true past a comma (more follow), false past the closing bracket
    private static bool MoreItems(string text, ref int index, char close)
    {
        char separator = Next(text: text, index: ref index);
        index++;

        if (separator == ',')
        {
            return true;
        }

        return separator == close ? false : throw new JqException("Expected separator between values");
    }

    // The next character that is not whitespace, which must be there
    private static char Next(string text, ref int index)
    {
        return SkipWhitespace(text: text, index: ref index)
            ? text[index]
            : throw new JqException("Unfinished JSON term");
    }

    private static string ReadString(string text, ref int index)
    {
        StringBuilder value = new();
        index++;

        while (true)
        {
            if (index >= text.Length)
            {
                throw new JqException("Unfinished string");
            }

            char current = text[index];

            switch (current)
            {
                case '"':
                    index++;

                    return value.ToString();
                case '\\':
                    index = ReadEscape(text: text, index: index, value: value);

                    break;
                case < ' ':
                    throw new JqException("Control characters must be escaped");
                default:
                    value.Append(current);
                    index++;

                    break;
            }
        }
    }

    // Reads the escape at index (its backslash); returns the index after it
    private static int ReadEscape(string text, int index, StringBuilder value)
    {
        char escape = index + 1 < text.Length ? text[index + 1] : throw new JqException("Unfinished string");
        char? simple = escape switch
        {
            '"' => '"',
            '\\' => '\\',
            '/' => '/',
            'b' => '\b',
            'f' => '\f',
            'n' => '\n',
            'r' => '\r',
            't' => '\t',
            _ => null,
        };

        if (simple is not null)
        {
            value.Append(simple.Value);

            return index + 2;
        }

        int codePoint = escape == 'u' ? Hex4(text: text, at: index + 2) : throw new JqException("Invalid escape");

        if (codePoint is >= 0xD800 and <= 0xDBFF)
        {
            int low =
                index + 7 < text.Length && text[index + 6] == '\\' && text[index + 7] == 'u'
                    ? Hex4(text: text, at: index + 8)
                    : -1;

            if (low is < 0xDC00 or > 0xDFFF)
            {
                throw new JqException("Invalid \\uXXXX\\uXXXX surrogate pair escape");
            }

            value.Append(char.ConvertFromUtf32(0x10000 + ((codePoint - 0xD800) << 10) + (low - 0xDC00)));

            return index + 12;
        }

        value.Append(codePoint is >= 0xDC00 and <= 0xDFFF ? '�' : (char)codePoint);

        return index + 6;
    }

    private static int Hex4(string text, int at)
    {
        if (
            at + 4 > text.Length
            || !int.TryParse(
                s: text.AsSpan(start: at, length: 4),
                style: NumberStyles.AllowHexSpecifier,
                provider: CultureInfo.InvariantCulture,
                result: out int value
            )
        )
        {
            throw new JqException("Invalid escape");
        }

        return value;
    }

    // true, false, null, nan or a number: everything up to whitespace, a bracket, a colon, a comma or a quote
    private static JqValue ReadLiteral(string text, ref int index)
    {
        int start = index;

        while (index < text.Length && !EndsLiteral(text[index]))
        {
            index++;
        }

        string token = text[start..index];

        return token[0] switch
        {
            't' => IsToken(token: token, word: "true") ? JqValue.True : throw Invalid(token),
            'f' => IsToken(token: token, word: "false") ? JqValue.False : throw Invalid(token),
            'n' when IsToken(token: token, word: "null") => JqValue.Null,
            'n' => IsToken(token: token, word: "nan") ? JqValue.NaN : throw Invalid(token),
            _ => ReadNumber(token),
        };
    }

    private static bool IsToken(string token, string word)
    {
        return StringComparer.Ordinal.Equals(x: token, y: word);
    }

    private static bool EndsLiteral(char current)
    {
        return current is ' ' or '\t' or '\r' or '\n' or '[' or ']' or '{' or '}' or ':' or ',' or '"';
    }

    private static JqException Invalid(string token)
    {
        return new("Invalid literal " + token);
    }

    private static JqValue ReadNumber(string token)
    {
        bool negative = token[0] == '-';
        string unsigned = token[0] is '-' or '+' ? token[1..] : token;

        if (IsWord(unsigned: unsigned, word: "nan") || IsWord(unsigned: unsigned, word: "snan"))
        {
            return JqValue.NaN;
        }

        if (IsWord(unsigned: unsigned, word: "inf") || IsWord(unsigned: unsigned, word: "infinity"))
        {
            return Largest(negative);
        }

        (string digits, long exponent) = Decimal(unsigned: unsigned, token: token);
        string significant = digits.TrimStart('0');
        string literal = negative ? "-" + unsigned : unsigned;

        if (significant.Length == 0)
        {
            // decNumber keeps a zero's exponent at the largest there is
            if (exponent <= LARGEST_ADJUSTED_EXPONENT)
            {
                return JqValue.FromNumberLiteral(literal);
            }

            return JqValue.FromNumberText(text: negative ? "-0E+999999999" : "0E+999999999", number: 0);
        }

        return exponent + significant.Length - 1 > LARGEST_ADJUSTED_EXPONENT
            ? Largest(negative)
            : JqValue.FromNumberLiteral(literal);
    }

    private static bool IsWord(string unsigned, string word)
    {
        return StringComparer.OrdinalIgnoreCase.Equals(x: unsigned, y: word);
    }

    private static JqValue Largest(bool negative)
    {
        return JqValue.FromNumberText(
            text: negative ? "-" + LARGEST_DOUBLE : LARGEST_DOUBLE,
            number: negative ? double.MinValue : double.MaxValue
        );
    }

    // The digits of a decimal (without its sign) and the exponent of its last digit: digits [. digits] or . digits,
    // at least one digit, then an optional e or E, an optional sign and at least one digit
    private static (string Digits, long Exponent) Decimal(string unsigned, string token)
    {
        int marker = unsigned.IndexOfAny(['e', 'E']);
        string mantissa = marker < 0 ? unsigned : unsigned[..marker];
        string exponentText = marker < 0 ? "0" : unsigned[(marker + 1)..];
        int point = mantissa.IndexOf('.', StringComparison.Ordinal);
        string whole = point < 0 ? mantissa : mantissa[..point];
        string fraction = point < 0 ? string.Empty : mantissa[(point + 1)..];
        string exponentDigits =
            exponentText.Length != 0 && exponentText[0] is '+' or '-' ? exponentText[1..] : exponentText;

        if (
            whole.Length + fraction.Length == 0
            || !AllDigits(whole)
            || !AllDigits(fraction)
            || exponentDigits.Length == 0
            || !AllDigits(exponentDigits)
        )
        {
            throw Invalid(token);
        }

        string exponentValue = exponentDigits.TrimStart('0');

        if (exponentValue.Length > LONGEST_EXPONENT_DIGITS)
        {
            if (exponentText[0] == '-')
            {
                throw Invalid(token);
            }

            return (whole + fraction, long.MaxValue / 2);
        }

        long exponent =
            exponentValue.Length == 0 ? 0 : long.Parse(s: exponentValue, provider: CultureInfo.InvariantCulture);
        long last = (exponentText[0] == '-' ? -exponent : exponent) - fraction.Length;

        return last < SMALLEST_EXPONENT ? throw Invalid(token) : (whole + fraction, last);
    }

    private static bool AllDigits(string text)
    {
        return text.All(char.IsAsciiDigit);
    }
}
