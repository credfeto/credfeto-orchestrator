using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Fingerprints;

namespace Credfeto.Orchestrator.Run;

// main after a session that ran (slice 127 of 128 of #252): the infra-failure streak and the pre-flight record
// cleared, the idle accounting, the outcome recorded (before the counters, whose saves can die), the counters saved,
// the success line, then the post-run fingerprints (both of a pivoted pull request's pair or neither) and, for a pull
// request, the newest trusted comment the session was given saved as seen. A fingerprint that cannot be worked out
// only warns: the agent's work is already in GitHub
public sealed partial class Session
{
    private async ValueTask AfterSessionAsync(SessionState state, CancellationToken cancellationToken)
    {
        SessionRequest request = state.Request;
        _ = this.StateMarker(state: state, command: "clear", kind: "infra-failures");
        _ = this.StateMarker(state: state, command: "clear", kind: "preflight-failure");
        (int idle, bool noProgress) = request.IsPullRequest
            ? await this.PullRequestIdleAsync(state: state, cancellationToken: cancellationToken)
            : (0, false);

        if (request.IsIssue && request.Flag("ISSUE_IDLE_ADVANCE"))
        {
            idle = request.Number("ISSUE_INVOCATION_IDLE") + 1;
        }

        this.RecordOutcome(state: state, noProgress: noProgress);

        if (request.IsPullRequest)
        {
            this.SaveInvocationCounts(state: state, total: request.Number("PR_INVOCATION_TOTAL") + 1, idle: idle);
        }
        else if (request.IsIssue)
        {
            this.SaveInvocationCounts(state: state, total: request.Number("ISSUE_INVOCATION_TOTAL") + 1, idle: idle);
        }

        this._tools.Success("Completed one workflow phase for " + request.Item);

        if (request.IsPullRequest)
        {
            await this.SavePullRequestFingerprintsAsync(state, cancellationToken: cancellationToken);
        }
        else if (request.IsIssue)
        {
            await this.SaveIssueFingerprintAsync(state, cancellationToken: cancellationToken);
        }

        state.Answer.Verdict = SessionAnswer.Completed;
    }

    private void SaveInvocationCounts(SessionState state, int total, int idle)
    {
        SessionRequest request = state.Request;
        string directory = request.Text("SESSION_BASE_DIR");
        bool saved = this.StateWrite(
            state: state,
            arguments:
            [
                "save-invocations",
                "--session-dir",
                directory,
                "--type",
                request.ItemType,
                "--id",
                request.ItemId,
                "--total",
                Text(total),
                "--idle",
                Text(idle),
            ]
        );

        if (!saved)
        {
            throw new SessionDiedException(
                "Failed to write invocation guard file: "
                    + directory
                    + "/"
                    + request.ItemType
                    + "_"
                    + request.ItemId
                    + ".invocations"
            );
        }
    }

    private async ValueTask SavePullRequestFingerprintsAsync(SessionState state, CancellationToken cancellationToken)
    {
        SessionRequest request = state.Request;
        string issue = request.Text("ORIGINAL_ISSUE_ID");
        string? pullRequestFingerprint = await this.PullRequestFingerprintAsync(
            state: state,
            cancellationToken: cancellationToken
        );
        string? issueFingerprint =
            issue.Length > 0
                ? await this.IssueFingerprintAsync(state: state, number: issue, cancellationToken: cancellationToken)
                : string.Empty;

        if (pullRequestFingerprint is not null && issueFingerprint is not null)
        {
            this.SaveStateFile(
                state: state,
                name: "PullRequest_" + request.ItemId + ".fingerprint",
                value: pullRequestFingerprint,
                what: "fingerprint file"
            );

            if (issue.Length > 0)
            {
                this.SaveStateFile(
                    state: state,
                    name: "Issue_" + issue + ".fingerprint",
                    value: issueFingerprint,
                    what: "fingerprint file"
                );
            }
        }
        else
        {
            this._tools.Warn(
                "Failed to compute post-run fingerprint(s) for "
                    + request.Item
                    + " - skipping save, will re-evaluate next tick"
            );
        }

        if (state.PreCommentTime is not null)
        {
            this.SaveStateFile(
                state: state,
                name: "PullRequest_" + request.ItemId + ".last-agent-comment-seen",
                value: state.PreCommentTime,
                what: "last-agent-comment-seen state file"
            );
        }
        else
        {
            this._tools.Warn(
                "Failed to compute the pre-session last-agent-comment-seen for PR #"
                    + request.ItemId
                    + " in "
                    + request.ItemRepo
                    + ": a trusted comment may be re-evaluated as unaddressed next tick"
            );
        }
    }

