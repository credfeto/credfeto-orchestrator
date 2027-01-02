using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Discord;
using Credfeto.Orchestrator.Discovery;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Run;

// update_workflow_status and _wf_set_item_field, and report_missing_workflow_project (slice 128 of 128 of #252),
// through the cfwf MCP server (slice 139 of 140): workflow_item_add, workflow_status_set by the state's name, the open
// setup issue found by its title alone and a new one filed as an automation tracker
public sealed partial class TickWorkflowBoard
{
    private const string SETUP_LABEL = "AI-Work";

    // The setup issue's title before slice 139 of 140: the server files an issue only under a "prefix: text" title
    private const string LEGACY_SETUP_TITLE = "Workflow project setup required";

    private const string SETUP_BODY_START =
        "The orchestrator could not obtain a usable \"Workflow\" GitHub Project for this repository, so workflow board"
        + " status updates are disabled for it.\n\nThe workflow MCP server creates the board with its board token"
        + " the first time an item of ";

    private const string SETUP_BODY_END =
        " is added to the board, for example when an agent sets an item's workflow status. It sets up the built-in"
        + " \"Status\" field with the workflow states and links the project to this repository. If this issue stays"
        + " open, check that the workflow MCP server's board token can create and link projects for the owner; the"
        + " board is picked up on the next tick once it exists.";

    public ValueTask UpdateStatusAsync(
        TickRepository repository,
        string itemType,
        string number,
        string statusName,
        CancellationToken cancellationToken
    )
    {
        this.WriteStatus(repository: repository, itemType: itemType, number: number, statusName: statusName);

        return ValueTask.CompletedTask;
    }

    public ValueTask ReportMissingAsync(TickRepository repository, CancellationToken cancellationToken)
    {
        this.FileMissingReport(repository);

        return ValueTask.CompletedTask;
    }

    // A no-op without a board: the item added to the board (a no-op for one already on it), then its Status set by
    // the state's name. The board holds the workflow states, so a name outside them is never written
    private void WriteStatus(TickRepository repository, string itemType, string number, string statusName)
    {
        if (this.State.ProjectId.Length == 0)
        {
            return;
        }

        string item = itemType + " #" + number;
        this._tools.Info("Workflow: adding " + item + " to board with status '" + statusName + "'");

        if (!this.State.OptionIds.TryGetValue(key: statusName, value: out string? optionId) || optionId.Length == 0)
        {
            this._tools.Warn("Workflow: unknown status '" + statusName + "' - skipping update for " + item);

            return;
        }

        string kind = StringComparer.Ordinal.Equals(x: itemType, y: ISSUE) ? "--issue" : "--pr";

        if (!this.AddItem(repository: repository, item: item, kind: kind, number: number))
        {
            return;
        }

        SessionOutput set = this._tools.GitHub(
            arguments: ["board", "set", "--repo", repository.RepoFull, kind, number, "--status", statusName],
            input: null
        );

        if (set.Status != 0)
        {
            this._tools.Warn("Workflow: failed to set status '" + statusName + "' for " + item);
        }

        this._tools.Info("Workflow: " + item + " added to board with status '" + statusName + "'");
    }

    // Whether the item is on the board: when adding it failed the cached board may be one deleted and made again, so
    // the cache is dropped and the next discovery reads the board afresh
    private bool AddItem(TickRepository repository, string item, string kind, string number)
    {
        SessionOutput added = this._tools.GitHub(
            arguments: ["board", "add", "--repo", repository.RepoFull, kind, number],
            input: null
        );

        if (added.Status == 0 && OneLine.IsMatch(added.Text))
        {
            return true;
        }

        this._tools.Warn(
            "Workflow: failed to add "
                + item
                + " to project"
                + Shown(ErrorSummary(added.Errors))
                + " - skipping board update"
        );
        this.InvalidateCache(repository);

        return false;
    }

    // Files the setup issue once per repository per run, leaving an open one with the same title alone; a failed
    // check of the open issues files nothing, so a transient error never makes a duplicate
    private void FileMissingReport(TickRepository repository)
    {
        string repoFull = repository.RepoFull;
        string title = this._settings.WfSetupIssueTitle;

        if (this._reported.Contains(repoFull))
        {
            return;
        }

        // The search holds the words both titles share, so an open issue filed under the old title is found too
        SessionOutput listed = this._tools.GitHub(
            arguments:
            [
                "issue",
                "list",
                "--repo",
                repoFull,
                "--state",
                "open",
                "--search",
                LEGACY_SETUP_TITLE,
                "--limit",
                "100",
                "--json",
                "number,title",
            ],
            input: null
        );
        string? existing = listed.Status == 0 ? this.SetupIssue(issues: listed.Text, title: title) : null;

        if (existing is { Length: 0 } && !StringComparer.Ordinal.Equals(x: title, y: LEGACY_SETUP_TITLE))
        {
            existing = this.SetupIssue(issues: listed.Text, title: LEGACY_SETUP_TITLE);
        }

        if (existing is null)
        {
            return;
        }

        if (existing.Length > 0)
        {
            _ = this._reported.Add(repoFull);

            return;
        }

        this.FileSetupIssue(repoFull: repoFull, title: title);
    }

    // The open issue's number with exactly that title, empty for none, null (warned) when the list cannot be read
    private string? SetupIssue(string issues, string title)
    {
        string? number = BoardWrites.SetupIssueNumber(issues: issues, title: title, problem: out string problem);

        return this.Answer(answer: number, problem: problem, read: "board-setup-issue", pattern: SetupIssueAnswer);
    }

    private void FileSetupIssue(string repoFull, string title)
    {
        string body = SETUP_BODY_START + repoFull + SETUP_BODY_END;
        SessionOutput created = this._tools.GitHub(
            arguments:
            [
                "issue",
                "create",
                "--repo",
                repoFull,
                "--title",
                title,
                "--label",
                SETUP_LABEL,
                "--body",
                body,
            ],
            input: null
        );

        if (created.Status == 0)
        {
            _ = this._reported.Add(repoFull);
        }
        else
        {
            this._tools.Warn("Failed to create Workflow-project setup issue for " + repoFull);
        }
    }
}
