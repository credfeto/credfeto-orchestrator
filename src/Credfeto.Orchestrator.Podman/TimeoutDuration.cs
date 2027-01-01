using System;
using System.Globalization;
using System.Threading;

namespace Credfeto.Orchestrator.Podman;

// A duration as coreutils timeout reads one (slice 137 of 140 of #252): a number that is not negative, then at most
// one suffix, s (seconds, as no suffix), m (minutes), h (hours) or d (days). Zero means no limit, as it does to
// timeout, and so does an interval longer than a timer here can run (about 49 days), which never ends in practice
internal static class TimeoutDuration
{
    private const double MAX_SECONDS = 4294967.294;

    private const NumberStyles NUMBER =
        NumberStyles.AllowLeadingWhite
        | NumberStyles.AllowLeadingSign
        | NumberStyles.AllowDecimalPoint
        | NumberStyles.AllowExponent;

    // The interval, TimeSpan.Zero for none (Timeout.InfiniteTimeSpan for one too long to run), or false when the text
    // is not a duration timeout takes
    public static bool TryParse(string text, out TimeSpan interval)
    {
        interval = TimeSpan.Zero;

        if (text.Length == 0)
        {
            return false;
        }

        double scale = Scale(text[^1]);
        string number = scale > 0 ? text[..^1] : text;

        if (
            !double.TryParse(
                s: number,
                style: NUMBER,
                provider: CultureInfo.InvariantCulture,
                result: out double seconds
            ) || !(seconds >= 0)
        )
        {
            return false;
        }

        double factor = Math.Max(val1: scale, val2: 1);
        interval = Interval(factor * seconds);

        return true;
    }

    // The seconds a suffix stands for, or 0 when the last character is not one
    private static double Scale(char suffix)
    {
        return suffix switch
        {
            's' => 1,
            'm' => 60,
            'h' => 3600,
            'd' => 86400,
            _ => 0,
        };
    }

    private static TimeSpan Interval(double seconds)
    {
        if (seconds == 0)
        {
            return TimeSpan.Zero;
        }

        double ticks = Math.Ceiling(seconds * TimeSpan.TicksPerSecond);
        long whole = Math.Max(val1: 1, val2: (long)ticks);

        return seconds >= MAX_SECONDS ? Timeout.InfiniteTimeSpan : TimeSpan.FromTicks(whole);
    }
}
