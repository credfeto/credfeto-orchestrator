using System;
using System.Collections.Generic;
using System.Globalization;

namespace Credfeto.Orchestrator.Run;

// How Session asks the tool (slice 127 of 128 of #252), as lib/podman's _podman_tool_answers, _podman_tool_did,
// _claude_result_tool_answers and _claude_text_tool_answers, lib/state's _state_tool_read and _state_tool_write and
// lib/git's _git_tool_did asked it, with their warnings
public sealed partial class Session
{
    // The status Session gives a read the tool gave no answer to, as bash's callers returned 2
    private const int UNKNOWN = 2;

    // _podman_tool_answers: podman's answer (0 or 1) and what the tool printed; null, with a warning, for none
    private SessionOutput? PodmanAnswer(SessionState state, IReadOnlyList<string> arguments, bool quiet)
    {
        SessionOutput output = this._tools.Tool(
            request: state.Request,
            arguments: ["podman", .. arguments],
            input: null,
            quiet: quiet
        );

        if (output.Status is 0 or 1)
        {
            return output;
        }

        this.ToolFailed(
            state: state,
            what: "podman " + arguments[0],
            status: output.Status,
            then: "taking its answer as unknown"
        );

        return null;
    }

    // _podman_tool_did: podman's status (0 or 1); null, with a warning that the write was not done, for no answer
    private int? PodmanDid(SessionState state, IReadOnlyList<string> arguments, string what)
    {
        int status = this._tools.ToolRun(request: state.Request, arguments: ["podman", .. arguments], toErrors: true);

        if (status is 0 or 1)
        {
            return status;
        }

        this.ToolFailed(state: state, what: "podman " + arguments[0], status: status, then: what + " not done");

        return null;
    }

    // A read of the session's result (claude_result_read): its status (0 or 1, as jq's) and what it printed, or status
    // 2 and nothing when the tool gave no answer
    private SessionOutput ResultRead(SessionState state, string read)
    {
        string file = state.ResultFile ?? string.Empty;

        return this.PodmanAnswer(state: state, arguments: [read, "--result", file], quiet: true)
            ?? SessionOutput.Of(status: UNKNOWN, output: string.Empty);
    }

    // _claude_result_check: true only when the read answered 0 and the last line it printed is exactly "true"; null
    // when the tool gave no answer
    private bool? ResultCheck(SessionState state, string read)
    {
        SessionOutput output = this.ResultRead(state: state, read: read);

        if (output.Status == UNKNOWN)
        {
            return null;
        }

        string text = output.Text;
        string last = text.Length > 0 && text[^1] == '\n' ? text[..^1] : text;
        int newline = last.AsSpan().LastIndexOf('\n');

        return output.Status == 0 && StringComparer.Ordinal.Equals(x: last[(newline + 1)..], y: "true");
    }

    // _claude_text_tool_answers: the heuristic's answer (0 or 1) and what it printed for the message, given on stdin
    // as a here-string with the locale; null, with a warning, for no answer
    private SessionOutput? TextAnswer(SessionState state, string query, string text, IReadOnlyList<string> arguments)
    {
        SessionRequest request = state.Request;
        SessionOutput output = this._tools.Tool(
            request: request,
            arguments:
            [
                "podman",
                query,
                "--ctype",
                request.Text("CTYPE"),
                "--collate",
                request.Text("COLLATE"),
                .. arguments,
            ],
            input: text + "\n",
            quiet: true
        );

        if (output.Status is 0 or 1)
        {
            return output;
        }

        this.ToolFailed(
            state: state,
            what: "podman " + query,
            status: output.Status,
            then: "taking its answer as unknown"
        );

        return null;
    }

    // A heuristic's yes: answered 0
    private bool TextMatches(SessionState state, string query, string text, IReadOnlyList<string> arguments)
    {
        return this.TextAnswer(state: state, query: query, text: text, arguments: arguments) is { Status: 0 };
    }

    // _state_tool_read: the tool's status (0 or 1) and what it printed; null, with a warning, for no answer
    private SessionOutput? StateRead(SessionState state, IReadOnlyList<string> arguments)
    {
        SessionOutput output = this._tools.Tool(
            request: state.Request,
            arguments: ["state", .. arguments],
            input: null,
            quiet: false
        );

        if (output.Status is 0 or 1)
        {
            return output;
        }

        this.ToolFailed(
            state: state,
            what: "state " + arguments[0],
            status: output.Status,
            then: "taking its answer as unknown"
        );

        return null;
    }

    // _state_tool_write: whether the tool made the change (exit 0), a warning when not
    private bool StateWrite(SessionState state, IReadOnlyList<string> arguments)
    {
        int status = this._tools.ToolRun(request: state.Request, arguments: ["state", .. arguments], toErrors: false);

        if (status == 0)
        {
            return true;
        }

        this.ToolFailed(
            state: state,
            what: "state " + arguments[0],
            status: status,
            then: "taking the state change as not made"
        );

        return false;
    }

    // _state_tool_cleared and _state_tool_marked for the item
    private bool StateMarker(SessionState state, string command, string kind)
    {
        SessionRequest request = state.Request;

        return this.StateWrite(
            state: state,
            arguments:
            [
                command,
                "--session-dir",
                request.Text("SESSION_BASE_DIR"),
                "--type",
                request.ItemType,
                "--id",
                request.ItemId,
                "--kind",
                kind,
            ]
        );
    }

    // _git_tool_did: git's status (0, 1, 128 or 129) taken as done when 0; any other warns that it was not done
    private bool GitDid(SessionState state, IReadOnlyList<string> arguments)
    {
        int status = this._tools.ToolRun(request: state.Request, arguments: ["git", .. arguments], toErrors: false);

        if (status is not (0 or 1 or 128 or 129))
        {
            this.ToolFailed(state: state, what: "git " + arguments[0], status: status, then: "the clean not done");
        }

        return status == 0;
    }

    private void ToolFailed(SessionState state, string what, int status, string then)
    {
        string exit = status.ToString(CultureInfo.InvariantCulture);
        this._tools.Warn(state.Request.Command + " " + what + " failed (exit " + exit + "); " + then);
    }

    private static string Text(int number)
    {
        return number.ToString(CultureInfo.InvariantCulture);
    }

    private static string Text(long number)
    {
        return number.ToString(CultureInfo.InvariantCulture);
    }
}
