using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// lib/project-status's project_status_convert for the discovery (slice 128 of 128 of #252): the Status options made
// the ten workflow states, every item's Workflow Status value copied onto Status and read back until it shows, then
// the Workflow Status field and the "Pull request linked to issue" Default Workflow deleted. The first step that fails
// stops it with the step named, leaving the old field in place so no value is lost
public sealed partial class TickWorkflowBoard
{
    private const string LEGACY_FIELD = "Workflow Status";

    private const string REMOVED_WORKFLOW = "Pull request linked to issue";

    private const char UNIT_SEPARATOR = '\u001f';

    private const string ALREADY_DELETED = "Could not resolve to a node with the global id";

    // PROJECT_STATUS_READBACK_ATTEMPTS and PROJECT_STATUS_READBACK_DELAY_SECS' defaults
    private const int READBACK_ATTEMPTS = 20;

    private const int READBACK_DELAY_SECONDS = 15;

    private string _failedStep = string.Empty;

    // The Status field's JSON once the board carries the states, or null with the step that failed
    private async ValueTask<ConversionOutcome> ConvertAsync(
        string projectId,
        string project,
        CancellationToken cancellationToken
    )
    {
        this._failedStep = string.Empty;
        string? field = await this.ConvertStepsAsync(
            projectId: projectId,
            project: project,
            cancellationToken: cancellationToken
        );

        return new(Field: field, FailedStep: this._failedStep);
    }

    private async ValueTask<string?> ConvertStepsAsync(
        string projectId,
        string project,
        CancellationToken cancellationToken
    )
    {
        string? board = project.Length > 0 ? project : this.ReadProject(projectId);

        if (board is null)
        {
            return this.Fail(step: "reading the project", reason: "its fields and workflows could not be read");
        }

        string? status = this.StatusRead(field: "status", pattern: JsonLineOrNothing, input: board);

        if (status is null)
        {
            return this.Fail(step: "reading the Status field", reason: "the board could not be read");
        }

        if (status.Length == 0)
        {
            return this.Fail(step: "reading the Status field", reason: "the project has no built-in Status field");
        }

        bool? converted = this.Converted(board);

        if (converted is null)
        {
            return this.Fail(step: "reading whether the board is converted", reason: "the board could not be read");
        }

        if (converted.Value)
        {
            return status;
        }

        status = this.StatesOnStatus(status);

        if (status is null)
        {
            return null;
        }

        bool done = await this.RemoveLegacyAsync(
            projectId: projectId,
            board: board,
            status: status,
            cancellationToken: cancellationToken
        );

        return done && this.RemoveWorkflow(board) ? status : null;
    }

    // Step 1: the Status field with all ten states, renamed and added when it lacks any
    private string? StatesOnStatus(string status)
    {
        bool? hasAll = this.Truth(field: "has-all-states", input: status);

        if (hasAll is null)
        {
            return this.Fail(step: "reading the Status options", reason: "the Status field could not be read");
        }

        if (hasAll.Value)
        {
            return status;
        }

        this._tools.Info("Converting the built-in Status field to the workflow states...");

        return this.ConvertOptions(status)
            ?? this.Fail(step: "renaming and adding the Status options", reason: "see the message above");
    }

    // Step 2: the old field's values copied, then the field deleted
    private async ValueTask<bool> RemoveLegacyAsync(
        string projectId,
        string board,
        string status,
        CancellationToken cancellationToken
    )
    {
        string? legacy = this.StatusRead(field: "legacy-id", pattern: TextLineOrNothing, input: board);

        if (legacy is null)
        {
            return this.Failed(step: "reading the Workflow Status field", reason: "the board could not be read");
        }

        if (legacy.Length == 0)
        {
            return true;
        }

        if (!await this.CopyValuesAsync(projectId: projectId, status: status, cancellationToken: cancellationToken))
        {
            return false;
        }

        if (!this.DeleteNode(this.Request(field: "delete-field-request", values: [legacy])))
        {
            return this.Failed(step: "deleting the Workflow Status field", reason: "deleteProjectV2Field was refused");
        }

        this._tools.Info("Deleted the \"" + LEGACY_FIELD + "\" field");

        return true;
    }

    // Step 3: the Default Workflow that would move a card back to Development deleted
    private bool RemoveWorkflow(string board)
    {
        string step = "deleting the \"" + REMOVED_WORKFLOW + "\" workflow";
        string? workflow = this.StatusRead(field: "removed-workflow-id", pattern: TextLineOrNothing, input: board);

        if (workflow is null)
        {
            return this.Failed(
                step: "reading the \"" + REMOVED_WORKFLOW + "\" workflow",
                reason: "the board could not be read"
            );
        }

        if (workflow.Length == 0)
        {
            return true;
        }

        if (!this.DeleteNode(this.Request(field: "delete-workflow-request", values: [workflow])))
        {
            return this.Failed(step: step, reason: "deleteProjectV2Workflow was refused");
        }

        this._tools.Info("Deleted the \"" + REMOVED_WORKFLOW + "\" Default Workflow");

        return true;
    }

