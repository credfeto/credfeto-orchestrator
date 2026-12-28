using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// oneshot main()'s loop over the work queue (slice 128 of 128 of #252), from the empty-queue check to the exit status:
// each item's gate, the skip_repos rules, the repository context, the board discovery, the Issue pivot or the pull
// request's path, the Work block and the session, then the no-work notice and the summary line. Returns the status
// main exited with: 0, or 1 after a pre-flight infra failure; a die throws TickDiedException
public sealed partial class TickLoop
{
    private const string ISSUE = "Issue";

    private const string PULL_REQUEST = "PullRequest";

    private const int FIELDS_PER_ITEM = 4;

    private readonly TickContext _context;
    private readonly TickParts _parts;
    private readonly List<string> _skipRepos = [];
    private readonly List<string> _statusLog = [];
    private bool _gatesWarned;
    private string _queueJson = "";

    public TickLoop(TickContext context, TickParts parts)
    {
        this._context = context;
        this._parts = parts;
    }

    // main's count_* counters, as the loop left them
    public TickCounters Counters { get; } = new();

    // The repositories marked as having active work (skip_repos), as the loop left them
    public IReadOnlyList<string> SkipRepos => this._skipRepos;

    private TickSettings Settings => this._context.Settings;

    private TickRunState Run => this._context.Run;

    private ITickLog Log => this._parts.Log;

    public async ValueTask<int> RunAsync(TickWorkList queue, CancellationToken cancellationToken)
    {
        this._queueJson = queue.ListJson;

        if (queue.Count == 0)
        {
            await this.Log.SuccessAsync(
                message: "No open work items found in priorities",
                cancellationToken: cancellationToken
            );
            await this._parts.Notices.NoWorkAsync(
                owner: this._context.Owner,
                counters: null,
                itemsJson: "[]",
                cancellationToken: cancellationToken
            );

            return 0;
        }

        await this.Log.InfoAsync(
            message: "Found " + Number(queue.Count) + " open work item(s) - scanning for actionable work...",
            cancellationToken: cancellationToken
        );

        for (int index = 0; index < queue.Count; ++index)
        {
            int? ended = await this.ItemAsync(queue: queue, index: index, cancellationToken: cancellationToken);

            if (ended is not null)
            {
                return ended.Value;
            }
        }

        return await this.NoWorkAsync(cancellationToken);
    }

    // The end of a loop that found no work: the notice, the summary line and the exit status
    private async ValueTask<int> NoWorkAsync(CancellationToken cancellationToken)
    {
        TickCounters counters = this.Counters;
        await this._parts.Notices.NoWorkAsync(
            owner: this._context.Owner,
            counters: counters,
            itemsJson: this._parts.Notices.SerializeItemStatusLog(this._statusLog),
            cancellationToken: cancellationToken
        );
        await this.Log.SuccessAsync(
            cancellationToken: cancellationToken,
            message: "No actionable work items found across all priorities (blocked: "
                + Number(counters.Blocked)
                + ", unchanged: "
                + Number(counters.Unchanged)
                + ", repo-active: "
                + Number(counters.ActiveRepo)
                + ", not-open: "
                + Number(counters.NotOpen)
                + ", errors: "
                + Number(counters.Error)
                + ", human-driven: "
                + Number(counters.HumanDriven)
                + ")"
        );

        if (counters.InfraFailure == 0)
        {
            return 0;
        }

        await this.Log.WarnAsync(
            cancellationToken: cancellationToken,
            message: Number(counters.InfraFailure)
                + " item(s) had an agent container fail before Claude started - exiting non-zero so the unit's"
                + " OnFailure= handler reports it"
        );

        return 1;
    }

