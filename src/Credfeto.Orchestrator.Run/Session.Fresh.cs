using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace Credfeto.Orchestrator.Run;

// run_claude_fresh (slice 127 of 128 of #252): one session in the container, its result written to the result file
// and podman's stderr shown once it ends. True when the container exited before Claude ever produced a result (a
// pre-flight failure: a name conflict, the entrypoint's GitHub SSH-auth refusal, or another pre-flight check), with
// PreflightKind saying which; false when a result may be there (invoke_claude judges it). A timeout is a real session
// that ran: its outcome is recorded and the run dies
public sealed partial class Session
{
    private const string GITHUB_SSH_AUTH = "github-ssh-auth";

    private const string NAME_CONFLICT = "name-conflict";

    private bool RunFresh(SessionState state, string container, IReadOnlyList<string> claudeArguments)
    {
        SessionRequest request = state.Request;
        string errors = this._tools.TemporaryFile(directory: string.Empty, suffix: ".stderr")
            ?? throw new SessionDiedException("Failed to create temp file for podman stderr");

        try
        {
            if (request.Text("PROMPT").Length == 0)
            {
                throw new SessionDiedException("Prompt is empty - refusing to start container");
            }

            this.ValidateBindMounts(state);
            this.Note("Starting new Claude session in container " + container + "...");
            int status = this.RunContainer(state: state, claudeArguments: claudeArguments, errors: errors);
            byte[] stderr = this._tools.ReadFile(errors) ?? [];

            if (status == 0)
            {
                this._tools.Error(stderr);

                return false;
            }

            return this.Failed(state: state, container: container, status: status, stderr: stderr);
        }
        finally
        {
            _ = this._tools.Delete(errors);
        }
    }

    // run_container_with_timeout through the tool (_podman_tool_ran): timeout's status from the status file, the
    // tool's own when it stopped while the container ran, 125 when it never started the container
    private int RunContainer(SessionState state, IReadOnlyList<string> claudeArguments, string errors)
    {
        SessionRequest request = state.Request;
        string? statusFile = this._tools.TemporaryFile(directory: string.Empty, suffix: ".run-status");

        if (statusFile is null)
        {
            this._tools.Warn(
                "Failed to create the status file for " + request.Command + " podman run-container; the run not done"
            );

            return 125;
        }

        IReadOnlyList<string> toolArguments =
        [
            "--timeout",
            request.Text("AGENT_TIMEOUT_SECS"),
            "--kill-after",
            request.Text("AGENT_CONTAINER_KILL_AFTER"),
            "--logged-arguments",
            Text(state.RunArguments.Count + 1),
            "--status-file",
            statusFile,
        ];
        IReadOnlyList<string> podmanArguments =
        [
            .. state.RunArguments,
            request.Text("ORCHESTRATOR_IMAGE"),
            .. claudeArguments,
        ];
        this._tools.MarkStarted();
        int status = this._tools.RunContainer(
            request: request,
            toolArguments: toolArguments,
            podmanArguments: podmanArguments,
            outputFile: state.ResultFile ?? string.Empty,
            errorFile: errors
        );
        string[] lines = Encoding.UTF8.GetString(this._tools.ReadFile(statusFile) ?? []).Split('\n');
        _ = this._tools.Delete(statusFile);

        return this.RanStatus(state: state, lines: lines, status: status);
    }

    private int RanStatus(SessionState state, string[] lines, int status)
    {
        string command = state.Request.Command + " podman run-container";

        if (!StringComparer.Ordinal.Equals(x: lines[0], y: "started"))
        {
            this._tools.Warn(command + " failed (exit " + Text(status) + "); the run not done");

            return 125;
        }

        if (lines.Length > 1 && lines[1].Length is > 0 and < 10 && Digits.IsMatch(lines[1]))
        {
            return int.Parse(s: lines[1], provider: System.Globalization.CultureInfo.InvariantCulture);
        }

        this._tools.Warn(
            command + " stopped while the container ran (exit " + Text(status) + "); not running it again"
        );

        return status;
    }

    // A container that exited non-zero: a timeout dies, a name conflict or a run with no result is a pre-flight
    // failure, and a result file that holds a result message (or one the tool cannot judge) goes on to invoke_claude's
    // checks
    private bool Failed(SessionState state, string container, int status, byte[] stderr)
    {
        SessionRequest request = state.Request;
        this._tools.Error(stderr);

        if (status == 124)
        {
            this.TimedOut(state: state, container: container);
        }

        string text = Encoding.UTF8.GetString(stderr);

        if (Array.Exists(array: text.Split('\n'), match: NameInUse.IsMatch))
        {
            _ = this._tools.Delete(state.ResultFile ?? string.Empty);
            state.PreflightKind = NAME_CONFLICT;

            return true;
        }

        bool sshAuthFailed = text.Contains(
            value: request.Text("PREFLIGHT_GITHUB_SSH_AUTH_TEXT"),
            comparisonType: StringComparison.Ordinal
        );

        if (this.HasResult(state))
        {
            return false;
        }

        SessionOutput shown = this.ResultRead(state: state, read: "result-text");
        this._tools.Error(shown.Output.Span);
        _ = this._tools.Delete(state.ResultFile ?? string.Empty);
        state.PreflightKind = sshAuthFailed ? GITHUB_SSH_AUTH : "container";

        return true;
    }

    // A result file with something in it that is a result message, or that the tool cannot judge (never taken for a
    // pre-flight failure, which would re-launch the item uncounted)
    private bool HasResult(SessionState state)
    {
        byte[]? content = this._tools.ReadFile(state.ResultFile ?? string.Empty);

        return content is { Length: > 0 } && this.ResultCheck(state: state, read: "result-type-check") != false;
    }

    private void TimedOut(SessionState state, string container)
    {
        SessionRequest request = state.Request;
        string minutes = request.Text("AGENT_TIMEOUT_MINUTES");
        _ = this.PodmanDid(
            state: state,
            arguments: ["remove-container", "--name", container, "--hide-output"],
            what: "the removal"
        );
        state.Answer.NoticeKind = "claude-error";
        state.Answer.NoticeText = "Container " + container + " timed out after " + minutes + " minutes - killed";
        this.RecordOutcome(state: state, noProgress: false);

        throw new SessionDiedException("Agent container " + container + " timed out after " + minutes + " minutes");
    }

    // info ... >&2
    private void Note(string message)
    {
        this._tools.Note(message);
    }

    [GeneratedRegex(pattern: "^[0-9]+$", options: RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Digits { get; }

    [GeneratedRegex(
        pattern: "name.*already in use",
        options: RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex NameInUse { get; }
}