    // _ps_fail: always null, so a caller can end with it
    private string? Fail(string step, string reason)
    {
        this._failedStep = step;
        this._tools.Warn("Workflow board conversion failed at " + step + ": " + reason);

        return null;
    }

    private bool Failed(string step, string reason)
    {
        _ = this.Fail(step: step, reason: reason);

        return false;
    }

    // _ps_read_project: the board shape of the project's own read
    private string? ReadProject(string projectId)
    {
        string? response = this.GraphQl(this.Request(field: "read-project-request", values: [projectId]));
        string? node = response is null
            ? null
            : this.ConversionRead(field: "project-node", pattern: JsonLineOrNull, input: response);

        return node is null ? null : this.StatusRead(field: "board-shape", pattern: JsonLine, input: node);
    }

    // _ps_convert_options: the updated Status field
    private string? ConvertOptions(string status)
    {
        string? fieldId = this.StatusRead(field: "id", pattern: TextLineOrNothing, input: status);

        if (string.IsNullOrEmpty(fieldId))
        {
            this._tools.Warn(
                fieldId is null
                    ? "could not read the id of the Status field"
                    : "the project has no built-in Status field"
            );

            return null;
        }

        string? options = this.ConversionRead(field: "options-input", pattern: JsonArrayLine, input: status);
        string? extra = options is null
            ? null
            : this.ConversionRead(field: "extra-option-names", pattern: OneLine, input: options);

        if (options is null || extra is null)
        {
            this._tools.Warn("could not build the Status option list");

            return null;
        }

        if (extra.Length > 0)
        {
            this._tools.Warn("Keeping Status options that are not workflow states: " + extra);
        }

        string? response = this.GraphQl(this.Request(field: "update-field-request", values: [fieldId, options]));
        string updated = response is null
            ? string.Empty
            : this.ConversionRead(field: "updated-field", pattern: JsonLineOrNothing, input: response) ?? string.Empty;

        if (updated.Length == 0)
        {
            this._tools.Warn(
                response is null ? "updateProjectV2Field was refused" : "updateProjectV2Field returned no field"
            );

            return null;
        }

        return updated;
    }

    // _ps_copy_values: each item set to its target, then read back until every item shows it
    private async ValueTask<bool> CopyValuesAsync(string projectId, string status, CancellationToken cancellationToken)
    {
        string? fieldId = this.ConversionRead(field: "raw-id", pattern: OneLine, input: status);

        if (fieldId is null)
        {
            return this.Failed(step: "reading the Status field", reason: "its id could not be read");
        }

        string? items = this.ReadItems(projectId);

        if (items is null)
        {
            return this.Failed(step: "reading the board's items", reason: "the items could not be listed");
        }

        string? writes = status.Contains('\n', StringComparison.Ordinal)
            ? null
            : this.ConversionRead(field: "item-writes", pattern: Lines, input: status + "\n" + items + "\n");

        if (writes is null)
        {
            return this.Failed(step: "reading the board's items", reason: "the items could not be parsed");
        }

        return this.WriteItems(projectId: projectId, fieldId: fieldId, writes: writes)
            && await this.ReadBackAsync(projectId: projectId, cancellationToken: cancellationToken);
    }

    private bool WriteItems(string projectId, string fieldId, string writes)
    {
        int copied = 0;

        foreach (string line in writes.Split('\n'))
        {
            string[] parts = line.Split(separator: UNIT_SEPARATOR, count: 3);
            string itemId = parts[0];

            if (itemId.Length == 0)
            {
                continue;
            }

            string optionId = parts.Length > 1 ? parts[1] : string.Empty;
            string name = parts.Length > 2 ? parts[2] : string.Empty;
            string step = "copying Workflow Status values";

            if (optionId.Length == 0)
            {
                return this.Failed(
                    step: step,
                    reason: "item " + itemId + " has \"" + name + "\", which is not a Status option"
                );
            }

            string? set = this.Request(field: "set-item-request", values: [projectId, itemId, fieldId, optionId]);

            if (this.GraphQl(set) is null)
            {
                return this.Failed(step: step, reason: "item " + itemId + " could not be set to \"" + name + "\"");
            }

            ++copied;
        }

        if (copied > 0)
        {
            this._tools.Info(
                "Set "
                    + copied.ToString(CultureInfo.InvariantCulture)
                    + " item(s) on Status: closed ones to Complete, open ones to their Workflow Status"
            );
        }

        return true;
    }

