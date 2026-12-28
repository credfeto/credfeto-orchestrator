using System;
using System.Globalization;

namespace Credfeto.Orchestrator.Run;

// main's pre-flight/infra failure branch (slice 127 of 128 of #252): the container failed before Claude ran, so the
// invocation budget is not charged. The entrypoint refusing the item's own checkout is recorded against the image and
// head and skipped once it repeats; a fault of the host (a name conflict or the GitHub SSH-auth refusal) advances the
// consecutive-infra-failure count, which Blocks the item at its limit. A count the tool cannot read is neither
// advanced nor saved. The SSH-auth refusal is also a likely GitHub outage, which ends the tick
public sealed partial class Session
{
    private const string NOT_COUNTED = "not Blocked and not counted against the invocation budget";

    private void InfraFailure(SessionState state)
    {
        SessionRequest request = state.Request;
        SessionAnswer answer = state.Answer;
        answer.Verdict = SessionAnswer.Infra;
        bool sshAuthFailed = StringComparer.Ordinal.Equals(x: state.PreflightKind, y: GITHUB_SSH_AUTH);
        answer.Outage = sshAuthFailed;
        int? count = this.InfraFailureCount(state);
        bool hostFault = sshAuthFailed || StringComparer.Ordinal.Equals(x: state.PreflightKind, y: NAME_CONFLICT);

        if (count is not null && !hostFault)
        {
            this.PreflightFailure(state: state, count: count.Value);

            return;
        }

        if (count is null)
        {
            this._tools.Warn(
                request.Item
                    + ": agent container failed before Claude started, and its infra-failure count could not be read - nothing recorded, retrying next tick; not counted against the invocation budget"
            );
            answer.InfraKind = SessionAnswer.Unreadable;
            answer.StatusReason =
                "agent container failed before Claude started and its infra-failure count could not be read - retrying next tick";

            return;
        }

        int failures = count.Value + 1;
        this.SaveInfraFailureCount(state: state, count: failures);
        this.CountInfraFailure(state: state, failures: failures);
    }

    private void CountInfraFailure(SessionState state, int failures)
    {
        SessionRequest request = state.Request;
        SessionAnswer answer = state.Answer;
        string max = request.Text("MAX_CONSECUTIVE_INFRA_FAILURES");

        if (failures >= request.Number("MAX_CONSECUTIVE_INFRA_FAILURES"))
        {
            string times = Text(failures) + " times in a row before Claude could even start";
            this._tools.Warn(request.Item + ": agent container failed " + times + " - marking Blocked");
            answer.InfraKind = SessionAnswer.Blocked;
            answer.BlockedReason =
                "This item's agent container has failed "
                + times
                + " (a pre-flight/infra failure, not a Claude-level one - e.g. a workspace-trust or environment check in entrypoint.sh). Blocking for a human to investigate the container/image rather than retrying forever.";
            answer.StatusReason = "agent container failed " + times + " - marking Blocked";

            return;
        }

        this._tools.Warn(
            request.Item
                + ": agent container failed before Claude started (pre-flight/infra failure, "
                + Text(failures)
                + "/"
                + max
                + ") - not counted against the invocation budget"
        );
        answer.InfraKind = SessionAnswer.Counted;
        answer.StatusReason =
            "agent container failed before Claude started (pre-flight/infra failure) - not counted against the invocation budget";
    }

    // The entrypoint refused the item's checkout: the image and head it failed on recorded, the item never Blocked
    private void PreflightFailure(SessionState state, int count)
    {
        SessionRequest request = state.Request;
        SessionAnswer answer = state.Answer;

        if (count < 1)
        {
            this.SaveInfraFailureCount(state: state, count: 1);
        }

        (string image, int failures) = this.RecordPreflightFailure(state);
        string head = request.Text("ITEM_HEAD_SHA");
        string on = "'" + request.Text("CHECKOUT_BRANCH") + "' (" + (head.Length > 0 ? head : "unknown head") + ")";
        string failed = request.Item + ": agent container failed its pre-flight on " + on;

        if (image.Length == 0)
        {
            this._tools.Warn(
                failed
                    + " and the image SHA could not be read or the failure could not be recorded - retrying next tick; "
                    + NOT_COUNTED
            );
        }
        else if (failures >= request.Number("PREFLIGHT_FAILURES_BEFORE_SKIP"))
        {
            this._tools.Warn(
                failed + " with image " + image + " - skipping it until the image or the branch changes; " + NOT_COUNTED
            );
        }
        else
        {
            string tries = Text(failures) + "/" + request.Text("PREFLIGHT_FAILURES_BEFORE_SKIP");
            this._tools.Warn(failed + " with image " + image + " (" + tries + ") - retrying next tick; " + NOT_COUNTED);
        }

        answer.InfraKind = SessionAnswer.Preflight;
        answer.StatusReason =
            "agent container failed its pre-flight on the item's branch - skipped until the image or branch changes, not counted against the invocation budget";
    }

