using System;
using System.Globalization;
using System.Runtime.Versioning;

namespace Credfeto.Orchestrator.State;

// date -d "<day> -<n> day" +%Y-%m-%d, as date_days_before runs it, worked out as GNU date and glibc do it (GnuDate) in
// the time zone TZ and TZDIR give. The day lib/state passes is date +%Y-%m-%d output and the day count a plain number
// (the constant SESSION_DENIALS_RETENTION_DAYS, or 1), so the tool refuses any other shape of either.
[SupportedOSPlatform("linux")]
public static class StateCalendar
{
    private const int DATE_LENGTH = 10;
    private const int FIRST_HYPHEN = 4;
    private const int SECOND_HYPHEN = 7;
    private const int FIRST_YEAR = 1000;

    // A day count of more digits would land before the year 0 from any day the tool takes
    private const int LONGEST_DAY_COUNT = 7;

    // [[ =~ ^[0-9]{4}-[0-9]{2}-[0-9]{2}$ ]] over ASCII text
    public static bool IsDateShape(string text)
    {
        if (text.Length != DATE_LENGTH)
        {
            return false;
        }

        for (int index = 0; index < text.Length; index++)
        {
            bool fits = index is FIRST_HYPHEN or SECOND_HYPHEN ? text[index] == '-' : char.IsAsciiDigit(text[index]);

            if (!fits)
            {
                return false;
            }
        }

        return true;
    }

    // date_days_before day days: what date prints, or null when date fails (a day that is not a real date, or whose
    // midnight the time zone skips)
    public static string? DaysBefore(string day, string days, string? timeZone, string? directory)
    {
        return Run(day: day, days: days, timeZone: timeZone, directory: directory).Printed;
    }

    // As DaysBefore, for the prune of the session-denials files (still answered in bash when the tool refuses): only
    // a TZ that names a zone file (or none, or an empty one), real dates from the years 1000 to 9999, and midnights the
    // zone keeps are taken, as before glibc's own reading of TZ was worked out
    public static string DaysBeforeStrictly(string day, string days, string? timeZone, string? directory)
    {
        RequireZoneName(timeZone);
        GnuDateResult result = Run(day: day, days: days, timeZone: timeZone, directory: directory);

        if (timeZone is { Length: > 0 } && !result.ZoneFromFile)
        {
            throw new StateRefusedException("TZ does not name a zone in the zone database");
        }

        if (result.Printed is not { } printed || result.Moved)
        {
            throw new StateRefusedException($"date fails on {days} days before {day}, or moves the day it lands on");
        }

        int year = int.Parse(s: printed.AsSpan(start: 0, length: 4), provider: CultureInfo.InvariantCulture);

        return year >= FIRST_YEAR && Year(day) >= FIRST_YEAR
            ? printed
            : throw new StateRefusedException($"{days} days before {day} is outside the years 1000 to 9999");
    }

    private static GnuDateResult Run(string day, string days, string? timeZone, string? directory)
    {
        if (!IsDateShape(day))
        {
            throw new StateRefusedException($"'{day}' does not have the shape of the date date +%Y-%m-%d prints");
        }

        if (timeZone is not null && timeZone.Contains('�', StringComparison.Ordinal))
        {
            throw new StateRefusedException("TZ is not UTF-8");
        }

        return GnuDate.DaysBefore(
            year: Year(day),
            month: int.Parse(s: day.AsSpan(start: 5, length: 2), provider: CultureInfo.InvariantCulture),
            day: int.Parse(s: day.AsSpan(start: 8, length: 2), provider: CultureInfo.InvariantCulture),
            days: DayCount(days),
            timeZone: timeZone,
            directory: directory
        );
    }

    private static int Year(string day)
    {
        return int.Parse(s: day.AsSpan(start: 0, length: 4), provider: CultureInfo.InvariantCulture);
    }

    // date -d reads a number of days as decimal whatever leading zeros it has, and a sign or a space before it changes
    // its meaning, so only a plain number is taken
    private static int DayCount(string days)
    {
        bool plain =
            days.Length is > 0 and <= LONGEST_DAY_COUNT
            && StateText.IsDigits(days.AsSpan())
            && (days.Length == 1 || days[0] != '0');

        return plain
            ? int.Parse(s: days, style: NumberStyles.None, provider: CultureInfo.InvariantCulture)
            : throw new StateRefusedException(
                $"the day count '{days}' is not a plain number, which date reads its own way"
            );
    }

    // The zone names the prune takes: unset, empty, or a relative name under the zone directory (a leading colon
    // dropped)
    private static void RequireZoneName(string? timeZone)
    {
        if (timeZone is not { Length: > 0 })
        {
            return;
        }

        string name = timeZone[0] == ':' ? timeZone[1..] : timeZone;

        if (name.Length == 0 || name[0] == '/' || name.Contains("..", StringComparison.Ordinal))
        {
            throw new StateRefusedException("TZ does not name a zone in the zone database");
        }
    }
}