    // GitHub's reads lag its writes by seconds, so a difference counts only after the last read-back
    private async ValueTask<bool> ReadBackAsync(string projectId, CancellationToken cancellationToken)
    {
        const string step = "checking the copied values";

        int attempt = 1;

        while (true)
        {
            string? items = this.ReadItems(projectId);

            if (items is null)
            {
                return this.Failed(step: step, reason: "the items could not be listed again");
            }

            string? mismatches = this.ConversionRead(field: "mismatches", pattern: JsonArrayLine, input: items + "\n");

            if (mismatches is null)
            {
                return this.Failed(step: step, reason: "the items could not be compared");
            }

            if (StringComparer.Ordinal.Equals(x: mismatches, y: "[]"))
            {
                return true;
            }

            if (attempt >= READBACK_ATTEMPTS)
            {
                return this.Failed(
                    step: step,
                    reason: "Status does not show the expected value on items "
                        + mismatches
                        + " after "
                        + attempt.ToString(CultureInfo.InvariantCulture)
                        + " read(s)"
                );
            }

            await this._tools.PauseAsync(seconds: READBACK_DELAY_SECONDS, cancellationToken: cancellationToken);
            ++attempt;
        }
    }

    // _ps_read_items: every item's row, one a line, every page read; null when any page cannot be
    private string? ReadItems(string projectId)
    {
        StringBuilder rows = new();
        string cursor = string.Empty;

        while (true)
        {
            string? response = this.GraphQl(
                this.Request(field: "read-items-request", values: [projectId, cursor, LEGACY_FIELD])
            );
            string? page = response is null
                ? null
                : this.ConversionRead(field: "items-page", pattern: JsonLineOrNothing, input: response);
            string? listed = string.IsNullOrEmpty(page)
                ? null
                : this.ConversionRead(field: "item-rows", pattern: JsonLines, input: page);

            if (page is null || listed is null)
            {
                return null;
            }

            if (listed.Length > 0)
            {
                rows.Append(rows.Length > 0 ? "\n" : string.Empty).Append(listed);
            }

            string? next = this.NextCursor(page);

            if (next is null)
            {
                return null;
            }

            if (next.Length == 0)
            {
                return rows.ToString();
            }

            cursor = next;
        }
    }

    // The cursor of the page that follows, empty when none does, or null when the paging cannot be read
    private string? NextCursor(string page)
    {
        string? more = this.ConversionRead(field: "has-next-page", pattern: OneLine, input: page);

        if (more is null)
        {
            return null;
        }

        if (StringComparer.Ordinal.Equals(x: more, y: "false"))
        {
            return string.Empty;
        }

        if (!StringComparer.Ordinal.Equals(x: more, y: "true"))
        {
            this._tools.Warn("the item listing says \"" + more + "\" for whether another page follows");

            return null;
        }

        string? cursor = this.ConversionRead(field: "end-cursor", pattern: OneLine, input: page);

        if (cursor is null || cursor.Length == 0 || StringComparer.Ordinal.Equals(x: cursor, y: "null"))
        {
            this._tools.Warn("the item listing says another page follows but gives no cursor to read it by");

            return null;
        }

        return cursor;
    }

    // _ps_request: the request's body, or null when it cannot be built
    private string? Request(string field, IReadOnlyList<string> values)
    {
        if (values.Any(static value => value.Contains(UNIT_SEPARATOR, StringComparison.Ordinal)))
        {
            this._tools.Warn("a value of the " + field + " holds the unit separator, so the request cannot be built");

            return null;
        }

        return this.ConversionRead(
            field: field,
            pattern: JsonLine,
            input: string.Join(separator: UNIT_SEPARATOR, values: values)
        );
    }

    // _ps_graphql: the response, or null (its messages warned) when gh failed or the response carries errors
    private string? GraphQl(string? body)
    {
        (string? response, string messages) = this.GraphQlWithMessages(body);

        if (response is null && messages.Length > 0)
        {
            this._tools.Warn(messages);
        }

        return response;
    }

    private (string? Response, string Messages) GraphQlWithMessages(string? body)
    {
        if (string.IsNullOrEmpty(body))
        {
            return (null, "the GraphQL request could not be built, so it was not sent");
        }

        SessionOutput sent = this._tools.GitHub(arguments: ["api", "graphql", "--input", "-"], input: body + "\n");
        string response = sent.Text;
        string? hasErrors =
            sent.Status == 0 ? this.ConversionRead(field: "has-errors", pattern: Boolean, input: response) : null;

        if (StringComparer.Ordinal.Equals(x: hasErrors, y: "false"))
        {
            return (response, string.Empty);
        }

        List<string> messages = [];
        string errors = string.Join(separator: '\n', values: sent.Errors.Split('\n').Take(3)).TrimEnd('\n');

        if (errors.Length > 0)
        {
            messages.Add(errors);
        }

        string? reported =
            response.Length == 0 ? null : this.ConversionRead(field: "error-messages", pattern: Lines, input: response);

        if (!string.IsNullOrEmpty(reported))
        {
            messages.Add(reported);
        }

        return (null, string.Join(separator: '\n', values: messages));
    }

    // _ps_delete_node: deleted, or already gone (a read shortly after a delete can still list it)
    private bool DeleteNode(string? body)
    {
        (string? response, string messages) = this.GraphQlWithMessages(body);

        if (response is not null || messages.Contains(ALREADY_DELETED, StringComparison.Ordinal))
        {
            return true;
        }

        this._tools.Warn(messages);

        return false;
    }
}
