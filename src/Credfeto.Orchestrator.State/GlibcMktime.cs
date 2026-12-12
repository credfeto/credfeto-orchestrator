using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Credfeto.Orchestrator.State;

// glibc 2.44's mktime (time/mktime.c, __mktime_internal) for a broken-down time whose tm_isdst is -1, as GNU date's
// parse_datetime asks it: it guesses the time from the offset the last call found (the process's localtime_offset,
// 0 at first), then corrects the guess by how far localtime of it lands from the time asked for, up to six probes. A
// time the zone skips makes the probes swing between two times on either side of the gap; mktime then takes the one
// it reached last unless the one before was daylight saving time and this one is not, which is how a skipped midnight
// lands on the day before or keeps its date.
public static class GlibcMktime
{
    private const int PROBES = 6;
    private const int LAST_SECOND = 59;
    private const int LEAP_SECOND = 60;

    // __mktime_internal for tm_isdst -1: the time, with broken set to localtime of it; null when glibc fails (the
    // probes run out, or localtime fails); offset is the process's localtime_offset, which the call updates
    public static long? Mktime(BrokenDownTime broken, Func<long, BrokenDownTime?> convert, ref long offset)
    {
        if (broken.IsDst >= 0)
        {
            throw new StateRefusedException("mktime is only worked out for a time whose daylight saving is unknown");
        }

        int month = broken.Month;
        int monthRemainder = month % GlibcCalendar.MONTHS;
        int negativeRemainder = monthRemainder < 0 ? 1 : 0;
        long year = (long)broken.Year + (month / GlibcCalendar.MONTHS - negativeRemainder);
        int monthYearDay =
            GlibcCalendar.DaysBeforeMonth(
                leap: IsLeapTmYear(year),
                month: monthRemainder + GlibcCalendar.MONTHS * negativeRemainder
            ) - 1;
        long yearDay = monthYearDay + (long)broken.Day;
        int hour = broken.Hour;
        int minute = broken.Minute;
        int secondRequested = broken.Second;
        int second = Math.Clamp(value: secondRequested, min: 0, max: LAST_SECOND);
        int negativeOffsetGuess = unchecked((int)(0 - offset));
        Requested requested = new(Year: year, YearDay: yearDay, Hour: hour, Minute: minute, Second: second);
        long first = Difference(
            requested: requested,
            year0: GlibcCalendar.EPOCH_YEAR - GlibcCalendar.TM_YEAR_BASE,
            yearDay0: 0,
            hour0: 0,
            minute0: 0,
            second0: negativeOffsetGuess
        );

        if (Probe(requested: requested, first: first, convert: convert) is not { } found)
        {
            return null;
        }

        (long time, BrokenDownTime local) = found;
        offset = unchecked(time - first - negativeOffsetGuess);

        if (secondRequested == local.Second)
        {
            CopyTo(source: local, target: broken);

            return time;
        }

        // Adjust to the tm_sec asked for, repairing a false match on a leap second
        long adjustment = (second == 0 && local.Second == LEAP_SECOND ? 1 : 0) - second + secondRequested;
        time += adjustment;

        if (convert(time) is not { } adjusted)
        {
            return null;
        }

        CopyTo(source: adjusted, target: broken);

        return time;
    }

    // The probing loop: a match, or the last probe of a swing over a gap the zone skips
    private static (long Time, BrokenDownTime Local)? Probe(
        Requested requested,
        long first,
        Func<long, BrokenDownTime?> convert
    )
    {
        long time = first;
        long twoBack = first;
        long oneBack = first;
        bool previousWasDst = false;
        int remaining = PROBES;

        while (true)
        {
            if (convert(time) is not { } local)
            {
                throw new StateRefusedException("mktime's guess is outside the times localtime can work out");
            }

            long error = Difference(
                requested: requested,
                year0: local.Year,
                yearDay0: local.YearDay,
                hour0: local.Hour,
                minute0: local.Minute,
                second0: local.Second
            );

            if (error == 0)
            {
                return (time, local);
            }

            // Swinging between two times: the requested time is in a gap; prefer the one with daylight saving time
            // when only one of the two has it
            bool localIsDst = local.IsDst != 0;

            if (
                time == twoBack
                && time != oneBack
                && (local.IsDst < 0 || (previousWasDst ? 1 : 0) <= (localIsDst ? 1 : 0))
            )
            {
                return (time, local);
            }

            remaining--;

            if (remaining == 0)
            {
                return null;
            }

            twoBack = oneBack;
            oneBack = time;
            time += error;
            previousWasDst = localIsDst;
        }
    }

    // leapyear () for a year counted from 1900, as mktime.c tests it
    private static bool IsLeapTmYear(long year)
    {
        return (year & 3) == 0 && (year % 100 != 0 || ((year / 100) & 3) == (-(GlibcCalendar.TM_YEAR_BASE / 100) & 3));
    }

    // ydhms_diff: the seconds from (year0, yearDay0, hour0, minute0, second0) to the requested time, the years
    // counted from 1900
    private static long Difference(Requested requested, long year0, long yearDay0, int hour0, int minute0, int second0)
    {
        long year1 = requested.Year;
        int a4 = unchecked((int)((year1 >> 2) + (GlibcCalendar.TM_YEAR_BASE >> 2) - ((year1 & 3) == 0 ? 1 : 0)));
        int b4 = unchecked((int)((year0 >> 2) + (GlibcCalendar.TM_YEAR_BASE >> 2) - ((year0 & 3) == 0 ? 1 : 0)));
        int a100 = (a4 + (a4 < 0 ? 1 : 0)) / 25 - (a4 < 0 ? 1 : 0);
        int b100 = (b4 + (b4 < 0 ? 1 : 0)) / 25 - (b4 < 0 ? 1 : 0);
        int a400 = a100 >> 2;
        int b400 = b100 >> 2;
        int interveningLeapDays = a4 - b4 - (a100 - b100) + (a400 - b400);
        long years = year1 - year0;
        long days = 365 * years + requested.YearDay - yearDay0 + interveningLeapDays;
        long hours = 24 * days + requested.Hour - hour0;
        long minutes = 60 * hours + requested.Minute - minute0;

        return 60 * minutes + requested.Second - second0;
    }

    private static void CopyTo(BrokenDownTime source, BrokenDownTime target)
    {
        target.Second = source.Second;
        target.Minute = source.Minute;
        target.Hour = source.Hour;
        target.Day = source.Day;
        target.Month = source.Month;
        target.Year = source.Year;
        target.WeekDay = source.WeekDay;
        target.YearDay = source.YearDay;
        target.IsDst = source.IsDst;
        target.UtcOffset = source.UtcOffset;
    }

    [DebuggerDisplay("{Year} {YearDay} {Hour}:{Minute}:{Second}")]
    [StructLayout(LayoutKind.Auto)]
    private readonly record struct Requested(long Year, long YearDay, int Hour, int Minute, int Second);
}
