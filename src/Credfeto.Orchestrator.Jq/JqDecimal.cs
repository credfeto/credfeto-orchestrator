using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Credfeto.Orchestrator.Jq;

// A jq 1.8.2 number as tonumber, unary minus, + and the ordering sort_by and group_by use see it (jv.c, decNumber).
// A literal (what tonumber reads) keeps its decimal digits and exponent, so it prints as decNumber's
// to-scientific-string (1.50, 1E+2, -0) and two literals compare exactly; its double is decNumberReduce in decimal64
// with 17 digits (rounding half even) read by strtod. nan and arithmetic results are doubles: + takes both doubles,
// a double prints in jq's shortest dtoa form (1e+16, 1e-05), an infinity as the largest double and nan as null.
// Unary minus keeps a literal a literal.
[DebuggerDisplay("{ToJson()}")]
public sealed class JqDecimal
{
    // jq's decNumber context (jv.c tsd_dec_ctx_get): DEC_INIT_BASE's exponent limits, digits as many as the
    // exponent arithmetic allows, rounding half up
    private const long LARGEST_EXPONENT = 999_999_999;
    private const long SMALLEST_NORMAL_EXPONENT = -999_999_999;
    private const int CONTEXT_DIGITS = 147_483_648;
    private const long SMALLEST_EXPONENT = SMALLEST_NORMAL_EXPONENT - (CONTEXT_DIGITS - 1);

    // jvp_literal_number_new refuses a text longer than DEC_MAX_DIGITS
    private const int LONGEST_TEXT = 999_999_999;

    // decNumberFromString takes an exponent of up to ten digits starting with 1, else sets it to twice DECNUMMAXE
    private const int LONGEST_EXPONENT_DIGITS = 10;
    private const uint CERTAIN_OVERFLOW = 1_999_999_998;

    // jvp_literal_number_to_double: decimal64 with DEC_NUMBER_DOUBLE_PRECISION digits
    private const int DOUBLE_DIGITS = 17;
    private const int DOUBLE_LARGEST_ADJUSTED = 384;
    private const int DOUBLE_SMALLEST_ADJUSTED = -383;

    // jv_dump_term prints an infinity as the largest double
    private const string NULL_TEXT = "null";

    private const int PLAIN_SMALLEST_ADJUSTED = -6;

    public static readonly JqDecimal Zero = Literal(negative: false, coefficient: "0", exponent: 0);

    private readonly JqDecimalForm _form;
    private readonly bool _negative;
    private readonly string _coefficient;
    private readonly long _exponent;

    private JqDecimal(JqDecimalForm form, bool negative, string coefficient, long exponent, double value)
    {
        this._form = form;
        this._negative = negative;
        this._coefficient = coefficient;
        this._exponent = exponent;
        this.Value = value;
    }

    // jv_number_value
    public double Value { get; }

    // jvp_number_is_nan: only a double can be nan (tonumber turns a literal NaN into one)
    public bool IsNaN => this._form == JqDecimalForm.NATIVE && double.IsNaN(this.Value);

    // A number made by arithmetic or length: jv_number(x)
    public static JqDecimal FromDouble(double value)
    {
        return new(form: JqDecimalForm.NATIVE, negative: false, coefficient: string.Empty, exponent: 0, value: value);
    }

    // tonumber on a string (f_tonumber, jv_number_with_literal, decNumberFromString): null where jq raises an error.
    // The text must not hold a NUL (jq compares its length with strlen), nor be longer than DEC_MAX_DIGITS bytes,
    // then it is an optional sign and either digits with at most one point and an optional exponent (e or E, an
    // optional sign, digits), or inf/infinity in any case, or nan/snan in any case followed by zeros only (a payload
    // jq refuses). No space, no hex, no non-ASCII digit.
    public static JqDecimal? FromText(string text)
    {
        if (text.Contains('\0', StringComparison.Ordinal) || Encoding.UTF8.GetByteCount(text) > LONGEST_TEXT)
        {
            return null;
        }

        return new DecimalText(text).Read();
    }

    // jv_number_negate: a literal stays a literal (decNumberMinus: 0 - x, so a zero is positive), a double negates
    public JqDecimal Negate()
    {
        return this._form switch
        {
            JqDecimalForm.NATIVE => FromDouble(-this.Value),
            JqDecimalForm.INFINITY => Infinity(!this._negative),
            _ => Literal(
                negative: !this._negative && !IsZeroCoefficient(this._coefficient),
                coefficient: this._coefficient,
                exponent: this._exponent
            ),
        };
    }

    // binop_plus of two numbers: the sum of their doubles
    public static JqDecimal Add(JqDecimal left, JqDecimal right)
    {
        return FromDouble(left.Value + right.Value);
    }

