using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// invoke_claude (slice 127 of 128 of #252): the prompt's length and the item checked, the container made ready and
// its arguments built, one fresh session run, then its result read and judged. True when the container failed before
// Claude ever ran (run_claude_fresh's 2): the caller then takes the pre-flight/infra failure branch
public sealed partial class Session
{
    private bool Invoke(SessionState state)
    {
        SessionRequest request = state.Request;
        this.CheckPromptLength(state);

        if (request.ItemType.Length == 0 || request.ItemId.Length == 0)
        {
            throw DiesWithError(
                state: state,
                message: "An agent container launch needs both an item type and an item id"
            );
        }

        string container = "orchestrator-" + request.Owner;
        this.EnsureContainerReady(state: state, container: container);
        this.PrepareContainer(state: state, container: container);
        this.AddCodeGraphIndex(state);

        IReadOnlyList<string> claudeArguments =
        [
            "--model",
            "opusplan",
            "--print",
            "--output-format",
            "json",
            "--permission-mode",
            "dontAsk",
            "--add-dir",
            request.Text("CONTAINER_REPO_PATH"),
            request.Text("CONTAINER_RULES_PATH"),
            request.Text("CONTAINER_SCRATCH_PATH"),
            "--",
            request.Text("PROMPT"),
        ];
        state.ResultFile = this._tools.TemporaryFile(directory: string.Empty, suffix: ".json")
            ?? throw new SessionDiedException("Failed to create temp file for Claude output");

        if (this.RunFresh(state: state, container: container, claudeArguments: claudeArguments))
        {
            this.CleanupInvocation(state);
            this.PruneImages(state);

            return true;
        }

        this.ReadSession(state);
        this.CleanupInvocation(state);
        this.PruneImages(state);

        return false;
    }

    // prompt_exceeds_max_chars: the tool counts the prompt; too long, or a count that fails, starts nothing
    private void CheckPromptLength(SessionState state)
    {
        SessionRequest request = state.Request;
        string max = request.Text("MAX_PROMPT_CHARS");
        SessionOutput output = this._tools.Tool(
            request: request,
            arguments: ["prompt", "check-length", "--max", max],
            input: request.Text("PROMPT"),
            quiet: false
        );
        string length = output.Trimmed;
        bool counted = length.Length > 0 && output.Status is 0 or 3;

        if (counted && output.Status == 3)
        {
            throw Dies(
                state: state,
                message: "Prompt is too long: " + length + " characters exceeds limit of " + max,
                noticeKind: "claude-error",
                noticeText: "Prompt is too long: " + length + " characters (max " + max + ")"
            );
        }

        if (!counted)
        {
            this.ToolFailed(
                state: state,
                what: "prompt check-length",
                status: output.Status,
                then: "the prompt's length is not known"
            );

            throw DiesWithError(
                state: state,
                message: "The prompt's length could not be checked: " + request.Command + " prompt check-length failed"
            );
        }
    }

    // podman image prune of dangling images (cleanup_dangling_images): never a failure
    private void PruneImages(SessionState state)
    {
        _ = this.PodmanDid(state: state, arguments: ["prune-images"], what: "the prune");
    }

    // The session's result, read once run_claude_fresh returned 0: its denials and final message (a read the tool gave
    // no answer to stops the run), the last diagnostic and the outcome recorded, an errored session handled, the
    // background-stall marker set or cleared, the message shown, and a run with no result object stopped
    private void ReadSession(SessionState state)
    {
        (string summary, bool denialsRead) = this.HandleDenials(state);
        SessionOutput text = denialsRead
            ? this.ResultRead(state: state, read: "result-text")
            : SessionOutput.Of(status: UNKNOWN, output: string.Empty);

        if (text.Status == UNKNOWN)
        {
            this.RecordOutcome(state: state, noProgress: false);

            throw new SessionDiedException(
                "Claude's result could not be read: " + state.Request.Command + " podman gave no answer"
            );
        }

        string resultText = text.Trimmed;
        this.RecordLastDiagnostic(state: state, resultText: resultText, summary: summary);
        this.CaptureOutcome(state: state, summary: summary, resultText: resultText);

        if (this.IsError(state))
        {
            this.RecordOutcome(state: state, noProgress: false);
            this.HandleIsError(state);
        }

        this.RecordBackgroundStall(state: state, resultText: resultText);
        this._tools.Error(System.Text.Encoding.UTF8.GetBytes(resultText + "\n"));

        if (this.ResultCheck(state: state, read: "result-object-check") != true)
        {
            this.RecordOutcome(state: state, noProgress: false);

            throw new SessionDiedException("Claude did not return a result object");
        }
    }

    // Whether the session ended in error: what the read prints, false when it fails, an error when the tool gave no
    // answer
    private bool IsError(SessionState state)
    {
        SessionOutput output = this.ResultRead(state: state, read: "result-is-error");

        return output.Status switch
        {
            0 => StringComparer.Ordinal.Equals(x: output.Trimmed, y: "true"),
            1 => false,
            _ => true,
        };
    }
}
