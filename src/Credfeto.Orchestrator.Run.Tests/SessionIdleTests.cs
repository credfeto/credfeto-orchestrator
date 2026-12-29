using System;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// A pull request's idle accounting after its session (slice 127 of 128 of #252): an unchanged phase advance is charged
// only when nothing moved, CI was not still pending and no one else holds the pull request; the newest trusted comment
// the session was given is saved as seen
public sealed class SessionIdleTests : TestBase
{
    private const string SAVED =
        "state save-invocations --session-dir /state/sessions --type PullRequest --id 9 --total 4 --idle ";

    private readonly FakeSessionTools _tools = new();

    public SessionIdleTests()
    {
        this._tools.Answer(
            words: "discovery pr-fields-for",
            status: 0,
            output: SessionRequests.PullRequestFields(head: "head1", assignedToAnother: false)
        );
    }

    [Fact]
    public async Task ASessionThatIsNotAnIdleAdvanceResetsTheIdleCountAsync()
    {
        _ = await this.RunAsync(SessionRequests.PullRequest(), cancellationToken: this.CancellationToken());

        Assert.Equal(expected: 1, actual: this._tools.Count(SAVED + "0"));
        Assert.Equal(expected: 0, actual: this._tools.Count("checks session-progress-reason"));
    }

    [Fact]
    public async Task AnIdleAdvanceWithNothingMovedIsChargedAndJudgedForAStallAsync()
    {
        _ = await this.RunAsync(IdleAdvance(), cancellationToken: this.CancellationToken());

        Assert.Equal(expected: 1, actual: this._tools.Count(SAVED + "2"));
        Assert.Equal(
            expected: 1,
            actual: this._tools.Count("state session-outcome --quit 0 --denials 0 --no-progress 1")
        );
        Assert.Contains(
            expected: "info: PR #9 in acme/r1: no progress this session (board, non-orchestrator trusted comments and head commit unchanged), idle budget charged (2/5)",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task CiStillPendingAfterTheSessionIsNotChargedAsync()
    {
        this._tools.Answer(words: "predicate pr-has-pending-ci-checks", status: 0, output: string.Empty);

        _ = await this.RunAsync(IdleAdvance(), cancellationToken: this.CancellationToken());

        Assert.Equal(expected: 1, actual: this._tools.Count(SAVED + "1"));
        Assert.Contains(
            expected: "info: PR #9 in acme/r1: still CI-pending after this session - not counting it against the idle budget",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task APullRequestSomeoneElseHoldsIsNotChargedAsync()
    {
        this._tools.Answer(
            words: "discovery pr-fields-for",
            status: 0,
            output: SessionRequests.PullRequestFields(head: "head1", assignedToAnother: true)
        );

        _ = await this.RunAsync(IdleAdvance(), cancellationToken: this.CancellationToken());

        Assert.Equal(expected: 1, actual: this._tools.Count(SAVED + "1"));
    }

    [Fact]
    public async Task ProgressTheSessionMadeResetsTheIdleCountAsync()
    {
        this._tools.Answer(words: "checks session-progress-reason", status: 0, output: "the head commit moved\n");

        _ = await this.RunAsync(IdleAdvance(), cancellationToken: this.CancellationToken());

        Assert.Equal(expected: 1, actual: this._tools.Count(SAVED + "0"));
        Assert.Contains(
            expected: "info: PR #9 in acme/r1: not charging this session against the idle budget (the head commit moved)",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task TheNewestTrustedCommentTheSessionWasGivenIsSavedAsSeenAsync()
    {
        this._tools.Answer(
            words: "predicate pr-latest-trusted-comment-timestamp",
            status: 0,
            output: "2026-12-01T10:00:00Z\n"
        );

        _ = await this.RunAsync(SessionRequests.PullRequest(), cancellationToken: this.CancellationToken());

        Assert.Equal(
            expected: "2026-12-01T10:00:00Z\n",
            actual: System.Text.Encoding.UTF8.GetString(
                this._tools.ReadFile("/state/sessions/PullRequest_9.last-agent-comment-seen") ?? []
            )
        );
        Assert.True(
            condition: this._tools.HasFile("/state/sessions/PullRequest_9.fingerprint"),
            userMessage: "fingerprint"
        );
    }

    [Fact]
    public async Task AFingerprintThatCannotBeWorkedOutOnlyWarnsAsync()
    {
        this._tools.GitHubAnswer = SessionOutput.Of(status: 1, output: string.Empty);

        SessionAnswer answer = await this.RunAsync(
            SessionRequests.PullRequest(),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: SessionAnswer.Completed, actual: answer.Verdict);
        Assert.Contains(
            expected: "warn: Failed to compute post-run fingerprint(s) for PullRequest #9 in acme/r1 - skipping save, will re-evaluate next tick",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.False(
            condition: this._tools.HasFile("/state/sessions/PullRequest_9.fingerprint"),
            userMessage: "not saved"
        );
    }

    private static SessionRequest IdleAdvance()
    {
        return SessionRequests.PullRequest(("PR_IDLE_ADVANCE", "1"));
    }

    private ValueTask<SessionAnswer> RunAsync(SessionRequest request, CancellationToken cancellationToken)
    {
        return new Session(tools: this._tools, fingerprints: new FakeFingerprints()).RunAsync(
            request,
            cancellationToken: cancellationToken
        );
    }
}
