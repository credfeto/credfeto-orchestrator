using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Orchestrator.Jq;
using Credfeto.Orchestrator.Predicates;

namespace Credfeto.Orchestrator.Discovery;

// The pull request stand-off oneshot's main asked lib/github about before the tool decided it (slice 102 of ~110):
// pr_is_human_driven, then, for a pull request no human drives, pr_json_assigned_to_another with its owner-adopted
// dependency exemption (pr_json_is_owner_adopted_dependency_pr). The answer is one word on a line: human-driven,
// assigned, none, or authorship-unknown where pr_is_human_driven returned 2 (jq failed on the author or the commits,
// or the trusted users were not JSON). Each step is the jq program or tool read the shell ran, with jq's
// short-circuiting, so it fails exactly where jq did
public static class PrStandOff
{
    public const string HUMAN_DRIVEN = "human-driven";
    public const string ASSIGNED = "assigned";
    public const string NONE = "none";
    public const string AUTHORSHIP_UNKNOWN = "authorship-unknown";

    // What the log says of a pull request the bot drives because it is assigned to the bot and to no trusted human
    public const string HANDED_TO_BOT =
        " is assigned to the bot and to no trusted human, so the bot drives it (adopted through assignment)";

    private const string NEUTRAL_REVIEWER = "copilot-pull-request-reviewer";
    private const string BOT_SUFFIX = "[bot]";

    // Returns the answer and a newline, or null with the reason where read_pr_fields' read fails on the pull request
    // (it is not one JSON text, or jq cannot index it), which main never asks about. <pr> is the pull request as jq
    // reads it; <commitsText> as the commits-have-author-identity predicate reads it. <trustedUsers> is what
    // trusted_users_from printed, or null when it failed, so no trusted user counts. A pull request handed to the bot
    // by assignment (BotAssignment, #1745) is never human-driven: <note> then says so, for the log, else it is empty
    public static string? Decide(
        string pr,
        string commitsText,
        string me,
        string email,
        string creator,
        string? trustedUsers,
        out string problem,
        out string note
    )
    {
        note = string.Empty;
        JqValue? value = PrFields.ReadValue(pr: pr, problem: out problem);

        if (value is null)
        {
            return null;
        }

        string verdict = HumanDriven(
            pr: value,
            commitsText: commitsText,
            me: me,
            email: email,
            creator: creator,
            trustedUsers: trustedUsers
        );

        if (
            StringComparer.Ordinal.Equals(x: verdict, y: HUMAN_DRIVEN)
            && BotAssignment.HandedToBot(pullRequest: value, me: me, creator: creator, trusted: trustedUsers)
        )
        {
            verdict = string.Empty;
            note = Named(value) + HANDED_TO_BOT;
        }

        if (verdict.Length == 0)
        {
            verdict = Assigned(pr: value, me: me, creator: creator, trustedUsers: trustedUsers);
        }

        return verdict + "\n";
    }

    // pr_is_human_driven: human-driven for 0, authorship-unknown for 2, and empty for 1 (no human drives it)
    private static string HumanDriven(
        JqValue pr,
        string commitsText,
        string me,
        string email,
        string creator,
        string? trustedUsers
    )
    {
        // commits_json_has_author_identity: the predicate's answer, where a problem is "no"
        if (PullRequestPredicates.HasCommitAuthorIdentity(json: commitsText, meLogin: me, myEmail: email).Holds)
        {
            return string.Empty;
        }

        if (PrFields.IsDependencyBranch(pr))
        {
            return string.Empty;
        }

        bool? own = OwnPrAuthor(pr: pr, me: me, creator: creator);

        if (own is null)
        {
            return AUTHORSHIP_UNKNOWN;
        }

        if (own.Value)
        {
            return HUMAN_DRIVEN;
        }

        if (PrFields.HasDependencyLabel(pr) || trustedUsers is null)
        {
            return string.Empty;
        }

        bool? trusted = TrustedHumanCommitted(pr: pr, me: me, trustedUsers: trustedUsers);

        return trusted switch
        {
            null => AUTHORSHIP_UNKNOWN,
            true => HUMAN_DRIVEN,
            false => string.Empty,
        };
    }

    // jq -e --arg me --arg creator 'own_pr_author' (lib/globals' _JQ_DEF_OWN_PR_AUTHOR): null where jq fails
    private static bool? OwnPrAuthor(JqValue pr, string me, string creator)
    {
        try
        {
            JqValue login = JqBuiltins.AsciiDowncase(
                JqOps.Alternative(
                    value: JqOps.Field(value: JqOps.Field(value: pr, name: "author"), name: "login"),
                    fallback: string.Empty
                )
            );

            return JqBuiltins.Equal(left: login, right: JqBuiltins.AsciiDowncase(JqValue.FromString(me)))
                || JqBuiltins.Equal(left: login, right: JqBuiltins.AsciiDowncase(JqValue.FromString(creator)));
        }
        catch (JqException)
        {
            return null;
        }
    }

