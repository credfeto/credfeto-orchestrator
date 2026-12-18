using System;
using System.Text;

namespace Credfeto.Orchestrator.State;

// bash 5.3's $((name + 1)) for a variable whose value [[ =~ ^[0-9]+$ ]] took in the caller's locale (probed against
// bash 5.3.20): the value is evaluated as an expression of its own. Its ASCII digits at the start are one number
// token, read as strlong reads it (a leading 0 makes it octal, so 8 or 9 in it is "value too great for base", and the
// value wraps modulo 2^64 however long it is); a non-ASCII digit (which an English collation lets [0-9] take) is no
// token bash knows: first, it is "operand expected", after the number "invalid arithmetic operator". An error aborts
// the function bash runs it in, so the caller's $(...) ends with status 1 and the message on stderr.
public static class BashArithmetic
{
    private const int DECIMAL = 10;
    private const int OCTAL = 8;

    // The value plus one as bash prints it (a signed 64-bit integer), or false and bash's message, without the
    // "<script>: line <n>: " it starts with
    public static bool TryIncrement(ReadOnlySpan<byte> value, out long result, out string error)
    {
        result = 0;
        int digits = value.IndexOfAnyExceptInRange(lowInclusive: (byte)'0', highInclusive: (byte)'9');
        digits = digits < 0 ? value.Length : digits;
        string text = Encoding.UTF8.GetString(value);

        if (digits == 0)
        {
            error = $"{text}: arithmetic syntax error: operand expected (error token is \"{text}\")";

            return false;
        }

        ReadOnlySpan<byte> number = value[..digits];

        if (!TryNumber(number: number, value: out ulong parsed))
        {
            string token = Encoding.ASCII.GetString(number);
            error = $"{token}: value too great for base (error token is \"{token}\")";

            return false;
        }

        if (digits < value.Length)
        {
            string rest = Encoding.UTF8.GetString(value[digits..]);
            error = $"{text}: arithmetic syntax error: invalid arithmetic operator (error token is \"{rest}\")";

            return false;
        }

        error = string.Empty;
        result = unchecked((long)(parsed + 1));

        return true;
    }

    // $((value)) for a value of ASCII digits only, as bash reads it (octal after a leading 0, wrapping modulo 2^64), or
    // false for an empty value, any other byte, or an 8 or 9 in an octal value (bash's "value too great for base")
    public static bool TryValue(ReadOnlySpan<byte> value, out long result)
    {
        result = 0;

        if (value.IsEmpty || value.IndexOfAnyExceptInRange(lowInclusive: (byte)'0', highInclusive: (byte)'9') >= 0)
        {
            return false;
        }

        if (!TryNumber(number: value, value: out ulong parsed))
        {
            return false;
        }

        result = unchecked((long)parsed);

        return true;
    }

    // strlong over ASCII digits: octal after a leading 0 (a 0 alone is 0), else decimal, wrapping as bash's intmax_t
    // arithmetic does; false for a digit too great for the base
    private static bool TryNumber(ReadOnlySpan<byte> number, out ulong value)
    {
        value = 0;
        int radix = number.Length > 1 && number[0] == (byte)'0' ? OCTAL : DECIMAL;

        foreach (byte digit in number)
        {
            uint each = (uint)(digit - '0');

            if (each >= radix)
            {
                return false;
            }

            value = unchecked(value * (uint)radix + each);
        }

        return true;
    }
}
