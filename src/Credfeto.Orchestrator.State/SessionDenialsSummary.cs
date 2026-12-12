using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.State;

// summarise_session_denials_day's jq program over one per-day session-denials file (jq -R -s -c), as jq 1.8.2 runs it:
//   [split("\n")[] | select(length > 0) | split("\t") | select(length >= 8)
//       | {repo: .[1], denials: ((.[4] | sub("^ +"; "") | tonumber?) // 0), stalled: (.[5] == "1"),
//          quit: (.[6] == "1"), commands: (if .[7] == "-" then [] else (.[7] | split(",")) end)}] as $s
//   | {sessions: ($s | length), denials: ([$s[].denials] | add // 0), stalled, quits, repos: ($s | group_by(.repo)
//      | map(totals) | sort_by(-.denials, -.stalled, .repo)), top_commands: ([$s[].commands[]] | group_by(.)
//      | map({name, count}) | sort_by(-.count, .name) | .[0:5])} (the program in lib/state)
// The file is read as jq -R -s reads it (JqUtf8.DecodeRawInput: NUL bytes kept, bytes that are not UTF-8 replaced as
// jq's 4091-byte reads cut them). The denial count is the field with its leading spaces (0x20 only) removed, read by
// tonumber (JqDecimal: a literal, nan, an infinity, or 0 where tonumber fails); add keeps a lone count's literal and
// sums two or more as doubles; group_by and sort_by order as glibc's merge sort does over jv_cmp (JqSort).
public static class SessionDenialsSummary
{
    private const int FIELDS = 8;
    private const int TOP_COMMANDS = 5;

    // The whole file as jq -R -s reads it, and jq -c's line for it
    public static byte[] SummariseRawInput(ReadOnlySpan<byte> content)
    {
        return Encoding.UTF8.GetBytes(Summarise(JqUtf8.DecodeRawInput(content)) + "\n");
    }

    // The program's output (without jq's newline) for the text jq read
    public static string Summarise(string text)
    {
        IReadOnlyList<Session> sessions =
        [
            .. text.Split('\n')
                .Where(line => line.Length > 0)
                .Select(line => line.Split('\t'))
                .Where(fields => fields.Length >= FIELDS)
                .Select(fields => new Session(
                    Repository: fields[1],
                    Denials: Denials(fields[4]),
                    Stalled: IsOne(fields[5]),
                    Quit: IsOne(fields[6]),
                    Commands: Commands(fields[7])
                )),
        ];

        StringBuilder json = new();
        json.Append("{\"sessions\":")
            .Append(Count(sessions.Count))
            .Append(",\"denials\":")
            .Append((Add(sessions) ?? JqDecimal.Zero).ToJson())
            .Append(",\"stalled\":")
            .Append(Count(sessions.Count(session => session.Stalled)))
            .Append(",\"quits\":")
            .Append(Count(sessions.Count(session => session.Quit)))
            .Append(",\"repos\":[");
        AppendRepositories(json: json, sessions: sessions);
        json.Append("],\"top_commands\":[");
        AppendTopCommands(json: json, sessions: sessions);

        return json.Append("]}").ToString();
    }

    // group_by(.repo) | map({repo: .[0].repo, sessions: length, denials: ([.[].denials] | add),
    // stalled: ([.[] | select(.stalled)] | length)}) | sort_by(-.denials, -.stalled, .repo)
    private static void AppendRepositories(StringBuilder json, IReadOnlyList<Session> sessions)
    {
        IReadOnlyList<RepositoryTotals> totals =
        [
            .. JqSort
                .GroupBy(items: sessions, key: session => session.Repository, keyCompare: CompareStrings)
                .Select(group => new RepositoryTotals(
                    Repository: group[0].Repository,
                    Sessions: group.Count,
                    Denials: Add(group)!,
                    Stalled: group.Count(session => session.Stalled)
                )),
        ];
        IReadOnlyList<RepositoryTotals> sorted = JqSort.SortBy(
            items: totals,
            key: repository => repository,
            keyCompare: CompareRepositoryKeys
        );

        for (int index = 0; index < sorted.Count; index++)
        {
            RepositoryTotals repository = sorted[index];

            if (index != 0)
            {
                json.Append(',');
            }

            json.Append("{\"repo\":")
                .Append(Text(repository.Repository))
                .Append(",\"sessions\":")
                .Append(Count(repository.Sessions))
                .Append(",\"denials\":")
                .Append(repository.Denials.ToJson())
                .Append(",\"stalled\":")
                .Append(Count(repository.Stalled))
                .Append('}');
        }
    }

