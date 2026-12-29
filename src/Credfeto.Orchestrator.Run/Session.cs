using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Fingerprints;

namespace Credfeto.Orchestrator.Run;

// One work item's agent session and the steps after it (slice 127 of 128 of #252), as oneshot's main took them from
// the pre-session captures to the tick's exit: the captures, invoke_claude (the launch checks, the container made
// ready, its arguments, secrets and mounts, the run, the result read and judged), clean_ignored_files, then either the
// pre-flight/infra failure branch or the budget and idle accounting, the session outcome, the counters and the
// post-run fingerprints. Every temporary file and directory and every secret made for the container is removed on
// every path, at the point lib/podman removed it, and once more at the end for a path that died
public sealed partial class Session
{
    private const string PULL_REQUEST = "PullRequest";

    private readonly IFingerprintCalculator _fingerprints;
    private readonly ISessionTools _tools;
    private SessionState? _current;

    public Session(ISessionTools tools, IFingerprintCalculator fingerprints)
    {
        this._tools = tools;
        this._fingerprints = fingerprints;
    }

    // The EXIT trap's cleanup when a signal ends the tool mid-session: the temporary files and directories and the
    // secrets made so far removed, as a finally block does not run then
    public void Abandon()
    {
        SessionState? state = this._current;

        if (state is not null)
        {
            this.CleanupInvocation(state);
        }
    }

    public async ValueTask<SessionAnswer> RunAsync(SessionRequest request, CancellationToken cancellationToken)
    {
        SessionState state = new(request);
        this._current = state;

        try
        {
            this.Captures(state);
            bool preflightFailed = this.Invoke(state);
            this.CleanIgnoredFiles(state);

            if (preflightFailed)
            {
                this.InfraFailure(state);
            }
            else
            {
                await this.AfterSessionAsync(state, cancellationToken: cancellationToken);
            }
        }
        catch (SessionDiedException died)
        {
            state.Answer.Verdict = SessionAnswer.Died;
            state.Answer.DieMessage = died.Message;
        }
        finally
        {
            this.CleanupInvocation(state);
        }

        state.Answer.ImagePulled = state.Pulled;
        state.Answer.Memory = state.Memory;

        return state.Answer;
    }

    // main's captures before invoke_claude: the newest trusted comment the session is given, for every pull request,
    // and, when the idle advance applies, the board's status and the head commit
    private void Captures(SessionState state)
    {
        SessionRequest request = state.Request;

        if (!request.IsPullRequest)
        {
            return;
        }

        state.PreCommentTime = this.LatestTrustedComment(
            state: state,
            prJson: request.Text("PR_JSON"),
            trusted: request.Text("TRUSTED_LOGINS"),
            reviewComments: request.Text("PR_REVIEW_COMMENTS"),
            issueComments: request.Text("PR_ISSUE_COMMENTS")
        );

        if (request.Flag("PR_IDLE_ADVANCE"))
        {
            state.PreBoard = this.BoardStatus(state: state, itemType: PULL_REQUEST, number: request.ItemId);
            state.PreHead = request.Text("PR_HEAD_SHA");
        }
    }

    // clean_ignored_files: git clean -fdX of the checkout, through the tool; a failure has been warned about
    private void CleanIgnoredFiles(SessionState state)
    {
        SessionRequest request = state.Request;
        _ = this.GitDid(state: state, arguments: ["clean-ignored", "--repo", request.Text("REPO_WORK_DIR")]);
    }

    // Records die's notice and message: the caller throws what this returns
    private static SessionDiedException Dies(SessionState state, string message, string noticeKind, string noticeText)
    {
        state.Answer.NoticeKind = noticeKind;
        state.Answer.NoticeText = noticeText;

        return new(message);
    }

    // notify_discord_claude_error with the message, then die with it
    private static SessionDiedException DiesWithError(SessionState state, string message)
    {
        return Dies(state: state, message: message, noticeKind: "claude-error", noticeText: message);
    }
}
