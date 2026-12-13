namespace Credfeto.Orchestrator.State;

// The proleptic Gregorian calendar as glibc 2.44 works it out: __mon_yday, __isleap and __offtime (time/offtime.c),
// which turns seconds since the epoch, moved by an offset east of UTC, into a broken-down time
public static class GlibcCalendar
{
    public const long SECONDS_PER_DAY = 86400;
    public const int SECONDS_PER_HOUR = 3600;
    public const int SECONDS_PER_MINUTE = 60;
    public const int EPOCH_YEAR = 1970;
    public const int TM_YEAR_BASE = 1900;
    public const int MONTHS = 12;

    private const int DAYS_PER_YEAR = 365;
    private const int DAYS_PER_LEAP_YEAR = 366;
    private const int EPOCH_WEEK_DAY = 4;
    private const int WEEK = 7;

    // __mon_yday: the days before each month (and the year's length last), for a common and a leap year
    private static readonly int[] CommonYear = [0, 31, 59, 90, 120, 151, 181, 212, 243, 273, 304, 334, 365];
    private static readonly int[] LeapYear = [0, 31, 60, 91, 121, 152, 182, 213, 244, 274, 305, 335, 366];

    // __mon_yday[leap][month], month 0 to 12
    public static int DaysBeforeMonth(bool leap, int month)
    {
        return leap ? LeapYear[month] : CommonYear[month];
    }

    // __isleap
    public static bool IsLeap(long year)
    {
        return year % 4 == 0 && (year % 100 != 0 || year % 400 == 0);
    }

    // __offtime: false (EOVERFLOW) when the year does not fit tm_year; tm_isdst and tm_gmtoff are left as they are
    public static bool TryOffTime(long time, long offset, BrokenDownTime broken)
    {
        long days = time / SECONDS_PER_DAY;
        long remainder = time % SECONDS_PER_DAY + offset;

        while (remainder < 0)
        {
            remainder += SECONDS_PER_DAY;
            days--;
        }

        while (remainder >= SECONDS_PER_DAY)
        {
            remainder -= SECONDS_PER_DAY;
            days++;
        }

        broken.Hour = (int)(remainder / SECONDS_PER_HOUR);
        remainder %= SECONDS_PER_HOUR;
        broken.Minute = (int)(remainder / SECONDS_PER_MINUTE);
        broken.Second = (int)(remainder % SECONDS_PER_MINUTE);
        int weekDay = (int)((EPOCH_WEEK_DAY + days) % WEEK);
        broken.WeekDay = weekDay < 0 ? weekDay + WEEK : weekDay;
        long year = EPOCH_YEAR;

        while (days < 0 || days >= (IsLeap(year) ? DAYS_PER_LEAP_YEAR : DAYS_PER_YEAR))
        {
            long guess = year + days / DAYS_PER_YEAR - (days % DAYS_PER_YEAR < 0 ? 1 : 0);
            days -= (guess - year) * DAYS_PER_YEAR + LeapsThroughEndOf(guess - 1) - LeapsThroughEndOf(year - 1);
            year = guess;
        }

        long tmYear = year - TM_YEAR_BASE;

        if (tmYear is < int.MinValue or > int.MaxValue)
        {
            return false;
        }

        broken.Year = (int)tmYear;
        broken.YearDay = (int)days;
        bool leap = IsLeap(year);
        int month = MONTHS - 1;

        while (days < DaysBeforeMonth(leap: leap, month: month))
        {
            month--;
        }

        broken.Month = month;
        broken.Day = (int)(days - DaysBeforeMonth(leap: leap, month: month)) + 1;

        return true;
    }

    // DIV (a, b): division rounding down
    private static long FloorDivide(long dividend, long divisor)
    {
        return dividend / divisor - (dividend % divisor < 0 ? 1 : 0);
    }

    private static long LeapsThroughEndOf(long year)
    {
        return FloorDivide(dividend: year, divisor: 4)
            - FloorDivide(dividend: year, divisor: 100)
            + FloorDivide(dividend: year, divisor: 400);
    }
}
