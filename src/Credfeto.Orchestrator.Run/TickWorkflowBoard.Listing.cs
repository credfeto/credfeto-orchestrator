using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Discovery;

namespace Credfeto.Orchestrator.Run;

// The board's reads (slice 128 of 128 of #252): fetch_board_approved_items and issue_plan_approved,
// fetch_board_item_statuses, _wf_lookup_item_on_board, board_substatus_for_item and
// workflow_status_name_for_option_id, then sync_pr_workflow_status_from_linked_issues with _wf_status_ordinal.
// The listing and the item's own card are read through the cfwf MCP server (slice 135 of 140): the tool's github
// board-items and board-item-status reads, whose Status names map back to the board's option ids
public sealed partial class TickWorkflowBoard
{
    private const string APPROVED = "Approved";

    private const string DEVELOPMENT = "Development";

    private const string UNKNOWN = "unknown";

    // board_substatus_for_item's answer when the board does not know the item's status
    private const string UNKNOWN_SUBSTATUS = "Unknown";

    private const string FETCHED = "1";

    private const string ISSUE = "Issue";

    private const string PULL_REQUEST = "PullRequest";

    private const string PRESENT = "present";

    private const string ABSENT = "absent";

    public ValueTask<bool> PlanApprovedAsync(
        TickRepository repository,
        string itemRepo,
        string itemId,
        CancellationToken cancellationToken
    )
    {
        // As issue_plan_approved: the caller discovered the board just before asking, so it is not discovered again
        // here (a board that cannot be found costs no extra query); a board left from another repository is never read
        if (!StringComparer.Ordinal.Equals(x: this.State.CachedRepo, y: repository.RepoFull))
        {
            return ValueTask.FromResult(false);
        }

        this.FetchApproved(repository);

        return ValueTask.FromResult(this._approved.Contains(itemRepo + "/" + itemId));
    }

