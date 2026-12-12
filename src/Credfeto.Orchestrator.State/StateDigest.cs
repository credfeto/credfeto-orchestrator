using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Git;

namespace Credfeto.Orchestrator.State;

// The daily digest's state in the owner's directory: the first day the digest is due for, from the digest marker
// (daily_digest_first_due_day), the marker write (save_daily_digest_marker) and the prune of the old session-denials
// files (prune_session_denials_files). The days come from date_days_before's arithmetic (StateCalendar) in the time
// zone TZ gives; anything the tool cannot be sure to do as bash would is refused before anything changes.
[SupportedOSPlatform("linux")]
public static class StateDigest
{
    // daily_digest_marker_path
    private const string MARKER = "last-digest-sent";

    // session_denials_file_path, without the day
    private const string SESSION_DENIALS = "session-denials.";

    private const string CATCH_UP = "catch-up ";

    private const byte NEWLINE = (byte)'\n';

    private const int NOT_FOUND = 2;

    private const byte FIRST_NON_ASCII = 0x80;
    private const int DATE_LENGTH = 10;
    private const int FIRST_HYPHEN = 4;
    private const int SECOND_HYPHEN = 7;

    // What the command prints and its status: only digest-due prints anything or returns 1. timeZone and directory are
    // the caller's TZ and TZDIR (null when unset).
    public static async ValueTask<StateResult> RunAsync(
        StateCommand command,
        string? timeZone,
        string? directory,
        CancellationToken cancellationToken
    )
    {
        string owner =
            command.Option(StateCommandParser.StateDirectory)
            + "/"
            + StateWrites.PathPart(command: command, name: StateCommandParser.Owner);

        switch (command.Query)
        {
            case StateQuery.DIGEST_DUE:
                return FirstDueDay(
                    marker: owner + "/" + MARKER,
                    days: Days(command: command, timeZone: timeZone, directory: directory),
                    ctype: command.OptionalOption(StateCommandParser.Ctype),
                    collate: command.OptionalOption(StateCommandParser.Collate)
                );
            case StateQuery.SAVE_DIGEST_MARKER:
                // printf '%s\n' "${day}" > marker.tmp && mv marker.tmp marker
                await StateFileWriter.ReplaceAsync(
                    path: owner + "/" + MARKER,
                    content: Encoding.UTF8.GetBytes(command.Option(StateCommandParser.Day) + "\n"),
                    replacement: StateReplacement.MOVED,
                    cancellationToken: cancellationToken
                );

                break;
            default:
                Prune(owner: owner, days: Days(command: command, timeZone: timeZone, directory: directory));

                break;
        }

        return new(Output: ReadOnlyMemory<byte>.Empty, ExitCode: StateQueries.Answered);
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
    private static bool IsDateShaped(ReadOnlySpan<byte> text, GitTextLocale locale)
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

    // prune_session_denials_files: rm -f of every session-denials.<day> that [ -f ] takes and whose day has the date's
    // shape and comes before the cutoff, the date the retention period before today
    private static void Prune(string owner, DigestDays days)
    {
        RequireDateShape(days.Today);
        string cutoff = StateCalendar.DaysBeforeStrictly(
            day: days.Today,
            days: days.RetentionDays,
            timeZone: days.TimeZone,
            directory: days.Directory
        );
        IReadOnlyList<string> old = [.. Candidates(owner).Where(file => IsBefore(file: file, cutoff: cutoff))];

        for (int index = 0; index < old.Count; index++)
        {
            int error = UnixFiles.Remove(old[index]);

            if (error is 0 or NOT_FOUND)
            {
                continue;
            }

            string problem = $"cannot remove {old[index]}: {UnixFiles.Describe(error)}";

            // Nothing removed yet: bash does it all, with rm's own message
            throw index == 0
                ? new StateRefusedException(problem + ", so neither can rm")
                : new IOException(problem + $", after removing {index} of {old.Count}");
        }
    }

    // The files bash's glob <owner>/session-denials.* finds that [ -f ] takes; nothing when the directory cannot be
    // listed, as the glob then matches nothing
    private static IEnumerable<string> Candidates(string owner)
    {
        List<string> entries;

        try
        {
            entries = [.. Directory.EnumerateFileSystemEntries(owner)];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        return entries.Where(path =>
            Path.GetFileName(path).StartsWith(value: SESSION_DENIALS, comparisonType: StringComparison.Ordinal)
            && IsRegularFile(path)
        );
    }

    // [ -f path ]: a regular file, or a link that ends at one; a FIFO or a device is not, and is never opened
    private static bool IsRegularFile(string path)
    {
        UnixFileStatus? status = UnixFiles.Status(path);

        if (status is not { } file)
        {
            return false;
        }

        if (!file.IsSymbolicLink)
        {
            return file.IsRegularFile;
        }

        try
        {
            return File.ResolveLinkTarget(linkPath: path, returnFinalTarget: true) is { } target
                && UnixFiles.Status(target.FullName) is { IsRegularFile: true };
        }
        catch (IOException)
        {
            // A loop of links, which [ -f ] also takes as no file
            return false;
        }
    }

    // [[ "${day}" =~ ^[0-9]{4}-[0-9]{2}-[0-9]{2}$ ]] and [[ "${day}" < "${cutoff}" ]]: the locale decides both for a
    // name with a non-ASCII character, so the tool leaves those to bash
    private static bool IsBefore(string file, string cutoff)
    {
        string day = Path.GetFileName(file)[SESSION_DENIALS.Length..];

        if (!Ascii.IsValid(day))
        {
            throw new StateRefusedException($"{file} has a non-ASCII character in its day, which bash reads by locale");
        }

        return StateCalendar.IsDateShape(day) && StringComparer.Ordinal.Compare(x: day, y: cutoff) < 0;
    }

    // [[ "${last_sent}" < "${today}" ]] compares by the locale, which orders two dates as bytes do
    private static void RequireDateShape(string today)
    {
        if (!StateCalendar.IsDateShape(today))
        {
            throw new StateRefusedException($"--today '{today}' does not have the shape of a date");
        }
    }
}
