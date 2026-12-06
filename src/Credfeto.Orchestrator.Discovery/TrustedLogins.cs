using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

public static class TrustedLogins
{
    // GitHub's own Copilot reviewer and Advanced Security (code scanning) bots: the trusted Apps get_trusted_apps always
    // gives (_BUILTIN_TRUSTED_APPS)
    public static readonly IReadOnlyList<string> GitHubBots =
    [
        "copilot-pull-request-reviewer",
        "github-advanced-security[bot]",
    ];

    // get_trusted_logins' list: the trusted users (owner when not empty, the collaborators and the whitelisted users)
    // and the trusted Apps (the GitHub bots and the comma-separated apps, TRUSTED_APPS), less creator (the pull request
    // bot, which is never trusted), sorted and unique, printed as jq prints the JSON array (two-space indented). The
    // shell prints every login on its own line and splits the text on newlines, so a login holding a newline is split
    // here too
    public static string Build(
        string owner,
        IReadOnlyList<string> collaborators,
        string whitelist,
        string creator,
        string apps = ""
    )
    {
        IEnumerable<string> logins = (owner.Length == 0 ? [] : new[] { owner })
            .Concat(collaborators.Where(static login => login.Length != 0))
            .Concat(Apps(apps))
            .Concat(Whitelisted(whitelist));

        IReadOnlyList<string> trusted =
        [
            .. logins
                .SelectMany(static login => login.Split('\n'))
                .Where(login => login.Length != 0 && !StringComparer.Ordinal.Equals(x: login, y: creator))
                .Distinct(StringComparer.Ordinal)
                .Order(JqStringComparer.Instance),
        ];

        return Pretty(trusted);
    }

    // get_trusted_apps' Apps before the creator is left out: the GitHub bots, then TRUSTED_APPS split as the whitelist is
    public static IReadOnlyList<string> Apps(string apps)
    {
        return [.. GitHubBots.Concat(Whitelisted(apps))];
    }

    // WHITELISTED_USERS (and TRUSTED_APPS): comma-separated, each entry with its leading and trailing spaces removed, empty entries
    // skipped
    public static IReadOnlyList<string> Whitelisted(string whitelist)
    {
        return [.. whitelist.Split(',').Select(static user => user.Trim(' ')).Where(static user => user.Length != 0)];
    }

    // jq's indented array; the list is never empty, since the creator can be at most one of the two GitHub bots
    private static string Pretty(IReadOnlyList<string> logins)
    {
        return "[\n"
            + string.Join(
                separator: ",\n",
                values: logins.Select(static login => "  " + JqFormatter.ToJson(JqValue.FromString(login)))
            )
            + "\n]";
    }
}
