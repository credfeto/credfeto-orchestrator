using System;
using System.Collections.Generic;
using System.Linq;

namespace Credfeto.Orchestrator.Run;

// board_substatus_for_item (lib/workflow-board) for the notice's pull request, run inside bash's $(...), so nothing it
// finds is kept (slice 122 of ~128 of #252): its discover_or_create_workflow_project does nothing, as bash asks only
// once this repository's project was discovered this tick; fetch_board_item_statuses lists the board's items a page at
// a time (gh's api graphql of the project, the tool's discovery board-item-statuses read of each page, the warnings),
// unless the project is unset or the listing was fetched this tick; then, when neither the listing nor bash's cache
// gave the pull request an option id, _wf_lookup_item_on_board reads its own card (gh's api graphql, the tool's
// discovery board-item-card read), unless bash already knew its presence; the name is the first option of
// _WF_OPTION_IDS, in bash's order, with that id, else "Unknown"
internal sealed class BlockedNoticeBoard
{
    // ChildProcess's status for a command bash did not find
    private const int NOT_FOUND = 127;

    private static readonly byte[] ListingWarning = "fetch_board_item_statuses: "u8.ToArray();

    private static readonly byte[] ListingQuery = (
        "query="u8
        + "query($p:ID!,$cursor:String){node(id:$p){...on ProjectV2{items(first:100,after:$cursor){"u8
        + "pageInfo{endCursor hasNextPage}nodes{content{...on Issue{number repository{nameWithOwner"u8
        + "}}...on PullRequest{number repository{nameWithOwner}}}fieldValues(first:50){nodes{...on "u8
        + "ProjectV2ItemFieldSingleSelectValue{optionId field{...on ProjectV2SingleSelectField{name"u8
        + "}}}}}}}}}}"u8
    ).ToArray();

    private static readonly byte[] CardQuery = (
        "query="u8
        + "query($o:String!,$n:String!,$i:Int!){repository(owner:$o,name:$n){issueOrPullRequest(num"u8
        + "ber:$i){...on Issue{projectItems(first:50){nodes{project{id} fieldValueByName(name:\"Stat"u8
        + "us\"){...on ProjectV2ItemFieldSingleSelectValue{optionId}}}}}...on PullRequest{projectIte"u8
        + "ms(first:50){nodes{project{id} fieldValueByName(name:\"Status\"){...on ProjectV2ItemFieldS"u8
        + "ingleSelectValue{optionId}}}}}}}}"u8
    ).ToArray();

    private static readonly byte[] Unknown = "Unknown"u8.ToArray();

    private readonly BlockedNoticeRun _run;

    public BlockedNoticeBoard(BlockedNoticeRun run)
    {
        this._run = run;
    }

    // The sub-status as the caller's $(...) keeps it, or null to refuse
    public byte[]? Substatus()
    {
        PullRequestBlockedNoticeRequest request = this._run.Request;
        byte[] option = request.CachedOption.ToArray();
        bool board = !request.ProjectId.IsEmpty;

        if (board && !request.Fetched.Span.SequenceEqual("1"u8))
        {
            (byte[]? listed, bool refuse) = this.Listing();

            if (refuse)
            {
                return null;
            }

            option = listed ?? option;
        }

        if (option.Length == 0 && board && request.CachedPresence.IsEmpty)
        {
            (byte[]? card, bool refuse) = this.Card();

            if (refuse)
            {
                return null;
            }

            option = card ?? option;
        }

        return this.Name(option);
    }

    // workflow_status_name_for_option_id's name, through two $(...), or "Unknown"
    private byte[] Name(byte[] option)
    {
        if (option.Length == 0)
        {
            return Unknown;
        }

        foreach ((byte[] name, byte[] id) in this._run.Plan.Options)
        {
            if (id.AsSpan().SequenceEqual(option))
            {
                byte[] text = CommandSubstitution.Text(name);

                return text.Length == 0 ? Unknown : text;
            }
        }

        return Unknown;
    }

