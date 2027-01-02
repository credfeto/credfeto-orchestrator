using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// lib/workflow-board for the run's tick (slice 128 of 128 of #252): discover_or_create_workflow_project with the
// project cache on disk and in memory, the missing-board report, the status writes, the plan-approval and status
// listings, the item's own card and the PR's sync from its linked issues. The run-wide globals bash kept are State
// and the private caches here. Every GitHub call is a cfwf MCP server tool (slice 139 of 140): the board is found,
// made and written by name, so its Status "options" are the workflow states themselves, each named by itself, and the
// old board's conversion is gone (every board is on the built-in Status field)
public sealed partial class TickWorkflowBoard : ITickBoard
{
    // What the cache records as the Status field: the server writes the board's built-in Status field by name
    private const string STATUS_FIELD = "Status";

    // _WF_STATUS_ORDER (lib/globals): the ordinal of each Workflow status, earliest first
    private static readonly string[] StatusOrder =
    [
        "Not Started",
        "Planning",
        "Approved",
        "Development",
        "AI Simplify",
        "AI Review",
        "AI Security Review",
        "AI Coverage",
        "Human Review",
        "Complete",
    ];

    // _WF_CACHE's discovered boards, keyed by repository
    private readonly Dictionary<string, TickBoardCacheEntry> _discovered = [with(StringComparer.Ordinal)];

    // _WF_REPORTED_REPOS
    private readonly HashSet<string> _reported = [with(StringComparer.Ordinal)];

    // _WF_APPROVED_FETCHED and _WF_APPROVED_ITEMS
    private readonly HashSet<string> _approvedFetched = [with(StringComparer.Ordinal)];
    private readonly HashSet<string> _approved = [with(StringComparer.Ordinal)];

    private readonly TickSettings _settings;
    private readonly ITickBoardTools _tools;

    public TickWorkflowBoard(ITickBoardTools tools, TickSettings settings)
    {
        this._tools = tools;
        this._settings = settings;
    }

    public TickBoardState State { get; } = new();

    public async ValueTask DiscoverAsync(TickRepository repository, CancellationToken cancellationToken)
    {
        string repoFull = repository.RepoFull;

        // The live board belongs to the repository last discovered
        if (StringComparer.Ordinal.Equals(x: this.State.CachedRepo, y: repoFull))
        {
            return;
        }

        if (this._discovered.TryGetValue(key: repoFull, value: out TickBoardCacheEntry? known))
        {
            this.Apply(entry: known, repoFull: repoFull);

            return;
        }

        TickBoardCacheEntry? cached = await this.LoadCacheAsync(
            repository: repository,
            cancellationToken: cancellationToken
        );

        if (cached is not null)
        {
            this._discovered[repoFull] = cached;
            this.Apply(entry: cached, repoFull: repoFull);

            return;
        }

        this.Reset();
        this.DiscoverLive(repository);
    }

    // The discovery's live part: the project found or made, then its states taken
    private void DiscoverLive(TickRepository repository)
    {
        this.EnableProjects(repository);

        if (!this.FindProject(repository: repository, projectId: out string? projectId))
        {
            return;
        }

        if (projectId is null)
        {
            this._tools.Info(
                "Workflow project: no 'Workflow' project found for " + repository.RepoFull + " - creating one"
            );
            projectId = this.CreateProject(repository);

            if (projectId is null)
            {
                this._tools.Warn(
                    "Workflow project: creation failed for " + repository.RepoFull + " - status updates disabled"
                );
                this.State.CreationFailed = true;

                return;
            }
        }

        this.Ready(repository: repository, projectId: projectId);
    }

    // The board's states taken, cached in memory and on disk, and the board made the live one
    private void Ready(TickRepository repository, string projectId)
    {
        TickBoardCacheEntry entry = new(
            ProjectId: projectId,
            StatusFieldId: STATUS_FIELD,
            Options: [.. StatusOrder.Select(static name => new KeyValuePair<string, string>(key: name, value: name))]
        );
        this._discovered[repository.RepoFull] = entry;
        this.Apply(entry: entry, repoFull: repository.RepoFull);
        this.SaveCache(repository: repository, entry: entry);
        this._tools.Info("Workflow project ready for " + repository.RepoFull + ": " + entry.ProjectId);
    }

    private void Apply(TickBoardCacheEntry entry, string repoFull)
    {
        this.State.ProjectId = entry.ProjectId;
        this.State.StatusFieldId = entry.StatusFieldId;
        this.State.OptionIds.Clear();

        foreach ((string name, string id) in entry.Options)
        {
            this.State.OptionIds[name] = id;
        }

        this.State.CachedRepo = repoFull;
        this.State.CreationFailed = false;
    }

    private void Reset()
    {
        this.State.ProjectId = string.Empty;
        this.State.StatusFieldId = string.Empty;
        this.State.CreationFailed = false;
        this.State.CachedRepo = string.Empty;
        this.State.OptionIds.Clear();
    }

