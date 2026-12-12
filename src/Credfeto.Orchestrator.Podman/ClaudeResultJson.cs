using System.Linq;
using System.Text;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Podman;

// The jq string semantics the two denial programs rely on
internal static class ClaudeResultJson
{
    // tostring, and what string interpolation inserts: a string as itself, anything else as compact JSON, each number
    // as jq prints it (JqNumber)
    public static string ToText(JqValue value)
    {
        return value.Kind == JqKind.TEXT ? value.Text : JqFormatter.ToJson(value);
    }

    // length of a string: its code points
    public static int CodePointLength(string value)
    {
        return value.EnumerateRunes().Count();
    }

    // .[0:count] of a string: its first count code points
    public static string CodePointPrefix(string value, int count)
    {
        int end = 0;

        foreach (Rune rune in value.EnumerateRunes().Take(count))
        {
            end += rune.Utf16SequenceLength;
        }

        return value[..end];
    }
}