    // One item: null to go on to the next, else the status main exits with
    private async ValueTask<int?> ItemAsync(TickWorkList queue, int index, CancellationToken cancellationToken)
    {
        int at = index * FIELDS_PER_ITEM;
        TickItem item = new(
            id: queue.ItemFields[at],
            type: queue.ItemFields[at + 1],
            repo: queue.ItemFields[at + 2],
            priority: queue.ItemFields[at + 3]
        );

        if (!await this.GateAsync(queue: queue, index: index, item: item, cancellationToken: cancellationToken))
        {
            return null;
        }

        item.RepoActiveBefore = this._skipRepos.Contains(item.Repo);

        if (StringComparer.Ordinal.Equals(x: item.Type, y: ISSUE) && item.RepoActiveBefore)
        {
            await this.Log.InfoAsync(
                message: "Skipping Issue #" + item.Id + " in " + item.Repo + " - repo already has active work",
                cancellationToken: cancellationToken
            );
            ++this.Counters.ActiveRepo;
            this.Record(item: item, reason: "repo already has active work");

            return null;
        }

        await this.Log.InfoAsync(
            message: "Checking "
                + item.Type
                + " #"
                + item.Id
                + " in "
                + item.Repo
                + " (priority "
                + item.Priority
                + ")...",
            cancellationToken: cancellationToken
        );

        return await this.WorkAsync(item: item, cancellationToken: cancellationToken);
    }

    // From the repository context to the session
    private async ValueTask<int?> WorkAsync(TickItem item, CancellationToken cancellationToken)
    {
        TickRepository repository = this.SetRepoContext(item.Repo);
        item.Repository = repository;
        await this._parts.Board.DiscoverAsync(repository: repository, cancellationToken: cancellationToken);

        if (this._parts.Board.State.ConversionFailed)
        {
            await this.Log.InfoAsync(
                message: "Skipping "
                    + item.Type
                    + " #"
                    + item.Id
                    + " in "
                    + item.Repo
                    + " - its Workflow board could not be converted",
                cancellationToken: cancellationToken
            );
            ++this.Counters.Error;
            this.Record(item: item, reason: "Workflow board conversion failed - skipping the repository");

            return null;
        }

        bool worked =
            await this.PathAsync(item: item, repository: repository, cancellationToken: cancellationToken)
            && await this.WorkBlockAsync(item: item, repository: repository, cancellationToken: cancellationToken);

        return worked
            ? await this.SessionAsync(item: item, repository: repository, cancellationToken: cancellationToken)
            : null;
    }

    // The Issue's pivot into its repository's bot pull request, else the Issue's own path; or a pull request's path
    private async ValueTask<bool> PathAsync(
        TickItem item,
        TickRepository repository,
        CancellationToken cancellationToken
    )
    {
        if (!StringComparer.Ordinal.Equals(x: item.Type, y: ISSUE))
        {
            return await this.PullRequestPathAsync(
                item: item,
                repository: repository,
                mode: "direct",
                plan: "false",
                cancellationToken: cancellationToken
            );
        }

        await this.DiscoverAsync(repository: repository, cancellationToken: cancellationToken);
        bool approved = await this._parts.Board.PlanApprovedAsync(
            repository: repository,
            itemRepo: item.Repo,
            itemId: item.Id,
            cancellationToken: cancellationToken
        );

        if (
            !await this.PullRequestPathAsync(
                item: item,
                repository: repository,
                mode: "pivot",
                plan: approved ? "true" : "false",
                cancellationToken: cancellationToken
            )
        )
        {
            return false;
        }

        if (item.OpenPr.Length == 0)
        {
            return await this.IssuePathAsync(item: item, repository: repository, cancellationToken: cancellationToken);
        }

        item.OriginalIssueId = item.Id;
        item.Id = item.OpenPr;
        item.Type = PULL_REQUEST;

        return true;
    }

    // discover_or_create_workflow_project, then report_missing_workflow_project when the board could not be made
    private async ValueTask DiscoverAsync(TickRepository repository, CancellationToken cancellationToken)
    {
        await this._parts.Board.DiscoverAsync(repository: repository, cancellationToken: cancellationToken);

        if (this._parts.Board.State.CreationFailed)
        {
            await this._parts.Board.ReportMissingAsync(repository: repository, cancellationToken: cancellationToken);
        }
    }

