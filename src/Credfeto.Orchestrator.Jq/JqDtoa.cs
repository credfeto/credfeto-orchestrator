using System;
using System.Globalization;
using System.Text;

namespace Credfeto.Orchestrator.Jq;

// jvp_dtoa_fmt (jv_dtoa.c): how jq 1.8.2 prints a double that is not a literal. The shortest digits that read back as
// the same double (dtoa mode 0, which .NET's round-trip format also gives), then plain notation unless the decimal
// point is 4 or more places before the first digit or more than 15 places after the last, where it is d.ddde+XX
// with at least two exponent digits (1e+16, 1e-05, 1.7976931348623157e+308).
public static class JqDtoa
{
    private const int SMALLEST_PLAIN_POINT = -3;
    private const int PLAIN_EXTRA_ZEROS = 15;

    public static string Format(double value)
    {
        (bool negative, string digits, int point) = ShortestDigits(value);
        StringBuilder text = new();

        if (negative)
        {
            text.Append('-');
        }

        if (point < SMALLEST_PLAIN_POINT || point > digits.Length + PLAIN_EXTRA_ZEROS)
        {
            text.Append(digits[0]);

            if (digits.Length > 1)
            {
                text.Append('.').Append(digits.AsSpan(1));
            }

            int exponent = point - 1;

            return text.Append('e')
                .Append(exponent < 0 ? '-' : '+')
                .Append(Math.Abs(exponent).ToString(format: "D2", provider: CultureInfo.InvariantCulture))
                .ToString();
        }

        if (point <= 0)
        {
            return text.Append("0.").Append(value: '0', repeatCount: -point).Append(digits).ToString();
        }

        if (point >= digits.Length)
        {
            return text.Append(digits).Append(value: '0', repeatCount: point - digits.Length).ToString();
        }

        return text.Append(digits.AsSpan(start: 0, length: point)).Append('.').Append(digits.AsSpan(point)).ToString();
    }

    // dtoa's sign, digits (no leading or trailing zeros; "0" for a zero) and decimal point position (decpt: the
    // value is 0.digits times ten to the point), from .NET's shortest round-trip text
    private static (bool Negative, string Digits, int Point) ShortestDigits(double value)
    {
        string text = value.ToString(format: "R", provider: CultureInfo.InvariantCulture);
        bool negative = text[0] == '-';
        ReadOnlySpan<char> unsigned = negative ? text.AsSpan(1) : text.AsSpan();
        int marker = unsigned.IndexOf('E');
        int exponent =
            marker < 0
                ? 0
                : int.Parse(
                    s: unsigned[(marker + 1)..],
                    style: NumberStyles.AllowLeadingSign,
                    provider: CultureInfo.InvariantCulture
                );
        ReadOnlySpan<char> mantissa = marker < 0 ? unsigned : unsigned[..marker];
        int dot = mantissa.IndexOf('.');
        string whole = dot < 0 ? mantissa.ToString() : string.Concat(mantissa[..dot], mantissa[(dot + 1)..]);
        int point = (dot < 0 ? mantissa.Length : dot) + exponent;
        string significant = whole.TrimStart('0');
        point -= whole.Length - significant.Length;
        significant = significant.TrimEnd('0');

        return significant.Length == 0 ? (negative, "0", 1) : (negative, significant, point);
    }
}