    private async ValueTask SaveIssueFingerprintAsync(SessionState state, CancellationToken cancellationToken)
    {
        SessionRequest request = state.Request;
        string? fingerprint = await this.IssueFingerprintAsync(
            state: state,
            number: request.ItemId,
            cancellationToken: cancellationToken
        );

        if (fingerprint is null)
        {
            this._tools.Warn(
                "Failed to compute post-run fingerprint for Issue #"
                    + request.ItemId
                    + " in "
                    + request.ItemRepo
                    + " - skipping save, will re-evaluate next tick"
            );

            return;
        }

        this.SaveStateFile(
            state: state,
            name: "Issue_" + request.ItemId + ".fingerprint",
            value: fingerprint,
            what: "fingerprint file"
        );
    }

    // compute_pr_fingerprint: the pull request, the trusted logins and the inline review comments read now
    private async ValueTask<string?> PullRequestFingerprintAsync(
        SessionState state,
        CancellationToken cancellationToken
    )
    {
        SessionRequest request = state.Request;
        string? json = await this.FetchPullRequestJsonAsync(state, cancellationToken: cancellationToken);
        string trusted = request.Text("FINGERPRINT_TRUSTED");
        string? reviewComments =
            json is null || trusted.Length == 0
                ? null
                : await this.FetchCommentListAsync(
                    state: state,
                    read: "pr-review-comments",
                    cancellationToken: cancellationToken
                );

        if (json is null || reviewComments is null)
        {
            return null;
        }

        return Fingerprint(() =>
            this._fingerprints.PullRequest(
                pullRequestJson: json,
                trustedLoginsJson: trusted,
                reviewCommentsJson: reviewComments,
                schemaVersion: request.Number("FINGERPRINT_SCHEMA_VERSION")
            )
        );
    }

    // compute_issue_fingerprint: the Issue read now, the trusted logins and whether its plan is Approved on the board
    private async ValueTask<string?> IssueFingerprintAsync(
        SessionState state,
        string number,
        CancellationToken cancellationToken
    )
    {
        SessionRequest request = state.Request;
        string? json = await this.FetchIssueJsonAsync(
            state: state,
            number: number,
            cancellationToken: cancellationToken
        );
        string trusted = request.Text("FINGERPRINT_TRUSTED");

        if (json is null || trusted.Length == 0)
        {
            return null;
        }

        string approved = request.Text("PLAN_APPROVED");

        return Fingerprint(() =>
            this._fingerprints.Issue(
                issueJson: json,
                trustedLoginsJson: trusted,
                planApproved: approved.Length > 0 ? approved : "false",
                schemaVersion: request.Number("FINGERPRINT_SCHEMA_VERSION")
            )
        );
    }

    private static string? Fingerprint(Func<string> compute)
    {
        try
        {
            string fingerprint = compute();

            return fingerprint.Length > 0 ? fingerprint : null;
        }
        catch (FingerprintException)
        {
            return null;
        }
    }

    // mkdir -p SESSION_BASE_DIR, then the value and a newline over the file: either failing stops the run
    private void SaveStateFile(SessionState state, string name, string value, string what)
    {
        string directory = state.Request.Text("SESSION_BASE_DIR");

        if (!this._tools.MakeDirectories(directory))
        {
            throw new SessionDiedException("Failed to create session directory: " + directory);
        }

        string path = directory + "/" + name;

        if (!this._tools.WriteFile(path: path, content: Encoding.UTF8.GetBytes(value + "\n")))
        {
            throw new SessionDiedException("Failed to write " + what + ": " + path);
        }
    }
}
