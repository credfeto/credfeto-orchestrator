using System;
using System.Globalization;

namespace Credfeto.Orchestrator.Run;

// An item's invocation counters as lib/state's _load_invocation_counts read them (slice 127 of 128 of #252): the
// tool's "<total> <idle>", or null when it could not say (it has warned)
public static class WorkCounters
{
    public static (int Total, int Idle)? Read(IWorkTools tools, WorkContext context)
    {
        WorkStateAnswer? answer = tools.StateRead(
            context: context,
            query: "invocations",
            arguments:
            [
                "--session-dir",
                context.SessionDirectory,
                "--type",
                context.ItemType,
                "--id",
                context.Number,
                "--ctype",
                context.CharacterType,
                "--collate",
                context.Collation,
            ]
        );

        if (answer is not { Status: 0 } read)
        {
            return null;
        }

        string[] parts = read.Output.Split(' ');

        return parts.Length == 2 && Count(parts[0]) is { } total && Count(parts[1]) is { } idle ? (total, idle) : null;
    }

    private static int? Count(string text)
    {
        return
            text.Length is > 0 and < 10
            && int.TryParse(
                s: text,
                style: NumberStyles.None,
                provider: CultureInfo.InvariantCulture,
                result: out int count
            )
            ? count
            : null;
    }
}
