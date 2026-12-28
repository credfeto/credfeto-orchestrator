using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// lib/workflow-board for the run's tick (slice 128 of 128 of #252): discover_or_create_workflow_project with the
// project cache on disk and in memory, the old board's conversion (lib/project-status), the missing-board report, the
// status writes, the plan-approval and status listings, the item's own card and the PR's sync from its linked
// issues. The run-wide globals bash kept are State and the private caches here; every gh call goes through the tools
// and every response is read in process by the readers the tool's discovery command answered with
public sealed partial class TickWorkflowBoard : ITickBoard
{
    private const string WORKFLOW_TITLE = "Workflow";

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

    // _WF_CACHE's conversion_failed entries
    private readonly HashSet<string> _conversionFailed = [with(StringComparer.Ordinal)];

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

        // The live board belongs to the repository last discovered; the conversion failure is per call
        if (StringComparer.Ordinal.Equals(x: this.State.CachedRepo, y: repoFull))
        {
            this.State.ConversionFailed = false;

            return;
        }

        if (this._discovered.TryGetValue(key: repoFull, value: out TickBoardCacheEntry? known))
        {
            this.Apply(entry: known, repoFull: repoFull);

            return;
        }

        // A conversion that failed this run, or within PROJECT_CACHE_TTL on an earlier one, is not retried
        if (this._conversionFailed.Contains(repoFull) || this.ConversionFailedRecently(repository))
        {
            _ = this._conversionFailed.Add(repoFull);
            this.State.CachedRepo = string.Empty;
            this.State.ProjectId = string.Empty;
            this.State.ConversionFailed = true;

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
        await this.DiscoverLiveAsync(repository: repository, cancellationToken: cancellationToken);
    }

    // The discovery's live part: the project found or created, converted when it is not yet, its Status options read
    private async ValueTask DiscoverLiveAsync(TickRepository repository, CancellationToken cancellationToken)
    {
        this.EnableProjects(repository);

        if (!this.FindProject(repository: repository, project: out string? project))
        {
            return;
        }

        if (project is null)
        {
            this._tools.Info(
                "Workflow project: no 'Workflow' project found for " + repository.RepoFull + " - creating one"
            );
            project = this.CreateProject(repository);

            if (project is null)
            {
                this._tools.Warn(
                    "Workflow project: creation failed for " + repository.RepoFull + " - status updates disabled"
                );
                this.State.CreationFailed = true;

                return;
            }
        }

        string projectId = TickBoardJson.ProjectId(project);

        if (projectId.Length == 0)
        {
            this._tools.Warn("Workflow project: could not read project ID - status updates disabled");

            return;
        }

        this.State.ProjectId = projectId;
        string? statusNode = await this.StatusNodeAsync(
            repository: repository,
            project: project,
            cancellationToken: cancellationToken
        );

        if (statusNode is not null)
        {
            this.Ready(repository: repository, statusNode: statusNode);
        }
    }

    // The board's Status field once it carries the workflow states, converting it first when it does not; null, with
    // ProjectId emptied, when the board cannot be read or the conversion failed
    private async ValueTask<string?> StatusNodeAsync(
        TickRepository repository,
        string project,
        CancellationToken cancellationToken
    )
    {
        string repoFull = repository.RepoFull;
        string? board = this.StatusRead(field: "board-shape", pattern: JsonLine, input: project);

        if (board is null)
        {
            return this.Unusable(
                "Workflow project: could not read the board of " + repoFull + " - status updates disabled this tick"
            );
        }

        bool? converted = this.Converted(board);

        if (converted is null)
        {
            return this.Unusable(
                "Workflow project: could not tell whether the board of "
                    + repoFull
                    + " is converted - status updates disabled this tick"
            );
        }

        if (converted.Value)
        {
            return this.StatusRead(field: "status-node", pattern: JsonLineOrNull, input: board) ?? string.Empty;
        }

        this._tools.Info("Workflow project: converting the Status field of " + repoFull + " to the workflow states");

        // A discovered board is handed over so the conversion does not read it again; a project just created has no
        // fields in its JSON, so the conversion reads it itself
        string statusId = this.StatusRead(field: "status-id", pattern: TextLineOrNothing, input: board) ?? string.Empty;
        string knownBoard = statusId.Length == 0 ? string.Empty : board;
        ConversionOutcome outcome = await this.ConvertAsync(
            projectId: this.State.ProjectId,
            project: knownBoard,
            cancellationToken: cancellationToken
        );

        if (outcome.Field is null)
        {
            this.ConversionFailed(repository: repository, step: outcome.FailedStep);

            return null;
        }

        this._tools.RemoveFile(ConversionFailureFile(repository));

        return outcome.Field;
    }

