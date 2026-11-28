using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.State;

// The lib/state writes that read their file first: record_pull_duration's rolling history and
// record_preflight_failure's record, each worked out from what is there as bash works it out
[SupportedOSPlatform("linux")]
public static class StateRecords
{
    private const byte NEWLINE = (byte)'\n';

    // record_pull_duration: the file's lines that are only digits, then the new duration's (printf '%s\n' of it,
    // through the same grep -E '^[0-9]+$'), the last historySize of them, through <file>.tmp and mv
    public static async ValueTask PullDurationAsync(
        string path,
        string duration,
        string historySize,
        CancellationToken cancellationToken
    )
    {
        long size = StateQueries.SafeNumber(text: historySize, what: "the history size");
        byte[] added = Encoding.UTF8.GetBytes(duration);
        StateText.RefuseNonAscii(content: added, path: "the duration");
        List<byte[]> samples = [];

        if (StateFile.IsRegularFile(path))
        {
            byte[] content = await StateFile.ReadAsync(path: path, cancellationToken: cancellationToken);
            StateText.RefuseNonAscii(content: content, path: path);
            samples.AddRange(DigitLines(content));
        }

        samples.AddRange(DigitLines(added));
        IEnumerable<byte[]> kept = samples.Skip((int)Math.Max(val1: 0, val2: samples.Count - size));

        await StateFileWriter.ReplaceAsync(
            path: path,
            content: kept.SelectMany(line => (byte[])[.. line, NEWLINE]).ToArray(),
            replacement: StateReplacement.MOVED,
            cancellationToken: cancellationToken
        );
    }

    // record_preflight_failure once it has the image SHA: reads the record's first line as read -r image head failures
    // reads it, counts one more failure when image and head are the same (else starts at 1), writes
    // "<image> <head> <failures>" in place and gives back "<image> <failures>", what the function prints
    public static async ValueTask<byte[]> PreflightFailureAsync(
        string path,
        string image,
        string head,
        CancellationToken cancellationToken
    )
    {
        long failures = 1;

        if (StateFile.IsRegularFile(path))
        {
            byte[] content = await StateFile.ReadAsync(path: path, cancellationToken: cancellationToken);
            failures = NextFailureCount(content: content, path: path, image: image, head: head);
        }

        string count = failures.ToString(CultureInfo.InvariantCulture);

        await StateFileWriter.ReplaceAsync(
            path: path,
            content: Encoding.UTF8.GetBytes(image + " " + head + " " + count + "\n"),
            replacement: StateReplacement.IN_PLACE,
            cancellationToken: cancellationToken
        );

        return Encoding.UTF8.GetBytes(image + " " + count);
    }

    private static long NextFailureCount(byte[] content, string path, string image, string head)
    {
        int end = Array.IndexOf(array: content, value: NEWLINE);
        ReadOnlySpan<byte> line = end < 0 ? content : content.AsSpan(start: 0, length: end);
        StateText.RefuseNonAscii(content: line, path: path);
        string[] fields = ReadFields(Encoding.ASCII.GetString(line));

        if (
            !StringComparer.Ordinal.Equals(x: fields[0], y: image)
            || !StringComparer.Ordinal.Equals(x: fields[1], y: head)
            || !StateText.IsDigits(fields[2].AsSpan())
        )
        {
            return 1;
        }

        if (fields[2].Length > 1 && fields[2][0] == '0')
        {
            throw new StateRefusedException("the recorded failure count has a leading zero, which bash reads as octal");
        }

        return StateQueries.SafeNumber(text: fields[2], what: "the recorded failure count") + 1;
    }

    // read -r a b c with the default IFS: leading and trailing spaces and tabs go, a and b are the first two words, and
    // c is the rest of the line, the spaces and tabs inside it kept
    private static string[] ReadFields(string line)
    {
        char[] separators = [' ', '\t'];
        string rest = line.Trim(separators);
        string[] fields = new string[3];

        for (int index = 0; index < 2; index++)
        {
            int separator = rest.IndexOfAny(separators);
            fields[index] = separator < 0 ? rest : rest[..separator];
            rest = separator < 0 ? string.Empty : rest[separator..].TrimStart(separators);
        }

        fields[2] = rest;

        return fields;
    }

    // grep -E '^[0-9]+$' over the lines of text, the last one counted even without a newline
    private static List<byte[]> DigitLines(byte[] text)
    {
        List<byte[]> lines = [];
        int start = 0;

        while (start < text.Length)
        {
            int end = Array.IndexOf(array: text, value: NEWLINE, startIndex: start);
            int length = (end < 0 ? text.Length : end) - start;

            if (StateText.IsDigits(text.AsSpan(start: start, length: length)))
            {
                lines.Add(text[start..(start + length)]);
            }

            start += length + 1;
        }

        return lines;
    }
}
