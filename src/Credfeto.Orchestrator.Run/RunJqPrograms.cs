using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Run;

// The jq programs the run's pull-request path ran as jq 1.8.2 (slice 131 of 141 of #252), run in this process over the
// same input: each JSON text read as jq reads its stdin (JqFileInput), the program run once a text, and what each run
// printed kept up to the point it failed (JqRun). The runs are on a thread with jq's stack (JqDeepThread), since
// printing a value recurses once a level.
public static class RunJqPrograms
{
    private const string NEW_LINE = "\n";

    // jq --arg m <marker> '[.comments[]? | select(.body // "" | contains($m))] | length': what jq printed, whatever
    // its exit status (the caller keeps it only when it is digits)
    public static byte[] Count(ReadOnlyMemory<byte> source, ReadOnlyMemory<byte> marker)
    {
        string text = JqUtf8.Decode(marker.Span);
        JqRunResult result = JqDeepThread.RunToEnd(() =>
            JqRun.EachText(texts: JqFileInput.Read(source.Span), program: (input, output) =>
                CountOne(input, output, text)
            )
        );

        return Encoding.UTF8.GetBytes(result.Output);
    }

    // jq -c '.headCheckRunsRunning = true': what jq printed, and whether it exited 0
    public static (byte[] Output, bool Succeeded) MarkRunning(ReadOnlyMemory<byte> json)
    {
        JqRunResult result = JqDeepThread.RunToEnd(() =>
            JqRun.EachText(texts: JqFileInput.Read(json.Span), program: MarkRunningOne)
        );

        return (Encoding.UTF8.GetBytes(result.Output), result.Succeeded);
    }

    // jq -R -s --arg creator <creator> 'split("\n") | map(select(length > 0 and . != $creator)) | unique': the array
    // jq printed, as the value the next program's --argjson reads back from it (raw input is always one string, so the
    // program cannot fail)
    public static JqValue Apps(ReadOnlySpan<byte> lines, ReadOnlySpan<byte> creator)
    {
        string text = JqUtf8.DecodeRawInput(lines);
        string excluded = JqUtf8.Decode(creator);
        IEnumerable<JqValue> kept = JqBuiltins
            .Split(value: JqValue.FromString(text), separator: NEW_LINE)
            .Where(line => line.Text.Length > 0 && !StringComparer.Ordinal.Equals(x: line.Text, y: excluded));
        JqValue array = JqValue.FromArray([.. kept]);

        IReadOnlyList<JqValue> unique = JqBuiltins.UniqueBy(value: array, key: static item => item);

        return JqValue.FromArray(unique);
    }

    // jq -c --argjson apps <apps> 'if type == "array" then ($apps | map(ascii_downcase)) as $a | map(select(type !=
    // "string" or ((ascii_downcase) as $l | $a | index($l) == null))) else . end' over the logins: what jq printed, or
    // null when it did not exit 0
    public static byte[]? Users(ReadOnlyMemory<byte> logins, JqValue apps)
    {
        JqValue lowered = JqBuiltins.Map(value: apps, selector: JqBuiltins.AsciiDowncase);
        JqRunResult result = JqDeepThread.RunToEnd(() =>
            JqRun.EachText(texts: JqFileInput.Read(logins.Span), program: (input, output) =>
                UsersOne(input, output, lowered)
            )
        );

        return result.Succeeded ? Encoding.UTF8.GetBytes(result.Output) : null;
    }

    private static void CountOne(JqValue input, ICollection<string> output, string marker)
    {
        JqValue comments = JqOps.Field(value: input, name: "comments");
        int count = JqBuiltins.IterateOptional(comments).Count(comment => Mentions(comment: comment, marker: marker));
        string printed = RestRun.Number(count);
        output.Add(printed + NEW_LINE);
    }

    // .body // "" | contains($m): a string holds the marker's bytes; anything else cannot be checked against a string
    private static bool Mentions(JqValue comment, string marker)
    {
        JqValue field = JqOps.Field(value: comment, name: "body");
        JqValue body = JqOps.Alternative(value: field, fallback: string.Empty);

        return body.Kind == JqKind.TEXT
            ? body.Text.Contains(value: marker, comparisonType: StringComparison.Ordinal)
            : throw new JqException($"{body.TypeName()} and string cannot have their containment checked");
    }

    private static void MarkRunningOne(JqValue input, ICollection<string> output)
    {
        JqValue marked = JqBuiltins.SetField(value: input, name: "headCheckRunsRunning", field: JqValue.True);
        string printed = JqFormatter.ToJson(marked);
        output.Add(printed + NEW_LINE);
    }

    private static void UsersOne(JqValue input, ICollection<string> output, JqValue apps)
    {
        JqValue users =
            input.Kind == JqKind.ARRAY
                ? JqOps.Filter(value: input, predicate: user => !IsApp(user: user, apps: apps))
                : input;
        string printed = JqFormatter.ToJson(users);
        output.Add(printed + NEW_LINE);
    }

    // type == "string" and ($a | index(ascii_downcase) != null)
    private static bool IsApp(JqValue user, JqValue apps)
    {
        return user.Kind == JqKind.TEXT && JqOps.Contains(values: apps, item: JqBuiltins.AsciiDowncase(user));
    }
}