    // jv_cmp of two numbers: a nan compares as null does with a number, so it is below everything, itself included
    // (whichever side it is on); two literals compare exactly (decNumberCompare), anything else by its double, where
    // equal doubles are equal
    public static int Compare(JqDecimal left, JqDecimal right)
    {
        if (left.IsNaN)
        {
            return -1;
        }

        if (right.IsNaN)
        {
            return 1;
        }

        if (left._form != JqDecimalForm.NATIVE && right._form != JqDecimalForm.NATIVE)
        {
            return CompareLiterals(left: left, right: right);
        }

        double x = left.Value;
        double y = right.Value;

        if (x < y)
        {
            return -1;
        }

        return x > y ? 1 : 0;
    }

    // jv_dump_term: nan as null, a finite literal as decNumberToString prints it, anything else as jvp_dtoa_fmt
    // prints its double, an infinity as the largest double
    public string ToJson()
    {
        if (this.IsNaN)
        {
            return NULL_TEXT;
        }

        return this._form == JqDecimalForm.LITERAL
            ? ScientificText(negative: this._negative, coefficient: this._coefficient, exponent: this._exponent)
            : JqDtoa.Format(Math.Clamp(value: this.Value, min: double.MinValue, max: double.MaxValue));
    }

    private static int CompareLiterals(JqDecimal left, JqDecimal right)
    {
        int leftSign = left.Sign();
        int rightSign = right.Sign();

        if (leftSign != rightSign)
        {
            return leftSign.CompareTo(rightSign);
        }

        bool leftInfinite = left._form == JqDecimalForm.INFINITY;
        bool rightInfinite = right._form == JqDecimalForm.INFINITY;

        if (leftInfinite || rightInfinite || leftSign == 0)
        {
            return leftSign * leftInfinite.CompareTo(rightInfinite);
        }

        return leftSign * CompareMagnitudes(left: left, right: right);
    }

    // Two non-zero finite literals of one sign: by adjusted exponent, then digit by digit
    private static int CompareMagnitudes(JqDecimal left, JqDecimal right)
    {
        long leftAdjusted = left._exponent + left._coefficient.Length - 1;
        long rightAdjusted = right._exponent + right._coefficient.Length - 1;

        if (leftAdjusted != rightAdjusted)
        {
            return leftAdjusted.CompareTo(rightAdjusted);
        }

        return Math.Sign(
            string.CompareOrdinal(strA: left._coefficient.TrimEnd('0'), strB: right._coefficient.TrimEnd('0'))
        );
    }

    private int Sign()
    {
        if (this._form == JqDecimalForm.LITERAL && IsZeroCoefficient(this._coefficient))
        {
            return 0;
        }

        return this._negative ? -1 : 1;
    }

    private static bool IsZeroCoefficient(string coefficient)
    {
        return coefficient.Length == 1 && coefficient[0] == '0';
    }

    private static JqDecimal Infinity(bool negative)
    {
        return new(
            form: JqDecimalForm.INFINITY,
            negative: negative,
            coefficient: string.Empty,
            exponent: 0,
            value: negative ? double.NegativeInfinity : double.PositiveInfinity
        );
    }

    private static JqDecimal Literal(bool negative, string coefficient, long exponent)
    {
        return new(
            form: JqDecimalForm.LITERAL,
            negative: negative,
            coefficient: coefficient,
            exponent: exponent,
            value: LiteralDouble(negative: negative, coefficient: coefficient, exponent: exponent)
        );
    }

    // jvp_literal_number_to_double: decNumberReduce to 17 digits (half even) in decimal64, whose exponent limits make
    // anything past 9.99..E+384 infinite and anything below 1E-383 a zero there (a double zero either way), then the
    // decimal's text read by strtod (rounding correctly, as .NET does)
    private static double LiteralDouble(bool negative, string coefficient, long exponent)
    {
        if (IsZeroCoefficient(coefficient))
        {
            return negative ? -0.0 : 0.0;
        }

        (string digits, long rounded) = RoundHalfEven(coefficient: coefficient, exponent: exponent);
        long adjusted = rounded + digits.Length - 1;

        if (adjusted > DOUBLE_LARGEST_ADJUSTED)
        {
            return negative ? double.NegativeInfinity : double.PositiveInfinity;
        }

        if (adjusted < DOUBLE_SMALLEST_ADJUSTED)
        {
            return negative ? -0.0 : 0.0;
        }

        string text = (negative ? "-" : string.Empty) + digits + "E" + rounded.ToString(CultureInfo.InvariantCulture);

        return double.Parse(s: text, style: NumberStyles.Float, provider: CultureInfo.InvariantCulture);
    }