    public async ValueTask<string> SubstatusAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        CancellationToken cancellationToken
    )
    {
        await this.DiscoverAsync(repository: repository, cancellationToken: cancellationToken);

        return this.ReadSubstatus(repository: repository, itemType: itemType, itemId: itemId) ?? UNKNOWN_SUBSTATUS;
    }

    public async ValueTask SyncPullRequestFromLinkedIssuesAsync(
        TickRepository repository,
        string pullRequest,
        bool firstTouch,
        CancellationToken cancellationToken
    )
    {
        if (this.State.ProjectId.Length == 0)
        {
            return;
        }

        IReadOnlyList<string>? issues = this.ClosingIssues(repository: repository, pullRequest: pullRequest);

        if (issues is null)
        {
            this._tools.Warn(
                "Could not read the issues PR #"
                    + pullRequest
                    + " in "
                    + repository.RepoFull
                    + " closes - leaving its board status until the next tick"
            );

            return;
        }

        if (issues.Count == 0)
        {
            if (firstTouch)
            {
                this.WriteStatus(
                    repository: repository,
                    itemType: "PullRequest",
                    number: pullRequest,
                    statusName: "Not Started"
                );
            }

            return;
        }

        int best = Array.IndexOf(array: StatusOrder, value: DEVELOPMENT);

        foreach (string issue in issues)
        {
            string? name = await this.SubstatusAsync(
                repository: repository,
                itemType: "Issue",
                itemId: issue,
                cancellationToken: cancellationToken
            );
            best = Math.Max(val1: best, val2: Ordinal(name));
        }

        string own = await this.SubstatusAsync(
            repository: repository,
            itemType: "PullRequest",
            itemId: pullRequest,
            cancellationToken: cancellationToken
        );
        this.RaisePullRequest(repository: repository, pullRequest: pullRequest, ordinal: Ordinal(own), best: best);
    }

    // Forward only: a PR with no known status is raised only when its own card was read (absent, or present with no
    // status), since an unreadable card may be further along
    private void RaisePullRequest(TickRepository repository, string pullRequest, int ordinal, int best)
    {
        if (ordinal < 0 && this.CardUnreadable(repository: repository, pullRequest: pullRequest))
        {
            this._tools.Info(
                "Workflow: could not read PullRequest #"
                    + pullRequest
                    + "'s card - leaving its board status unchanged this tick"
            );

            return;
        }

        if (ordinal < 0 || best > ordinal)
        {
            this.WriteStatus(
                repository: repository,
                itemType: "PullRequest",
                number: pullRequest,
                statusName: StatusOrder[best]
            );
        }
    }

    // fetch_pr_closing_issue_numbers: the tool's read through the cfwf MCP server, one number a line; null when it
    // failed
    private IReadOnlyList<string>? ClosingIssues(TickRepository repository, string pullRequest)
    {
        SessionOutput read = this._tools.Tool([
            "github",
            "pr-closing-issues",
            "--repo",
            repository.RepoFull,
            "--pr",
            pullRequest,
        ]);

        if (read.Status != 0)
        {
            return null;
        }

        List<string> issues = [];

        foreach (string line in read.Trimmed.Split('\n'))
        {
            if (line.Length > 0)
            {
                issues.Add(line);
            }
        }

        return issues;
    }

    // _wf_status_ordinal: -1 for a blank or unknown name
    private static int Ordinal(string? name)
    {
        return string.IsNullOrEmpty(name) ? -1 : Array.IndexOf(array: StatusOrder, value: name);
    }

    // The item's status name from the listing, or its own card on a miss; null when neither names one
    private string? ReadSubstatus(TickRepository repository, string itemType, string itemId)
    {
        this.FetchItemStatuses(repository);
        string key = repository.RepoFull + "/" + itemId;

        if (!this.State.ItemStatusOptionId.TryGetValue(key: key, value: out string? optionId) || optionId.Length == 0)
        {
            if (this.State.ProjectId.Length == 0)
            {
                return null;
            }

            _ = this.Card(repository: repository, itemType: itemType, itemId: itemId);
            optionId = this.State.ItemStatusOptionId.GetValueOrDefault(key: key, defaultValue: string.Empty);
        }

        return this.OptionName(optionId);
    }

    // workflow_status_name_for_option_id: null for an empty or unknown id
    private string? OptionName(string optionId)
    {
        if (optionId.Length == 0)
        {
            return null;
        }

        foreach ((string name, string id) in this.State.OptionIds)
        {
            if (StringComparer.Ordinal.Equals(x: id, y: optionId))
            {
                return name;
            }
        }

        return null;
    }

    // fetch_board_approved_items: once per repository per run, the Issues whose card holds the Approved option
    private void FetchApproved(TickRepository repository)
    {
        if (this.State.ProjectId.Length == 0 || !this._approvedFetched.Add(repository.RepoFull))
        {
            return;
        }

        if (!this.State.OptionIds.TryGetValue(key: APPROVED, value: out string? approvedId) || approvedId.Length == 0)
        {
            return;
        }

        IReadOnlyList<string[]>? items = this.BoardItems(
            repository: repository,
            function: "fetch_board_approved_items"
        );

        foreach (string[] item in (items ?? []).Where(IsApprovedIssue))
        {
            _ = this._approved.Add(item[1]);
        }
    }

    private bool CardUnreadable(TickRepository repository, string pullRequest)
    {
        string presence = this.Card(repository: repository, itemType: PULL_REQUEST, itemId: pullRequest);

        return StringComparer.Ordinal.Equals(x: presence, y: UNKNOWN);
    }

    private static bool IsApprovedIssue(string[] item)
    {
        return StringComparer.Ordinal.Equals(x: item[0], y: ISSUE)
            && StringComparer.Ordinal.Equals(x: item[2], y: APPROVED);
    }

    // fetch_board_item_statuses: once per repository per run, every card's Status option id into State
    private void FetchItemStatuses(TickRepository repository)
    {
        string repoFull = repository.RepoFull;

        if (
            this.State.ProjectId.Length == 0
            || StringComparer.Ordinal.Equals(x: this.State.ItemStatusFetched.GetValueOrDefault(repoFull), y: FETCHED)
        )
        {
            return;
        }

        this.State.ItemStatusFetched[repoFull] = FETCHED;
        IReadOnlyList<string[]>? items = this.BoardItems(repository: repository, function: "fetch_board_item_statuses");

        foreach (string[] item in items ?? [])
        {
            // A Status the board's options do not name sets nothing, as an option id no name matches reads as none
            if (this.State.OptionIds.TryGetValue(key: item[2], value: out string? optionId))
            {
                this.State.ItemStatusOptionId[item[1]] = optionId;
            }
        }
    }

    // Every card the board-items read lists, as its kind, owner/repo/number key and Status name; null (warned) when
    // the read fails or prints what cannot be read
    private IReadOnlyList<string[]>? BoardItems(TickRepository repository, string function)
    {
        SessionOutput read = this._tools.Tool(["github", "board-items", "--repo", repository.RepoFull]);

        if (read.Status != 0)
        {
            this._tools.Warn($"{function}: board read failed for {repository.RepoFull}");

            return null;
        }

        string text = read.Text;

        if (!BoardItemsAnswer.IsMatch(text))
        {
            this._tools.Warn(
                $"{function}: the board read for {repository.RepoFull} printed an answer that cannot be read"
            );

            return null;
        }

        List<string[]> items = [];

        foreach (string line in text.Split('\n'))
        {
            if (line.Length > 0)
            {
                items.Add(line.Split('\t'));
            }
        }

        return items;
    }

    // _wf_lookup_item_on_board: the item's own card on this board, present, absent or unknown, read once per item
    private string Card(TickRepository repository, string itemType, string itemId)
    {
        string key = repository.RepoFull + "/" + itemId;

        if (this.State.ItemBoardPresence.TryGetValue(key: key, value: out string? known) && known.Length > 0)
        {
            return known;
        }

        if (this.State.ProjectId.Length == 0)
        {
            return UNKNOWN;
        }

        (string presence, string optionId) = this.ReadCard(repository: repository, itemType: itemType, itemId: itemId);
        this.State.ItemBoardPresence[key] = presence;

        if (optionId.Length > 0)
        {
            this.State.ItemStatusOptionId[key] = optionId;
        }

        return presence;
    }

    // The item's own card through the board-item-status read: present with the option id of its Status (none when it
    // has no Status or one the board's options do not name), absent, or unknown when it cannot be read
    private (string Presence, string OptionId) ReadCard(TickRepository repository, string itemType, string itemId)
    {
        (string presence, string status) = this.CardStatus(repository: repository, itemType: itemType, itemId: itemId);

        return StringComparer.Ordinal.Equals(x: presence, y: PRESENT)
            ? (PRESENT, this.State.OptionIds.GetValueOrDefault(key: status, defaultValue: string.Empty))
            : (presence, string.Empty);
    }

    // The board-item-status read: present with its Status name (empty when it has none), absent, or unknown when it
    // cannot be read
    private (string Presence, string Status) CardStatus(TickRepository repository, string itemType, string itemId)
    {
        SessionOutput read = this._tools.Tool([
            "github",
            "board-item-status",
            "--repo",
            repository.RepoFull,
            StringComparer.Ordinal.Equals(x: itemType, y: PULL_REQUEST) ? "--pr" : "--issue",
            itemId,
        ]);

        if (read.Status != 0)
        {
            return (UNKNOWN, string.Empty);
        }

        string text = read.Text;

        if (!CardStatusAnswer.IsMatch(text))
        {
            this._tools.Warn(
                $"board-item-status: the card read for {repository.RepoFull} printed an answer that cannot be read"
            );

            return (UNKNOWN, string.Empty);
        }

        string[] fields = text.TrimEnd('\n').Split('\t');

        if (!StringComparer.Ordinal.Equals(x: fields[0], y: PRESENT))
        {
            return (ABSENT, string.Empty);
        }

        return (PRESENT, fields[1]);
    }
}
