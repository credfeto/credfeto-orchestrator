using System;
using System.Globalization;

namespace Credfeto.Orchestrator.State;

// date -d "<day> -<n> day" +%Y-%m-%d, as date_days_before runs it: GNU date reads the day as its midnight in the local
// time zone, moves it by whole calendar days and prints the date it lands on. The tool works that out on the calendar
// and refuses whatever date could read or print differently: a day that is not a real date, a year outside 1000-9999
// (date prints those in another shape), a midnight the time zone skips (date calls such a day invalid, or lands on
// another one), and a TZ that names no zone file (glibc reads a POSIX rule there, or falls back to UTC).
public static class StateCalendar
{
    private const string DATE_FORMAT = "yyyy-MM-dd";
    private const int DATE_LENGTH = 10;
    private const int FIRST_HYPHEN = 4;
    private const int SECOND_HYPHEN = 7;

    // A day count of more digits would land before the year 1000 from any day the tool takes
    private const int LONGEST_DAY_COUNT = 7;

    private static readonly int FirstDay = new DateOnly(year: 1000, month: 1, day: 1).DayNumber;
    private static readonly int LastDay = DateOnly.MaxValue.DayNumber;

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

    // The zone glibc takes from TZ: the host's when TZ is not set, UTC when it is empty, otherwise the zone file it
    // names, a leading colon dropped
    public static TimeZoneInfo Zone(string? timeZone)
    {
        if (timeZone is null)
        {
            return TimeZoneInfo.Local;
        }

        if (timeZone.Length == 0)
        {
            return TimeZoneInfo.Utc;
        }

        string name = timeZone[0] == ':' ? timeZone[1..] : timeZone;

        if (name.Length == 0 || name[0] == '/' || name.Contains("..", StringComparison.Ordinal))
        {
            throw new StateRefusedException("TZ does not name a zone in the zone database");
        }

        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(name);
        }
        catch (TimeZoneNotFoundException exception)
        {
            throw new StateRefusedException(
                message: "TZ does not name a zone in the zone database, so date may read it another way",
                innerException: exception
            );
        }
        catch (InvalidTimeZoneException exception)
        {
            throw new StateRefusedException(
                message: "TZ names a zone file that cannot be read",
                innerException: exception
            );
        }
    }

    // date_days_before day days: the date days calendar days before day
    public static string DaysBefore(string day, string days, TimeZoneInfo zone)
    {
        DateOnly start = Date(day: day, zone: zone);
        long count = DayCount(days);
        long number = start.DayNumber - count;

        if (number < FirstDay || number > LastDay)
        {
            throw new StateRefusedException($"{days} days before {day} is outside the years 1000 to 9999");
        }

        DateOnly end = DateOnly.FromDayNumber((int)number);
        RequireMidnight(date: end, zone: zone);

        return end.ToString(format: DATE_FORMAT, provider: CultureInfo.InvariantCulture);
    }

    private static DateOnly Date(string day, TimeZoneInfo zone)
    {
        if (
            !IsDateShape(day)
            || !DateOnly.TryParseExact(
                s: day,
                format: DATE_FORMAT,
                provider: CultureInfo.InvariantCulture,
                style: DateTimeStyles.None,
                result: out DateOnly date
            )
            || date.DayNumber < FirstDay
        )
        {
            throw new StateRefusedException($"{day} is not a date from the years 1000 to 9999, which date fails on");
        }

        RequireMidnight(date: date, zone: zone);

        return date;
    }

    // date -d reads a number of days as decimal whatever leading zeros it has, and a sign or a space before it changes
    // its meaning, so only a plain number is taken
    private static long DayCount(string days)
    {
        bool plain =
            days.Length is > 0 and <= LONGEST_DAY_COUNT
            && StateText.IsDigits(days.AsSpan())
            && (days.Length == 1 || days[0] != '0');

        return plain
            ? long.Parse(s: days, style: NumberStyles.None, provider: CultureInfo.InvariantCulture)
            : throw new StateRefusedException(
                $"the day count '{days}' is not a plain number, which date reads its own way"
            );
    }

    private static void RequireMidnight(DateOnly date, TimeZoneInfo zone)
    {
        DateTime midnight = date.ToDateTime(time: TimeOnly.MinValue, kind: DateTimeKind.Unspecified);

        if (zone.IsInvalidTime(midnight))
        {
            string text = date.ToString(format: DATE_FORMAT, provider: CultureInfo.InvariantCulture);

            throw new StateRefusedException($"the time zone skips midnight on {text}, where date fails or moves it");
        }
    }
}
