using System.Globalization;
using System.Runtime.Versioning;

namespace Credfeto.Orchestrator.State;

// One run of date -d "YYYY-MM-DD -N day" +%Y-%m-%d (GNU coreutils 9.12, its parse_datetime from gnulib) in a process
// with the given TZ and TZDIR: the day is read as its midnight with daylight saving unknown and handed to mktime; when
// mktime moves any of the date or time (a day that is not a real date, or a midnight the zone skips) date fails
// ("invalid date"). Otherwise N is taken from the day of the month and the result's midnight is handed to mktime again
// (which starts from the offset the first call found), and date prints the date localtime gives for the time mktime
// returns, which for a midnight the zone skips may be the day before.
[SupportedOSPlatform("linux")]
public static class GnuDate
{
    // date +%Y-%m-%d at time now (seconds since the epoch), as orchestrator_today runs it: localtime in the zone TZ
    // and TZDIR give, printed as nstrftime prints it; null when the year does not fit
    public static string? Today(long now, string? timeZone, string? directory)
    {
        GlibcTimeZone zone = new(timeZone: timeZone, directory: directory);

        return zone.LocalTime(now) is { } shown ? Format(shown) : null;
    }

    // The date printed and whether the result's midnight was moved by mktime; Printed null when date fails
    public static GnuDateResult DaysBefore(int year, int month, int day, int days, string? timeZone, string? directory)
    {
        GlibcTimeZone zone = new(timeZone: timeZone, directory: directory);

        // parse_datetime's localtime_rz of the current time sets the zone up first
        zone.Tzset(always: false);
        BrokenDownTime requested = Midnight(year: year - GlibcCalendar.TM_YEAR_BASE, month: month - 1, day: day);
        BrokenDownTime start = requested.Copy();

        if (zone.Mktime(start) is null || !IsSameTime(requested: requested, normalised: start))
        {
            return new(Printed: null, Moved: false, ZoneFromFile: zone.FromZoneFile);
        }

        BrokenDownTime moved = Midnight(year: start.Year, month: start.Month, day: start.Day - days);

        if (zone.Mktime(moved) is not { } time || zone.LocalTime(time) is not { } shown)
        {
            return new(Printed: null, Moved: false, ZoneFromFile: zone.FromZoneFile);
        }

        return new(
            Printed: Format(shown),
            Moved: !IsPlainMidnight(start: start, days: days, shown: shown),
            ZoneFromFile: zone.FromZoneFile
        );
    }

    // Whether the time shown is midnight of the day the calendar gives for days before start
    private static bool IsPlainMidnight(BrokenDownTime start, int days, BrokenDownTime shown)
    {
        BrokenDownTime plain = new();
        long day =
            DaysFromEpoch(year: (long)start.Year + GlibcCalendar.TM_YEAR_BASE, month: start.Month + 1, day: start.Day)
            - days;

        return GlibcCalendar.TryOffTime(time: day * GlibcCalendar.SECONDS_PER_DAY, offset: 0, broken: plain)
            && shown.Hour == 0
            && shown.Minute == 0
            && shown.Second == 0
            && shown.Day == plain.Day
            && shown.Month == plain.Month
            && shown.Year == plain.Year;
    }

    // The days from 1970-01-01 to a date of the proleptic Gregorian calendar
    private static long DaysFromEpoch(long year, int month, int day)
    {
        long shifted = month <= 2 ? year - 1 : year;
        long era = (shifted >= 0 ? shifted : shifted - 399) / 400;
        long yearOfEra = shifted - era * 400;
        long dayOfYear = (153 * (month > 2 ? month - 3 : month + 9) + 2) / 5 + day - 1;
        long dayOfEra = yearOfEra * 365 + yearOfEra / 4 - yearOfEra / 100 + dayOfYear;

        return era * 146097 + dayOfEra - 719468;
    }

    private static BrokenDownTime Midnight(int year, int month, int day)
    {
        return new()
        {
            Year = year,
            Month = month,
            Day = day,
            IsDst = -1,
            WeekDay = -1,
        };
    }

    // mktime_ok: mktime left the date and time as they were asked for
    internal static bool IsSameTime(BrokenDownTime requested, BrokenDownTime normalised)
    {
        return requested.Second == normalised.Second
            && requested.Minute == normalised.Minute
            && requested.Hour == normalised.Hour
            && requested.Day == normalised.Day
            && requested.Month == normalised.Month
            && requested.Year == normalised.Year;
    }

    // +%Y-%m-%d; a year before 0 or after 9999 is printed in another shape, which the tool does not take
    // +%Y-%m-%d by gnulib's nstrftime: the year at least four characters wide, zero-padded, a minus sign counted in
    // the width (-002, -712, -25353)
    private static string Format(BrokenDownTime shown)
    {
        long year = (long)shown.Year + GlibcCalendar.TM_YEAR_BASE;
        string printed =
            year < 0
                ? string.Create(provider: CultureInfo.InvariantCulture, $"-{-year:D3}")
                : string.Create(provider: CultureInfo.InvariantCulture, $"{year:D4}");

        return string.Create(provider: CultureInfo.InvariantCulture, $"{printed}-{shown.Month + 1:D2}-{shown.Day:D2}");
    }
}
