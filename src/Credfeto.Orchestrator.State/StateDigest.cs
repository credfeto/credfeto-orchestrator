using System;
using System.Runtime.Versioning;
using System.Text;
using Credfeto.Orchestrator.Git;

namespace Credfeto.Orchestrator.State;

// The daily digest's first day due, from the digest marker in the owner's directory (daily_digest_first_due_day). The
// days come from date_days_before's arithmetic (StateCalendar) in the time zone TZ gives. The marker write and the
// prune of the old session-denials files are StateShellWrites'.
[SupportedOSPlatform("linux")]
public static class StateDigest
{
    // daily_digest_marker_path
    private const string MARKER = "last-digest-sent";

    private const string CATCH_UP = "catch-up ";

    private const byte NEWLINE = (byte)'\n';

    private const byte FIRST_NON_ASCII = 0x80;
    private const int DATE_LENGTH = 10;
    private const int FIRST_HYPHEN = 4;
    private const int SECOND_HYPHEN = 7;

    // digest-due's answer and status. timeZone and directory are the caller's TZ and TZDIR (null when unset).
    public static StateResult Run(StateCommand command, string? timeZone, string? directory)
    {
        string owner =
            command.Option(StateCommandParser.StateDirectory)
            + "/"
            + PathPart(command: command, name: StateCommandParser.Owner);

        return FirstDueDay(
            marker: owner + "/" + MARKER,
            days: Days(command: command, timeZone: timeZone, directory: directory),
            ctype: command.OptionalOption(StateCommandParser.Ctype),
            collate: command.OptionalOption(StateCommandParser.Collate)
        );
    }

    private static DigestDays Days(StateCommand command, string? timeZone, string? directory)
    {
        return new(
            today: command.Option(StateCommandParser.Today),
            retentionDays: command.Option(StateCommandParser.RetentionDays),
            timeZone: timeZone,
            directory: directory
        );
    }

    // daily_digest_first_due_day: nothing when the marker's date (the day the last digest went out) is not before
    // today; else that date, or yesterday without a usable marker, moved forward to the earliest day still on record
    // with a "catch-up <marker date>" line when it is before it; status 1 when date cannot work out yesterday. Without
    // a locale the tool knows (--ctype and --collate) the answer must be the same in every locale it knows, and with a
    // name it does not know the marker's first line must be ASCII.
    private static StateResult FirstDueDay(string marker, DigestDays days, string? ctype, string? collate)
    {
        RequireDateShape(days.Today);
        byte[]? content = StateFile.IsRegularFile(marker) ? StateFile.ReadAsCat(marker) : null;
        DigestLocale? locale = DigestLocale.From(ctype: ctype, collate: collate);

        if (locale is { } known)
        {
            return FirstDueDay(content: content, days: days, locale: known);
        }

        if (
            (
                ctype is not null && StateTextLocales.IsUtf8(ctype) is null
                || collate is not null && StateTextLocales.IsEnglishCollation(collate) is null
            )
            && content is not null
            && FirstLine(content).ContainsAnyInRange(lowInclusive: FIRST_NON_ASCII, highInclusive: byte.MaxValue)
        )
        {
            throw new StateRefusedException(
                marker + " has a non-ASCII first line, which bash reads by a locale the tool does not know"
            );
        }

        StateResult? agreed = null;

        foreach (DigestLocale each in DigestLocale.All)
        {
            StateResult answer = FirstDueDay(content: content, days: days, locale: each);

            if (
                agreed is { } first
                && (first.ExitCode != answer.ExitCode || !first.Output.Span.SequenceEqual(answer.Output.Span))
            )
            {
                throw new StateRefusedException(
                    "the digest marker "
                        + marker
                        + " reads differently by locale, and the tool was not told the caller's"
                );
            }

            agreed = answer;
        }

        return agreed ?? throw new InvalidOperationException("no locales");
    }

    private static ReadOnlySpan<byte> FirstLine(byte[] content)
    {
        int end = Array.IndexOf(array: content, value: NEWLINE);

        return end < 0 ? content : content.AsSpan(start: 0, length: end);
    }

    // The function in one locale: [ -f marker ] && read -r last_sent < marker, the date's shape by [[ =~ ]], and the
    // comparisons by [[ < ]]
    private static StateResult FirstDueDay(byte[]? content, DigestDays days, DigestLocale locale)
    {
        byte[] lastSent = content is null ? [] : StateRead.ReadFirstLineSplit(content: content, utf8: locale.Utf8);
        byte[] day;

        if (IsDateShaped(text: lastSent, locale: locale.Regex))
        {
            if (
                StateCollation.Compare(
                    left: lastSent,
                    right: Encoding.ASCII.GetBytes(days.Today),
                    english: locale.English
                ) >= 0
            )
            {
                return new(Output: ReadOnlyMemory<byte>.Empty, ExitCode: StateQueries.Answered);
            }

            day = lastSent;
        }
        else if (days.Yesterday() is { } yesterday)
        {
            day = Encoding.ASCII.GetBytes(yesterday);
        }
        else
        {
            return new(Output: ReadOnlyMemory<byte>.Empty, ExitCode: StateQueries.NotFound);
        }

        if (
            days.Earliest() is { } earliest
            && StateCollation.Compare(left: day, right: Encoding.ASCII.GetBytes(earliest), english: locale.English) < 0
        )
        {
            return new(
                Output: (byte[])[.. Encoding.ASCII.GetBytes(earliest + "\n" + CATCH_UP), .. lastSent, NEWLINE],
                ExitCode: StateQueries.Answered
            );
        }

        return new(Output: (byte[])[.. day, NEWLINE], ExitCode: StateQueries.Answered);
    }

    // [[ "${text}" =~ ^[0-9]{4}-[0-9]{2}-[0-9]{2}$ ]]: four, two and two characters [0-9] takes in the locale, with
    // ASCII hyphens between; with a UTF-8 LC_CTYPE glibc decodes the text (GlibcUtf8), and a byte it refuses matches
    // nothing
    public static bool IsDateShaped(ReadOnlySpan<byte> text, GitTextLocale locale)
    {
        if (locale != GitTextLocale.UTF8_ENGLISH)
        {
            return Ascii.IsValid(text) && StateCalendar.IsDateShape(Encoding.ASCII.GetString(text));
        }

        for (int index = 0; index < DATE_LENGTH; index++)
        {
            int length = GlibcUtf8.Decode(text: text, codePoint: out int codePoint);
            bool fits =
                length > 0
                && (
                    index is FIRST_HYPHEN or SECOND_HYPHEN
                        ? codePoint == '-'
                        : EnglishCharacterRanges.IsDigit(codePoint)
                );

            if (!fits)
            {
                return false;
            }

            text = text[length..];
        }

        return text.IsEmpty;
    }

    // [[ "${last_sent}" < "${today}" ]] compares by the locale, which orders two dates as bytes do
    private static void RequireDateShape(string today)
    {
        if (!StateCalendar.IsDateShape(today))
        {
            throw new StateRefusedException($"--today '{today}' does not have the shape of a date");
        }
    }

    // A part of the file name with a slash in it names a file in another directory, which the read refuses
    private static string PathPart(StateCommand command, string name)
    {
        string value = command.Option(name);

        return value.Contains('/', StringComparison.Ordinal)
            ? throw new StateRefusedException($"--{name} holds a slash")
            : value;
    }
}
