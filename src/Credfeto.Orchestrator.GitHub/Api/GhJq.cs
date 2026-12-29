using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.GitHub.Api;

// The two kinds of --jq program oneshot gave gh, run as gh ran them: a path of fields (.a.b.c) and whether the labels
// hold one exact name ([.labels[].name] | index("<name>") != null). Each result prints on its own line: a string as
// itself, null as an empty line, anything else as compact JSON
public static partial class GhJq
{
    private const int REGEX_TIMEOUT_MILLISECONDS = 1000;

    public static bool IsKnown(string program)
    {
        return FieldPath().IsMatch(program) || LabelIndex().IsMatch(program);
    }

    // What the program printed, or null when it failed on this input (gh's exit 1)
    public static byte[]? Run(string program, JqValue input)
    {
        Match labels = LabelIndex().Match(program);

        if (labels.Success)
        {
            JqValue list = JqOps.Field(value: input, name: "labels");

            return list.Kind != JqKind.ARRAY
                ? null
                : Line(JqValue.FromBoolean(HasLabel(list: list, name: labels.Groups["name"].Value)));
        }

        JqValue current = input;

        foreach (string name in program.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            if (current.Kind is not (JqKind.DICTIONARY or JqKind.NULL))
            {
                return null;
            }

            current = JqOps.Field(value: current, name: name);
        }

        return Line(current);
    }

    private static bool HasLabel(JqValue list, string name)
    {
        return list.Items.Any(label =>
            JqOps.Field(value: label, name: "name") is { Kind: JqKind.TEXT } text
            && StringComparer.Ordinal.Equals(x: text.Text, y: name)
        );
    }

    private static byte[] Line(JqValue value)
    {
        string text = value.Kind switch
        {
            JqKind.NULL => string.Empty,
            JqKind.TEXT => value.Text,
            _ => JqFormatter.ToJson(value),
        };

        return Encoding.UTF8.GetBytes(text + "\n");
    }

    [GeneratedRegex(
        pattern: @"\A(\.[A-Za-z_][A-Za-z0-9_]*)+\z",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: REGEX_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex FieldPath();

    [GeneratedRegex(
        pattern: @"\A\[\.labels\[\]\.name\] \| index\(""(?<name>[^""\\]+)""\) != null\z",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: REGEX_TIMEOUT_MILLISECONDS
    )]
    private static partial Regex LabelIndex();
}
