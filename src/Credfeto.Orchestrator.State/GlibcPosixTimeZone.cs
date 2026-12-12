using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.State;

// A POSIX TZ string (std offset [dst [offset] [,start[/time],end[/time]]]) as glibc 2.44 reads and applies it
// (time/tzset.c: parse_tzname, parse_offset, parse_rule, __tzset_parse_tz, compute_change and __tz_compute). glibc
// takes what it can and keeps what a failed part already set: a name it cannot read leaves UTC, an offset's hours,
// minutes and seconds are read with sscanf's %hu (leading blanks and a sign taken, the value wrapped to 16 bits) and
// capped at 24:59:59, a DST zone with no offset is an hour ahead of standard time, one with no rules takes the US
// rules (M3.2.0,M11.1.0) when the posixrules file cannot supply them, and a rule that fails part-way keeps the fields
// it read. Each change is worked out from 1 January of the year localtime is in, or 1970 for an earlier year.
public static class GlibcPosixTimeZone
{
    private const int DEFAULT_RULE_TIME = 2 * GlibcCalendar.SECONDS_PER_HOUR;
    private const int DST_STEP = GlibcCalendar.SECONDS_PER_HOUR;
    private const int MOST_HOURS = 24;
    private const int MOST_MINUTES_OR_SECONDS = 59;
    private const int MOST_JULIAN_DAY = 365;
    private const int MARCH_FIRST_JULIAN = 60;
    private const int LONGEST_WEEK = 5;
    private const int LAST_WEEK_DAY = 6;
    private const int NAME_SHORTEST = 3;
    private const int DAYS_IN_WEEK = 7;

    // The rules __tzset_parse_tz starts from: unnamed UTC, every field zero
    public static IReadOnlyList<GlibcTzRule> NewRules()
    {
        return [new(), new()];
    }

    // __tzset_parse_tz into rules (fresh from NewRules), up to the point where glibc asks for the posixrules file: the
    // position the rules would be read from when the string names a DST zone with no rules (wantsDefault; the caller
    // tries that file, then ReadRules from there if it cannot be used), else the string is fully read
    public static int ReadZones(ReadOnlySpan<byte> text, IReadOnlyList<GlibcTzRule> rules, out bool wantsDefault)
    {
        wantsDefault = false;
        int position = 0;

        if (!ReadName(text: text, position: ref position) || !ReadOffset(text, ref position, rules, which: 0))
        {
            return position;
        }

        if (position >= text.Length)
        {
            // No DST
            rules[1].Offset = rules[0].Offset;

            return position;
        }

        if (ReadName(text: text, position: ref position))
        {
            ReadOffset(text: text, position: ref position, rules: rules, which: 1);

            if (position >= text.Length || text[position] == ',' && position + 1 == text.Length)
            {
                wantsDefault = true;

                return position;
            }
        }

        ReadRules(text: text, position: position, rules: rules);

        return position;
    }

    // glibc reads the second rule only when the first one parsed (parse_rule for each, in turn)
    public static void ReadRules(ReadOnlySpan<byte> text, int position, IReadOnlyList<GlibcTzRule> rules)
    {
        if (ReadRule(text: text, position: ref position, rule: rules[0], first: true))
        {
            ReadRule(text: text, position: ref position, rule: rules[1], first: false);
        }
    }

    // __tz_compute for localtime: whether the time is DST and its offset east of UTC; year is the UTC year
    // (1900 + tm_year of __offtime (timer, 0))
    public static (int IsDst, int Offset) Compute(long time, int year, IReadOnlyList<GlibcTzRule> rules)
    {
        ComputeChange(rule: rules[0], year: year);
        ComputeChange(rule: rules[1], year: year);
        bool dst =
            rules[0].Change > rules[1].Change
                ? time < rules[1].Change || time >= rules[0].Change
                : time >= rules[0].Change && time < rules[1].Change;

        return dst ? (1, rules[1].Offset) : (0, rules[0].Offset);
    }

    // parse_tzname: three or more ASCII letters, or <...> holding three or more letters, digits, '+' or '-'
    private static bool ReadName(ReadOnlySpan<byte> text, ref int position)
    {
        int end = position;

        while (end < text.Length && char.IsAsciiLetter((char)text[end]))
        {
            end++;
        }

        if (end - position >= NAME_SHORTEST)
        {
            position = end;

            return true;
        }

        if (position >= text.Length || text[position] != '<')
        {
            return false;
        }

        int start = position + 1;
        end = start;

        while (end < text.Length && IsQuotedNameCharacter(text[end]))
        {
            end++;
        }

        if (end >= text.Length || text[end] != '>' || end - start < NAME_SHORTEST)
        {
            return false;
        }

        position = end + 1;

        return true;
    }

