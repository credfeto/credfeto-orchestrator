using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The reads of the GitHub responses outside the Workflow board (#252, main-loop slice 22): what gh's own --jq filter
// prints for the response of repo_allows_auto_merge's and arm_missing_auto_merge's gh calls (lib/github-status) and of
// report_unparseable_rate_limit's tracker read (lib/state). Like BoardWrites.ResponseField, each answers only for a
// response whose every value it reads has the shape GitHub gives, so the answer is certain; anything else is refused
// (null with the reason) and the shell runs gh with its --jq filter instead. The GitHub calls stay in the shell.
public static class GitHubResponses
{
    private const char NEW_LINE = '\n';
    private const string TRUE_LINE = "true\n";
    private const string FALSE_LINE = "false\n";

    private const string ALLOW_AUTO_MERGE = "allow-auto-merge";
    private const string AUTO_MERGE_ARMED = "auto-merge-armed";
    private const string ISSUE_TEXTS = "issue-texts";

    private const string LABEL_NAMES = "label-names";

    // The fields ResponseField reads, sorted
    public static IReadOnlyList<string> FieldNames { get; } = [ALLOW_AUTO_MERGE, AUTO_MERGE_ARMED, ISSUE_TEXTS];

    // The name lists ResponseNames reads, sorted (#252, main-loop slice 23)
    public static IReadOnlyList<string> NameListNames { get; } = [LABEL_NAMES];

    public static bool IsField(string field)
    {
        return FieldNames.Contains(value: field, comparer: StringComparer.Ordinal);
    }

    public static bool IsNameList(string field)
    {
        return NameListNames.Contains(value: field, comparer: StringComparer.Ordinal);
    }

    // The named field of the response as gh's --jq filter prints it
    public static string? ResponseField(string response, string field, out string problem)
    {
        if (!IsField(field))
        {
            problem = "there is no field " + field;

            return null;
        }

        JqValue? root = BoardWrites.Parse(json: response, problem: out problem);

        if (root is null)
        {
            return null;
        }

        if (root.Kind != JqKind.DICTIONARY)
        {
            problem = "the response is " + root.TypeName() + ", not an object";

            return null;
        }

        return field switch
        {
            ALLOW_AUTO_MERGE => AllowAutoMerge(root: root, problem: out problem),
            AUTO_MERGE_ARMED => AutoMergeArmed(root: root, problem: out problem),
            _ => IssueTexts(root: root, problem: out problem),
        };
    }

    // repo_allows_auto_merge: gh api repos/<repo> --jq '.allow_auto_merge // false'
    private static string? AllowAutoMerge(JqValue root, out string problem)
    {
        JqValue value = JqOps.Field(value: root, name: "allow_auto_merge");
        problem = string.Empty;

        return value.Kind switch
        {
            JqKind.TRUE => TRUE_LINE,
            JqKind.FALSE or JqKind.NULL => FALSE_LINE,
            _ => Refuse(problem: out problem, reason: "allow_auto_merge is " + value.TypeName() + ", not a boolean"),
        };
    }

    // arm_missing_auto_merge: gh pr view <pr> --json autoMergeRequest --jq '.autoMergeRequest != null'
    private static string AutoMergeArmed(JqValue root, out string problem)
    {
        problem = string.Empty;

        return JqOps.Field(value: root, name: "autoMergeRequest").Kind == JqKind.NULL ? FALSE_LINE : TRUE_LINE;
    }

    // report_unparseable_rate_limit: gh issue view <issue> --json body,comments --jq '.body, .comments[].body', each
    // text as itself and ended by a newline; only text bodies and an array of objects are read
    private static string? IssueTexts(JqValue root, out string problem)
    {
        StringBuilder texts = new();

        JqValue body = JqOps.Field(value: root, name: "body");

        if (!AppendText(texts: texts, value: body, name: "the body", problem: out problem))
        {
            return null;
        }

        JqValue comments = JqOps.Field(value: root, name: "comments");

        if (comments.Kind != JqKind.ARRAY)
        {
            return Refuse(problem: out problem, reason: "the comments are " + comments.TypeName() + ", not an array");
        }

        foreach (JqValue comment in comments.Items)
        {
            if (comment.Kind != JqKind.DICTIONARY)
            {
                return Refuse(problem: out problem, reason: "a comment is " + comment.TypeName() + ", not an object");
            }

            if (
                !AppendText(
                    texts: texts,
                    value: JqOps.Field(value: comment, name: "body"),
                    name: "a comment's body",
                    problem: out problem
                )
            )
            {
                return null;
            }
        }

        problem = string.Empty;

        return texts.ToString();
    }

    // A text gh prints as itself: no control character but a line break or a tab, and no lone surrogate
    private static bool AppendText(StringBuilder texts, JqValue value, string name, out string problem)
    {
        if (value.Kind != JqKind.TEXT)
        {
            problem = name + " is " + value.TypeName() + ", not a string";

            return false;
        }

        string text = value.Text;

        if (text.Any(IsUnprintedControl) || !WorkItemFields.IsWellFormed(text))
        {
            problem = name + " holds a control character or a lone surrogate";

            return false;
        }

        texts.Append(text).Append(NEW_LINE);
        problem = string.Empty;

        return true;
    }

    // The named list, each name ended by a newline, as gh's --jq filter would print it (#252, main-loop slice 23): the
    // label names sync_pr_labels_from_linked_issues compares, (.labels // [])[] | .name over the pull request JSON
    // (label-names). Refused (null with the reason) unless every value read has the shape GitHub gives: an array (or
    // no labels at all) of objects whose name is a string with no control character and no lone surrogate.
    public static string? ResponseNames(string response, string field, out string problem)
    {
        if (!IsNameList(field))
        {
            problem = "there is no name list " + field;

            return null;
        }

        JqValue? root = BoardWrites.Parse(json: response, problem: out problem);

        return root is null ? null : LabelNames(root: root, problem: out problem);
    }

    // sync_pr_labels_from_linked_issues: the pull request's label names, (.labels // [])[] | .name
    private static string? LabelNames(JqValue root, out string problem)
    {
        if (root.Kind != JqKind.DICTIONARY)
        {
            return Refuse(problem: out problem, reason: "the pull request is " + root.TypeName() + ", not an object");
        }

        JqValue labels = JqOps.Field(value: root, name: "labels");

        if (labels.Kind == JqKind.NULL)
        {
            problem = string.Empty;

            return string.Empty;
        }

        if (labels.Kind != JqKind.ARRAY)
        {
            return Refuse(problem: out problem, reason: "the labels are " + labels.TypeName() + ", not an array");
        }

        StringBuilder names = new();

        foreach (JqValue label in labels.Items)
        {
            if (label.Kind != JqKind.DICTIONARY)
            {
                return Refuse(problem: out problem, reason: "a label is " + label.TypeName() + ", not an object");
            }

            JqValue name = JqOps.Field(value: label, name: "name");

            if (name.Kind != JqKind.TEXT || !IsLabelName(name.Text))
            {
                return Refuse(problem: out problem, reason: "a label name is not a string without control characters");
            }

            names.Append(name.Text).Append(NEW_LINE);
        }

        problem = string.Empty;

        return names.ToString();
    }

    // A label name gh prints on one line: no control character and no lone surrogate
    private static bool IsLabelName(string name)
    {
        return !name.Any(char.IsControl) && WorkItemFields.IsWellFormed(name);
    }

    private static bool IsUnprintedControl(char c)
    {
        return char.IsControl(c) && c is not ('\n' or '\r' or '\t');
    }

    private static string? Refuse(out string problem, string reason)
    {
        problem = reason;

        return null;
    }
}
