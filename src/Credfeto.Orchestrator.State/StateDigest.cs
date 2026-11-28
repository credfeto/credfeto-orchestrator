using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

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

    private static readonly char[] ReadSeparators = [' ', '\t'];

    // What the command prints: only digest-due prints anything
    public static async ValueTask<ReadOnlyMemory<byte>> RunAsync(
        StateCommand command,
        string? timeZone,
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
                return Encoding.ASCII.GetBytes(
                    await FirstDueDayAsync(
                        owner: owner,
                        today: command.Option(StateCommandParser.Today),
                        retentionDays: command.Option(StateCommandParser.RetentionDays),
                        timeZone: timeZone,
                        cancellationToken: cancellationToken
                    )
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
                Prune(
                    owner: owner,
                    today: command.Option(StateCommandParser.Today),
                    retentionDays: command.Option(StateCommandParser.RetentionDays),
                    timeZone: timeZone
                );

                break;
        }

        return ReadOnlyMemory<byte>.Empty;
    }

    // daily_digest_first_due_day: nothing when the marker's date (the day the last digest went out) is not before
    // today; else that date, or yesterday without a usable marker, moved forward to the earliest day still on record
    // with a "catch-up <marker date>" line when it is before it
    private static async ValueTask<string> FirstDueDayAsync(
        string owner,
        string today,
        string retentionDays,
        string? timeZone,
        CancellationToken cancellationToken
    )
    {
        RequireDateShape(today);
        string lastSent = await MarkerDateAsync(path: owner + "/" + MARKER, cancellationToken: cancellationToken);
        string day;

        if (StateCalendar.IsDateShape(lastSent))
        {
            if (StringComparer.Ordinal.Compare(x: lastSent, y: today) >= 0)
            {
                return string.Empty;
            }

            day = lastSent;
        }
        else
        {
            day = StateCalendar.DaysBefore(day: today, days: "1", zone: StateCalendar.Zone(timeZone));
        }

        string earliest = StateCalendar.DaysBefore(day: today, days: retentionDays, zone: StateCalendar.Zone(timeZone));

        return StringComparer.Ordinal.Compare(x: day, y: earliest) < 0
            ? earliest + "\n" + CATCH_UP + lastSent + "\n"
            : day + "\n";
    }

    // [ -f marker ] && read -r last_sent < marker: the first line, the spaces and tabs at either end dropped
    private static async ValueTask<string> MarkerDateAsync(string path, CancellationToken cancellationToken)
    {
        if (!IsRegularFile(path))
        {
            return string.Empty;
        }

        byte[] content = await StateFile.ReadAsync(path: path, cancellationToken: cancellationToken);
        int end = Array.IndexOf(array: content, value: NEWLINE);
        ReadOnlySpan<byte> line = end < 0 ? content : content.AsSpan(start: 0, length: end);
        StateText.RefuseNonAscii(content: line, path: path);

        return Encoding.ASCII.GetString(line).Trim(ReadSeparators);
    }

    // prune_session_denials_files: rm -f of every session-denials.<day> that [ -f ] takes and whose day has the date's
    // shape and comes before the cutoff, the date the retention period before today
    private static void Prune(string owner, string today, string retentionDays, string? timeZone)
    {
        RequireDateShape(today);
        string cutoff = StateCalendar.DaysBefore(day: today, days: retentionDays, zone: StateCalendar.Zone(timeZone));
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
