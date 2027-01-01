using System;
using System.Collections.Generic;
using System.Text.Unicode;

namespace Credfeto.Orchestrator.Run;

// board_substatus_for_item (lib/workflow-board) for the notice's pull request, run inside bash's $(...), so nothing it
// finds is kept (slice 122 of ~128 of #252), read through the cfwf MCP server (slice 135 of 140): its
// discover_or_create_workflow_project does nothing, as bash asks only once this repository's project was discovered
// this tick; fetch_board_item_statuses lists the board's cards with the tool's github board-items read, unless the
// project is unset or the listing was fetched this tick; then, when neither the listing nor bash's cache gave the pull
// request an option id, _wf_lookup_item_on_board reads its own card with the tool's github board-item-status read,
// unless bash already knew its presence; a Status name maps to the id of the option with that name, and the name is
// the first option of _WF_OPTION_IDS, in bash's order, with that id, else "Unknown"
internal sealed class BlockedNoticeBoard
{
    private static readonly byte[] ListingWarning = "fetch_board_item_statuses: "u8.ToArray();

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

    // fetch_board_item_statuses: the option id of the pull request's card in the listing, null when it has none; a
    // warning when the read fails or prints what cannot be read; refuse for a NUL or text that is not UTF-8
    private (byte[]? Option, bool Refuse) Listing()
    {
        ChildOutput output = this.Read([
            "board-items"u8.ToArray(),
            "--repo"u8.ToArray(),
            this._run.Request.RepositoryFull,
        ]);

        if (Refused(output))
        {
            return (null, true);
        }

        if (output.Status != 0)
        {
            this._run.Hold([.. ListingWarning, .. "board read failed for "u8, .. this.Repository()]);

            return (null, false);
        }

        IReadOnlyList<(byte[] Kind, byte[] Key, byte[] Status)>? items = BoardToolAnswers.Items(output.Output.Span);

        if (items is null)
        {
            this._run.Hold([
                .. ListingWarning,
                .. "the board read for "u8,
                .. this.Repository(),
                .. " printed an answer that cannot be read"u8,
            ]);

            return (null, false);
        }

        byte[] key = this.Key();
        byte[]? found = null;

        foreach ((byte[] _, byte[] itemKey, byte[] name) in items)
        {
            if (itemKey.AsSpan().SequenceEqual(key))
            {
                found = BoardToolAnswers.OptionId(options: this._run.Plan.Options, name: name) ?? found;
            }
        }

        return (found, false);
    }

    // _wf_lookup_item_on_board's read of the card: its option id, null when it has none or could not be read
    private (byte[]? Option, bool Refuse) Card()
    {
        ChildOutput output = this.Read([
            "board-item-status"u8.ToArray(),
            "--repo"u8.ToArray(),
            this._run.Request.RepositoryFull,
            "--pr"u8.ToArray(),
            this._run.Request.Number,
        ]);

        if (Refused(output))
        {
            return (null, true);
        }

        if (output.Status != 0)
        {
            return (null, false);
        }

        (bool Present, byte[] Status)? card = BoardToolAnswers.Card(output.Output.Span);

        if (card is null)
        {
            this._run.Hold([
                .. "board-item-status: the card read for "u8,
                .. this.Repository(),
                .. " printed an answer that cannot be read"u8,
            ]);

            return (null, false);
        }

        return card.Value.Present && card.Value.Status.Length > 0
            ? (BoardToolAnswers.OptionId(options: this._run.Plan.Options, name: card.Value.Status), false)
            : (null, false);
    }

    // The tool's github read with these words, stdin /dev/null
    private ChildOutput Read(IReadOnlyList<ReadOnlyMemory<byte>> words)
    {
        return this._run.Tools.Capture(
            path: this._run.Plan.Command,
            arguments: [this._run.Request.Command, "github"u8.ToArray(), .. words],
            environment: this._run.Environment(this._run.Plan.Command)
        );
    }

    // A NUL or text that is not UTF-8 in what the read printed
    private static bool Refused(ChildOutput output)
    {
        ReadOnlySpan<byte> text = output.Output.Span;

        return BlockedNoticeRun.HasNul(text) || !Utf8.IsValid(text);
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