    private static bool IsQuotedNameCharacter(byte value)
    {
        return char.IsAsciiLetterOrDigit((char)value) || value == '+' || value == '-';
    }

    // parse_offset
    private static bool ReadOffset(
        ReadOnlySpan<byte> text,
        ref int position,
        IReadOnlyList<GlibcTzRule> rules,
        int which
    )
    {
        int at = position;

        if (which == 0 && (at >= text.Length || !IsSign(text[at]) && !char.IsAsciiDigit((char)text[at])))
        {
            return false;
        }

        int sign = -1;

        if (at < text.Length && IsSign(text[at]))
        {
            sign = text[at] == '-' ? 1 : -1;
            at++;
        }

        int consumed = ScanTime(text: text, start: at, out ushort hours, out ushort minutes, out ushort seconds);

        if (consumed > 0)
        {
            rules[which].Offset = sign * CappedOffset(hours: hours, minutes: minutes, seconds: seconds);
        }
        else if (which == 0)
        {
            rules[0].Offset = 0;
            position = at;

            return false;
        }
        else
        {
            rules[1].Offset = rules[0].Offset + DST_STEP;
        }

        position = at + Math.Max(val1: consumed, val2: 0);

        return true;
    }

    private static bool IsSign(byte value)
    {
        return value is (byte)'+' or (byte)'-';
    }

    // compute_offset
    private static int CappedOffset(ushort hours, ushort minutes, ushort seconds)
    {
        return Math.Min(val1: (int)seconds, val2: MOST_MINUTES_OR_SECONDS)
            + Math.Min(val1: (int)minutes, val2: MOST_MINUTES_OR_SECONDS) * GlibcCalendar.SECONDS_PER_MINUTE
            + Math.Min(val1: (int)hours, val2: MOST_HOURS) * GlibcCalendar.SECONDS_PER_HOUR;
    }

    // sscanf (tz, "%hu%n:%hu%n:%hu%n", &hh, &consumed, &mm, &consumed, &ss, &consumed): the bytes consumed up to the
    // last field read, or 0 when not even the hours could be read; a field not read keeps its value (hours 0 then)
    private static int ScanTime(
        ReadOnlySpan<byte> text,
        int start,
        out ushort hours,
        out ushort minutes,
        out ushort seconds
    )
    {
        hours = 0;
        minutes = 0;
        seconds = 0;
        int at = start;

        if (!ScanUnsignedShort(text: text, position: ref at, value: out hours))
        {
            return 0;
        }

        int consumed = at - start;

        if (at < text.Length && text[at] == ':')
        {
            at++;

            if (ScanUnsignedShort(text: text, position: ref at, value: out minutes))
            {
                consumed = at - start;

                if (at < text.Length && text[at] == ':')
                {
                    at++;

                    if (ScanUnsignedShort(text: text, position: ref at, value: out seconds))
                    {
                        consumed = at - start;
                    }
                }
            }
        }

        return consumed;
    }

    // parse_rule
    private static bool ReadRule(ReadOnlySpan<byte> text, ref int position, GlibcTzRule rule, bool first)
    {
        int at = position;

        if (at < text.Length && text[at] == ',')
        {
            at++;
        }

        if (!ReadRuleDate(text: text, position: ref at, rule: rule, first: first))
        {
            return false;
        }

        if (at < text.Length && text[at] != '/' && text[at] != ',')
        {
            return false;
        }

        if (at < text.Length && text[at] == '/')
        {
            at++;

            if (at >= text.Length)
            {
                return false;
            }

            bool negative = text[at] == '-';

            if (negative)
            {
                at++;
            }

            int consumed = ScanRuleTime(text: text, start: at, out int seconds);
            at += consumed;
            rule.Seconds = negative ? -seconds : seconds;
        }
        else
        {
            rule.Seconds = DEFAULT_RULE_TIME;
        }

        rule.ComputedFor = -1;
        position = at;

        return true;
    }

