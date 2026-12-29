using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Credfeto.Orchestrator.Run;

// The entry's Workflow-board reads (slice 127 of 128 of #252), as lib/workflow-board's fetch_board_approved_items,
// fetch_board_item_statuses and _wf_lookup_item_on_board ran them: gh api graphql of each page (stderr /dev/null), then
// the tool's discovery read of the response (_discovery_tool_read: stderr /dev/null, its warnings when it cannot answer)
public sealed partial class IssuePathTools
{
    private const string APPROVED_QUERY =
        "query=query($p:ID!,$cursor:String){node(id:$p){...on ProjectV2{items(first:100,after:$cursor){pageInfo{"
        + "endCursor hasNextPage}nodes{content{...on Issue{number repository{nameWithOwner}}}fieldValues(first:50){"
        + "nodes{...on ProjectV2ItemFieldSingleSelectValue{optionId}}}}}}}}";

    private const string LISTING_QUERY =
        "query=query($p:ID!,$cursor:String){node(id:$p){...on ProjectV2{items(first:100,after:$cursor){pageInfo{endCursor"
        + " hasNextPage}nodes{content{...on Issue{number repository{nameWithOwner}}...on PullRequest{number repository{"
        + "nameWithOwner}}}fieldValues(first:50){nodes{...on ProjectV2ItemFieldSingleSelectValue{optionId field{...on "
        + "ProjectV2SingleSelectField{name}}}}}}}}}}";

    private const string CARD_QUERY =
        "query=query($o:String!,$n:String!,$i:Int!){repository(owner:$o,name:$n){issueOrPullRequest(number:$i){...on "
        + "Issue{projectItems(first:50){nodes{project{id} fieldValueByName(name:\"Status\"){...on "
        + "ProjectV2ItemFieldSingleSelectValue{optionId}}}}}...on PullRequest{projectItems(first:50){nodes{project{id} "
        + "fieldValueByName(name:\"Status\"){...on ProjectV2ItemFieldSingleSelectValue{optionId}}}}}}}}";

    private const string UNKNOWN = "unknown";

    public bool? ApprovedOnBoard(IssueEntryRequest entry, string optionId)
    {
        IssuePathRequest request = entry.Path;
        string key = request.Repository + "/" + request.Number;
        string cursor = string.Empty;

        while (true)
        {
            string? page = GitHubQuietly(
                request: entry.Path,
                arguments: PageArguments(query: APPROVED_QUERY, entry: entry, cursor: cursor)
            );

            if (page is null)
            {
                this.Warn("fetch_board_approved_items: GraphQL request failed for " + request.Repository);

                return null;
            }

            string? answer = this.DiscoveryRead(
                request: request,
                read: "board-approved-items",
                response: page,
                options: ["--option-id", optionId],
                pattern: ApprovedAnswer
            );

            if (answer is null)
            {
                return null;
            }

            string[] lines = answer.Split('\n');

            if (Array.IndexOf(array: lines, value: key, startIndex: 2) >= 0)
            {
                return true;
            }

            cursor = lines[1];

            if (!StringComparer.Ordinal.Equals(x: lines[0], y: "true") || cursor.Length == 0)
            {
                return false;
            }
        }
    }

    public IReadOnlyList<(string Key, string OptionId)> BoardListing(IssueEntryRequest entry)
    {
        IssuePathRequest request = entry.Path;
        List<(string Key, string OptionId)> entries = [];
        string cursor = string.Empty;

        while (true)
        {
            string? page = GitHubQuietly(
                request: entry.Path,
                arguments: PageArguments(query: LISTING_QUERY, entry: entry, cursor: cursor)
            );

            if (page is null)
            {
                this.Warn("fetch_board_item_statuses: GraphQL request failed for " + request.Repository);

                return entries;
            }

            string answer = this.DiscoveryRead(
                request: request,
                read: "board-item-statuses",
                response: page,
                options: [],
                pattern: ListingAnswer
            ) ?? string.Empty;
            string[] lines = answer.Split('\n');
            bool more = StringComparer.Ordinal.Equals(x: lines[0], y: "true");
            string next = lines.Length > 1 ? lines[1] : string.Empty;
            AddListed(lines: lines, entries: entries);

            if (
                lines.Length > 2
                && StringComparer.Ordinal.Equals(x: lines[2], y: "empty")
                && (cursor.Length > 0 || more)
            )
            {
                this.Warn(
                    "fetch_board_item_statuses: board listing for "
                        + request.Repository
                        + " returned an empty page - falling back to per-item reads for misses"
                );
            }

            cursor = next;

            if (!more || cursor.Length == 0)
            {
                return entries;
            }
        }
    }

