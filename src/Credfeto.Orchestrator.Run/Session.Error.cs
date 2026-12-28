using System;
using System.Text.RegularExpressions;

namespace Credfeto.Orchestrator.Run;

// handle_claude_is_error and rate_limit_resume_verdict (slice 127 of 128 of #252): an errored session always dies. A
// rate limit (HTTP 429) saves the owner's resume time the tool reads from the message (plus the buffer), or asks
// oneshot to report a message with no reset time the tool could read; a tool that gives no answer saves and reports
// nothing
public sealed partial class Session
{
    private void HandleIsError(SessionState state)
    {
        SessionRequest request = state.Request;
        string reason = this.ResultRead(state: state, read: "result-terminal-reason").Trimmed;
        string apiStatus = this.ResultRead(state: state, read: "result-api-error-status").Trimmed;
        SessionOutput error = this.ResultRead(state: state, read: "result-error-text");
        string resultText = error.Status == 0 ? error.Trimmed : (error.Text + "Unknown error").TrimEnd('\n');
        this.Note("Claude error: " + resultText);

        if (StringComparer.Ordinal.Equals(x: reason, y: "blocking_limit"))
        {
            this._tools.Warn(
                "Fresh single-phase session still exceeded the context window for "
                    + request.RepoFull
                    + " - a single phase is too large to fit; a human should split the work"
            );
        }

        if (!StringComparer.Ordinal.Equals(x: apiStatus, y: "429"))
        {
            throw Dies(
                state: state,
                message: "Claude invocation failed: " + resultText,
                noticeKind: "claude-error",
                noticeText: resultText
            );
        }

        string? resume = this.RateLimitResume(state: state, resultText: resultText);

        if (resume is not null && resume.Length > 0)
        {
            this.SaveRateLimit(state: state, resume: resume);
        }

        state.Answer.ReportUnparseable = resume is { Length: 0 };
        state.Answer.NoticeExtra = resume ?? string.Empty;

        throw Dies(
            state: state,
            message: "Claude rate limited: " + resultText,
            noticeKind: "rate-limited",
            noticeText: resultText
        );
    }

    // The resume time the tool read (a whole number), empty for a message with no reset time it could read, or null
    // when it gave no answer
    private string? RateLimitResume(SessionState state, string resultText)
    {
        SessionRequest request = state.Request;
        string now = Text(this._tools.Now().ToUnixTimeSeconds());
        SessionOutput output = this._tools.Tool(
            request: request,
            arguments:
            [
                "podman",
                "rate-limit-resume",
                "--ctype",
                request.Text("CTYPE"),
                "--collate",
                request.Text("COLLATE"),
                "--now",
                now,
                "--buffer",
                request.Text("RATE_LIMIT_RESUME_BUFFER_SECS"),
            ],
            input: resultText + "\n",
            quiet: true
        );
        string text = output.Text;

        if (output.Status == 0 && ResumeTime.IsMatch(text))
        {
            return text[..^1];
        }

        if (output.Status == 1 && text.Length == 0)
        {
            return string.Empty;
        }

        this._tools.Warn(
            request.Command
                + " podman rate-limit-resume gave no answer (exit "
                + Text(output.Status)
                + "); not saving a resume time for this rate limit"
        );

        return null;
    }

    // save_rate_limit: a resume time that is not saved stops the run without the notice
    private void SaveRateLimit(SessionState state, string resume)
    {
        SessionRequest request = state.Request;
        string stateDirectory = request.Text("ORCHESTRATOR_STATE_DIR");
        bool saved = this.StateWrite(
            state: state,
            arguments: ["save-rate-limit", "--state-dir", stateDirectory, "--owner", request.Owner, "--reset", resume]
        );

        if (!saved)
        {
            throw new SessionDiedException(
                "Failed to write rate-limit file: " + stateDirectory + "/" + request.Owner + "/rate-limit"
            );
        }
    }

    // The tool's resume time and a newline, ASCII digits only
    [GeneratedRegex(
        pattern: "^(?:0|-?[1-9][0-9]*)\n\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex ResumeTime { get; }
}