    // The time of a rule: hours 2, minutes and seconds 0 unless read, with no cap
    private static int ScanRuleTime(ReadOnlySpan<byte> text, int start, out int seconds)
    {
        int at = start;
        ushort hours = 2;
        ushort minutes = 0;
        ushort secondsRead = 0;
        int consumed = 0;

        if (ScanUnsignedShort(text: text, position: ref at, value: out ushort value))
        {
            hours = value;
            consumed = at - start;

            if (at < text.Length && text[at] == ':')
            {
                at++;

                if (ScanUnsignedShort(text: text, position: ref at, value: out value))
                {
                    minutes = value;
                    consumed = at - start;

                    if (at < text.Length && text[at] == ':')
                    {
                        at++;

                        if (ScanUnsignedShort(text: text, position: ref at, value: out value))
                        {
                            secondsRead = value;
                            consumed = at - start;
                        }
                    }
                }
            }
        }

        seconds = hours * GlibcCalendar.SECONDS_PER_HOUR + minutes * GlibcCalendar.SECONDS_PER_MINUTE + secondsRead;

        return consumed;
    }

    // The date part of parse_rule: Jn, n, Mm.n.d, or nothing (the US rules)
    private static bool ReadRuleDate(ReadOnlySpan<byte> text, ref int position, GlibcTzRule rule, bool first)
    {
        int at = position;

        if (at < text.Length && (text[at] == 'J' || char.IsAsciiDigit((char)text[at])))
        {
            bool julian = text[at] == 'J';
            rule.Type = julian ? GlibcTzRuleType.J1 : GlibcTzRuleType.J0;

            if (julian)
            {
                at++;

                if (at >= text.Length || !char.IsAsciiDigit((char)text[at]))
                {
                    return false;
                }
            }

            int start = at;
            ulong day = ScanDigits(text: text, position: ref at, overflow: out bool overflow);

            if (at == start || overflow || day > MOST_JULIAN_DAY || julian && day == 0)
            {
                return false;
            }

            rule.Day = (ushort)day;
        }
        else if (at < text.Length && text[at] == 'M')
        {
            rule.Type = GlibcTzRuleType.M;
            at++;

            if (!ReadMonthWeekDay(text: text, position: ref at, rule: rule))
            {
                return false;
            }
        }
        else if (at >= text.Length)
        {
            rule.Type = GlibcTzRuleType.M;
            rule.Month = (ushort)(first ? 3 : 11);
            rule.Week = (ushort)(first ? 2 : 1);
            rule.Day = 0;
        }
        else
        {
            return false;
        }

        position = at;

        return true;
    }

    // sscanf (tz, "M%hu.%hu.%hu%n", &m, &n, &d, &consumed) == 3 and the fields in range; each field read is kept
    private static bool ReadMonthWeekDay(ReadOnlySpan<byte> text, ref int position, GlibcTzRule rule)
    {
        int at = position;

        if (!ScanUnsignedShort(text: text, position: ref at, value: out ushort month))
        {
            return false;
        }

        rule.Month = month;

        if (!ScanSeparated(text: text, position: ref at, value: out ushort week))
        {
            return false;
        }

        rule.Week = week;

        if (!ScanSeparated(text: text, position: ref at, value: out ushort day))
        {
            return false;
        }

        rule.Day = day;
        position = at;

        return rule.Month is >= 1 and <= GlibcCalendar.MONTHS
            && rule.Week is >= 1 and <= LONGEST_WEEK
            && rule.Day <= LAST_WEEK_DAY;
    }

    // ".%hu"
    private static bool ScanSeparated(ReadOnlySpan<byte> text, ref int position, out ushort value)
    {
        value = 0;

        if (position >= text.Length || text[position] != '.')
        {
            return false;
        }

        position++;

        return ScanUnsignedShort(text: text, position: ref position, value: out value);
    }

    // glibc scanf's %hu: blanks skipped, an optional sign, then decimal digits read as strtoul does (past
    // ULONG_MAX is ULONG_MAX, a '-' negates modulo 2^64), cut to 16 bits; false when no digit follows
    private static bool ScanUnsignedShort(ReadOnlySpan<byte> text, ref int position, out ushort value)
    {
        value = 0;
        int at = position;

        while (at < text.Length && IsScanfSpace(text[at]))
        {
            at++;
        }

        bool negative = false;

        if (at < text.Length && IsSign(text[at]))
        {
            negative = text[at] == '-';
            at++;
        }

        if (at >= text.Length || !char.IsAsciiDigit((char)text[at]))
        {
            return false;
        }

        ulong number = ScanDigits(text: text, position: ref at, overflow: out bool overflow);
        ulong result = negative ? unchecked(0UL - number) : number;
        value = unchecked((ushort)(overflow ? ulong.MaxValue : result));
        position = at;

        return true;
    }