    // fetch_board_item_statuses: the option id the last page entry for the pull request gave, null when none did; each
    // page's read in the process substitution bash reads it from
    private (byte[]? Option, bool Refuse) Listing()
    {
        byte[] key = this.Key();
        byte[] cursor = [];
        byte[]? found = null;

        while (true)
        {
            ChildOutput page = this.Page(cursor);

            if (BlockedNoticeRun.HasNul(page.Output.Span))
            {
                return (null, true);
            }

            if (page.Status != 0)
            {
                this._run.Hold([.. ListingWarning, .. "GraphQL request failed for "u8, .. this.Repository()]);

                return (found, false);
            }

            (byte[]? answer, bool refuse) = this._run.DiscoveryRead(
                read: "board-item-statuses",
                response: CommandSubstitution.Text(page.Output.Span),
                options: [],
                readable: IsStatusesAnswer,
                asynchronous: true
            );

            if (refuse)
            {
                return (null, true);
            }

            (bool more, byte[] next) = this.TakePage(answer: answer ?? [], cursor: cursor, key: key, found: ref found);
            cursor = next;

            if (!more || cursor.Length == 0)
            {
                return (found, false);
            }
        }
    }

    // gh api graphql of the listing's page after cursor (none for the first), stdout read and stderr /dev/null
    private ChildOutput Page(byte[] cursor)
    {
        if (this._run.Plan.GitHub is not { } gitHub)
        {
            return new(Status: NOT_FOUND, Started: false, Output: ReadOnlyMemory<byte>.Empty);
        }

        IReadOnlyList<ReadOnlyMemory<byte>> arguments =
        [
            "gh"u8.ToArray(),
            "api"u8.ToArray(),
            "graphql"u8.ToArray(),
            "-f"u8.ToArray(),
            ListingQuery,
            "-f"u8.ToArray(),
            (byte[])[.. "p="u8, .. this._run.Request.ProjectId.Span],
            .. cursor.Length == 0
                ? []
                : (ReadOnlyMemory<byte>[])["-f"u8.ToArray(), (byte[])[.. "cursor="u8, .. cursor]],
        ];

        return this._run.Tools.Capture(path: gitHub, arguments: arguments, environment: this._run.Environment(gitHub));
    }

    // One page's answer as the group's reads take it: whether more follow, the next cursor; the pull request's entries
    // into found, and the empty-page warning
    private (bool More, byte[] Next) TakePage(byte[] answer, byte[] cursor, byte[] key, ref byte[]? found)
    {
        List<byte[]> lines = Lines(answer);
        byte[] more = Line(lines: lines, at: 0);
        byte[] next = Line(lines: lines, at: 1);
        byte[] listing = Line(lines: lines, at: 2);

        for (int i = 3; i < lines.Count; ++i)
        {
            int tab = lines[i].AsSpan().IndexOf((byte)'\t');

            if (lines[i].AsSpan(start: 0, length: tab).SequenceEqual(key))
            {
                found = lines[i][(tab + 1)..];
            }
        }

        bool hasMore = more.AsSpan().SequenceEqual("true"u8);

        if (listing.AsSpan().SequenceEqual("empty"u8) && (cursor.Length > 0 || hasMore))
        {
            this._run.Hold([
                .. ListingWarning,
                .. "board listing for "u8,
                .. this.Repository(),
                .. " returned an empty page — falling back to per-item reads for misses"u8,
            ]);
        }

        return (hasMore, next);
    }

    // _wf_lookup_item_on_board's read of the card: its option id, null when it has none or could not be read
    private (byte[]? Option, bool Refuse) Card()
    {
        if (this._run.Plan.GitHub is not { } gitHub)
        {
            return (null, false);
        }

        ChildOutput output = this._run.Tools.Capture(
            path: gitHub,
            arguments: this.CardArguments(),
            environment: this._run.Environment(gitHub)
        );

        if (BlockedNoticeRun.HasNul(output.Output.Span))
        {
            return (null, true);
        }

        if (output.Status != 0)
        {
            return (null, false);
        }

        (byte[]? answer, bool refuse) = this._run.DiscoveryRead(
            read: "board-item-card",
            response: CommandSubstitution.Text(output.Output.Span),
            options: ["--project-id"u8.ToArray(), this._run.Request.ProjectId],
            readable: IsCardAnswer,
            asynchronous: false
        );

        return (answer is null ? null : CardOption(answer), refuse);
    }

