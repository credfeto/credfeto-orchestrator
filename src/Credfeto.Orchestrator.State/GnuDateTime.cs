using System.Runtime.Versioning;

namespace Credfeto.Orchestrator.State;

// One run of TZ=<zone> date -d "<day> <hour>:<minute>" +%s (GNU coreutils 9.12, its parse_datetime from gnulib), at
// the given time, for the shapes lib/state's parse_reset_time gave it: "today H:M", "tomorrow H:M" and "<month> <day>
// H:M". parse_datetime takes the date it does not name (and always the year) from localtime of the current time in the
// zone, sets the hour and minute with second 0, and hands that to mktime with daylight saving unknown; when mktime
// moves any of the date or time (a day that is not a real date, a time the zone skips) date fails ("invalid date").
// "tomorrow" then adds the day to that date and hands it to mktime again (which starts from the offset the first call
// found, and may move a time the zone skips on the new day rather than fail), and date prints the time mktime returns.
// Each call is one process of its own: the zone's state (whether tzset ran, mktime's offset) starts afresh.
[SupportedOSPlatform("linux")]
public static class GnuDateTime
{
    // date -d "today H:M" (daysAfter 0) or "tomorrow H:M" (daysAfter 1): the time printed, or null when date fails
    public static long? OnCurrentDay(int hour, int minute, int daysAfter, long now, string timeZone, string? directory)
    {
        return Run(
            month: null,
            day: null,
            daysAfter: daysAfter,
            hour: hour,
            minute: minute,
            now: now,
            timeZone: timeZone,
            directory: directory
        );
    }

    // date -d "<month> <day> H:M" with month 1 to 12 and the day as parse_datetime took it (any int): the time
    // printed, or null when date fails
    public static long? OnDay(int month, int day, int hour, int minute, long now, string timeZone, string? directory)
    {
        return Run(
            month: month,
            day: day,
            daysAfter: 0,
            hour: hour,
            minute: minute,
            now: now,
            timeZone: timeZone,
            directory: directory
        );
    }

    private static long? Run(
        int? month,
        int? day,
        int daysAfter,
        int hour,
        int minute,
        long now,
        string timeZone,
        string? directory
    )
    {
        GlibcTimeZone zone = new(timeZone: timeZone, directory: directory);

        // parse_datetime's localtime_rz of the current time, which sets the zone up first
        if (zone.LocalTime(now) is not { } current)
        {
            return null;
        }

        BrokenDownTime requested = new()
        {
            Year = current.Year,
            Month = month is { } named ? named - 1 : current.Month,
            Day = day ?? current.Day,
            Hour = hour,
            Minute = minute,
            Second = 0,
            IsDst = -1,
            WeekDay = -1,
        };
        BrokenDownTime start = requested.Copy();

        if (zone.Mktime(start) is not { } time || !GnuDate.IsSameTime(requested: requested, normalised: start))
        {
            return null;
        }

        if (daysAfter == 0)
        {
            return time;
        }

        BrokenDownTime moved = new()
        {
            Year = start.Year,
            Month = start.Month,
            Day = start.Day + daysAfter,
            Hour = requested.Hour,
            Minute = requested.Minute,
            Second = requested.Second,
            IsDst = -1,
            WeekDay = -1,
        };

        return zone.Mktime(moved);
    }
}