    private string? Unusable(string message)
    {
        this._tools.Warn(message);
        this.State.ProjectId = string.Empty;

        return null;
    }

    private void ConversionFailed(TickRepository repository, string step)
    {
        string named = step.Length == 0 ? "an unknown step" : step;
        this._tools.Warn(
            "Workflow project: converting " + repository.RepoFull + " failed at " + named + " - skipping the repository"
        );
        this.NotifyConversionFailed(repoFull: repository.RepoFull, step: named);
        this.RecordConversionFailure(repository);
        _ = this._conversionFailed.Add(repository.RepoFull);
        this.State.ConversionFailed = true;
        this.State.ProjectId = string.Empty;
    }

    // The Status field's id and options taken, cached in memory and on disk, and the board made the live one
    private void Ready(TickRepository repository, string statusNode)
    {
        string fieldId = this.StatusRead(field: "id", pattern: TextLineOrNothing, input: statusNode) ?? string.Empty;

        if (fieldId.Length == 0)
        {
            _ = this.Unusable(
                "Workflow project: Status field not found in project "
                    + this.State.ProjectId
                    + " - status updates disabled"
            );

            return;
        }

        TickBoardCacheEntry entry = new(
            ProjectId: this.State.ProjectId,
            StatusFieldId: fieldId,
            Options: TickBoardJson.Options(statusNode)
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
        this.State.ConversionFailed = false;
    }

    private void Reset()
    {
        this.State.ProjectId = string.Empty;
        this.State.StatusFieldId = string.Empty;
        this.State.CreationFailed = false;
        this.State.ConversionFailed = false;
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

    // The repository's first project titled Workflow, read page by page; false (warned) when a page cannot be read,
    // which disables the board for the call rather than create a second project
    private bool FindProject(TickRepository repository, out string? project)
    {
        project = null;
        string cursor = string.Empty;

        while (true)
        {
            List<string> arguments =
            [
                "api",
                "graphql",
                "-f",
                "query=" + PROJECTS_QUERY,
                "-f",
                "owner=" + repository.Owner,
                "-f",
                "repo=" + repository.Repo,
            ];

            if (cursor.Length > 0)
            {
                arguments.AddRange(["-f", "cursor=" + cursor]);
            }

            SessionOutput response = this._tools.GitHub(arguments: arguments, input: null);
            TickBoardProjectsPage? page = response.Status == 0 ? TickBoardJson.ProjectsPage(response.Text) : null;

            if (page is null)
            {
                this.WarnProjectsFailed(repository: repository, errors: ErrorSummary(response.Errors));

                return false;
            }

            if (page.Project is not null || !page.HasNextPage || page.EndCursor.Length == 0)
            {
                project = page.Project;

                return true;
            }

            cursor = page.EndCursor;
        }
    }

    private void WarnProjectsFailed(TickRepository repository, string errors)
    {
        if (AuthFailure.IsMatch(errors))
        {
            this._tools.Warn(
                "Workflow project: GraphQL auth failed for "
                    + repository.RepoFull
                    + " - run 'gh auth refresh -s project' on the host to enable Projects API access"
            );

            return;
        }

        this._tools.Warn(
            "Workflow project: GraphQL query failed for "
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

    // _wf_conversion_failure_file
    private static string ConversionFailureFile(TickRepository repository)
    {
        return repository.SessionBaseDir + "/board-conversion-failed";
    }

    private void RecordConversionFailure(TickRepository repository)
    {
        if (
            !this._tools.WriteFile(
                directory: repository.SessionBaseDir,
                path: ConversionFailureFile(repository),
                content: this._tools.Now().ToString(CultureInfo.InvariantCulture) + "\n"
            )
        )
        {
            this._tools.Warn("Workflow project: failed to record the conversion failure for " + repository.RepoFull);
        }
    }

    // _wf_conversion_failed_recently: the marker's time within PROJECT_CACHE_TTL of now
    private bool ConversionFailedRecently(TickRepository repository)
    {
        string? marker = this._tools.ReadFile(ConversionFailureFile(repository));

        if (marker is null)
        {
            return false;
        }

        int newline = marker.IndexOf('\n', StringComparison.Ordinal);
        string failedAt = (newline < 0 ? marker : marker[..newline]).Trim(' ', '\t');

        return failedAt.Length > 0
            && BashArithmetic.TryValue(value: Encoding.ASCII.GetBytes(failedAt), result: out long at)
            && this.TryTtl(out long ttl)
            && this._tools.Now() - at <= ttl;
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