    // When Projects is disabled on the repository its projectsV2 is always empty, so it is enabled first
    private void EnableProjects(TickRepository repository)
    {
        SessionOutput enabled = this._tools.GitHub(
            arguments:
            [
                "repo",
                "view",
                repository.RepoFull,
                "--json",
                "hasProjectsEnabled",
                "--jq",
                ".hasProjectsEnabled",
            ],
            input: null
        );

        if (enabled.Status != 0 || !StringComparer.Ordinal.Equals(x: enabled.Trimmed, y: "false"))
        {
            return;
        }

        this._tools.Info("Workflow project: Projects disabled on " + repository.RepoFull + " - enabling");

        SessionOutput edited = this._tools.GitHub(
            arguments: ["repo", "edit", repository.RepoFull, "--enable-projects"],
            input: null
        );

        if (edited.Status != 0)
        {
            this._tools.Warn(
                "Workflow project: could not enable Projects on " + repository.RepoFull + " - discovery may fail"
            );
        }
    }

    // The id of the open project titled Workflow linked to the repository (null for none), the one the server writes;
    // false (warned) when the projects cannot be read or more than one such project is open, which disables the board
    // for the call rather than make another or write to the wrong one
    private bool FindProject(TickRepository repository, out string? projectId)
    {
        projectId = null;
        SessionOutput response = this._tools.GitHub(
            arguments: ["board", "projects", "--repo", repository.RepoFull],
            input: null
        );
        IReadOnlyList<string>? found = response.Status == 0 ? TickBoardJson.WorkflowProjects(response.Text) : null;

        if (found is null)
        {
            this.WarnProjectsFailed(repository: repository, errors: ErrorSummary(response.Errors));

            return false;
        }

        if (found.Count > 1)
        {
            string message =
                "Workflow project: more than one open 'Workflow' project is linked to "
                + repository.RepoFull
                + " - status updates disabled";
            this._tools.Warn(message);

            return false;
        }

        projectId = found.Count == 1 ? found[0] : null;

        return true;
    }

    private void WarnProjectsFailed(TickRepository repository, string errors)
    {
        if (AuthFailure.IsMatch(errors))
        {
            this._tools.Warn(
                "Workflow project: the projects read was refused for "
                    + repository.RepoFull
                    + " - check the GitHub token the host gives the workflow MCP server"
            );

            return;
        }

        this._tools.Warn(
            "Workflow project: the projects read failed for "
                + repository.RepoFull
                + (errors.Length > 0 ? " - " + errors : string.Empty)
                + " - status updates disabled"
        );
    }

    // load_project_cache: a TTL bash cannot evaluate is a miss without a read; a hit this cannot read is unknown
    private async ValueTask<TickBoardCacheEntry?> LoadCacheAsync(
        TickRepository repository,
        CancellationToken cancellationToken
    )
    {
        if (!this.TryTtl(out long ttl))
        {
            return null;
        }

        StateResult result = await this._tools.LoadProjectCacheAsync(
            sessionDirectory: repository.SessionBaseDir,
            repository: repository.RepoFull,
            cacheVersion: this._settings.ProjectCacheVersion,
            ttl: ttl,
            now: this._tools.Now(),
            cancellationToken: cancellationToken
        );

        if (result.Warning is not null)
        {
            this._tools.Warn(result.Warning);
        }

        if (result.ExitCode != StateQueries.Answered)
        {
            return null;
        }

        TickBoardCacheEntry? entry = TickBoardJson.CacheHit(Encoding.UTF8.GetString(result.Output.Span));

        if (entry is null)
        {
            this._tools.Warn("state project-cache answered a hit this cannot read; taking its answer as unknown");
        }

        return entry;
    }

    // save_project_cache: best-effort, a failure only warns
    private void SaveCache(TickRepository repository, TickBoardCacheEntry entry)
    {
        string path = ProjectCache.FilePath(repository.SessionBaseDir);

        try
        {
            byte[] content = ProjectCache.Content(
                repository: repository.RepoFull,
                projectId: entry.ProjectId,
                statusFieldId: entry.StatusFieldId,
                options: entry.Options,
                cacheVersion: this._settings.ProjectCacheVersion,
                cachedAt: this._tools.Now().ToString(CultureInfo.InvariantCulture)
            );

            if (
                this._tools.WriteFile(
                    directory: repository.SessionBaseDir,
                    path: path,
                    content: Encoding.UTF8.GetString(content)
                )
            )
            {
                return;
            }
        }
        catch (StateRefusedException)
        {
            // Written as a failure below
        }

        this._tools.Warn("Workflow project: failed to write disk cache " + path);
    }

    // invalidate_project_cache: the file deleted and the run's caches of the repository dropped
    private void InvalidateCache(TickRepository repository)
    {
        this._tools.RemoveFile(ProjectCache.FilePath(repository.SessionBaseDir));
        _ = this._discovered.Remove(repository.RepoFull);

        if (StringComparer.Ordinal.Equals(x: this.State.CachedRepo, y: repository.RepoFull))
        {
            this.State.CachedRepo = string.Empty;
            this.State.ProjectId = string.Empty;
            this.State.StatusFieldId = string.Empty;
            this.State.OptionIds.Clear();
        }
    }

    // PROJECT_CACHE_TTL as a plain number; anything else fails the age checks, as bash's (( )) did
    private bool TryTtl(out long ttl)
    {
        return BashArithmetic.TryValue(
            value: Encoding.ASCII.GetBytes(this._settings.ProjectCacheTtl.Trim()),
            result: out ttl
        );
    }
}
