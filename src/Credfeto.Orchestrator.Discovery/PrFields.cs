using System;
using System.Collections.Generic;
using System.Text;
using Credfeto.Orchestrator.Jq;
using Credfeto.Orchestrator.Predicates;

namespace Credfeto.Orchestrator.Discovery;

// The fields oneshot's item scan reads from a pull request it has just fetched (#252): what the shell's
// $(jq -r '.state'), $(jq -r '.isDraft // false'), $(jq -r '.mergeStateStatus // "UNKNOWN"'),
// $(jq -r '.headRefName // empty'), $(jq -r '.title // empty') and $(jq -r '.headRefOid // empty') give, then true or
// false for whether jq -e '.isCrossRepository == true' succeeds, then the comments as $(jq -c '.comments // []')
// gives them, then true or false for whether the pull request is a same-repository dependency-update branch
// (pr_has_dependency_update_branch) and whether it carries a dependencies label (pr_has_dependency_label), then
// whether it carries Blocked (pr_json_has_blocked_label: true, false, or empty when only grep can say), then true or
// false for whether jq -e '.autoMergeRequest == null' succeeds and whether the review test of pr_should_arm_missing_auto_merge
// succeeds, then what $(jq -r '.baseRefName // empty') gives, then true or false for whether the changes-requested,
// review-required, DIRTY-or-BEHIND and placeholder-file tests succeed, in that order, then the label names the label
// sync compares (true and the names one per line, or empty twice when only jq can compare them), each ended by a NUL;
// asked about a login,
// then true or false for whether the pull request is assigned to someone other than that login, as
// pr_json_assigned_to_another's jq -e test decides it, then whether it carries a claim label naming someone other than
// that login (ClaimLabels, #2193)
public static class PrFields
{
    private const char NUL = '\0';
    private const char NEW_LINE = '\n';
    private const int FIRST_EMPTY_ALTERNATIVE = 3;
    private const char REPLACEMENT_CHARACTER = '�';

    // Returns the fields, or null with the reason when the shell must read them itself: the input is not one JSON
    // value, it is neither an object nor null (jq fails to index it), it or the login holds U+FFFD, which may stand
    // for bytes that are not UTF-8, or a field holds a NUL, U+FFFD or a lone surrogate
    public static string? Render(string pr, out string problem)
    {
        return Render(pr: pr, me: null, problem: out problem);
    }

    // As Render, with the assignee answer for <me> after the other fields when it is not null
    public static string? Render(string pr, string? me, out string problem)
    {
        IReadOnlyList<string>? fields = Read(pr: pr, me: me, problem: out problem);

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
        return Read(pr: pr, me: null, problem: out problem);
    }

    public static IReadOnlyList<string>? Read(string pr, string? me, out string problem)
    {
        JqValue? value = Parse(pr: pr, me: me, problem: out problem);

        if (value is null)
        {
            return null;
        }

        List<string>? fields = TextFields(value: value, problem: out problem);

        if (fields is null)
        {
            return null;
        }

        // jq -e '.isCrossRepository == true' succeeds only when the field is the boolean true
        fields.Add(JqOps.Field(value: value, name: "isCrossRepository").Kind == JqKind.TRUE ? "true" : "false");

        string? comments = Comments(value: value, problem: out problem);

        if (comments is null)
        {
            return null;
        }

        fields.Add(comments);

        List<string>? merge = MergeAnswers(pr: value, problem: out problem);

        if (merge is null)
        {
            return null;
        }

        merge.AddRange(RoutingAnswers(pr: value, json: pr));
        merge.AddRange(LabelAnswers(value));
        fields.AddRange(Answers(pr: value, me: me, merge: merge));

        return fields;
    }

    // state, isDraft // false, mergeStateStatus // "UNKNOWN", then headRefName, title and headRefOid // empty, as
    // $(jq -r) gives each; null with the reason when one holds what the shell's command substitution changes
    private static List<string>? TextFields(JqValue value, out string problem)
    {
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

        problem = string.Empty;

        return fields;
    }

