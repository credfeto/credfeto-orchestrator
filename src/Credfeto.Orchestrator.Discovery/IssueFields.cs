using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The fields oneshot's item scan reads from an Issue it has just fetched (#252): what the shell's $(jq -r '.state')
// and $(jq -r '.title // empty') give, then true or false for whether the Issue is assigned to someone other than the
// login asked about, as the stand-off's jq -e test decides it (empty when no login is asked about), then whether it
// carries Blocked (issue_json_has_blocked_label: true, false, or empty when only grep can say), then true or false for
// whether it carries a claim label naming someone other than that login (ClaimLabels, empty when no login is asked
// about), each ended by a NUL
public static class IssueFields
{
    private const char NUL = '\0';
    private const char REPLACEMENT_CHARACTER = '\ufffd';

    // Returns the fields, or null with the reason when the shell must read them itself: the input or the login is
    // not text jq reads the same way (U+FFFD may stand for bytes that are not UTF-8), the input is not one JSON value,
    // it is neither an object nor null (jq fails to index it), or a field holds a NUL, U+FFFD or a lone surrogate
    public static string? Render(string issue, string? me, out string problem)
    {
        IReadOnlyList<string>? fields = Read(issue: issue, me: me, problem: out problem);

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

    public static IReadOnlyList<string>? Read(string issue, string? me, out string problem)
    {
        if (issue.Contains(value: REPLACEMENT_CHARACTER, comparisonType: StringComparison.Ordinal))
        {
            problem = "the Issue holds U+FFFD, which may stand for bytes that are not UTF-8";

            return null;
        }

        if (me is not null && me.Contains(value: REPLACEMENT_CHARACTER, comparisonType: StringComparison.Ordinal))
        {
            problem = "the login holds U+FFFD, which may stand for bytes that are not UTF-8";

            return null;
        }

        JqValue? value = Parse(issue: issue, problem: out problem);

        if (value is null)
        {
            return null;
        }

        string? state = WorkItemFields.Text(
            value: JqOps.Field(value: value, name: "state"),
            name: "state",
            problem: out problem
        );

        if (state is null)
        {
            return null;
        }

        // .title // empty prints nothing for null or false
        JqValue title = JqOps.Field(value: value, name: "title");
        string? titleText = title.IsTruthy
            ? WorkItemFields.Text(value: title, name: "title", problem: out problem)
            : string.Empty;

        if (titleText is null)
        {
            return null;
        }

        problem = string.Empty;

        return
        [
            state,
            titleText,
            Assignment(issue: value, me: me),
            PrFields.BlockedLabel(value),
            Claim(issue: value, me: me),
        ];
    }

    // The claim label answer for the login asked about, or empty when none is (#2193)
    private static string Claim(JqValue issue, string? me)
    {
        if (me is null)
        {
            return string.Empty;
        }

        return ClaimLabels.ClaimedByAnother(item: issue, me: me) ? "true" : "false";
    }

    // The assignee answer for the login asked about, or empty when none is
    private static string Assignment(JqValue issue, string? me)
    {
        if (me is null)
        {
            return string.Empty;
        }

        return AssignedToAnother(issue: issue, me: me) ? "true" : "false";
    }

    // ((.assignees // []) | length > 0) and ([(.assignees // [])[].login] | index($me) == null), under jq -e: anything
    // but a true result, a jq failure included, is false
    public static bool AssignedToAnother(JqValue issue, string me)
    {
        try
        {
            JqValue assignees = JqOps.Alternative(
                value: JqOps.Field(value: issue, name: "assignees"),
                fallback: JqValue.EmptyArray
            );

            if (!(JqOps.Length(assignees).Number > 0))
            {
                return false;
            }

            JqValue login = JqValue.FromString(me);

            return !JqOps
                .Iterate(assignees)
                .Select(static assignee => JqOps.Field(value: assignee, name: "login"))
                .ToList()
                .Exists(candidate => JqComparer.Instance.Compare(x: candidate, y: login) == 0);
        }
        catch (JqException)
        {
            return false;
        }
    }

    private static JqValue? Parse(string issue, out string problem)
    {
        try
        {
            JqValue value = JqParser.Parse(issue);

            if (value.Kind is not (JqKind.NULL or JqKind.DICTIONARY))
            {
                problem = "the Issue is " + value.TypeName() + ", which jq cannot index";

                return null;
            }

            problem = string.Empty;

            return value;
        }
        catch (JqException exception)
        {
            problem = "the Issue is not JSON: " + exception.Message;

            return null;
        }
    }
}
