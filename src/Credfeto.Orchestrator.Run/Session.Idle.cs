using System;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// main's idle accounting for a pull request whose session was an unchanged phase advance (slice 127 of 128 of #252):
// not charged when CI is still pending on a fresh re-read, when someone else holds the pull request, or when the board,
// a trusted comment or the head commit moved; a clean review the session reported but left unrecorded advances the
// board itself (neither charged nor reset); otherwise the idle budget is charged. Returns the new idle count and
// whether the no-progress branch ran
public sealed partial class Session
{
    private async ValueTask<(int Idle, bool NoProgress)> PullRequestIdleAsync(
        SessionState state,
        CancellationToken cancellationToken
    )
    {
        SessionRequest request = state.Request;
        int idle = request.Number("PR_INVOCATION_IDLE");

        if (!request.Flag("PR_IDLE_ADVANCE"))
        {
            return (0, false);
        }

        string? postJson = await this.FetchPullRequestJsonAsync(state, cancellationToken: cancellationToken);
        string[]? fields = postJson is null ? null : this.ReadPullRequestFields(state: state, prJson: postJson);

        if (postJson is not null && fields is not null)
        {
            postJson = this.AnnotateRequiredChecks(state: state, prJson: postJson);
            postJson = this.AnnotateHeadCheckRuns(state: state, prJson: postJson, fields: fields);
        }

        string prefix = "PR #" + request.ItemId + " in " + request.ItemRepo + ": ";

        if (
            fields is not null
            && postJson is not null
            && this.HasPendingChecks(state: state, prJson: postJson, quiet: false)
        )
        {
            this._tools.Info(prefix + "still CI-pending after this session - not counting it against the idle budget");

            return (idle, false);
        }

        if (
            fields is not null
            && postJson is not null
            && AssignedToAnother(request: request, prJson: postJson, fields: fields)
        )
        {
            this._tools.Info(
                prefix
                    + "assigned to another user after this session, so the session stopped at the assign step - not counting it against the idle budget"
            );

            return (idle, false);
        }

        return await this.JudgeProgressAsync(
            state: state,
            postJson: fields is null ? null : postJson,
            fields: fields,
            idle: idle,
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask<(int Idle, bool NoProgress)> JudgeProgressAsync(
        SessionState state,
        string? postJson,
        string[]? fields,
        int idle,
        CancellationToken cancellationToken
    )
    {
        SessionRequest request = state.Request;
        string prefix = "PR #" + request.ItemId + " in " + request.ItemRepo + ": ";
        string postBoard = this.BoardStatus(state: state, itemType: PULL_REQUEST, number: request.ItemId);
        string postHead = fields is null ? string.Empty : fields[HEAD_SHA];
        SessionOutput? progress = this.ProgressReason(
            state: state,
            postBoard: postBoard,
            postComment: string.Empty,
            postHead: postHead
        );

        if (progress is not { Status: 0 } && state.PreCommentTime is not null)
        {
            string postComment = await this.FetchLatestTrustedCommentAsync(
                state: state,
                prJson: postJson,
                cancellationToken: cancellationToken
            ) ?? string.Empty;
            progress = this.ProgressReason(
                state: state,
                postBoard: postBoard,
                postComment: postComment,
                postHead: postHead
            );
        }

        string reason = progress?.Trimmed ?? string.Empty;

        if (reason.Length > 0)
        {
            this._tools.Info(prefix + "not charging this session against the idle budget (" + reason + ")");

            return (0, false);
        }

        string? next = this.CleanReviewAdvance(state: state, postBoard: postBoard);

        if (next is not null)
        {
            this.AdvanceCleanReview(state: state, next: next);

            return (idle, false);
        }

        string charged = Text(idle + 1) + "/" + request.Text("MAX_PR_IDLE_INVOCATIONS");
        this._tools.Info(
            prefix
                + "no progress this session (board, non-orchestrator trusted comments and head commit unchanged), idle budget charged ("
                + charged
                + ")"
        );

        return (idle + 1, true);
    }

    // pr_session_progress_reason (checks session-progress-reason)
    private SessionOutput? ProgressReason(SessionState state, string postBoard, string postComment, string postHead)
    {
        return this.Checks(
            state: state,
            query: "session-progress-reason",
            arguments:
            [
                "--pre-board",
                state.PreBoard,
                "--post-board",
                postBoard,
                "--pre-comment-ts",
                state.PreCommentTime ?? string.Empty,
                "--post-comment-ts",
                postComment,
                "--pre-head",
                state.PreHead,
                "--post-head",
                postHead,
            ]
        );
    }

    // pr_clean_review_board_advance: the status after a review board the session left where it was, when its final
    // message reports a clean review
    private string? CleanReviewAdvance(SessionState state, string postBoard)
    {
        SessionRequest request = state.Request;
        string pre = state.PreBoard;

        if (
            request.Text("WF_PROJECT_ID").Length == 0
            || pre.Length == 0
            || StringComparer.Ordinal.Equals(x: pre, y: UNKNOWN_STATUS)
            || !StringComparer.Ordinal.Equals(x: pre, y: postBoard)
        )
        {
            return null;
        }

        string? next = pre switch
        {
            "AI Review" => "AI Security Review",
            "AI Security Review" => "AI Coverage",
            _ => null,
        };

        return next is not null && this.IsCleanReview(state) ? next : null;
    }

    // claude_result_indicates_clean_review: never for an empty message
    private bool IsCleanReview(SessionState state)
    {
        SessionRequest request = state.Request;

        return state.ResultText.Length > 0
            && this.TextMatches(
                state: state,
                query: "clean-review",
                text: state.ResultText,
                arguments:
                [
                    "--clean-marker",
                    request.Text("REVIEW_RESULT_CLEAN_MARKER"),
                    "--findings-marker",
                    request.Text("REVIEW_RESULT_FINDINGS_MARKER"),
                    "--clean",
                    request.Text("CLEAN_REVIEW"),
                    "--findings",
                    request.Text("REVIEW_FINDINGS"),
                    "--negated",
                    request.Text("REVIEW_FINDINGS_NEGATED"),
                ]
            );
    }

    // The board moved and the phase's status comment posted, as the review phase would have
    private void AdvanceCleanReview(SessionState state, string next)
    {
        SessionRequest request = state.Request;
        string prefix = "PR #" + request.ItemId + " in " + request.ItemRepo + ": ";
        this._tools.Info(
            prefix
                + "the session reported a clean review but left the board at "
                + state.PreBoard
                + " - advancing it to "
                + next
                + " and not charging the idle budget"
        );
        this.UpdateBoard(state: state, itemType: PULL_REQUEST, number: request.ItemId, status: next);
        string comment = this.Checks(
            state: state,
            query: "clean-review-comment",
            arguments: ["--status", next]
        )?.Trimmed
            ?? string.Empty;
        SessionOutput posted = this._tools.GitHub(
            arguments: ["pr", "comment", request.ItemId, "--repo", request.ItemRepo, "--body", comment],
            input: null
        );

        if (posted.Status != 0)
        {
            this._tools.Warn(prefix + "failed to post the clean-review status comment");
        }
    }
}
