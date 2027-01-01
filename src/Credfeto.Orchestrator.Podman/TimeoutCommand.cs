using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Credfeto.Orchestrator.Podman;

// What PodmanRun asks timeout for (slice 137 of 140 of #252): --kill-after=<grace> (the last one given counts), the
// duration, then the command and its arguments. An interval timeout would refuse is kept as it was written, so the
// run can answer as timeout did
[DebuggerDisplay("Duration={Duration}, KillAfter={KillAfter}, Invalid={InvalidInterval}")]
internal sealed record TimeoutCommand(
    TimeSpan Duration,
    TimeSpan KillAfter,
    IReadOnlyList<string> Command,
    string? InvalidInterval
)
{
    private const string KILL_AFTER = "--kill-after=";

    public static TimeoutCommand Parse(IReadOnlyList<string> arguments)
    {
        int index = 0;
        TimeSpan grace = TimeSpan.Zero;

        while (index < arguments.Count && arguments[index].StartsWith(value: KILL_AFTER, StringComparison.Ordinal))
        {
            string text = arguments[index][KILL_AFTER.Length..];

            if (!TimeoutDuration.TryParse(text: text, out grace))
            {
                return Invalid(text);
            }

            ++index;
        }

        string interval =
            arguments.Count - index >= 2
                ? arguments[index]
                : throw new PodmanException("timeout needs a duration and a command");

        return TimeoutDuration.TryParse(text: interval, out TimeSpan duration)
            ? new(Duration: duration, KillAfter: grace, [.. arguments.Skip(index + 1)], InvalidInterval: null)
            : Invalid(interval);
    }

    private static TimeoutCommand Invalid(string text)
    {
        return new(Duration: TimeSpan.Zero, KillAfter: TimeSpan.Zero, Command: [], InvalidInterval: text);
    }
}
