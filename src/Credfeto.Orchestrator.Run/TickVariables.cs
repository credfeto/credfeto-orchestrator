using System;
using System.Globalization;
using System.Linq;

namespace Credfeto.Orchestrator.Run;

// lib/globals' reads of the environment (slice 128 of 128 of #252): a set, non-empty value or the default, and the
// pattern-checked fallbacks, plain ASCII digits only; a number too large to hold falls back too
internal sealed class TickVariables
{
    private readonly Func<string, string?> _variable;

    public TickVariables(Func<string, string?> variable)
    {
        this._variable = variable;
    }

    // The variable's value, empty when unset
    public string Raw(string name)
    {
        return this._variable(name) ?? string.Empty;
    }

    // The value when set and not empty, else the fallback
    public string Default(string name, string fallback)
    {
        string value = this.Raw(name);

        return value.Length == 0 ? fallback : value;
    }

    // One or more digits without a leading zero
    public long Positive(string name, long fallback)
    {
        return Number(text: this.Raw(name), first: '1', digits: int.MaxValue) ?? fallback;
    }

    // One or more digits
    public long NonNegative(string name, long fallback)
    {
        string text = this.Raw(name);

        return text.Length != 0 && IsDigits(text) && Parse(text) is { } value ? value : fallback;
    }

    // Zero, or digits without a leading zero
    public long ZeroOrPositive(string name, long fallback)
    {
        string text = this.Raw(name);

        return StringComparer.Ordinal.Equals(x: text, y: "0")
            ? 0
            : Number(text: text, first: '1', digits: int.MaxValue) ?? fallback;
    }

    // At most the given number of digits, without a leading zero
    public long Budget(string name, long fallback, int digits)
    {
        return Number(text: this.Raw(name), first: '1', digits: digits) ?? fallback;
    }

    private static long? Number(string text, char first, int digits)
    {
        if (text.Length == 0 || text.Length > digits || text[0] < first || !IsDigits(text))
        {
            return null;
        }

        return Parse(text);
    }

    private static bool IsDigits(string text)
    {
        return text.All(static character => character is >= '0' and <= '9');
    }

    private static long? Parse(string text)
    {
        return long.TryParse(
            s: text,
            style: NumberStyles.None,
            provider: CultureInfo.InvariantCulture,
            result: out long value
        )
            ? value
            : null;
    }
}
