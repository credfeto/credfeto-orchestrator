using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// The Workflow-board reads of an Issue's entry (slice 127 of 128 of #252), as lib/workflow-board answered them for
// oneshot's Issue block: issue_plan_approved (is the Issue in the board listing's Approved items) and
// board_substatus_for_item (its option id from the listing, unless the shell fetched the listing already, then its own
// card for a miss, named from _WF_OPTION_IDS), with issue_plan_approved_or_later's ordinal on it. Unlike bash, a read
// that could not be told is null, never false: the entry skips the Issue rather than take its card as not approved.
// No board, no Approved option, an Issue with no card or a card whose option has no name are definite answers
public sealed class IssueBoardRead
{
    public const string Unknown = "Unknown";

    private const string APPROVED = "Approved";

    private const string UNKNOWN_PRESENCE = "unknown";

    // _WF_STATUS_ORDER (lib/globals): the ordinal of each Workflow status, earliest first
    private static readonly string[] StatusOrder =
    [
        "Not Started",
        "Planning",
        APPROVED,
        "Development",
        "AI Simplify",
        "AI Review",
        "AI Security Review",
        "AI Coverage",
        "Human Review",
        "Complete",
    ];

    private readonly IssueEntryRequest _entry;
    private readonly IIssuePathTools _tools;
    private bool _read;
    private string? _substatus;

    public IssueBoardRead(IIssuePathTools tools, IssueEntryRequest entry)
    {
        this._tools = tools;
        this._entry = entry;
    }

    // Whether the Issue is exactly Approved on the board, or null when the listing could not be read
    public bool? Approved()
    {
        string approvedId = this.OptionId(APPROVED);

        if (this._entry.ProjectId.Length == 0 || approvedId.Length == 0)
        {
            return false;
        }

        return this._tools.ApprovedOnBoard(entry: this._entry, optionId: approvedId);
    }

    // Whether the Issue's card is at or past Approved, or null when its status could not be read
    public bool? AtOrPastApproved()
    {
        string? substatus = this.Substatus();

        if (substatus is null)
        {
            return null;
        }

        int ordinal = Array.IndexOf(array: StatusOrder, value: substatus);

        return ordinal >= Array.IndexOf(array: StatusOrder, value: APPROVED);
    }

    // The card's status name, Unknown for none, or null when it could not be read; read once a run
    public string? Substatus()
    {
        if (!this._read)
        {
            this._substatus = this.ReadSubstatus();
            this._read = true;
        }

        return this._substatus;
    }

    private string? ReadSubstatus()
    {
        if (this._entry.ProjectId.Length == 0)
        {
            return Unknown;
        }

        string option = this._entry.ListingFetched ? this._entry.CachedOptionId : this.Listed();

        if (option.Length > 0)
        {
            return this.NameOf(option);
        }

        string presence = this._entry.CachedPresence;

        if (presence.Length == 0)
        {
            (presence, option) = this._tools.BoardCard(this._entry);
        }

        return option.Length == 0 && StringComparer.Ordinal.Equals(x: presence, y: UNKNOWN_PRESENCE)
            ? null
            : this.NameOf(option);
    }

    // The option id the listing's last entry for the Issue set, else the shell's cached one
    private string Listed()
    {
        string key = this._entry.Path.Repository + "/" + this._entry.Path.Number;
        string found = this._entry.CachedOptionId;

        foreach ((string entryKey, string optionId) in this._tools.BoardListing(this._entry))
        {
            if (StringComparer.Ordinal.Equals(x: entryKey, y: key))
            {
                found = optionId;
            }
        }

        return found;
    }

    // workflow_status_name_for_option_id: the first name, in the shell's order, with that id
    private string NameOf(string option)
    {
        if (option.Length == 0)
        {
            return Unknown;
        }

        foreach ((string name, string id) in this._entry.Options)
        {
            if (StringComparer.Ordinal.Equals(x: id, y: option))
            {
                return name.Length > 0 ? name : Unknown;
            }
        }

        return Unknown;
    }

    // ${_WF_OPTION_IDS[name]}: the id of that name, empty for none
    private string OptionId(string name)
    {
        IReadOnlyList<(string Name, string Id)> options = this._entry.Options;
        string id = string.Empty;

        foreach ((string optionName, string optionId) in options)
        {
            if (StringComparer.Ordinal.Equals(x: optionName, y: name))
            {
                id = optionId;
            }
        }

        return id;
    }
}
