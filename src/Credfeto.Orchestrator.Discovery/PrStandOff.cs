using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The pull request stand-off oneshot's main asks the tool about (#1745): who owns an open pull request is decided by
// its assignees alone. One assigned to the bot, or to nobody, is the bot's to work (none); one assigned to others and
// not to the bot is theirs (assigned). A dependency pull request trusted maintainers adopted (all its assignees,
// leaving out the bot and the PR create bot, are trusted people) is the bot's as well
// (pr_json_is_owner_adopted_dependency_pr). The answer is one word on a line
public static class PrStandOff
{
    public const string ASSIGNED = "assigned";
    public const string NONE = "none";

    private const string NEUTRAL_REVIEWER = "copilot-pull-request-reviewer";
    private const string BOT_SUFFIX = "[bot]";

    // Returns the answer and a newline, or null with the reason where read_pr_fields' read fails on the pull request
    // (it is not one JSON text, or jq cannot index it), which main never asks about. <pr> is the pull request as jq
    // reads it. <trustedUsers> is what trusted_users_from printed, or null when it failed, so no trusted user counts
    public static string? Decide(string pr, string me, string creator, string? trustedUsers, out string problem)
    {
        JqValue? value = PrFields.ReadValue(pr: pr, problem: out problem);

        return value is null ? null : Assigned(pr: value, me: me, creator: creator, trustedUsers: trustedUsers) + "\n";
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

    private static string Lower(string login)
    {
        return JqBuiltins.AsciiDowncase(JqValue.FromString(login)).Text;
    }
}