    // item_gate and main's case on it: true for an item the loop works
    private async ValueTask<bool> GateAsync(
        TickWorkList queue,
        int index,
        TickItem item,
        CancellationToken cancellationToken
    )
    {
        string gate = queue.Gates.Count > index ? queue.Gates[index] : "";

        bool gateLetThrough =
            StringComparer.Ordinal.Equals(x: gate, y: "ok")
            || StringComparer.Ordinal.Equals(x: gate, y: "skip-setting");

        if (!this._gatesWarned && gateLetThrough)
        {
            await this.WarnIgnoredSkipEntriesAsync(queue: queue, cancellationToken: cancellationToken);
        }

        string? warning = gate switch
        {
            "ok" => null,
            "skip-setting" => null,
            "bad-id" => "Non-numeric id from priorities API: " + item.Id + " - skipping this item",
            "bad-type" => "Unexpected itemType from priorities API: " + item.Type + " - skipping this item",
            "bad-repo" => "Malformed repository from priorities API: " + item.Repo + " - skipping this item",
            _ => $"Could not check {item.Type} #{item.Id} in {item.Repo} from the priorities API - skipping this item",
        };

        if (warning is not null)
        {
            await this.Log.WarnAsync(message: warning, cancellationToken: cancellationToken);
            ++this.Counters.Error;

            return false;
        }

        if (StringComparer.Ordinal.Equals(x: gate, y: "ok"))
        {
            return true;
        }

        await this.Log.InfoAsync(
            message: $"Skipping {item.Type} #{item.Id} in {item.Repo} - repository listed in ORCHESTRATOR_SKIP_REPOS",
            cancellationToken: cancellationToken
        );
        this.Record(item: item, reason: "repository listed in ORCHESTRATOR_SKIP_REPOS");

        return false;
    }

    // The ORCHESTRATOR_SKIP_REPOS entries that are not owner/name, warned once a run
    private async ValueTask WarnIgnoredSkipEntriesAsync(TickWorkList queue, CancellationToken cancellationToken)
    {
        foreach (string entry in queue.Ignored)
        {
            await this.Log.WarnAsync(
                message: $"ORCHESTRATOR_SKIP_REPOS entry '{entry}' is not owner/name; ignoring it",
                cancellationToken: cancellationToken
            );
        }

        this._gatesWarned = true;
    }

    // set_repo_context (lib/git): the repository's directories, and the trusted-logins cache cleared
    public TickRepository SetRepoContext(string repoFull)
    {
        int first = repoFull.IndexOf('/', StringComparison.Ordinal);
        int last = repoFull.LastIndexOf('/', StringComparison.Ordinal);
        string owner = first < 0 ? repoFull : repoFull[..first];
        string repo = last < 0 ? repoFull : repoFull[(last + 1)..];
        string rules = this.Settings.Work + "/" + owner + "/" + repo + "/rules";
        string sessions = this.Settings.OrchestratorStateDir + "/" + owner + "/" + repo;
        this.Run.TrustedLoginsJson = "";

        return new(
            Owner: owner,
            Repo: repo,
            RepoFull: repoFull,
            RepoWorkDir: rules[..^"rules".Length] + "repo",
            RulesDir: rules,
            SessionBaseDir: sessions,
            ClaudeStateDir: sessions + "/claude",
            OrchestratorCacheDir: sessions + "/orchestrator-cache"
        );
    }

    // record_item_status for the item, appended to the no-work breakdown
    private void Record(TickItem item, string reason)
    {
        this.RecordAs(type: item.Type, id: item.Id, repo: item.Repo, reason: reason);
    }

    private void RecordAs(string type, string id, string repo, string reason)
    {
        this._statusLog.Add(
            this._parts.Notices.RecordItemStatus(itemType: type, itemId: id, itemRepo: repo, reason: reason)
        );
    }

    private void UnmarkRepo(string repo)
    {
        this._skipRepos.RemoveAll(entry => StringComparer.Ordinal.Equals(x: entry, y: repo));
    }

    // LC_ALL when set, else the category's own variable, else LANG (empty when none is set)
    private string Locale(string category)
    {
        string? all = this._context.Variable("LC_ALL");

        if (!string.IsNullOrEmpty(all))
        {
            return all;
        }

        string? specific = this._context.Variable(category);

        return string.IsNullOrEmpty(specific) ? this._context.Variable("LANG") ?? "" : specific;
    }

    private string Ctype => this.Locale("LC_CTYPE");

    private string Collate => this.Locale("LC_COLLATE");

    private static string Number(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }
}