    // jq -e --arg me --argjson trusted '[(.commits // [])[] | (.authors // [])[] | .login // empty]
    // | any(. as $l | $l != $me and (($trusted | index($l)) != null))': null where jq fails, as it does when the trusted
    // users are not one JSON text (--argjson). The array is built whole before any looks at it; any stops at the first
    // login that holds, and and does not look the login up when it is the bot's
    private static bool? TrustedHumanCommitted(JqValue pr, string me, string trustedUsers)
    {
        JqValue? trusted = JqTextInput.Single(text: trustedUsers, subject: "the trusted users", problem: out _);

        if (trusted is null)
        {
            return null;
        }

        try
        {
            JqValue bot = JqValue.FromString(me);

            return CommitLogins(pr)
                .Exists(login =>
                    !JqBuiltins.Equal(left: login, right: bot) && JqBuiltins.HasIndex(value: trusted, item: login)
                );
        }
        catch (JqException)
        {
            return null;
        }
    }

    private static List<JqValue> CommitLogins(JqValue pr)
    {
        List<JqValue> logins = [];

        foreach (
            JqValue commit in JqOps.Iterate(
                JqOps.Alternative(value: JqOps.Field(value: pr, name: "commits"), fallback: JqValue.EmptyArray)
            )
        )
        {
            foreach (
                JqValue author in JqOps.Iterate(
                    JqOps.Alternative(value: JqOps.Field(value: commit, name: "authors"), fallback: JqValue.EmptyArray)
                )
            )
            {
                JqValue login = JqOps.Field(value: author, name: "login");

                if (login.IsTruthy)
                {
                    logins.Add(login);
                }
            }
        }

        return logins;
    }

    // pr_json_assigned_to_another for the bot's login: none for a dependency pull request trusted maintainers adopted,
    // else the assignee answer read_pr_fields gives (PrFields.AssignedToAnother)
    private static string Assigned(JqValue pr, string me, string creator, string? trustedUsers)
    {
        if (
            trustedUsers is not null
            && PrFields.IsDependencyBranch(pr)
            && Adopted(pr: pr, me: me, creator: creator, trustedUsers: trustedUsers)
        )
        {
            return NONE;
        }

        return PrFields.AssignedToAnother(pr: pr, me: me) ? ASSIGNED : NONE;
    }

    // pr_json_is_owner_adopted_dependency_pr's jq -e: the assignees, less the bot and the PR create bot, are at least
    // one and all trusted people; false where jq fails, as it does when the trusted users are not one JSON text
    private static bool Adopted(JqValue pr, string me, string creator, string trustedUsers)
    {
        JqValue? trusted = JqTextInput.Single(text: trustedUsers, subject: "the trusted users", problem: out _);

        if (trusted is null)
        {
            return false;
        }

        try
        {
            string bot = Lower(me);
            string maker = Lower(creator);
            string[] excluded = [bot, maker, NEUTRAL_REVIEWER, string.Empty];
            List<string> adopters =
            [
                .. JqOps
                    .Iterate(trusted)
                    .Where(static login => login.Kind == JqKind.TEXT)
                    .Select(static login => JqBuiltins.AsciiDowncase(login).Text)
                    .Where(login =>
                        !login.EndsWith(value: BOT_SUFFIX, comparisonType: StringComparison.Ordinal)
                        && !excluded.Contains(value: login, comparer: StringComparer.Ordinal)
                    ),
            ];
            List<string> neutral = [.. excluded[..2].Where(static login => login.Length != 0)];
            List<string> logins = [];

            foreach (
                JqValue assignee in JqOps.Iterate(
                    JqOps.Alternative(value: JqOps.Field(value: pr, name: "assignees"), fallback: JqValue.EmptyArray)
                )
            )
            {
                string login = JqBuiltins
                    .AsciiDowncase(
                        JqOps.Alternative(value: JqOps.Field(value: assignee, name: "login"), fallback: string.Empty)
                    )
                    .Text;

                if (!neutral.Contains(value: login, comparer: StringComparer.Ordinal))
                {
                    logins.Add(login);
                }
            }

            return logins.Count > 0
                && logins.TrueForAll(login => adopters.Contains(value: login, comparer: StringComparer.Ordinal));
        }
        catch (JqException)
        {
            return false;
        }
    }

    // The pull request, by its head branch where the JSON gives one as text
    private static string Named(JqValue pr)
    {
        JqValue? branch = pr.Kind == JqKind.DICTIONARY ? JqOps.Field(value: pr, name: "headRefName") : null;

        return branch is { Kind: JqKind.TEXT } ? "the pull request on " + branch.Text : "the pull request";
    }

    private static string Lower(string login)
    {
        return JqBuiltins.AsciiDowncase(JqValue.FromString(login)).Text;
    }
}