    // The dependency-branch, dependency-label and Blocked answers, then the auto-merge, review and base branch answers
    // and the routing answers, then the assignee and claim label answers when a login is asked about
    private static List<string> Answers(JqValue pr, string? me, List<string> merge)
    {
        List<string> answers = [Answer(IsDependencyBranch(pr)), Answer(HasDependencyLabel(pr)), BlockedLabel(pr)];
        answers.AddRange(merge);

        if (me is not null)
        {
            answers.Add(Answer(AssignedToAnother(pr: pr, me: me)));
            answers.Add(Answer(ClaimLabels.ClaimedByAnother(item: pr, me: me)));
        }

        return answers;
    }

    // Whether jq -e --arg me <me> '[(.assignees // [])[] | .login // "" | ascii_downcase] as $logins
    // | ($logins | length > 0) and ($logins | index($me | ascii_downcase) == null)' succeeds: assignees that cannot be
    // iterated, an assignee that is not an object or null, or a login that is not a string (null and false read as "")
    // make jq fail, and a failing jq -e is false. ascii_downcase lowers only A to Z
    public static bool AssignedToAnother(JqValue pr, string me)
    {
        try
        {
            List<string> logins = [];

            foreach (
                JqValue assignee in JqOps.Iterate(
                    JqOps.Alternative(value: JqOps.Field(value: pr, name: "assignees"), fallback: JqValue.EmptyArray)
                )
            )
            {
                JqValue login = JqOps.Alternative(
                    value: JqOps.Field(value: assignee, name: "login"),
                    fallback: string.Empty
                );
                logins.Add(JqBuiltins.AsciiDowncase(login).Text);
            }

            if (logins.Count == 0)
            {
                return false;
            }

            string mine = JqBuiltins.AsciiDowncase(JqValue.FromString(me)).Text;

            return !logins.Exists(candidate => StringComparer.Ordinal.Equals(x: candidate, y: mine));
        }
        catch (JqException)
        {
            return false;
        }
    }

    private static string Answer(bool value)
    {
        return value ? "true" : "false";
    }

    // true or false for whether jq -e '.autoMergeRequest == null' succeeds, true or false for whether
    // jq -e '.reviewDecision == "REVIEW_REQUIRED" or .reviewDecision == "APPROVED"' succeeds (neither fails on an object
    // or null), then what $(jq -r '.baseRefName // empty') gives: nothing for null or false; null with the reason when
    // the base branch holds a NUL, U+FFFD or a lone surrogate
    private static List<string>? MergeAnswers(JqValue pr, out string problem)
    {
        JqValue baseRef = JqOps.Field(value: pr, name: "baseRefName");
        string baseBranch = string.Empty;
        problem = string.Empty;

        if (baseRef.IsTruthy)
        {
            string? text = WorkItemFields.Text(value: baseRef, name: "baseRefName", problem: out problem);

            if (text is null)
            {
                return null;
            }

            baseBranch = text;
        }

        return [Answer(AutoMergeUnset(pr)), Answer(ReviewGated(pr)), baseBranch];
    }

    // true or false for whether jq -e '.reviewDecision == "CHANGES_REQUESTED"' (pr_json_has_unaddressed_review_request),
    // jq -e '.reviewDecision == "REVIEW_REQUIRED"' (pr_json_needs_review_approval),
    // jq -e '.mergeStateStatus == "DIRTY" or .mergeStateStatus == "BEHIND"' (pr_json_dirty_or_behind) and
    // pr_json_has_placeholder_file's jq -e succeed; none of the first three fails on an object or null, and a failing
    // placeholder-file test is false
    private static IReadOnlyList<string> RoutingAnswers(JqValue pr, string json)
    {
        return
        [
            Answer(TextIs(value: pr, name: "reviewDecision", expected: "CHANGES_REQUESTED")),
            Answer(TextIs(value: pr, name: "reviewDecision", expected: "REVIEW_REQUIRED")),
            Answer(
                TextIs(value: pr, name: "mergeStateStatus", expected: "DIRTY")
                    || TextIs(value: pr, name: "mergeStateStatus", expected: "BEHIND")
            ),
            Answer(PullRequestPredicates.HasPlaceholderFile(json).Holds),
        ];
    }

