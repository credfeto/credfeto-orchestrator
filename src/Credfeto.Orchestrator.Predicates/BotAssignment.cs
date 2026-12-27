using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Predicates;

// Whether a pull request has been handed to the bot by assignment (#1745): the bot's login is among its assignees and
// no trusted human is, so the bot drives it whoever opened it or authored its commits. A trusted human is an assignee
// whose login is in the trusted list, compared without regard to ASCII case, that is neither the bot, the PR create bot
// nor a GitHub App (a login ending "[bot]"). Without a trusted list that can be read, only a pull request with no other
// assignee is handed over. Assignees that cannot be read never hand it over, so the commit-authorship rule decides
public static class BotAssignment
{
    private const string BOT_SUFFIX = "[bot]";

    // The answer for the pull request JSON on stdin (predicate pr-handed-to-bot)
    public static PredicateAnswer HandedToBot(string json, string me, string creator, string? trusted)
    {
        JqRun run = JqProgram.Run(input: json, program: pullRequest =>
            Answer(pullRequest: pullRequest, me: me, creator: creator, trusted: trusted)
        );

        return JqProgram.Holds(run);
    }

    private static JqValue Answer(JqValue pullRequest, string me, string creator, string? trusted)
    {
        bool handed = HandedToBot(pullRequest: pullRequest, me: me, creator: creator, trusted: trusted);

        return JqValue.FromBoolean(handed);
    }

    public static bool HandedToBot(JqValue pullRequest, string me, string creator, string? trusted)
    {
        string bot = Lower(me);

        if (bot.Length == 0)
        {
            return false;
        }

        List<string>? assignees = Assignees(pullRequest);

        if (assignees is null || !assignees.Contains(value: bot, comparer: StringComparer.Ordinal))
        {
            return false;
        }

        string maker = Lower(creator);
        List<string> others =
        [
            .. assignees.Where(login =>
                login.Length != 0
                && !StringComparer.Ordinal.Equals(x: login, y: bot)
                && !StringComparer.Ordinal.Equals(x: login, y: maker)
                && !login.EndsWith(value: BOT_SUFFIX, comparisonType: StringComparison.Ordinal)
            ),
        ];

        if (others.Count == 0)
        {
            return true;
        }

        HashSet<string>? people = TrustedLogins(trusted);

        return people is not null && !others.Exists(people.Contains);
    }

    // The assignees' logins, lowered; null where they cannot be read
    private static List<string>? Assignees(JqValue pullRequest)
    {
        try
        {
            List<string> logins = [];
            JqValue field = JqOps.Field(value: pullRequest, name: "assignees");
            JqValue list = JqOps.Alternative(value: field, fallback: JqValue.EmptyArray);

            foreach (JqValue assignee in JqOps.Iterate(list))
            {
                JqValue named = JqOps.Field(value: assignee, name: "login");
                JqValue login = JqOps.Alternative(value: named, fallback: string.Empty);

                if (login.Kind != JqKind.TEXT)
                {
                    return null;
                }

                logins.Add(JqBuiltins.AsciiDowncase(login).Text);
            }

            return logins;
        }
        catch (JqException)
        {
            return null;
        }
    }

    // The trusted list's text logins, lowered; null where it is missing or not one JSON array
    private static HashSet<string>? TrustedLogins(string? trusted)
    {
        JqValue? list = trusted is null ? null : JqProgram.TryParse(json: trusted, problem: out _);

        return list is { Kind: JqKind.ARRAY } ? Lowered(list) : null;
    }

    private static HashSet<string> Lowered(JqValue list)
    {
        IEnumerable<string> logins = list
            .Items.Where(static login => login.Kind == JqKind.TEXT)
            .Select(static login => JqBuiltins.AsciiDowncase(login).Text);

        return [with(StringComparer.Ordinal), .. logins];
    }

    private static string Lower(string login)
    {
        return JqBuiltins.AsciiDowncase(JqValue.FromString(login)).Text;
    }
}
