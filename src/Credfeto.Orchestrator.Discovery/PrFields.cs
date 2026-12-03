using System;
using System.Collections.Generic;
using System.Text;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The fields oneshot's item scan reads from a pull request it has just fetched (#252): what the shell's
// $(jq -r '.state'), $(jq -r '.isDraft // false'), $(jq -r '.mergeStateStatus // "UNKNOWN"') and
// $(jq -r '.headRefName // empty') give, in that order, each ended by a NUL
public static class PrFields
{
    private const char NUL = '\0';
    private const char REPLACEMENT_CHARACTER = '�';

    // Returns the fields, or null with the reason when the shell must read them itself: the input is not one JSON
    // value, it is neither an object nor null (jq fails to index it), it holds U+FFFD, which may stand for bytes that
    // are not UTF-8, or a field holds a NUL, U+FFFD or a lone surrogate
    public static string? Render(string pr, out string problem)
    {
        IReadOnlyList<string>? fields = Read(pr: pr, problem: out problem);

        if (fields is null)
        {
            return null;
        }

        StringBuilder builder = new();

        foreach (string field in fields)
        {
            builder.Append(field).Append(NUL);
        }

        return builder.ToString();
    }

    public static IReadOnlyList<string>? Read(string pr, out string problem)
    {
        if (pr.Contains(value: REPLACEMENT_CHARACTER, comparisonType: StringComparison.Ordinal))
        {
            problem = "the pull request holds U+FFFD, which may stand for bytes that are not UTF-8";

            return null;
        }

        JqValue? value = Parse(pr: pr, problem: out problem);

        if (value is null)
        {
            return null;
        }

        JqValue headBranch = JqOps.Field(value: value, name: "headRefName");
        JqValue[] values =
        [
            JqOps.Field(value: value, name: "state"),
            JqOps.Alternative(value: JqOps.Field(value: value, name: "isDraft"), fallback: JqValue.False),
            JqOps.Alternative(value: JqOps.Field(value: value, name: "mergeStateStatus"), fallback: "UNKNOWN"),
            headBranch,
        ];
        string[] names = ["state", "isDraft", "mergeStateStatus", "headRefName"];
        List<string> fields = [];

        for (int index = 0; index < values.Length; index++)
        {
            // .headRefName // empty prints nothing for null or false
            if (index == values.Length - 1 && !headBranch.IsTruthy)
            {
                fields.Add(string.Empty);

                continue;
            }

            string? field = WorkItemFields.Text(value: values[index], name: names[index], problem: out problem);

            if (field is null)
            {
                return null;
            }

            fields.Add(field);
        }

        problem = string.Empty;

        return fields;
    }

    private static JqValue? Parse(string pr, out string problem)
    {
        try
        {
            JqValue value = JqParser.Parse(pr);

            if (value.Kind is not (JqKind.NULL or JqKind.DICTIONARY))
            {
                problem = "the pull request is " + value.TypeName() + ", which jq cannot index";

                return null;
            }

            problem = string.Empty;

            return value;
        }
        catch (JqException exception)
        {
            problem = "the pull request is not JSON: " + exception.Message;

            return null;
        }
    }
}