    // load_infra_failure_count: the saved count, or null when the tool gave no answer
    private int? InfraFailureCount(SessionState state)
    {
        SessionRequest request = state.Request;
        SessionOutput? output = this.StateRead(
            state: state,
            arguments:
            [
                "infra-failures",
                "--session-dir",
                request.Text("SESSION_BASE_DIR"),
                "--type",
                request.ItemType,
                "--id",
                request.ItemId,
                "--ctype",
                request.Text("CTYPE"),
                "--collate",
                request.Text("COLLATE"),
            ]
        );

        return
            output is not null
            && int.TryParse(
                s: output.Trimmed,
                style: NumberStyles.None,
                provider: CultureInfo.InvariantCulture,
                result: out int count
            )
            ? count
            : null;
    }

    // save_infra_failure_count: a count that is not written stops the run
    private void SaveInfraFailureCount(SessionState state, int count)
    {
        SessionRequest request = state.Request;
        string directory = request.Text("SESSION_BASE_DIR");
        bool saved = this.StateWrite(
            state: state,
            arguments:
            [
                "save-infra-failures",
                "--session-dir",
                directory,
                "--type",
                request.ItemType,
                "--id",
                request.ItemId,
                "--count",
                Text(count),
            ]
        );

        if (!saved)
        {
            throw new SessionDiedException(
                "Failed to write infra-failure guard file: "
                    + directory
                    + "/"
                    + request.ItemType
                    + "_"
                    + request.ItemId
                    + ".infra-failures"
            );
        }
    }

    // record_preflight_failure: the image SHA and the failures in a row on it and the head, or an empty SHA when the
    // SHA could not be read or the failure could not be recorded
    private (string Image, int Failures) RecordPreflightFailure(SessionState state)
    {
        SessionRequest request = state.Request;
        string image = this.CurrentImageSha(state);

        if (image.Length == 0)
        {
            return (string.Empty, 0);
        }

        string head = request.Text("ITEM_HEAD_SHA");
        SessionOutput recorded = this._tools.Tool(
            request: request,
            arguments:
            [
                "state",
                "record-preflight-failure",
                "--session-dir",
                request.Text("SESSION_BASE_DIR"),
                "--type",
                request.ItemType,
                "--id",
                request.ItemId,
                "--image",
                image,
                "--head",
                head.Length > 0 ? head : "-",
            ],
            input: null,
            quiet: false
        );

        if (recorded.Status != 0)
        {
            this.ToolFailed(
                state: state,
                what: "state record-preflight-failure",
                status: recorded.Status,
                then: "taking the state change as not made"
            );

            return (string.Empty, 0);
        }

        string[] words = recorded.Trimmed.Split(
            separator: [' ', '\t', '\n'],
            options: System.StringSplitOptions.RemoveEmptyEntries
        );
        int failures =
            words.Length > 1
            && int.TryParse(
                s: words[1],
                style: NumberStyles.None,
                provider: CultureInfo.InvariantCulture,
                result: out int number
            )
                ? number
                : 0;

        return words.Length > 0 ? (words[0], failures) : (string.Empty, 0);
    }

    // current_agent_image_sha: empty when the image has no SHA or the tool gave no answer
    private string CurrentImageSha(SessionState state)
    {
        SessionOutput? output = this.PodmanAnswer(
            state: state,
            arguments: ["image-sha", "--image", state.Request.Text("ORCHESTRATOR_IMAGE")],
            quiet: true
        );

        return output is { Status: 0 } ? output.Trimmed : string.Empty;
    }
}
