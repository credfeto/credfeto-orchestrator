using System;
using System.Collections.Generic;
using System.Linq;

namespace Credfeto.Orchestrator.GitHub;

// Who owns an open pull request (#1745), by its assignees alone: the bot when its login is among them, someone else when
// they are others. One nobody is assigned to is the bot's when the bot or the PR create bot opened it, which is how
// every pull request starts; an Issue never claims or stands off for one anybody else opened and nobody was given.
// Logins are compared without regard to case
public static class PullRequestOwnership
{
    public static bool BotOwns(string author, IReadOnlyList<string> assignees, string me, string creator)
    {
        return assignees.Count == 0
            ? IsLogin(login: author, other: me) || IsLogin(login: author, other: creator)
            : assignees.Any(assignee => IsLogin(login: assignee, other: me));
    }

    private static bool IsLogin(string login, string other)
    {
        return other.Length != 0 && StringComparer.OrdinalIgnoreCase.Equals(x: login, y: other);
    }
}
