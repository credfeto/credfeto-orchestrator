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

// update_workflow_status and _wf_set_item_field, report_missing_workflow_project, and the board-conversion-failed
// Discord notice (slice 128 of 128 of #252)
public sealed partial class TickWorkflowBoard
{
    private const string ADD_ITEM =
        "query=mutation($p:ID!,$c:ID!){addProjectV2ItemById(input:{projectId:$p,contentId:$c}){item{id}}}";

    private const string SET_FIELD =
        "query=mutation($p:ID!,$i:ID!,$f:ID!,$v:String!){updateProjectV2ItemFieldValue(input:{projectId:$p,"
        + "itemId:$i,fieldId:$f,value:{singleSelectOptionId:$v}}){projectV2Item{id}}}";

    private const string NOTICE_KEY = "board_conversion_failed";

    private const string SETUP_LABEL = "AI-Work";

    private const string SETUP_BODY_START =
        "The orchestrator could not obtain a usable \"Workflow\" GitHub Project for this repository, so workflow board"
        + " status updates are disabled for it.\n\nA bot account cannot create a project under a personal account,"
        + " so the project must be set up by the repository owner.\n\nFrom a checkout of"
        + " `credfeto/credfeto-orchestrator`, authenticated as the repository owner, run:\n\n```\n./create-project"
        + " --repo ";

    private const string SETUP_BODY_END =
        "\n```\n\nThe script is idempotent: it creates the \"Workflow\" project, sets up its built-in"
        + " \"Status\" field with the workflow states, links it to this repository, grants the orchestrator bot"
        + " (`dnyw4l3n13`) write access, and (on first creation only) seeds the board with all open issues and PRs."
        + " Re-running performs only whatever is still missing.";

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

    // A no-op without a board: the item added to the board (a no-op for one already on it), then its Status set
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

        string kind = StringComparer.Ordinal.Equals(x: itemType, y: "Issue") ? "issues" : "pulls";
        SessionOutput content = this._tools.GitHub(
            arguments: ["api", "repos/" + repository.RepoFull + "/" + kind + "/" + number],
            input: null
        );
        string? node = content.Status == 0 ? this.ResponseField(response: content.Text, field: "node-id") : null;

        if (node is null)
        {
            this._tools.Warn("Workflow: failed to get node ID for " + item + " - skipping board update");

            return;
        }

        string? itemId = this.AddItem(repository: repository, item: item, node: node);

        if (itemId is null)
        {
            return;
        }

        if (!this.SetItemField(itemId: itemId, fieldId: this.State.StatusFieldId, optionId: optionId))
        {
            this._tools.Warn("Workflow: failed to set status '" + statusName + "' for " + item);
        }