    // [$s[].commands[]] | group_by(.) | map({name: .[0], count: length}) | sort_by(-.count, .name) | .[0:5]
    private static void AppendTopCommands(StringBuilder json, IReadOnlyList<Session> sessions)
    {
        IReadOnlyList<(string Name, int Count)> counts =
        [
            .. JqSort
                .GroupBy(
                    items: [.. sessions.SelectMany(session => session.Commands)],
                    key: name => name,
                    keyCompare: CompareStrings
                )
                .Select(group => (Name: group[0], group.Count)),
        ];
        IReadOnlyList<(string Name, int Count)> sorted = JqSort.SortBy(
            items: counts,
            key: command => command,
            keyCompare: static (left, right) =>
            {
                int compared = JqDecimal.Compare(
                    left: JqDecimal.FromDouble(-(double)left.Count),
                    right: JqDecimal.FromDouble(-(double)right.Count)
                );

                return compared != 0 ? compared : CompareStrings(left: left.Name, right: right.Name);
            }
        );

        for (int index = 0; index < Math.Min(val1: sorted.Count, val2: TOP_COMMANDS); index++)
        {
            if (index != 0)
            {
                json.Append(',');
            }

            json.Append("{\"name\":")
                .Append(Text(sorted[index].Name))
                .Append(",\"count\":")
                .Append(Count(sorted[index].Count))
                .Append('}');
        }
    }

    // jv_cmp of [-.denials, -.stalled, .repo] keys: element by element
    private static int CompareRepositoryKeys(RepositoryTotals left, RepositoryTotals right)
    {
        int compared = JqDecimal.Compare(left: left.Denials.Negate(), right: right.Denials.Negate());

        if (compared != 0)
        {
            return compared;
        }

        compared = JqDecimal.Compare(
            left: JqDecimal.FromDouble(-(double)left.Stalled),
            right: JqDecimal.FromDouble(-(double)right.Stalled)
        );

        return compared != 0 ? compared : CompareStrings(left: left.Repository, right: right.Repository);
    }

    // jq compares strings by their UTF-8 bytes (memcmp, then length), which for the valid UTF-8 jq holds is code point
    // order
    private static int CompareStrings(string left, string right)
    {
        return JqStringComparer.Instance.Compare(x: left, y: right);
    }

    // add: reduce .[] as $x (null; . + $x), so null for none, the count itself (a literal stays one) for one, and the
    // double sum for more
    private static JqDecimal? Add(IReadOnlyList<Session> sessions)
    {
        JqDecimal? total = null;

        foreach (JqDecimal denials in sessions.Select(session => session.Denials))
        {
            total = total is null ? denials : JqDecimal.Add(left: total, right: denials);
        }

        return total;
    }

    // (.[4] | sub("^ +"; "") | tonumber?) // 0: ^ is the start of the text (the field holds no newline), and tonumber
    // yields a number (nan included, which // keeps as it is a number) or nothing
    private static JqDecimal Denials(string field)
    {
        return JqDecimal.FromText(field.TrimStart(' ')) ?? JqDecimal.Zero;
    }

    private static bool IsOne(string field)
    {
        return StringComparer.Ordinal.Equals(x: field, y: "1");
    }

    // if .[7] == "-" then [] else (.[7] | split(",")) end, where jq splits "" into no names at all
    private static IReadOnlyList<string> Commands(string field)
    {
        return field.Length == 0 || StringComparer.Ordinal.Equals(x: field, y: "-") ? [] : field.Split(',');
    }

    // length: a double
    private static string Count(int count)
    {
        return JqDecimal.FromDouble(count).ToJson();
    }

    private static string Text(string value)
    {
        return JqFormatter.ToJson(JqValue.FromString(value));
    }

    [DebuggerDisplay("Repository={Repository}")]
    private sealed record Session(
        string Repository,
        JqDecimal Denials,
        bool Stalled,
        bool Quit,
        IReadOnlyList<string> Commands
    );

    [DebuggerDisplay("Repository={Repository}, Sessions={Sessions}")]
    private sealed record RepositoryTotals(string Repository, int Sessions, JqDecimal Denials, int Stalled);
}
