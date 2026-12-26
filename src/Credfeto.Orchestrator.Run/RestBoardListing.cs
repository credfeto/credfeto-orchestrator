using System;
using System.Collections.Generic;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// fetch_board_item_statuses' pages for RestBoard (slice 124 of ~128 of #252): gh api graphql of each page of the
// project's items (stdout read, stderr /dev/null), the tool's discovery board-item-statuses read of it in the process
// substitution bash reads it from, and the group's reads: whether more follow, the next cursor, whether the page was
// empty, then each key and option id; the warnings as bash gives them
internal static class RestBoardListing
{
    private const string QUERY =
        "query=query($p:ID!,$cursor:String){node(id:$p){...on ProjectV2{items(first:100,after:$cursor){pageInfo{endCursor"
        + " hasNextPage}nodes{content{...on Issue{number repository{nameWithOwner}}...on PullRequest{number repository{"
        + "nameWithOwner}}}fieldValues(first:50){nodes{...on ProjectV2ItemFieldSingleSelectValue{optionId field{...on "
        + "ProjectV2SingleSelectField{name}}}}}}}}}}";

    // Every entry the pages set, in order (the shell's assignments: a later one for a key wins)
    public static IReadOnlyList<(byte[] Key, byte[] OptionId)> Read(RestRun run)
    {
        List<(byte[] Key, byte[] OptionId)> entries = [];
        byte[] cursor = [];

        while (true)
        {
            IReadOnlyList<ReadOnlyMemory<byte>> arguments = PageArguments(run: run, cursor: cursor);
            ChildOutput page = run.GitHub(arguments: arguments, io: ShellIo.ReadQuietly);

            if (page.Status != 0)
            {
                byte[] failed = Warning(run: run, text: "GraphQL request failed for ", tail: string.Empty);
                run.Warn(failed);

                return entries;
            }

            byte[] response = CommandSubstitution.Text(page.Output.Span);
            byte[] answer = run.DiscoveryRead(
                read: "board-item-statuses",
                response: response,
                options: [],
                readable: IsAnswer,
                asynchronous: true
            ) ?? [];
            IReadOnlyList<byte[]> lines = RestBoardText.Lines(answer);
            bool more = RestBoardText.LineAt(lines: lines, at: 0).AsSpan().SequenceEqual("true"u8);
            byte[] next = RestBoardText.LineAt(lines: lines, at: 1);
            bool empty = RestBoardText.LineAt(lines: lines, at: 2).AsSpan().SequenceEqual("empty"u8);
            AddEntries(lines: lines, entries: entries);

            if (empty && (cursor.Length > 0 || more))
            {
                byte[] warning = Warning(
                    run: run,
                    text: "board listing for ",
                    tail: " returned an empty page - falling back to per-item reads for misses"
                );
                run.Warn(warning);
            }

            cursor = next;

            if (!more || cursor.Length == 0)
            {
                return entries;
            }
        }
    }

    // gh api graphql -f query=... -f p=<project> [-f cursor=<cursor>]
    private static IReadOnlyList<ReadOnlyMemory<byte>> PageArguments(RestRun run, byte[] cursor)
    {
        List<ReadOnlyMemory<byte>> arguments =
        [
            RestRun.Ascii("api"),
            RestRun.Ascii("graphql"),
            RestRun.Ascii("-f"),
            RestRun.Ascii(QUERY),
            RestRun.Ascii("-f"),
            (byte[])[.. "p="u8, .. run.Request.ProjectId.Span],
        ];

        if (cursor.Length > 0)
        {
            arguments.Add(RestRun.Ascii("-f"));
            arguments.Add((byte[])[.. "cursor="u8, .. cursor]);
        }

        return arguments;
    }

    // while IFS=$'\t' read -r entry_key entry_opt: [ -n "${entry_key}" ] && the assignment
    private static void AddEntries(IReadOnlyList<byte[]> lines, List<(byte[] Key, byte[] OptionId)> entries)
    {
        for (int at = 3; at < lines.Count; ++at)
        {
            byte[] line = lines[at];
            int tab = Array.IndexOf(array: line, value: (byte)'\t');

            if (tab > 0)
            {
                entries.Add((line[..tab], line[(tab + 1)..]));
            }
        }
    }

    // "fetch_board_item_statuses: <text>${REPO_FULL}<tail>"
    private static byte[] Warning(RestRun run, string text, string tail)
    {
        return
        [
            .. "fetch_board_item_statuses: "u8,
            .. Encoding.ASCII.GetBytes(text),
            .. run.Request.RepositoryFull.Span,
            .. Encoding.ASCII.GetBytes(tail),
        ];
    }

    // ^(true|false)\n[^\n]*\n(empty|listed)\n([^\t\n]+\t[^\t\n]*\n)*$
    private static bool IsAnswer(byte[] text)
    {
        if (text.Length == 0 || text[^1] != (byte)'\n')
        {
            return false;
        }

        IReadOnlyList<byte[]> lines = RestBoardText.Lines(text);

        if (lines.Count < 3 || !RestBoardText.IsEither(lines[0], "true"u8, "false"u8))
        {
            return false;
        }

        if (!RestBoardText.IsEither(lines[2], "empty"u8, "listed"u8))
        {
            return false;
        }

        for (int at = 3; at < lines.Count; ++at)
        {
            ReadOnlySpan<byte> line = lines[at];
            int tab = line.IndexOf((byte)'\t');

            if (tab < 1 || line[(tab + 1)..].Contains((byte)'\t'))
            {
                return false;
            }
        }

        return true;
    }
}
