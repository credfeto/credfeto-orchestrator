using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace Credfeto.Orchestrator.Run;

// The Workflow board around the session (slice 127 of 128 of #252), over the project main discovered this tick
// (_WF_PROJECT_ID, _WF_STATUS_FIELD_ID and _WF_OPTION_IDS, sent in the request): fetch_single_item_workflow_status (one
// item's own card, Unknown when there is no board or a read fails) and update_workflow_status, each gh response read by
// the tool as _wf_gh_read had it read
public sealed partial class Session
{
    private const string UNKNOWN_STATUS = "Unknown";

    private const string ADD_ITEM =
        "mutation($p:ID!,$c:ID!){addProjectV2ItemById(input:{projectId:$p,contentId:$c}){item{id}}}";

    private const string ITEM_STATUS =
        "query($i:ID!){node(id:$i){... on ProjectV2Item{fieldValueByName(name:\"Status\"){... on ProjectV2ItemFieldSingleSelectValue{optionId}}}}}";

    private const string SET_FIELD =
        "mutation($p:ID!,$i:ID!,$f:ID!,$v:String!){updateProjectV2ItemFieldValue(input:{projectId:$p,itemId:$i,fieldId:$f,value:{singleSelectOptionId:$v}}){projectV2Item{id}}}";

    private string BoardStatus(SessionState state, string itemType, string number)
    {
        string project = state.Request.Text("WF_PROJECT_ID");

        if (project.Length == 0)
        {
            return UNKNOWN_STATUS;
        }

        string? node = this.BoardRead(
            state: state,
            field: "node-id",
            optional: false,
            arguments: ["api", ApiPath(state.Request, itemType, number)]
        );
        string? item = node is null
            ? null
            : this.BoardRead(
                state: state,
                field: "added-item-id",
                optional: false,
                arguments: ["api", "graphql", "-f", "query=" + ADD_ITEM, "-f", "p=" + project, "-f", "c=" + node]
            );

        if (item is null)
        {
            return UNKNOWN_STATUS;
        }

        string option = this.BoardRead(
            state: state,
            field: "status-option-id",
            optional: true,
            arguments: ["api", "graphql", "-f", "query=" + ITEM_STATUS, "-f", "i=" + item]
        ) ?? string.Empty;

        return OptionName(request: state.Request, option: option) ?? UNKNOWN_STATUS;
    }

    // update_workflow_status: the item added to the board (a no-op for one already on it) and its Status set
    private void UpdateBoard(SessionState state, string itemType, string number, string status)
    {
        SessionRequest request = state.Request;
        string project = request.Text("WF_PROJECT_ID");

        if (project.Length == 0)
        {
            return;
        }

        string item = itemType + " #" + number;
        this._tools.Info("Workflow: adding " + item + " to board with status '" + status + "'");
        string? option = OptionId(request: request, name: status);

        if (option is null)
        {
            this._tools.Warn("Workflow: unknown status '" + status + "' - skipping update for " + item);

            return;
        }

        string? node = this.BoardRead(
            state: state,
            field: "node-id",
            optional: false,
            arguments: ["api", ApiPath(request, itemType, number)]
        );

        if (node is null)
        {
            this._tools.Warn("Workflow: failed to get node ID for " + item + " - skipping board update");

            return;
        }

        this.SetBoardStatus(state: state, item: item, node: node, option: option, status: status);
    }

