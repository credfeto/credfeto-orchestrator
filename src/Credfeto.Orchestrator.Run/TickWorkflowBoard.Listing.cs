using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Discovery;

namespace Credfeto.Orchestrator.Run;

// The board's reads (slice 128 of 128 of #252): fetch_board_approved_items and issue_plan_approved,
// fetch_board_item_statuses, _wf_lookup_item_on_board, board_substatus_for_item and
// workflow_status_name_for_option_id, then sync_pr_workflow_status_from_linked_issues with _wf_status_ordinal
public sealed partial class TickWorkflowBoard
{
    private const string APPROVED = "Approved";

    private const string DEVELOPMENT = "Development";

    private const string UNKNOWN = "unknown";

    // board_substatus_for_item's answer when the board does not know the item's status
    private const string UNKNOWN_SUBSTATUS = "Unknown";

    private const string FETCHED = "1";

    private const string APPROVED_QUERY =
        "query=query($p:ID!,$cursor:String){node(id:$p){...on ProjectV2{items(first:100,after:$cursor){pageInfo{"
        + "endCursor hasNextPage}nodes{content{...on Issue{number repository{nameWithOwner}}}fieldValues(first:50){"
        + "nodes{...on ProjectV2ItemFieldSingleSelectValue{optionId}}}}}}}}";

    private const string LISTING_QUERY =
        "query=query($p:ID!,$cursor:String){node(id:$p){...on ProjectV2{items(first:100,after:$cursor){pageInfo{"
        + "endCursor hasNextPage}nodes{content{...on Issue{number repository{nameWithOwner}}...on PullRequest{number "
        + "repository{nameWithOwner}}}fieldValues(first:50){nodes{...on ProjectV2ItemFieldSingleSelectValue{optionId "
        + "field{...on ProjectV2SingleSelectField{name}}}}}}}}}}";

    private const string CARD_QUERY =
        "query=query($o:String!,$n:String!,$i:Int!){repository(owner:$o,name:$n){issueOrPullRequest(number:$i){...on "
        + "Issue{projectItems(first:50){nodes{project{id} fieldValueByName(name:\"Status\"){...on "
        + "ProjectV2ItemFieldSingleSelectValue{optionId}}}}}...on PullRequest{projectItems(first:50){nodes{project{id} "
        + "fieldValueByName(name:\"Status\"){...on ProjectV2ItemFieldSingleSelectValue{optionId}}}}}}}}";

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

        return this.Substatus(repository: repository, itemId: itemId) ?? UNKNOWN_SUBSTATUS;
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
        if (
            ordinal < 0
            && StringComparer.Ordinal.Equals(x: this.Card(repository: repository, itemId: pullRequest), y: UNKNOWN)
        )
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
    private string? Substatus(TickRepository repository, string itemId)
    {
        this.FetchItemStatuses(repository);
        string key = repository.RepoFull + "/" + itemId;

        if (!this.State.ItemStatusOptionId.TryGetValue(key: key, value: out string? optionId) || optionId.Length == 0)
        {
            if (this.State.ProjectId.Length == 0)
            {
                return null;
            }

            _ = this.Card(repository: repository, itemId: itemId);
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

        string cursor = string.Empty;

        while (true)
        {
            SessionOutput page = this._tools.GitHub(
                arguments: this.PageArguments(query: APPROVED_QUERY, cursor: cursor),
                input: null
            );

            if (page.Status != 0)
            {
                this._tools.Warn("fetch_board_approved_items: GraphQL request failed for " + repository.RepoFull);

                return;
            }

            string? answer = this.Answer(
                answer: BoardPages.ApprovedItems(page: page.Text, optionId: approvedId, problem: out string problem),
                problem: problem,
                read: "board-approved-items",
                pattern: ApprovedAnswer
            );

            if (answer is null)
            {
                return;
            }

            string[] lines = answer.TrimEnd('\n').Split('\n');

            for (int index = 2; index < lines.Length; ++index)
            {
                _ = this._approved.Add(lines[index]);
            }

            cursor = lines.Length > 1 ? lines[1] : string.Empty;

            if (!StringComparer.Ordinal.Equals(x: lines[0], y: "true") || cursor.Length == 0)
            {
                return;
            }
        }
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
        string cursor = string.Empty;

        while (true)
        {
            SessionOutput page = this._tools.GitHub(
                arguments: this.PageArguments(query: LISTING_QUERY, cursor: cursor),
                input: null
            );

            if (page.Status != 0)
            {
                this._tools.Warn("fetch_board_item_statuses: GraphQL request failed for " + repoFull);

                return;
            }

            string? answer = this.Answer(
                answer: BoardPages.ItemStatuses(page: page.Text, problem: out string problem),
                problem: problem,
                read: "board-item-statuses",
                pattern: ListingAnswer
            );

            if (answer is null)
            {
                return;
            }

            string[] lines = answer.TrimEnd('\n').Split('\n');
            bool more = StringComparer.Ordinal.Equals(x: lines[0], y: "true");
            this.AddListed(lines);

            if (StringComparer.Ordinal.Equals(x: lines[2], y: "empty") && (cursor.Length > 0 || more))
            {
                this._tools.Warn(
                    "fetch_board_item_statuses: board listing for "
                        + repoFull
                        + " returned an empty page - falling back to per-item reads for misses"
                );
            }

            cursor = lines[1];

            if (!more || cursor.Length == 0)
            {
                return;
            }
        }
    }

    private void AddListed(string[] lines)
    {
        for (int index = 3; index < lines.Length; ++index)
        {
            int tab = lines[index].IndexOf('\t', StringComparison.Ordinal);

            if (tab > 0)
            {
                this.State.ItemStatusOptionId[lines[index][..tab]] = lines[index][(tab + 1)..];
            }
        }
    }

    // _wf_lookup_item_on_board: the item's own card on this board, present, absent or unknown, read once per item
    private string Card(TickRepository repository, string itemId)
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

        (string presence, string optionId) = this.ReadCard(repository: repository, itemId: itemId);
        this.State.ItemBoardPresence[key] = presence;

        if (optionId.Length > 0)
        {
            this.State.ItemStatusOptionId[key] = optionId;
        }

        return presence;
    }

    private (string Presence, string OptionId) ReadCard(TickRepository repository, string itemId)
    {
        SessionOutput response = this._tools.GitHub(
            arguments:
            [
                "api",
                "graphql",
                "-f",
                CARD_QUERY,
                "-f",
                "o=" + repository.Owner,
                "-f",
                "n=" + repository.Repo,
                "-F",
                "i=" + itemId,
            ],
            input: null
        );

        if (response.Status != 0)
        {
            return (UNKNOWN, string.Empty);
        }

        string? card = this.Answer(
            answer: BoardPages.ItemCard(
                response: response.Text,
                projectId: this.State.ProjectId,
                problem: out string problem
            ),
            problem: problem,
            read: "board-item-card",
            pattern: CardAnswer
        );

        if (card is null)
        {
            return (UNKNOWN, string.Empty);
        }

        string[] lines = card.Split('\n');

        return (lines[0], lines.Length > 1 ? lines[1] : string.Empty);
    }

    private List<string> PageArguments(string query, string cursor)
    {
        List<string> arguments = ["api", "graphql", "-f", query, "-f", "p=" + this.State.ProjectId];

        if (cursor.Length > 0)
        {
            arguments.AddRange(["-f", "cursor=" + cursor]);
        }

        return arguments;
    }
}
