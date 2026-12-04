using System;
using System.Collections.Generic;
using System.Text;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The fields oneshot's item scan reads from a pull request it has just fetched (#252): what the shell's
// $(jq -r '.state'), $(jq -r '.isDraft // false'), $(jq -r '.mergeStateStatus // "UNKNOWN"'),
// $(jq -r '.headRefName // empty'), $(jq -r '.title // empty') and $(jq -r '.headRefOid // empty') give, then true or
// false for whether jq -e '.isCrossRepository == true' succeeds, then the comments as $(jq -c '.comments // []')
// gives them, then true or false for whether the pull request is a same-repository dependency-update branch
// (pr_has_dependency_update_branch) and whether it carries a dependencies label (pr_has_dependency_label), in that
// order, each ended by a NUL
public static class PrFields
{
    private const char NUL = '\0';
    private const int FIRST_EMPTY_ALTERNATIVE = 3;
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

        JqValue[] values =
        [
            JqOps.Field(value: value, name: "state"),
            JqOps.Alternative(value: JqOps.Field(value: value, name: "isDraft"), fallback: JqValue.False),
            JqOps.Alternative(value: JqOps.Field(value: value, name: "mergeStateStatus"), fallback: "UNKNOWN"),
            JqOps.Field(value: value, name: "headRefName"),
            JqOps.Field(value: value, name: "title"),
            JqOps.Field(value: value, name: "headRefOid"),
        ];
        string[] names = ["state", "isDraft", "mergeStateStatus", "headRefName", "title", "headRefOid"];
        List<string> fields = [];

        for (int index = 0; index < values.Length; index++)
        {
            // .headRefName // empty, .title // empty and .headRefOid // empty print nothing for null or false
            if (index >= FIRST_EMPTY_ALTERNATIVE && !values[index].IsTruthy)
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

        // jq -e '.isCrossRepository == true' succeeds only when the field is the boolean true
        fields.Add(JqOps.Field(value: value, name: "isCrossRepository").Kind == JqKind.TRUE ? "true" : "false");

        string? comments = Comments(value: value, problem: out problem);

        if (comments is null)
        {
            return null;
        }

        fields.AddRange([comments, Answer(IsDependencyBranch(value)), Answer(HasDependencyLabel(value))]);

        return fields;
    }

    private static string Answer(bool value)
    {
        return value ? "true" : "false";
    }

    // Whether jq -e '((.headRefName // "") | test("^(depends|dependabot)/")) and ((.isCrossRepository // false) | not)'
    // succeeds: jq's ^ anchors at the start of the string and the test is case-sensitive; test fails on anything but a
    // string, and a failing jq -e is false
    private static bool IsDependencyBranch(JqValue value)
    {
        JqValue branch = JqOps.Alternative(
            value: JqOps.Field(value: value, name: "headRefName"),
            fallback: string.Empty
        );

        if (branch.Kind != JqKind.TEXT)
        {
            return false;
        }

        bool prefixed =
            branch.Text.StartsWith(value: "depends/", comparisonType: StringComparison.Ordinal)
            || branch.Text.StartsWith(value: "dependabot/", comparisonType: StringComparison.Ordinal);

        return prefixed && !JqOps.Field(value: value, name: "isCrossRepository").IsTruthy;
    }

    // Whether jq -e '[(.labels // [])[] | .name | ascii_downcase] | any(contains("dependencies"))' succeeds: labels that
    // cannot be iterated, a label that is not an object or null, or a name that is not a string make jq fail, and a
    // failing jq -e is false
    private static bool HasDependencyLabel(JqValue value)
    {
        try
        {
            bool found = false;

            foreach (
                JqValue label in JqOps.Iterate(
                    JqOps.Alternative(value: JqOps.Field(value: value, name: "labels"), fallback: JqValue.EmptyArray)
                )
            )
            {
                string name = JqBuiltins.AsciiDowncase(JqOps.Field(value: label, name: "name")).Text;
                found |= name.Contains(value: "dependencies", comparisonType: StringComparison.Ordinal);
            }

            return found;
        }
        catch (JqException)
        {
            return false;
        }
    }

    // $(jq -c '.comments // []'): compact JSON, [] when the field is missing, null or false; null with the reason
    // when it would hold U+FFFD, which may stand for bytes that are not UTF-8
    private static string? Comments(JqValue value, out string problem)
    {
        string comments = JqFormatter.ToJson(
            JqOps.Alternative(value: JqOps.Field(value: value, name: "comments"), fallback: JqValue.EmptyArray)
        );

        if (comments.Contains(value: REPLACEMENT_CHARACTER, comparisonType: StringComparison.Ordinal))
        {
            problem = "comments holds U+FFFD, which may stand for bytes that are not UTF-8";

            return null;
        }

        problem = string.Empty;

        return comments;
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
