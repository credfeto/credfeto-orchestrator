using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// The entry's Workflow-board reads (slice 127 of 128 of #252), as lib/workflow-board's fetch_board_approved_items,
// fetch_board_item_statuses and _wf_lookup_item_on_board ran them, read through the cfwf MCP server (slice 135 of
// 140): the tool's github board-items read of the repository's board and its github board-item-status read of the
// Issue's own card, each Status name mapped to the id of the board's option with that name; a warning when a read
// fails or prints what cannot be read
public sealed partial class IssuePathTools
{
    private const string UNKNOWN = "unknown";

    private const string PRESENT = "present";

    private const string ABSENT = "absent";

    public bool? ApprovedOnBoard(IssueEntryRequest entry, string optionId)
    {
        IssuePathRequest request = entry.Path;
        IReadOnlyList<(byte[] Kind, byte[] Key, byte[] Status)>? items = this.BoardItems(
            request: request,
            function: "fetch_board_approved_items"
        );

        if (items is null)
        {
            return null;
        }

        string issue = request.Repository + "/" + request.Number;
        byte[] key = Bytes(issue);
        IReadOnlyList<(byte[] Name, byte[] Id)> options = OptionBytes(entry);
        byte[] approved = Bytes(optionId);

        return items.Any(item => IsApprovedIssue(item: item, key: key, options: options, approved: approved));
    }

    public IReadOnlyList<(string Key, string OptionId)> BoardListing(IssueEntryRequest entry)
    {
        List<(string Key, string OptionId)> entries = [];
        IReadOnlyList<(byte[] Kind, byte[] Key, byte[] Status)>? items = this.BoardItems(
            request: entry.Path,
            function: "fetch_board_item_statuses"
        );
        IReadOnlyList<(byte[] Name, byte[] Id)> options = OptionBytes(entry);

        foreach ((byte[] _, byte[] key, byte[] name) in items ?? [])
        {
            byte[]? optionId = BoardToolAnswers.OptionId(options: options, name: name);

            if (optionId is not null)
            {
                entries.Add((Encoding.UTF8.GetString(key), Encoding.UTF8.GetString(optionId)));
            }
        }

        return entries;
    }

    public (string Presence, string OptionId) BoardCard(IssueEntryRequest entry)
    {
        IssuePathRequest request = entry.Path;
        (int status, string text) = GitHubRead(
            request: request,
            arguments: ["board-item-status", "--repo", request.Repository, "--issue", request.Number]
        );

        if (status != 0)
        {
            return (UNKNOWN, string.Empty);
        }

        byte[] answer = Bytes(text);
        (bool Present, byte[] Status)? card = BoardToolAnswers.Card(answer);

        if (card is null)
        {
            string unreadable =
                "board-item-status: the card read for " + request.Repository + " printed an answer that cannot be read";
            this.Warn(unreadable);

            return (UNKNOWN, string.Empty);
        }

        if (!card.Value.Present)
        {
            return (ABSENT, string.Empty);
        }

        byte[]? optionId =
            card.Value.Status.Length == 0
                ? null
                : BoardToolAnswers.OptionId(options: OptionBytes(entry), name: card.Value.Status);

        return (PRESENT, optionId is null ? string.Empty : Encoding.UTF8.GetString(optionId));
    }

    // Every card the board-items read lists; null (warned) when the read fails or prints what cannot be read
    private IReadOnlyList<(byte[] Kind, byte[] Key, byte[] Status)>? BoardItems(
        IssuePathRequest request,
        string function
    )
    {
        (int status, string text) = GitHubRead(
            request: request,
            arguments: ["board-items", "--repo", request.Repository]
        );

        if (status != 0)
        {
            string failed = function + ": board read failed for " + request.Repository;
            this.Warn(failed);

            return null;
        }

        byte[] answer = Bytes(text);
        IReadOnlyList<(byte[] Kind, byte[] Key, byte[] Status)>? items = BoardToolAnswers.Items(answer);

        if (items is null)
        {
            string unreadable =
                function + ": the board read for " + request.Repository + " printed an answer that cannot be read";
            this.Warn(unreadable);
        }

        return items;
    }

    // The Issue's card (not a pull request's with the same number) with the Status whose option id is approved's
    private static bool IsApprovedIssue(
        (byte[] Kind, byte[] Key, byte[] Status) item,
        byte[] key,
        IReadOnlyList<(byte[] Name, byte[] Id)> options,
        byte[] approved
    )
    {
        if (!item.Kind.AsSpan().SequenceEqual("Issue"u8) || !item.Key.AsSpan().SequenceEqual(key))
        {
            return false;
        }

        byte[]? optionId = BoardToolAnswers.OptionId(options: options, name: item.Status);

        return optionId is not null && optionId.AsSpan().SequenceEqual(approved);
    }

    private static IReadOnlyList<(byte[] Name, byte[] Id)> OptionBytes(IssueEntryRequest entry)
    {
        return [.. entry.Options.Select(option => (Bytes(option.Name), Bytes(option.Id)))];
    }
}
