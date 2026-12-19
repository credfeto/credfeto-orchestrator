using System;
using System.Runtime.Versioning;
using System.Text;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Podman;

// The resume time handle_claude_is_error worked out for a Claude 429 message: lib/state's parse_reset_time (the regex,
// RateLimitMessage; the time zone filter; the 12-hour clock turned into 24, through $(( )) as bash 5.3 evaluates it;
// then TZ=<zone> date -d "<day> H:M" +%s, and "tomorrow H:M" when a time given without a date is not after now,
// GnuDateTime) plus the buffer, added as $(( )) adds (wrapping). Null where parse_reset_time printed nothing: no
// match, a zone with a character the filter turns away, an hour bash's arithmetic fails on (an 8 or 9 after a leading
// 0, a digit that is not ASCII: the error ends the $(...) parse_reset_time runs in), or a time date does not take.
// date's grammar is ported only as far as these inputs reach it: the hour and minute (a number gnulib's lexer
// overflows on fails; the hour must be 0 to 23; the minute is cut to an int as C converts it, then must be 0 to 59,
// as mktime_ok checks), a month name (its first three letters in any case) with the day, and any other word, which
// fails with a day of up to four digits (date reads the number as a second time of day) and is refused with a longer
// one (date may read that as a date, after a day name, zone or unit the tool does not look up).
[SupportedOSPlatform("linux")]
public static class RateLimitResume
{
    private const int MAXIMUM_SHORT_NUMBER = 4;

    private static readonly string[] Months =
    [
        "JAN",
        "FEB",
        "MAR",
        "APR",
        "MAY",
        "JUN",
        "JUL",
        "AUG",
        "SEP",
        "OCT",
        "NOV",
        "DEC",
    ];

    // The resume time, or null where bash found no reset time; throws PodmanRefusedException where the tool cannot
    // answer exactly as bash would. now is bash's date +%s, which the date runs take for the current time too.
    public static long? Answer(
        ReadOnlySpan<byte> text,
        SessionTextLocale locale,
        long now,
        long buffer,
        string? directory
    )
    {
        if (RateLimitMessage.Find(text: text, locale: locale) is not { } reset)
        {
            return null;
        }

        try
        {
            return ResetTime(reset: reset, now: now, directory: directory) is { } time
                ? unchecked(time + buffer)
                : null;
        }
        catch (StateRefusedException exception)
        {
            throw new PodmanRefusedException(message: exception.Message, innerException: exception);
        }
    }

    private static long? ResetTime(RateLimitReset reset, long now, string? directory)
    {
        if (!IsFilteredZone(reset.Zone) || Hour(reset) is not { } hour || Minute(reset.Minutes) is not { } minute)
        {
            return null;
        }

        string zone = Encoding.ASCII.GetString(reset.Zone);

        if (reset.Word is not { } word || reset.Day is not { } day)
        {
            return Today(hour: hour, minute: minute, now: now, zone: zone, directory: directory);
        }

        if (Month(word) is not { } month)
        {
            return IsAscii(word) && IsAscii(day) && day.Length > MAXIMUM_SHORT_NUMBER
                ? throw new PodmanRefusedException(
                    "the reset date's word is not a month, and date may read it with the number as a date"
                )
                : null;
        }

        return TryNumber(text: day, value: out long dayNumber) && dayNumber <= int.MaxValue
            ? GnuDateTime.OnDay(
                month: month,
                day: (int)dayNumber,
                hour: hour,
                minute: minute,
                now: now,
                timeZone: zone,
                directory: directory
            )
            : null;
    }

    // date -d "today H:M", and "tomorrow H:M" (another date run) when that is not after now
    private static long? Today(int hour, int minute, long now, string zone, string? directory)
    {
        if (
            GnuDateTime.OnCurrentDay(
                hour: hour,
                minute: minute,
                daysAfter: 0,
                now: now,
                timeZone: zone,
                directory: directory
            )
            is not { } today
        )
        {
            return null;
        }

        return today > now
            ? today
            : GnuDateTime.OnCurrentDay(
                hour: hour,
                minute: minute,
                daysAfter: 1,
                now: now,
                timeZone: zone,
                directory: directory
            );
    }

    // case "${tz}" in *[!a-zA-Z0-9/_+-]*) return: bash's range test takes only ASCII here (probed over every code point
    // in C.UTF-8 and en_GB.UTF-8; with LC_CTYPE C a byte of 0x80 or more is in no range)
    private static bool IsFilteredZone(ReadOnlySpan<byte> zone)
    {
        foreach (byte value in zone)
        {
            if (!(char.IsAsciiLetterOrDigit((char)value) || value is (byte)'/' or (byte)'_' or (byte)'+' or (byte)'-'))
            {
                return false;
            }
        }

        return true;
    }

    // hour24 as bash worked it out and date read it: null when $((hour + 12)) fails or date does not take the hour
    private static int? Hour(RateLimitReset reset)
    {
        bool twelve = reset.Hour.AsSpan().SequenceEqual("12"u8);

        if (reset.Pm && !twelve)
        {
            if (!BashArithmetic.TryValue(value: reset.Hour, result: out long value))
            {
                return null;
            }

            long hour24 = unchecked(value + 12);

            return hour24 is >= 0 and < 24 ? (int)hour24 : null;
        }

        if (!reset.Pm && twelve)
        {
            return 0;
        }

        return TryNumber(text: reset.Hour, value: out long hour) && hour < 24 ? (int)hour : null;
    }

    // The minute date takes: the digits (00 when none were given) as gnulib's lexer reads them, cut to an int as
    // tm_min = pc.minutes does, then checked by mktime_ok; null when date does not take it
    private static int? Minute(byte[]? minutes)
    {
        if (!TryNumber(text: minutes ?? "00"u8.ToArray(), value: out long value))
        {
            return null;
        }

        int minute = unchecked((int)value);

        return minute is >= 0 and < 60 ? minute : null;
    }

    // The month a three-letter word names (1 to 12) as gnulib's lookup_word finds it, or null
    private static int? Month(byte[] word)
    {
        if (!IsAscii(word))
        {
            return null;
        }

        string upper = Encoding.ASCII.GetString(word).ToUpperInvariant();
        int index = Array.IndexOf(array: Months, value: upper);

        return index < 0 ? null : index + 1;
    }

    // gnulib's lexer reading an unsigned number: ASCII digits whose value fits in a time_t; false otherwise (a minus
    // sign makes it a signed number, which no rule these inputs reach takes)
    private static bool TryNumber(ReadOnlySpan<byte> text, out long value)
    {
        value = 0;

        if (text.IsEmpty)
        {
            return false;
        }

        foreach (byte digit in text)
        {
            if (digit is < (byte)'0' or > (byte)'9')
            {
                return false;
            }

            if (value > (long.MaxValue - (digit - '0')) / 10)
            {
                return false;
            }

            value = value * 10 + (digit - '0');
        }

        return true;
    }

    private static bool IsAscii(ReadOnlySpan<byte> text)
    {
        return text.IndexOfAnyExceptInRange(lowInclusive: (byte)0, highInclusive: (byte)0x7F) < 0;
    }
}