    private static (string Digits, long Exponent) RoundHalfEven(string coefficient, long exponent)
    {
        if (coefficient.Length <= DOUBLE_DIGITS)
        {
            return (coefficient, exponent);
        }

        string kept = coefficient[..DOUBLE_DIGITS];
        ReadOnlySpan<char> dropped = coefficient.AsSpan(DOUBLE_DIGITS);
        long shifted = exponent + dropped.Length;
        int half = dropped[0].CompareTo('5');
        bool up = half > 0 || half == 0 && (dropped[1..].ContainsAnyExcept('0') || (kept[^1] - '0') % 2 == 1);

        if (!up)
        {
            return (kept, shifted);
        }

        string incremented = Increment(kept);

        // 99..9 rounds up to 10^17: one digit fewer, one exponent more
        return incremented.Length > DOUBLE_DIGITS
            ? (incremented[..DOUBLE_DIGITS], shifted + 1)
            : (incremented, shifted);
    }

    // A run of decimal digits plus one ("" is 0)
    private static string Increment(string digits)
    {
        char[] result = digits.ToCharArray();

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

    // decNumberToString: plain when the exponent is not positive and the adjusted exponent is at least -6, else one
    // digit, the rest after a point, and E with the adjusted exponent's sign
    private static string ScientificText(bool negative, string coefficient, long exponent)
    {
        StringBuilder text = new();

        if (negative)
        {
            text.Append('-');
        }

        long adjusted = exponent + coefficient.Length - 1;

        if (exponent <= 0 && adjusted >= PLAIN_SMALLEST_ADJUSTED)
        {
            AppendPlain(text: text, coefficient: coefficient, exponent: exponent);

            return text.ToString();
        }

        text.Append(coefficient[0]);

        if (coefficient.Length > 1)
        {
            text.Append('.').Append(coefficient.AsSpan(1));
        }

        return text.Append('E')
            .Append(adjusted >= 0 ? '+' : '-')
            .Append(Math.Abs(adjusted).ToString(CultureInfo.InvariantCulture))
            .ToString();
    }

    private static void AppendPlain(StringBuilder text, string coefficient, long exponent)
    {
        if (exponent == 0)
        {
            text.Append(coefficient);

            return;
        }

        long whole = coefficient.Length + exponent;

        if (whole > 0)
        {
            text.Append(coefficient.AsSpan(start: 0, length: (int)whole))
                .Append('.')
                .Append(coefficient.AsSpan((int)whole));

            return;
        }

        text.Append("0.").Append(value: '0', repeatCount: (int)-whole).Append(coefficient);
    }

    // decNumberFromString over one text, then jvp_literal_number_new's NaN rule
    private readonly ref struct DecimalText
    {
        private readonly string _text;

        public DecimalText(string text)
        {
            this._text = text;
        }

        // The character at index, or the NUL that ends the C string
        private char At(int index)
        {
            return index < this._text.Length ? this._text[index] : '\0';
        }

        public JqDecimal? Read()
        {
            (bool negative, int first, int last, int dot, int index) = this.Scan();

            if (last < 0)
            {
                return index == this._text.Length || dot >= 0 ? null : this.Special(start: index, negative: negative);
            }

            long exponent = 0;

            if (index < this._text.Length)
            {
                long? read = this.Exponent(index);

                if (read is null)
                {
                    return null;
                }

                exponent = read.Value;
            }

            return this.Finite(negative: negative, first: first, last: last, dot: dot, exponent: exponent);
        }

        // The sign, the digits and the first point: where the digits start (past a sign and a leading point), the
        // last digit (-1 for none), the point (-1 for none) and the first character that is none of them
        private (bool Negative, int First, int Last, int Dot, int End) Scan()
        {
            bool negative = false;
            int first = 0;
            int last = -1;
            int dot = -1;
            int index = 0;

            while (true)
            {
                char character = this.At(index);

                if (char.IsAsciiDigit(character))
                {
                    last = index;
                }
                else if (character == '.' && dot < 0)
                {
                    dot = index;

                    if (index == first)
                    {
                        first++;
                    }
                }
                else if (index == 0 && character is '-' or '+')
                {
                    first++;
                    negative = character == '-';
                }
                else
                {
                    return (negative, first, last, dot, index);
                }

                index++;
            }
        }

        // No digits: infinity or inf, or a NaN with no payload but zeros, in ASCII letters of any case
        private JqDecimal? Special(int start, bool negative)
        {
            ReadOnlySpan<char> rest = this._text.AsSpan(start);

            if (IsWord(text: rest, word: "infinity") || IsWord(text: rest, word: "inf"))
            {
                return Infinity(negative);
            }

            if (rest.Length != 0 && rest[0] is 's' or 'S')
            {
                rest = rest[1..];
            }

            if (rest.Length < 3 || !IsWord(text: rest[..3], word: "nan"))
            {
                return null;
            }

            // A payload of digits jq refuses unless it is all zeros, and anything else is a syntax error
            return rest[3..].ContainsAnyExcept('0') ? null : FromDouble(double.NaN);
        }

        // After an e or E: an optional sign, then digits to the end; the value, or one certain to overflow when it
        // has more than ten digits (after leading zeros) or ten starting with more than 1
        private long? Exponent(int start)
        {
            int index = start;
            char marker = this.At(index);

            if (marker is not ('e' or 'E'))
            {
                return null;
            }

            index++;
            bool negative = this.At(index) == '-';

            if (this.At(index) is '-' or '+')
            {
                index++;
            }

            if (index == this._text.Length)
            {
                return null;
            }

            while (this.At(index) == '0' && index + 1 < this._text.Length)
            {
                index++;
            }

            int firstDigit = index;
            uint value = 0;

            while (char.IsAsciiDigit(this.At(index)))
            {
                value = unchecked(value * 10 + (uint)(this.At(index) - '0'));
                index++;
            }

            if (index != this._text.Length)
            {
                return null;
            }

            if (
                index >= firstDigit + LONGEST_EXPONENT_DIGITS
                && (index > firstDigit + LONGEST_EXPONENT_DIGITS || this._text[firstDigit] > '1')
            )
            {
                value = CERTAIN_OVERFLOW;
            }

            int signed = unchecked((int)value);

            return negative ? -(long)signed : signed;
        }

        private JqDecimal Finite(bool negative, int first, int last, int dot, long exponent)
        {
            StringBuilder digits = new(last - first + 1);

            for (int index = first; index <= last; index++)
            {
                char character = this._text[index];

                if (character != '.')
                {
                    digits.Append(character);
                }
            }

            string coefficient = digits.ToString().TrimStart('0');

            if (coefficient.Length == 0)
            {
                coefficient = "0";
            }

            // decNumber's exponent is a 32-bit Int, so a fraction long enough to take it past the range wraps
            long adjustedForPoint = dot >= 0 && dot < last ? exponent - (last - dot) : exponent;
            long wrapped = unchecked((int)adjustedForPoint);

            return Finalise(negative: negative, coefficient: coefficient, exponent: wrapped);
        }

        // decSetCoeff and decFinalize in jq's context: more digits than the context holds round half up; a zero's
        // exponent is clamped into [Etiny, emax]; a non-zero number past emax is infinite, and one with a digit below
        // Etiny is rounded half up to whole units of Etiny
        private static JqDecimal Finalise(bool negative, string coefficient, long exponent)
        {
            if (coefficient.Length > CONTEXT_DIGITS)
            {
                (coefficient, exponent) = RoundHalfUp(
                    coefficient: coefficient,
                    exponent: exponent,
                    keep: CONTEXT_DIGITS
                );
            }

            if (IsZeroCoefficient(coefficient))
            {
                return Literal(
                    negative: negative,
                    coefficient: coefficient,
                    exponent: Math.Clamp(value: exponent, min: SMALLEST_EXPONENT, max: LARGEST_EXPONENT)
                );
            }

            if (exponent + coefficient.Length - 1 > LARGEST_EXPONENT)
            {
                return Infinity(negative);
            }

            if (exponent >= SMALLEST_EXPONENT)
            {
                return Literal(negative: negative, coefficient: coefficient, exponent: exponent);
            }

            long dropped = SMALLEST_EXPONENT - exponent;
            string units =
                dropped > coefficient.Length
                    ? "0"
                    : RoundHalfUp(
                        coefficient: coefficient,
                        exponent: exponent,
                        keep: (int)(coefficient.Length - dropped)
                    ).Digits;

            return Literal(negative: negative, coefficient: units, exponent: SMALLEST_EXPONENT);
        }

        // The first keep digits (keep may be 0), rounded half up by the first digit dropped; a carry past them adds a
        // digit, so the value stays exact with the exponent given back
        private static (string Digits, long Exponent) RoundHalfUp(string coefficient, long exponent, int keep)
        {
            string kept = coefficient[..keep];
            long shifted = exponent + (coefficient.Length - keep);
            string rounded = coefficient[keep] >= '5' ? Increment(kept) : kept;
            rounded = rounded.TrimStart('0');

            if (rounded.Length == 0)
            {
                return ("0", shifted);
            }

            // 99..9 + 1 has one digit more than the context holds: drop its last zero instead
            return keep == CONTEXT_DIGITS && rounded.Length > CONTEXT_DIGITS
                ? (rounded[..CONTEXT_DIGITS], shifted + 1)
                : (rounded, shifted);
        }

        private static bool IsWord(ReadOnlySpan<char> text, string word)
        {
            if (text.Length != word.Length)
            {
                return false;
            }

            for (int index = 0; index < text.Length; index++)
            {
                if (text[index] != word[index] && text[index] != char.ToUpperInvariant(word[index]))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