        this._tools.Info("Workflow: " + item + " added to board with status '" + statusName + "'");
    }

    // The board item's id, or null when adding it failed: the cached ids may name a project deleted and created again,
    // so the cache is dropped and the next discovery reads the board afresh
    private string? AddItem(TickRepository repository, string item, string node)
    {
        SessionOutput added = this._tools.GitHub(
            arguments: ["api", "graphql", "-f", ADD_ITEM, "-f", "p=" + this.State.ProjectId, "-f", "c=" + node],
            input: null
        );
        string? itemId = added.Status == 0 ? this.ResponseField(response: added.Text, field: "added-item-id") : null;

        if (itemId is not null)
        {
            return itemId;
        }

        this._tools.Warn(
            "Workflow: failed to add "
                + item
                + " to project"
                + Shown(ErrorSummary(added.Errors))
                + " - skipping board update"
        );
        this.InvalidateCache(repository);

        return null;
    }

    // _wf_set_item_field: whether gh accepted updateProjectV2ItemFieldValue
    private bool SetItemField(string itemId, string fieldId, string optionId)
    {
        return this._tools.GitHub(
                arguments:
                [
                    "api",
                    "graphql",
                    "-f",
                    SET_FIELD,
                    "-f",
                    "p=" + this.State.ProjectId,
                    "-f",
                    "i=" + itemId,
                    "-f",
                    "f=" + fieldId,
                    "-f",
                    "v=" + optionId,
                ],
                input: null
            ).Status == 0;
    }

    // _wf_gh_read's board-response-field: the field gh's --jq would print, its newline dropped; null (warned) when
    // the response cannot be read
    private string? ResponseField(string response, string field)
    {
        string? answer = this.Answer(
            answer: BoardWrites.ResponseField(response: response, field: field, problem: out string problem),
            problem: problem,
            read: "board-response-field",
            pattern: OneLine
        );

        return answer?.TrimEnd('\n');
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

        SessionOutput listed = this._tools.GitHub(
            arguments:
            [
                "issue",
                "list",
                "--state",
                "open",
                "--search",
                "repo:" + repoFull + " " + title + " in:title",
                "--limit",
                "100",
                "--json",
                "number,title",
            ],
            input: null
        );
        string? existing =
            listed.Status == 0
                ? this.Answer(
                    answer: BoardWrites.SetupIssueNumber(
                        issues: listed.Text,
                        title: title,
                        problem: out string problem
                    ),
                    problem: problem,
                    read: "board-setup-issue",
                    pattern: SetupIssueAnswer
                )
                : null;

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

    // notify_discord_board_conversion_failed: silent without DISCORD_WEBHOOK_URL, at most one an hour per repository,
    // the time recorded only when a webhook accepted it
    private void NotifyConversionFailed(string repoFull, string step)
    {
        string urls = this._settings.DiscordWebhook;

        if (urls.Length == 0)
        {
            return;
        }

        string stateFile =
            this._settings.OrchestratorStateDir + "/." + NOTICE_KEY + "_" + repoFull.Replace('/', '_') + ".state";
        long now = this._tools.Now();
        string? recorded = this._tools.ReadFile(stateFile);
        int newline = recorded?.IndexOf('\n', StringComparison.Ordinal) ?? -1;
        string firstLine = recorded ?? string.Empty;

        if (newline >= 0)
        {
            firstLine = firstLine[..newline];
        }
        NoticeDecision decision = NoticeDedup.Decide(
            isRegularFile: recorded is not null,
            firstLine: Encoding.UTF8.GetBytes(firstLine),
            now: now
        );

        if (decision != NoticeDecision.Send)
        {
            return;
        }

        string payload = JqFormatter.ToIndentedJson(
            DiscordPayloads.Build(
                new(
                    Kind: DiscordPayloadKind.BOARD_CONVERSION_FAILED,
                    Options: new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        [DiscordCommandParser.Title] = "Workflow Board Conversion Failed: " + repoFull,
                        [DiscordCommandParser.Step] = step,
                    }
                )
            )
        );

        if (this.Post(urls: urls, payload: payload))
        {
            _ = this._tools.WriteFile(
                directory: this._settings.OrchestratorStateDir,
                path: stateFile,
                content: now.ToString(CultureInfo.InvariantCulture) + "\n"
            );
        }
    }

    // _discord_post: every webhook in the list, a failed one warned about by its position, never its URL
    private bool Post(string urls, string payload)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> targets = WebhookPoster.Split(Encoding.UTF8.GetBytes(urls));
        int delivered = 0;

        for (int position = 1; position <= targets.Count; ++position)
        {
            string url = Encoding.UTF8.GetString(targets[position - 1].Span);

            if (this._tools.PostWebhook(url: url, payload: payload) == 0)
            {
                ++delivered;
            }
            else
            {
                this._tools.Warn(
                    targets.Count > 1
                        ? "Discord webhook notification failed (target "
                            + position.ToString(CultureInfo.InvariantCulture)
                            + " of "
                            + targets.Count.ToString(CultureInfo.InvariantCulture)
                            + ")"
                        : "Discord webhook notification failed"
                );
            }
        }

        return delivered > 0;
    }
}