    private void SetBoardStatus(SessionState state, string item, string node, string option, string status)
    {
        SessionRequest request = state.Request;
        string project = request.Text("WF_PROJECT_ID");
        SessionOutput added = this._tools.GitHub(
            arguments: ["api", "graphql", "-f", "query=" + ADD_ITEM, "-f", "p=" + project, "-f", "c=" + node],
            input: null
        );
        string? itemId =
            added.Status == 0
                ? this.ToolReadsResponse(state: state, field: "added-item-id", optional: false, response: added.Text)
                : null;

        if (itemId is null)
        {
            string[] lines = added.Errors.Split('\n');
            string errors = string.Join(separator: ' ', values: lines.AsSpan(0, Math.Min(val1: 3, val2: lines.Length)))
                .TrimEnd();
            string shown = added.Status != 0 && errors.Length > 0 ? " - " + errors : string.Empty;
            this._tools.Warn("Workflow: failed to add " + item + " to project" + shown + " - skipping board update");
            _ = this._tools.Delete(request.Text("SESSION_BASE_DIR") + "/project-cache.json");

            return;
        }

        SessionOutput set = this._tools.GitHub(
            arguments:
            [
                "api",
                "graphql",
                "-f",
                "query=" + SET_FIELD,
                "-f",
                "p=" + project,
                "-f",
                "i=" + itemId,
                "-f",
                "f=" + request.Text("WF_STATUS_FIELD_ID"),
                "-f",
                "v=" + option,
            ],
            input: null
        );

        if (set.Status != 0)
        {
            this._tools.Warn("Workflow: failed to set status '" + status + "' for " + item);
        }

        this._tools.Info("Workflow: " + item + " added to board with status '" + status + "'");
    }

    // _wf_gh_read for a board-response-field: the field the tool reads from gh's response, or null when gh failed or
    // the tool could not read it
    private string? BoardRead(SessionState state, string field, bool optional, IReadOnlyList<string> arguments)
    {
        SessionOutput response = this._tools.GitHub(arguments: arguments, input: null);

        return response.Status == 0
            ? this.ToolReadsResponse(state: state, field: field, optional: optional, response: response.Text)
            : null;
    }

    private string? ToolReadsResponse(SessionState state, string field, bool optional, string response)
    {
        SessionRequest request = state.Request;
        SessionOutput read = this._tools.Tool(
            request: request,
            arguments: ["discovery", "board-response-field", "--field", field],
            input: response,
            quiet: true
        );
        string command = request.Command + " discovery board-response-field";

        if (read.Status != 0)
        {
            this._tools.Warn(command + " could not read the response (exit " + Text(read.Status) + ")");

            return null;
        }

        if (!(optional ? OptionalLine : OneLine).IsMatch(read.Text))
        {
            this._tools.Warn(command + " printed an answer the shell cannot read");

            return null;
        }

        return read.Trimmed;
    }

    private static string ApiPath(SessionRequest request, string itemType, string number)
    {
        string kind = StringComparer.Ordinal.Equals(x: itemType, y: "Issue") ? "issues" : "pulls";

        return "repos/" + request.RepoFull + "/" + kind + "/" + number;
    }

    // _WF_OPTION_IDS: name, unit separator, id, record separator, for each option
    private static IEnumerable<(string Name, string Id)> Options(SessionRequest request)
    {
        foreach (string record in request.Text("WF_OPTION_IDS").Split('\u001e', StringSplitOptions.RemoveEmptyEntries))
        {
            int unit = record.IndexOf('\u001f', StringComparison.Ordinal);

            if (unit >= 0)
            {
                yield return (record[..unit], record[(unit + 1)..]);
            }
        }
    }

    private static string? OptionId(SessionRequest request, string name)
    {
        foreach ((string option, string id) in Options(request))
        {
            if (StringComparer.Ordinal.Equals(x: option, y: name) && id.Length > 0)
            {
                return id;
            }
        }

        return null;
    }

    // workflow_status_name_for_option_id: null for an empty or unknown id
    private static string? OptionName(SessionRequest request, string option)
    {
        if (option.Length == 0)
        {
            return null;
        }

        foreach ((string name, string id) in Options(request))
        {
            if (StringComparer.Ordinal.Equals(x: id, y: option))
            {
                return name.Length > 0 ? name : null;
            }
        }

        return null;
    }

    [GeneratedRegex(pattern: "^[^\n]*\n\\z", options: RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex OneLine { get; }

    [GeneratedRegex(
        pattern: "^(?:[^\n]*\n)?\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex OptionalLine { get; }
}
