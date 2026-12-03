using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The candidates of the Issue stand-off (#252): the open pull requests find_human_taken_over_pr_for_issue (lib/github)
// goes on to check for bot-authored commits, as its jq filter picks them from the open-PR list
// (fetch_open_prs_with_closing_issues). A candidate is authored by the bot (own_pr_author: the login or the PR creator,
// compared after ascii_downcase) or by a trusted login, and either closes the Issue (one of its closing issue numbers,
// through tostring, is the Issue number) or, when it closes none, has a head branch matching
// issue_branch_regex (^[A-Za-z]+/<issue>([^0-9]|$)). It prints each candidate's number on a line, as jq -r does
public static class StandOffCandidates
{
    private const char NEW_LINE = '\n';
    private const char REPLACEMENT_CHARACTER = '�';

    // Returns what to print, or null with the reason when the shell must pick the candidates itself: the Issue number
    // is not a whole number, an input holds U+FFFD (which may stand for bytes that are not UTF-8), the list or the
    // trusted logins are not the JSON arrays the shell passes, jq would fail on the list, or a candidate's number is
    // not a whole number (jq -r would print something the shell's caller does not expect)
    public static string? Render(
        string prs,
        string issue,
        string me,
        string creator,
        string trusted,
        out string problem
    )
    {
        if (issue.Length == 0 || !issue.All(char.IsAsciiDigit))
        {
            problem = "the Issue number is not a whole number";

            return null;
        }

        if (
            new[] { prs, me, creator, trusted }.Any(static text =>
                text.Contains(value: REPLACEMENT_CHARACTER, comparisonType: StringComparison.Ordinal)
            )
        )
        {
            problem = "an input holds U+FFFD, which may stand for bytes that are not UTF-8";

            return null;
        }

        try
        {
            return Pick(prs: prs, issue: issue, me: me, creator: creator, trusted: trusted, problem: out problem);
        }
        catch (JqException exception)
        {
            problem = "jq would fail on the list: " + exception.Message;

            return null;
        }
    }

    private static string? Pick(string prs, string issue, string me, string creator, string trusted, out string problem)
    {
        JqValue list = JqParser.Parse(prs);
        JqValue logins = JqParser.Parse(trusted);

        if (list.Kind != JqKind.ARRAY || logins.Kind != JqKind.ARRAY)
        {
            problem = "the open pull requests and the trusted logins must both be JSON arrays";

            return null;
        }

        JqValue bot = JqBuiltins.AsciiDowncase(JqValue.FromString(me));
        JqValue creatorLogin = JqBuiltins.AsciiDowncase(JqValue.FromString(creator));
        StringBuilder builder = new();

        foreach (JqValue pr in JqOps.Iterate(list))
        {
            if (!IsCandidate(pr: pr, issue: issue, bot: bot, creator: creatorLogin, logins: logins))
            {
                continue;
            }

            string number = JqFormatter.Raw(JqOps.Field(value: pr, name: "number"));

            if (number.Length == 0 || !number.All(char.IsAsciiDigit))
            {
                problem = "a candidate's number is not a whole number";

                return null;
            }

            builder.Append(number).Append(NEW_LINE);
        }

        problem = string.Empty;

        return builder.ToString();
    }

    // select((own_pr_author or trusted) and ((closes the Issue) or (closes nothing and the branch matches))), with
    // jq's short-circuiting, so it fails exactly where jq does
    private static bool IsCandidate(JqValue pr, string issue, JqValue bot, JqValue creator, JqValue logins)
    {
        JqValue author = JqOps.Alternative(
            value: JqOps.Field(value: JqOps.Field(value: pr, name: "author"), name: "login"),
            fallback: string.Empty
        );

        if (!IsOwnAuthor(author: author, bot: bot, creator: creator) && !IsTrusted(author: author, logins: logins))
        {
            return false;
        }

        JqValue references = JqOps.Alternative(
            value: JqOps.Field(value: pr, name: "closingIssuesReferences"),
            fallback: JqValue.EmptyArray
        );

        if (IsPositive(JqOps.Length(references)) && ClosesIssue(references: references, issue: issue))
        {
            return true;
        }

        return IsZero(JqOps.Length(references))
            && BranchMatches(
                branch: JqOps.Alternative(value: JqOps.Field(value: pr, name: "headRefName"), fallback: string.Empty),
                issue: issue
            );
    }

    // own_pr_author: the login, ascii_downcase'd, is the bot's or the PR creator's
    private static bool IsOwnAuthor(JqValue author, JqValue bot, JqValue creator)
    {
        JqValue login = JqBuiltins.AsciiDowncase(author);

        return JqBuiltins.Equal(left: login, right: bot) || JqBuiltins.Equal(left: login, right: creator);
    }

    // ($trusted | index($author)) != null: an element of the array equal to the login
    private static bool IsTrusted(JqValue author, JqValue logins)
    {
        return logins.Items.Any(login => JqBuiltins.Equal(left: login, right: author));
    }

    // [(.closingIssuesReferences // [])[] | .number | tostring] | index($n) != null
    private static bool ClosesIssue(JqValue references, string issue)
    {
        List<string> numbers = [];

        foreach (JqValue reference in JqOps.Iterate(references))
        {
            JqValue number = JqOps.Field(value: reference, name: "number");
            numbers.Add(number.Kind == JqKind.TEXT ? number.Text : JqFormatter.ToJson(number));
        }

        return numbers.Contains(value: issue, comparer: StringComparer.Ordinal);
    }

    private static bool IsPositive(JqValue length)
    {
        return JqBuiltins.Compare(left: length, right: JqValue.FromInteger(0)) > 0;
    }

    private static bool IsZero(JqValue length)
    {
        return JqBuiltins.Equal(left: length, right: JqValue.FromInteger(0));
    }

    // test("^[A-Za-z]+/<issue>([^0-9]|$)"): test fails on anything but a string
    private static bool BranchMatches(JqValue branch, string issue)
    {
        if (branch.Kind != JqKind.TEXT)
        {
            throw new JqException(branch.TypeName() + " cannot be matched, as it is not a string");
        }

        string text = branch.Text;
        int slash = text.IndexOf('/', StringComparison.Ordinal);

        if (slash <= 0 || !text[..slash].All(char.IsAsciiLetter))
        {
            return false;
        }

        string rest = text[(slash + 1)..];

        return rest.StartsWith(value: issue, comparisonType: StringComparison.Ordinal)
            && (rest.Length == issue.Length || !char.IsAsciiDigit(rest[issue.Length]));
    }
}