    // true and the names of [(.labels // [])[] | .name] one per line (empty when there are none), as
    // sync_pr_labels_from_linked_issues compares them with a linked Issue's labels; or empty twice when the list
    // cannot be read that way, so the shell compares them with its own jq: labels that cannot be iterated, a label that
    // is not an object or null, or a name that is not a string (jq fails, or compares it unlike its text), or a name
    // holding a newline, a NUL, U+FFFD or a lone surrogate
    private static IReadOnlyList<string> LabelAnswers(JqValue pr)
    {
        string? names = LabelNames(pr);

        return names is null ? [string.Empty, string.Empty] : ["true", names];
    }

    private static string? LabelNames(JqValue pr)
    {
        try
        {
            List<string> names = [];

            foreach (
                JqValue label in JqOps.Iterate(
                    JqOps.Alternative(value: JqOps.Field(value: pr, name: "labels"), fallback: JqValue.EmptyArray)
                )
            )
            {
                string? name = LabelName(JqOps.Field(value: label, name: "name"));

                if (name is null)
                {
                    return null;
                }

                names.Add(name);
            }

            return string.Join(separator: NEW_LINE, values: names);
        }
        catch (JqException)
        {
            return null;
        }
    }

    // The name as the shell compares it, or null when it is not a string or holds a newline, a NUL, U+FFFD or a lone
    // surrogate
    private static string? LabelName(JqValue name)
    {
        if (name.Kind != JqKind.TEXT || name.Text.Contains(value: NEW_LINE, comparisonType: StringComparison.Ordinal))
        {
            return null;
        }

        return WorkItemFields.Text(value: name, name: "label name", problem: out _);
    }

    // Whether jq's == finds the field equal to the string: jq compares strings exactly, and nothing else equals one
    private static bool TextIs(JqValue value, string name, string expected)
    {
        JqValue field = JqOps.Field(value: value, name: name);

        return field.Kind == JqKind.TEXT && StringComparer.Ordinal.Equals(x: field.Text, y: expected);
    }

    // Whether jq -e '.autoMergeRequest == null' succeeds: the field is missing or null
    public static bool AutoMergeUnset(JqValue pr)
    {
        return JqOps.Field(value: pr, name: "autoMergeRequest").Kind == JqKind.NULL;
    }

    // Whether jq -e '.reviewDecision == "REVIEW_REQUIRED" or .reviewDecision == "APPROVED"' succeeds: jq compares
    // strings exactly, so only those two strings hold
    public static bool ReviewGated(JqValue pr)
    {
        JqValue decision = JqOps.Field(value: pr, name: "reviewDecision");

        return decision.Kind == JqKind.TEXT
            && (
                StringComparer.Ordinal.Equals(x: decision.Text, y: "REVIEW_REQUIRED")
                || StringComparer.Ordinal.Equals(x: decision.Text, y: "APPROVED")
            );
    }

    // Whether the item carries Blocked as _json_has_blocked_label decides it (true or false), or empty when only grep
    // can say (a label name with a NUL byte, or a line grep -i might fold to blocked), so the shell asks it itself
    public static string BlockedLabel(JqValue item)
    {
        ChecksAnswer answer = LabelReads.HasBlockedLabel(item);

        return answer.Refusal is null ? Answer(answer.Holds) : string.Empty;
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

    // The pull request as jq reads it, or null with the reason when the shell must read it itself: it or the login
    // holds U+FFFD, which may stand for bytes that are not UTF-8, it is not one JSON value, or jq cannot index it
    private static JqValue? Parse(string pr, string? me, out string problem)
    {
        if (pr.Contains(value: REPLACEMENT_CHARACTER, comparisonType: StringComparison.Ordinal))
        {
            problem = "the pull request holds U+FFFD, which may stand for bytes that are not UTF-8";

            return null;
        }

        if (me is not null && me.Contains(value: REPLACEMENT_CHARACTER, comparisonType: StringComparison.Ordinal))
        {
            problem = "the login holds U+FFFD, which may stand for bytes that are not UTF-8";

            return null;
        }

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