    // isspace in the C, POSIX and UTF-8 locales
    private static bool IsScanfSpace(byte value)
    {
        return value is (byte)' ' or >= (byte)'\t' and <= (byte)'\r';
    }

    // strtoul's digits: overflow when the value passes ULONG_MAX
    private static ulong ScanDigits(ReadOnlySpan<byte> text, ref int position, out bool overflow)
    {
        ulong number = 0;
        overflow = false;

        while (position < text.Length && char.IsAsciiDigit((char)text[position]))
        {
            ulong digit = (ulong)(text[position] - '0');

            if (!overflow && number > (ulong.MaxValue - digit) / 10)
            {
                overflow = true;
            }

            if (!overflow)
            {
                number = number * 10 + digit;
            }

            position++;
        }

        return number;
    }

    // compute_change
    private static void ComputeChange(GlibcTzRule rule, int year)
    {
        if (year != -1 && rule.ComputedFor == year)
        {
            return;
        }

        long time = year > GlibcCalendar.EPOCH_YEAR ? YearStart(year) : 0;

        switch (rule.Type)
        {
            case GlibcTzRuleType.J1:
                time += (rule.Day - 1) * GlibcCalendar.SECONDS_PER_DAY;

                if (rule.Day >= MARCH_FIRST_JULIAN && GlibcCalendar.IsLeap(year))
                {
                    time += GlibcCalendar.SECONDS_PER_DAY;
                }

                break;
            case GlibcTzRuleType.J0:
                time += rule.Day * GlibcCalendar.SECONDS_PER_DAY;

                break;
            default:
                time += MonthWeekDay(rule: rule, year: year) * GlibcCalendar.SECONDS_PER_DAY;

                break;
        }

        rule.Change = time - rule.Offset + rule.Seconds;
        rule.ComputedFor = year;
    }

    // 1 January of the year, 00:00 UTC, as compute_change counts the days from 1970 (with C's division)
    private static long YearStart(int year)
    {
        long days =
            (year - GlibcCalendar.EPOCH_YEAR) * 365
            + ((year - 1) / 4 - GlibcCalendar.EPOCH_YEAR / 4)
            - ((year - 1) / 100 - GlibcCalendar.EPOCH_YEAR / 100)
            + ((year - 1) / 400 - GlibcCalendar.EPOCH_YEAR / 400);

        return days * GlibcCalendar.SECONDS_PER_DAY;
    }

    // Mm.n.d: the days from 1 January to the day wanted, by Zeller's congruence for the month's first week day
    private static int MonthWeekDay(GlibcTzRule rule, int year)
    {
        int month = rule.Month;

        if (month is < 1 or > GlibcCalendar.MONTHS)
        {
            throw new StateRefusedException("the TZ rule's month is outside 1 to 12, which glibc reads out of bounds");
        }

        bool leap = GlibcCalendar.IsLeap(year);
        int before = GlibcCalendar.DaysBeforeMonth(leap: leap, month: month - 1);
        int length = GlibcCalendar.DaysBeforeMonth(leap: leap, month: month) - before;
        int zellerMonth = (month + 9) % GlibcCalendar.MONTHS + 1;
        int zellerYear = month <= 2 ? year - 1 : year;
        int century = zellerYear / 100;
        int yearOfCentury = zellerYear % 100;
        int weekDay =
            ((26 * zellerMonth - 2) / 10 + 1 + yearOfCentury + yearOfCentury / 4 + century / 4 - 2 * century)
            % DAYS_IN_WEEK;

        if (weekDay < 0)
        {
            weekDay += DAYS_IN_WEEK;
        }

        int day = rule.Day - weekDay;

        if (day < 0)
        {
            day += DAYS_IN_WEEK;
        }

        for (uint week = 1; week < rule.Week; week++)
        {
            if (day + DAYS_IN_WEEK >= length)
            {
                break;
            }

            day += DAYS_IN_WEEK;
        }

        return before + day;
    }
}
