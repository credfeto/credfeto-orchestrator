using System.Globalization;
using System.Linq;

namespace Credfeto.Orchestrator.Run;

// The numbers TickSettings holds as text: a plain decimal number, else null (or 0 for Long), so a setting that is not
// one never counts as reached
internal static class TickNumbers
{
    public static long? Parse(string text)
    {
        return long.TryParse(
            s: text.Trim(),
            style: NumberStyles.AllowLeadingSign,
            provider: CultureInfo.InvariantCulture,
            result: out long value
        )
            ? value
            : null;
    }

    public static long Long(string text)
    {
        return Parse(text) ?? 0;
    }

    // Only ASCII digits, as bash's [[ =~ ^[0-9]+$ ]] takes a count
    public static long? Count(string text)
    {
        if (text.Length == 0)
        {
            return null;
        }

        return text.All(char.IsAsciiDigit) ? Parse(text) : null;
    }
}
