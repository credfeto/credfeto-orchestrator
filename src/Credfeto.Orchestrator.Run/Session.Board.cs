using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Credfeto.Orchestrator.Run;

// The Workflow board around the session (slice 127 of 128 of #252), over the project main discovered this tick
// (_WF_PROJECT_ID and _WF_OPTION_IDS, sent in the request), through the cfwf MCP server (slice 139 of 140):
// fetch_single_item_workflow_status (the item put on the board, as the read always did, then its own card's Status by
// name; Unknown when there is no board, a read fails or the name is not one of the board's) and update_workflow_status
// (the item put on the board, then its Status set by the state's name)
public sealed partial class Session
{
    private const string UNKNOWN_STATUS = "Unknown";

    private string BoardStatus(SessionState state, string itemType, string number)
    {
        SessionRequest request = state.Request;

        if (request.Text("WF_PROJECT_ID").Length == 0)
        {
            return UNKNOWN_STATUS;
        }

        SessionOutput added = this.AddToBoard(request: request, itemType: itemType, number: number);

        if (!OnBoard(added))
        {
            return UNKNOWN_STATUS;
        }

        SessionOutput card = this._tools.Tool(
            request: request,
            arguments: ["github", "board-item-status", "--repo", request.RepoFull, ItemKind(itemType), number],
            input: string.Empty,
            quiet: true
        );

        byte[] text = Encoding.UTF8.GetBytes(card.Text);

        if (card.Status != 0 || BoardToolAnswers.Card(text) is not { } answer)
        {
            return UNKNOWN_STATUS;
        }

        string status = Encoding.UTF8.GetString(answer.Status);

        return answer.Present && OptionId(request: request, name: status) is not null ? status : UNKNOWN_STATUS;
    }

    // update_workflow_status: the item added to the board (a no-op for one already on it) and its Status set
    private void UpdateBoard(SessionState state, string itemType, string number, string status)
    {
        SessionRequest request = state.Request;

        if (request.Text("WF_PROJECT_ID").Length == 0)
        {
            return;
        }

        string item = itemType + " #" + number;
        this._tools.Info("Workflow: adding " + item + " to board with status '" + status + "'");

        if (OptionId(request: request, name: status) is null)
        {
            this._tools.Warn("Workflow: unknown status '" + status + "' - skipping update for " + item);

            return;
        }

        SessionOutput added = this.AddToBoard(request: request, itemType: itemType, number: number);

        if (!OnBoard(added))
        {
            this.AddFailed(request: request, item: item, added: added);

            return;
        }

        SessionOutput set = this._tools.GitHub(
            arguments: ["board", "set", "--repo", request.RepoFull, ItemKind(itemType), number, "--status", status],
            input: null
        );

        if (set.Status != 0)
        {
            this._tools.Warn("Workflow: failed to set status '" + status + "' for " + item);
        }

        this._tools.Info("Workflow: " + item + " added to board with status '" + status + "'");
    }

    // workflow_item_add's answer: the board item's id on a line when the item is on the board
    private SessionOutput AddToBoard(SessionRequest request, string itemType, string number)
    {
        return this._tools.GitHub(
            arguments: ["board", "add", "--repo", request.RepoFull, ItemKind(itemType), number],
            input: null
        );
    }

    private static bool OnBoard(SessionOutput added)
    {
        return added.Status == 0 && OneLine.IsMatch(added.Text);
    }

    // The cached board may be one deleted and made again, so the cache is dropped for the next discovery
    private void AddFailed(SessionRequest request, string item, SessionOutput added)
    {
        string[] lines = added.Errors.Split('\n');
        int shownLines = Math.Min(val1: 3, val2: lines.Length);
        ReadOnlySpan<string> first = lines.AsSpan(start: 0, length: shownLines);
        string joined = string.Join(separator: ' ', values: first);
        string errors = joined.TrimEnd();
        bool showErrors = added.Status != 0 && errors.Length > 0;
        string shown = showErrors ? " - " + errors : string.Empty;
        string warning = "Workflow: failed to add " + item + " to project" + shown + " - skipping board update";
        this._tools.Warn(warning);
        string baseDir = request.Text("SESSION_BASE_DIR");
        _ = this._tools.Delete(baseDir + "/project-cache.json");
    }

    private static string ItemKind(string itemType)
    {
        return StringComparer.Ordinal.Equals(x: itemType, y: "Issue") ? "--issue" : "--pr";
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

    [GeneratedRegex(pattern: "^[^\n]*\n\\z", options: RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex OneLine { get; }
}