    // gh api graphql of the pull request's card: owner "${REPO_FULL%%/*}", name "${REPO_FULL#*/}", the number
    private IReadOnlyList<ReadOnlyMemory<byte>> CardArguments()
    {
        ReadOnlySpan<byte> repository = this._run.Request.RepositoryFull.Span;
        int slash = repository.IndexOf((byte)'/');
        ReadOnlySpan<byte> owner = slash < 0 ? repository : repository[..slash];
        ReadOnlySpan<byte> name = slash < 0 ? repository : repository[(slash + 1)..];

        return
        [
            "gh"u8.ToArray(),
            "api"u8.ToArray(),
            "graphql"u8.ToArray(),
            "-f"u8.ToArray(),
            CardQuery,
            "-f"u8.ToArray(),
            (byte[])[.. "o="u8, .. owner],
            "-f"u8.ToArray(),
            (byte[])[.. "n="u8, .. name],
            "-F"u8.ToArray(),
            (byte[])[.. "i="u8, .. this._run.Request.Number.Span],
        ];
    }

    // _wf_read_item_card's opt_id of the card=$(...) answer: what follows its first line, null when nothing does
    private static byte[]? CardOption(byte[] answer)
    {
        byte[] card = CommandSubstitution.Text(answer);
        int newline = card.AsSpan().IndexOf((byte)'\n');

        return newline < 0 || newline == card.Length - 1 ? null : card[(newline + 1)..];
    }

    // ^(true|false)\n[^\n]*\n(empty|listed)\n([^\t\n]+\t[^\t\n]*\n)*$
    private static bool IsStatusesAnswer(byte[] text)
    {
        List<byte[]> lines = Lines(text);

        if (text.Length == 0 || text[^1] != (byte)'\n' || lines.Count < 3)
        {
            return false;
        }

        bool more = IsOneOf(line: lines[0], first: "true"u8, second: "false"u8);
        bool listing = IsOneOf(line: lines[2], first: "empty"u8, second: "listed"u8);

        return more && listing && lines.Skip(3).All(IsEntry);
    }

    // [^\t\n]+\t[^\t\n]*
    private static bool IsEntry(byte[] line)
    {
        int tab = line.AsSpan().IndexOf((byte)'\t');

        return tab > 0 && !line.AsSpan(tab + 1).Contains((byte)'\t');
    }

    // ^(present\n[^\n]*|absent\n|unknown\n)\n$
    private static bool IsCardAnswer(byte[] text)
    {
        ReadOnlySpan<byte> span = text;

        bool none = span.SequenceEqual("absent\n\n"u8) || span.SequenceEqual("unknown\n\n"u8);

        // present, then its option id (which may be empty) on a line of its own
        bool present =
            span.Length >= "present\n\n".Length
            && span.StartsWith("present\n"u8)
            && span[^1] == (byte)'\n'
            && !span["present\n".Length..^1].Contains((byte)'\n');

        return none || present;
    }

    private static bool IsOneOf(byte[] line, ReadOnlySpan<byte> first, ReadOnlySpan<byte> second)
    {
        return line.AsSpan().SequenceEqual(first) || line.AsSpan().SequenceEqual(second);
    }

    // The lines of text, each without its newline; a last line without one too
    private static List<byte[]> Lines(byte[] text)
    {
        List<byte[]> lines = [];
        int start = 0;

        for (int i = 0; i < text.Length; ++i)
        {
            if (text[i] == (byte)'\n')
            {
                lines.Add(text[start..i]);
                start = i + 1;
            }
        }

        if (start < text.Length)
        {
            lines.Add(text[start..]);
        }

        return lines;
    }

    // IFS= read -r of line at: empty past the end
    private static byte[] Line(List<byte[]> lines, int at)
    {
        return at < lines.Count ? lines[at] : [];
    }

    // "${REPO_FULL}/${item_id}"
    private byte[] Key()
    {
        return [.. this._run.Request.RepositoryFull.Span, (byte)'/', .. this._run.Request.Number.Span];
    }

    private byte[] Repository()
    {
        return this._run.Request.RepositoryFull.ToArray();
    }
}
