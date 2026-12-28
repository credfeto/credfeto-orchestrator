using System;
using System.Linq;

namespace Credfeto.Orchestrator.Run;

// The session's result judged (slice 127 of 128 of #252), as handle_claude_permission_denials,
// record_last_session_diagnostic, capture_session_outcome and the background-stall marker did: the tool reads the file
// and matches the final message; a denial is warned about and noticed, the most recent diagnostic kept for a later
// Blocked comment, and the SESSION_* outcome set
public sealed partial class Session
{
    // claude_result_indicates_background_stall's pattern
    private const string STALL_PATTERN =
        "background.*(wait|still running|pause here)"
        + "|wait(ing)?[^.]*(background|monitor|notification)"
        + "|monitor (will|task)[^.]*(notif|wake)"
        + "|notify me (when|once)"
        + "|notification[^.]*before (proceeding|continuing)"
        + "|continue automatically"
        + "|I.ll continue (once|automatically)"
        + "|I.ll be notified"
        + "|I.ll (pick (this|it) up|resume|continue this)[^.]*(background|monitor|notification)"
        + "|(background|monitor|notification)[^.]*I.ll (pick (this|it) up|resume|continue this)";

    // claude_result_indicates_diagnostic_refusal's pattern, for a message of at most DIAGNOSTIC_LENGTH characters
    private const string REFUSAL_PATTERN =
        "denied by the permission system|I can.t proceed without|is denied|need you to [^.]*(confirm|allowlist)";

    private const int DIAGNOSTIC_LENGTH = 500;

    // The rendered denials ("- <tool>: <detail>" lines, empty for none) and whether the tool read them
    private (string Summary, bool Read) HandleDenials(SessionState state)
    {
        SessionOutput output = this.ResultRead(state: state, read: "denials-summary");

        if (output.Status == UNKNOWN)
        {
            return (string.Empty, false);
        }

        string summary = output.Trimmed;

        if (summary.Length == 0)
        {
            return (summary, true);
        }

        int count = DenialCount(summary);
        this._tools.Warn(
            "Claude reported " + Text(count) + " permission denial(s) for " + state.Request.RepoFull + ":\n" + summary
        );
        state.Answer.DenialsSummary = summary;
        state.Answer.DenialsCount = Text(count);

        return (summary, true);
    }

    // grep -c '^- ' over the summary's lines
    private static int DenialCount(string summary)
    {
        return summary
            .Split('\n')
            .Count(line => line.StartsWith(value: "- ", comparisonType: StringComparison.Ordinal));
    }

    // record_last_session_diagnostic: the denials, else a short diagnostic refusal, else nothing kept
    private void RecordLastDiagnostic(SessionState state, string resultText, string summary)
    {
        if (summary.Length > 0)
        {
            this.SaveLastDiagnostic(state: state, text: summary);
        }
        else if (this.IsDiagnosticRefusal(state: state, resultText: resultText))
        {
            this.SaveLastDiagnostic(state: state, text: resultText);
        }
        else
        {
            _ = this.StateMarker(state: state, command: "clear", kind: "last-diagnostic");
        }
    }

    private bool IsDiagnosticRefusal(SessionState state, string resultText)
    {
        int characters = resultText.EnumerateRunes().Count();

        return characters <= DIAGNOSTIC_LENGTH
            && this.TextMatches(
                state: state,
                query: "diagnostic-refusal",
                text: resultText,
                arguments: ["--pattern", REFUSAL_PATTERN]
            );
    }

    // save_last_diagnostic: written by the tool from a here-string; when it is not, the marker is removed rather than
    // left holding an older diagnostic
    private void SaveLastDiagnostic(SessionState state, string text)
    {
        SessionRequest request = state.Request;
        int status = this._tools.ToolRunWithInput(
            request: request,
            arguments:
            [
                "state",
                "save-last-diagnostic",
                "--session-dir",
                request.Text("SESSION_BASE_DIR"),
                "--type",
                request.ItemType,
                "--id",
                request.ItemId,
            ],
            input: text + "\n"
        );

        if (status == 0)
        {
            return;
        }

        this.ToolFailed(
            state: state,
            what: "state save-last-diagnostic",
            status: status,
            then: "taking the state change as not made"
        );
        this._tools.Warn(
            "Failed to write last-diagnostic marker for "
                + request.ItemType
                + " #"
                + request.ItemId
                + " - a later Blocked comment will not include it"
        );
        _ = this.StateMarker(state: state, command: "clear", kind: "last-diagnostic");
    }

    // capture_session_outcome: the SESSION_* outcome from the result
    private void CaptureOutcome(SessionState state, string summary, string resultText)
    {
        SessionRequest request = state.Request;
        state.ResultText = resultText;
        state.DenialCount = summary.Length > 0 ? DenialCount(summary) : 0;
        state.DeniedCommands = string.Empty;

        if (summary.Length > 0)
        {
            SessionOutput names = this.ResultRead(state: state, read: "denied-command-names");
            state.DeniedCommands = names.Status == 0 ? names.Trimmed : string.Empty;
        }

        state.ToolDeniedQuit = this.TextMatches(
            state: state,
            query: "tool-denied-quit",
            text: resultText,
            arguments:
            [
                "--mention",
                request.Text("TOOL_DENIAL_MENTION"),
                "--give-up",
                request.Text("TOOL_DENIED_GIVE_UP"),
                "--workaround",
                request.Text("TOOL_DENIED_WORKAROUND"),
                "--negated",
                request.Text("TOOL_DENIED_NEGATED"),
            ]
        );
    }

    // The background-stall marker set for a session that ended waiting on a backgrounded check, cleared otherwise
    private void RecordBackgroundStall(SessionState state, string resultText)
    {
        bool stalled = this.TextMatches(
            state: state,
            query: "background-stall",
            text: resultText,
            arguments: ["--pattern", STALL_PATTERN]
        );

        if (!stalled)
        {
            _ = this.StateMarker(state: state, command: "clear", kind: "background-stall");

            return;
        }

        if (!this.StateMarker(state: state, command: "mark", kind: "background-stall"))
        {
            SessionRequest request = state.Request;
            this._tools.Warn(
                "Failed to write background-stall marker for "
                    + request.ItemType
                    + " #"
                    + request.ItemId
                    + " - the next session will not see the extra warning"
            );
        }
    }
}
