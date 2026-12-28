using System;
using System.Globalization;

namespace Credfeto.Orchestrator.Run;

// record_session_outcome (slice 127 of 128 of #252): the tool judges whether the session stalled (state
// session-outcome); a judged session gets its line in the owner's per-day session-denials file, and a stalled one a
// warning and the session-stalled notice. When the tool cannot tell, neither is done
public sealed partial class Session
{
    private void RecordOutcome(SessionState state, bool noProgress)
    {
        SessionRequest request = state.Request;
        string quit = state.ToolDeniedQuit ? "1" : "0";
        string denials = Text(state.DenialCount);
        bool? stalled = this.Stalled(state: state, quit: quit, denials: denials, noProgress: noProgress);
        string item = request.ItemType + " #" + request.ItemId + " in " + request.RepoFull;

        if (stalled is null)
        {
            this._tools.Warn(
                item
                    + ": could not tell whether the session stalled - not recording it for the daily digest and not alerting"
            );

            return;
        }

        this.AppendSessionDenials(state: state, stalled: stalled.Value, quit: quit, denials: denials);

        if (!stalled.Value)
        {
            return;
        }

        this._tools.Warn(
            item + ": session stalled (" + denials + " denial(s), quit after a tool denial: " + quit + ")"
        );
        state.Answer.Stalled = true;
        state.Answer.StalledCount = denials;
        state.Answer.StalledCommands = state.DeniedCommands;
        state.Answer.StalledText = state.ResultText;
    }

    // session_outcome_verdict: true for stalled, false for ok, null when the tool could not tell
    private bool? Stalled(SessionState state, string quit, string denials, bool noProgress)
    {
        SessionOutput? output = this.StateRead(
            state: state,
            arguments:
            [
                "session-outcome",
                "--quit",
                quit,
                "--denials",
                denials,
                "--no-progress",
                noProgress ? "1" : "0",
            ]
        );

        if (output is null)
        {
            return null;
        }

        if (
            output.Status == 0
            && (
                StringComparer.Ordinal.Equals(x: output.Text, y: "stalled\n")
                || StringComparer.Ordinal.Equals(x: output.Text, y: "ok\n")
            )
        )
        {
            return StringComparer.Ordinal.Equals(x: output.Text, y: "stalled\n");
        }

        this._tools.Warn(
            state.Request.Command
                + " state session-outcome printed an answer the shell cannot read - cannot tell whether the session stalled"
        );

        return null;
    }

    // append_session_denials_line: today's file, the time as date -Iseconds prints it
    private void AppendSessionDenials(SessionState state, bool stalled, string quit, string denials)
    {
        SessionRequest request = state.Request;
        DateTimeOffset now = this._tools.Now();
        string day = now.ToString(format: "yyyy-MM-dd", formatProvider: CultureInfo.InvariantCulture);
        string time = now.ToString(format: "yyyy-MM-dd'T'HH:mm:sszzz", formatProvider: CultureInfo.InvariantCulture);
        string stateDirectory = request.Text("ORCHESTRATOR_STATE_DIR");
        string commands = state.DeniedCommands.Length > 0 ? state.DeniedCommands : "-";
        bool appended = this.StateWrite(
            state: state,
            arguments:
            [
                "append-session-denials",
                "--state-dir",
                stateDirectory,
                "--owner",
                request.Owner,
                "--day",
                day,
                "--time",
                time,
                "--repo",
                request.RepoFull,
                "--type",
                request.ItemType,
                "--id",
                request.ItemId,
                "--denials",
                denials,
                "--stalled",
                stalled ? "1" : "0",
                "--quit",
                quit,
                "--commands",
                commands,
            ]
        );

        if (!appended)
        {
            this._tools.Warn(
                "Failed to append the session outcome for "
                    + request.ItemType
                    + " #"
                    + request.ItemId
                    + " to "
                    + stateDirectory
                    + "/"
                    + request.Owner
                    + "/session-denials."
                    + day
                    + ": the daily digest will not count it"
            );
        }
    }
}
