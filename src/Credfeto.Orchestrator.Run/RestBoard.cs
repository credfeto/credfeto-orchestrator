using System;
using System.Collections.Generic;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// The Workflow-board reads on the rest of the pull-request path for PullRequestRest (slice 124 of ~128 of #252), over
// the child shell's caches as RestState holds them: board_substatus_for_item inside a command substitution (whatever
// it fetches is lost with the subshell, so a later call reads again) and fetch_board_item_statuses run by the shell
// itself (what it fetches is kept and handed back). discover_or_create_workflow_project does nothing on this path:
// the child asks only once REPO_FULL's project was discovered this tick
internal static class RestBoard
{
    private static readonly byte[] Unknown = "Unknown"u8.ToArray();

    // $(board_substatus_for_item <number>): the listing (unless the project is unset or it was fetched), then the
    // card when neither gave an option id and the presence is not cached, then the option's name, or "Unknown"
    public static byte[] Substatus(RestRun run)
    {
        RestState state = run.State;
        bool board = !run.Request.ProjectId.IsEmpty;
        byte[] option = state.ItemOptionId;

        if (board && !state.ListingFetched)
        {
            option = Listed(entries: RestBoardListing.Read(run), key: Key(run)) ?? option;
        }

        if (option.Length == 0 && board && state.ItemPresence.Length == 0)
        {
            option = RestBoardCard.Option(run) ?? option;
        }

        return Name(run: run, option: option);
    }

    // fetch_board_item_statuses, run by the shell (not in $(...)): the listing kept, as bash keeps it, in RestState
    public static void FetchListing(RestRun run)
    {
        RestState state = run.State;

        if (run.Request.ProjectId.IsEmpty || state.ListingFetched)
        {
            return;
        }

        state.ListingFetched = true;
        IReadOnlyList<(byte[] Key, byte[] OptionId)> entries = RestBoardListing.Read(run);
        state.ListingEntries.AddRange(entries);
        state.ItemOptionId = Listed(entries: entries, key: Key(run)) ?? state.ItemOptionId;
    }

    // coarse_status_for_substatus <substatus>
    public static string CoarseStatus(ReadOnlySpan<byte> substatus)
    {
        string name = Encoding.UTF8.GetString(substatus);

        return name switch
        {
            "Not Started" or "Planning" => "To Do",
            "Approved"
            or "Development"
            or "AI Simplify"
            or "AI Review"
            or "AI Security Review"
            or "AI Coverage"
            or "Human Review" => "In Progress",
            "Complete" => "Done",
            _ => "Unknown",
        };
    }

    // priority_name_for_rank <rank>
    public static string PriorityName(ReadOnlySpan<byte> rank)
    {
        string text = Encoding.UTF8.GetString(rank);

        return text switch
        {
            "0" => "Default",
            "1" => "Low",
            "2" => "Medium",
            "3" => "High",
            "4" => "Urgent",
            "5" => "Security",
            _ => "Undefined",
        };
    }

    // "${REPO_FULL}/<number>", the caches' key
    public static byte[] Key(RestRun run)
    {
        return [.. run.Request.RepositoryFull.Span, (byte)'/', .. run.Request.Number.Span];
    }

    // The option id the last entry for key set, or null when none did
    private static byte[]? Listed(IReadOnlyList<(byte[] Key, byte[] OptionId)> entries, byte[] key)
    {
        byte[]? found = null;

        foreach ((byte[] entryKey, byte[] optionId) in entries)
        {
            if (entryKey.AsSpan().SequenceEqual(key))
            {
                found = optionId;
            }
        }

        return found;
    }

    // $(workflow_status_name_for_option_id <id>): the first name of _WF_OPTION_IDS, in bash's order, with that id;
    // "Unknown" for none (or an empty name)
    private static byte[] Name(RestRun run, byte[] option)
    {
        if (option.Length == 0)
        {
            return Unknown;
        }

        foreach ((byte[] name, byte[] id) in run.Options)
        {
            if (!id.AsSpan().SequenceEqual(option))
            {
                continue;
            }

            byte[] kept = CommandSubstitution.Text(name);

            return kept.Length > 0 ? kept : Unknown;
        }

        return Unknown;
    }
}