    public (string Presence, string OptionId) BoardCard(IssueEntryRequest entry)
    {
        IssuePathRequest request = entry.Path;
        string repository = request.Repository;
        int slash = repository.IndexOf('/', StringComparison.Ordinal);
        string owner = slash < 0 ? repository : repository[..slash];
        string name = slash < 0 ? repository : repository[(slash + 1)..];
        string? response = GitHubQuietly(
            request: request,
            arguments:
            [
                "api",
                "graphql",
                "-f",
                CARD_QUERY,
                "-f",
                "o=" + owner,
                "-f",
                "n=" + name,
                "-F",
                "i=" + request.Number,
            ]
        );
        string? answer = response is null
            ? null
            : this.DiscoveryRead(
                request: request,
                read: "board-item-card",
                response: response,
                options: ["--project-id", entry.ProjectId],
                pattern: CardAnswer
            );

        return answer is null ? (UNKNOWN, string.Empty) : Card(answer.TrimEnd('\n'));
    }

    // presence="${card%%$'\n'*}", and the option id after the first newline less one trailing newline
    private static (string Presence, string OptionId) Card(string card)
    {
        int newline = card.IndexOf('\n', StringComparison.Ordinal);

        if (newline < 0)
        {
            return (card, string.Empty);
        }

        string option = card[(newline + 1)..];

        return (card[..newline], option.Length > 0 && option[^1] == '\n' ? option[..^1] : option);
    }

    // The keys and option ids after the three heading lines, as IFS=$'\t' read -r took them; an empty key sets nothing
    private static void AddListed(string[] lines, List<(string Key, string OptionId)> entries)
    {
        for (int index = 3; index < lines.Length; ++index)
        {
            string line = lines[index];
            int tab = line.IndexOf('\t', StringComparison.Ordinal);

            if (tab > 0)
            {
                entries.Add((line[..tab], line[(tab + 1)..]));
            }
        }
    }

    private static IReadOnlyList<string> PageArguments(string query, IssueEntryRequest entry, string cursor)
    {
        List<string> arguments = ["api", "graphql", "-f", query, "-f", "p=" + entry.ProjectId];

        if (cursor.Length > 0)
        {
            arguments.AddRange(["-f", "cursor=" + cursor]);
        }

        return arguments;
    }

    // _discovery_tool_read: the tool's answer for the response on stdin (stderr /dev/null), its trailing newlines kept,
    // or null with a warning when it exits non-zero or the answer does not match the pattern
    private string? DiscoveryRead(
        IssuePathRequest request,
        string read,
        string response,
        IReadOnlyList<string> options,
        Regex pattern
    )
    {
        ChildOutput output = ChildProcess.ReadFromInputQuietly(
            path: Bytes(request.Command),
            arguments: Words([request.Command, "discovery", read, .. options]),
            environment: ProcessEnvironment.ReadOwn(),
            blockedSignals: 0,
            input: Bytes(response)
        );
        string prefix = request.Command + " discovery " + read;
        int status = Status(output);

        if (status != 0)
        {
            this.Warn(
                prefix + " could not read the response (exit " + status.ToString(CultureInfo.InvariantCulture) + ")"
            );

            return null;
        }

        string answer = Encoding
            .UTF8.GetString(output.Output.Span)
            .Replace(oldValue: "\0", newValue: string.Empty, comparisonType: StringComparison.Ordinal);

        if (!pattern.IsMatch(answer))
        {
            this.Warn(prefix + " printed an answer the shell cannot read");

            return null;
        }

        return answer;
    }

    [GeneratedRegex(
        pattern: "\\A(true|false)\n[^\n]*\n([^\n]+\n)*\\z",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex ApprovedAnswer { get; }

    [GeneratedRegex(
        pattern: "\\A(true|false)\n[^\n]*\n(empty|listed)\n([^\t\n]+\t[^\t\n]*\n)*\\z",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex ListingAnswer { get; }

    [GeneratedRegex(
        pattern: "\\A(present\n[^\n]*|absent\n|unknown\n)\n\\z",
        options: RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex CardAnswer { get; }
}
