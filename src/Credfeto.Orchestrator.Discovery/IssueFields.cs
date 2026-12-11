using System.Collections.Generic;
using System.Linq;
using System.Text;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The fields oneshot's item scan reads from an Issue it has just fetched (#252): what the shell's $(jq -r '.state')
// and $(jq -r '.title // empty') give, then true or false for whether the Issue is assigned to someone other than the
// login asked about, as the stand-off's jq -e test decides it (empty when no login is asked about), then whether it
// carries Blocked (issue_json_has_blocked_label: true, false, or empty when only grep can say, which fails the shell's
// read), each ended by a NUL. The Issue is read as jq 1.8.2 reads it (JqTextInput), U+FFFD included, and the state and
// title are what the shell's command substitution made of jq's output: NULs dropped, then the trailing newlines
// (slice 74 of ~98)
public static class IssueFields
{
    private const char NUL = '\0';

    // Returns the fields, or null with the reason where jq fails, so the read fails and the caller skips the item: the
    // input is not one JSON text (none, more than one, or text that is not JSON), or it is neither an object nor null
    // (jq cannot index it)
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
        JqValue? value = Parse(issue: issue, problem: out problem);

        if (value is null)
        {
            return null;
        }

        string state = WorkItemFields.ShellText(JqOps.Field(value: value, name: "state"));

        // .title // empty prints nothing for null or false
        JqValue title = JqOps.Field(value: value, name: "title");
        string titleText = title.IsTruthy ? WorkItemFields.ShellText(title) : string.Empty;

        return [state, titleText, Assignment(issue: value, me: me), PrFields.BlockedLabel(value)];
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

    // The Issue as jq reads it, or null with the reason where jq fails: it is not one JSON text, or jq cannot index it
    private static JqValue? Parse(string issue, out string problem)
    {
        JqValue? value = JqTextInput.Single(text: issue, subject: "the Issue", problem: out problem);

        if (value is null)
        {
            return null;
        }

        if (value.Kind is not (JqKind.NULL or JqKind.DICTIONARY))
        {
            problem = "the Issue is " + value.TypeName() + ", which jq cannot index";

            return null;
        }

        return value;
    }
}
