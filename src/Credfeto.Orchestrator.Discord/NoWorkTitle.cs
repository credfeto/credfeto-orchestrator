using System;
using System.Collections.Generic;
using System.Text;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Discord;

// notify_discord_no_work's title: "[owner] " when there is an owner, "No actionable work items found.", then each count
// bash's [ "$n" -gt 0 ] takes as greater than zero, as "label: n" exactly as it was given, joined by ", " in brackets
public static class NoWorkTitle
{
    private const string HEADLINE = "No actionable work items found.";

    // Each count's option and the label the title gives it, in the order bash appends them
    private static readonly IReadOnlyList<(string Option, string Label)> Counts =
    [
        (DiscordTextCommandParser.Blocked, "blocked"),
        (DiscordTextCommandParser.Unchanged, "unchanged"),
        (DiscordTextCommandParser.ActiveRepo, "repo-active"),
        (DiscordTextCommandParser.NotOpen, "not-open"),
        (DiscordTextCommandParser.Errors, "errors"),
        (DiscordTextCommandParser.HumanDriven, "human-driven"),
    ];

    // The title and the newline the tool ends it with. Refuses an owner holding U+FFFD, which is where an owner that
    // was not UTF-8 had its bad bytes (bash would print them byte for byte and the tool cannot); an owner holding the
    // character itself is refused too, as the two cannot be told apart here
    public static string Build(IReadOnlyDictionary<string, string> options)
    {
        string owner = options[DiscordTextCommandParser.Owner];

        if (owner.Contains('�', StringComparison.Ordinal))
        {
            throw new DiscordRefusedException(
                "the owner is not UTF-8, or holds U+FFFD: the tool cannot print it as bash prints it"
            );
        }

        StringBuilder title = new();

        if (owner.Length != 0)
        {
            title.Append('[').Append(owner).Append("] ");
        }

        title.Append(HEADLINE);

        string detail = Detail(options);

        if (detail.Length != 0)
        {
            title.Append(" (").Append(detail).Append(')');
        }

        return title.Append('\n').ToString();
    }

    private static string Detail(IReadOnlyDictionary<string, string> options)
    {
        StringBuilder detail = new();

        foreach ((string option, string label) in Counts)
        {
            string count = options[option];

            if (!BashTest.IsGreaterThanZero(count))
            {
                continue;
            }

            if (detail.Length != 0)
            {
                detail.Append(", ");
            }

            detail.Append(label).Append(": ").Append(count);
        }

        return detail.ToString();
    }
}
