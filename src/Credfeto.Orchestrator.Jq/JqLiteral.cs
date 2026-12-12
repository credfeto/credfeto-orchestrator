using System;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Jq;

// check_literal (jv_parse.c): the bytes between two tokens. A literal starting with t must be true, with f false, with
// nu null, and one starting with a quote is an error; anything else is the text before its first NUL byte read as
// decNumber reads a number (jvp_literal_number_new), where a NaN with a payload other than zeros is an error.
internal static class JqLiteral
{
    private const byte LAST_ASCII = 0x7F;
    private const long LARGEST_ADJUSTED_EXPONENT = 999_999_999;

    // decNumber's Etiny in jq's context (emin -999999999 less 147483647, from the digits jv.c's DEC_CONTEXT allows):
    // a number with a digit below it is rounded, half up, to a whole number of units at it
    private const long SMALLEST_EXPONENT = -1_147_483_646;
    private const int LONGEST_EXPONENT_DIGITS = 15;
    private const string LARGEST_DOUBLE = "1.7976931348623157e+308";

    public static JqValue Read(ReadOnlySpan<byte> token)
    {
        return token[0] switch
        {
            (byte)'t' => token.SequenceEqual("true"u8) ? JqValue.True : throw Invalid(),
            (byte)'f' => token.SequenceEqual("false"u8) ? JqValue.False : throw Invalid(),
            (byte)'\'' => throw new JqException("Invalid string literal; expected \", but got '"),
            (byte)'n' when token.Length > 1 && token[1] == 'u' => token.SequenceEqual("null"u8)
                ? JqValue.Null
                : throw Invalid(),
            _ => ReadNumber(token),
        };
    }

    private static JqValue ReadNumber(ReadOnlySpan<byte> token)
    {
        int end = token.IndexOf((byte)0);
        ReadOnlySpan<byte> text = end < 0 ? token : token[..end];

        if (text.IsEmpty || text.ContainsAnyExceptInRange(lowInclusive: (byte)1, highInclusive: LAST_ASCII))
        {
            throw Invalid();
        }

        return ReadNumber(Encoding.ASCII.GetString(text));
    }

    private static JqValue ReadNumber(string token)
    {
        bool negative = token[0] == '-';
        string unsigned = token[0] is '-' or '+' ? token[1..] : token;

        if (IsNaN(unsigned))
        {
            return JqValue.NaN;
        }

        if (IsWord(unsigned: unsigned, word: "inf") || IsWord(unsigned: unsigned, word: "infinity"))
        {
            return Largest(negative);
        }

        (string digits, long exponent) = Decimal(unsigned);
        string significant = digits.TrimStart('0');
        string literal = negative ? "-" + unsigned : unsigned;

        if (exponent < SMALLEST_EXPONENT)
        {
            return JqValue.FromNumberLiteral(
                (negative ? "-" : string.Empty)
                    + RoundToSmallest(digits: digits, exponent: exponent)
                    + "E"
                    + SMALLEST_EXPONENT.ToString(CultureInfo.InvariantCulture)
            );
        }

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

    // nan or snan in any case, then only zeros (a payload jq takes as none)
    private static bool IsNaN(string unsigned)
    {
        string payload;

        if (unsigned.StartsWith(value: "nan", comparisonType: StringComparison.OrdinalIgnoreCase))
        {
            payload = unsigned[3..];
        }
        else if (unsigned.StartsWith(value: "snan", comparisonType: StringComparison.OrdinalIgnoreCase))
        {
            payload = unsigned[4..];
        }
        else
        {
            return false;
        }

        if (payload.Any(static character => character != '0'))
        {
            throw Invalid();
        }

        return true;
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
    private static (string Digits, long Exponent) Decimal(string unsigned)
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
            throw Invalid();
        }

        string exponentValue = exponentDigits.TrimStart('0');

        if (exponentValue.Length > LONGEST_EXPONENT_DIGITS)
        {
            return (whole + fraction, exponentText[0] == '-' ? long.MinValue / 2 : long.MaxValue / 2);
        }

        long exponent =
            exponentValue.Length == 0 ? 0 : long.Parse(s: exponentValue, provider: CultureInfo.InvariantCulture);

        return (whole + fraction, (exponentText[0] == '-' ? -exponent : exponent) - fraction.Length);
    }

    // The digits, whose last has the exponent given (below SMALLEST_EXPONENT), rounded half up to units at
    // SMALLEST_EXPONENT (decNumber's subnormal rounding), so 15E-1147483647 is 2E-1147483646 and 4E-1147483647 is 0
    private static string RoundToSmallest(string digits, long exponent)
    {
        long dropped = SMALLEST_EXPONENT - exponent;

        if (dropped > digits.Length)
        {
            return "0";
        }

        int kept = digits.Length - (int)dropped;
        string units = digits[..kept].TrimStart('0');

        if (digits[kept] < '5')
        {
            return units.Length == 0 ? "0" : units;
        }

        return Increment(units);
    }

    // A run of decimal digits (possibly empty, for 0) plus one
    private static string Increment(string units)
    {
        char[] result = units.ToCharArray();

        for (int index = result.Length - 1; index >= 0; index--)
        {
            if (result[index] != '9')
            {
                result[index]++;

                return new(result);
            }

            result[index] = '0';
        }

        return "1" + new string(result);
    }

    private static bool AllDigits(string text)
    {
        return text.All(char.IsAsciiDigit);
    }

    private static JqException Invalid()
    {
        return new("Invalid literal");
    }
}
