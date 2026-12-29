using System;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The session's result (slice 127 of 128 of #252): an errored session always dies (a rate limit saving its resume time
// or asking for the message's report), a result that cannot be read stops the run with the outcome recorded, and the
// denials and a stalled outcome are handed back for oneshot's notices
public sealed class SessionResultTests : TestBase
{
    private readonly FakeSessionTools _tools = new();

    [Fact]
    public async Task ARateLimitSavesTheResumeTimeAndDiesAsync()
    {
        this.Errored(apiStatus: "429");
        this._tools.Answer(words: "podman rate-limit-resume", status: 0, output: "1767000000\n");

        SessionAnswer answer = await this.RunAsync(cancellationToken: this.CancellationToken());

        Assert.Equal(expected: SessionAnswer.Died, actual: answer.Verdict);
        Assert.Equal(expected: "Claude rate limited: You have hit your limit", actual: answer.DieMessage);
        Assert.Equal(expected: "rate-limited", actual: answer.NoticeKind);
        Assert.Equal(expected: "1767000000", actual: answer.NoticeExtra);
        Assert.False(condition: answer.ReportUnparseable, userMessage: "a reset time was read");
        Assert.Equal(expected: 1, actual: this._tools.Count("state save-rate-limit"));
        Assert.Equal(expected: 1, actual: this._tools.Count("state session-outcome"));
        Assert.Empty(this._tools.Temporaries());
    }

    [Fact]
    public async Task ARateLimitWithNoReadableResetTimeAsksForItsReportAsync()
    {
        this.Errored(apiStatus: "429");
        this._tools.Answer(words: "podman rate-limit-resume", status: 1, output: string.Empty);

        SessionAnswer answer = await this.RunAsync(cancellationToken: this.CancellationToken());

        Assert.True(condition: answer.ReportUnparseable, userMessage: "reported");
        Assert.Equal(expected: string.Empty, actual: answer.NoticeExtra);
        Assert.Equal(expected: 0, actual: this._tools.Count("state save-rate-limit"));
    }

    [Fact]
    public async Task ARateLimitTheToolCannotJudgeIsNeitherSavedNorReportedAsync()
    {
        this.Errored(apiStatus: "429");
        this._tools.Answer(words: "podman rate-limit-resume", status: 2, output: string.Empty);

        SessionAnswer answer = await this.RunAsync(cancellationToken: this.CancellationToken());

        Assert.False(condition: answer.ReportUnparseable, userMessage: "not reported");
        Assert.Equal(expected: 0, actual: this._tools.Count("state save-rate-limit"));
        Assert.Equal(expected: "rate-limited", actual: answer.NoticeKind);
    }

    [Fact]
    public async Task AnyOtherErrorDiesWithAClaudeErrorNoticeAsync()
    {
        this.Errored(apiStatus: "500");

        SessionAnswer answer = await this.RunAsync(cancellationToken: this.CancellationToken());

        Assert.Equal(expected: "Claude invocation failed: You have hit your limit", actual: answer.DieMessage);
        Assert.Equal(expected: "claude-error", actual: answer.NoticeKind);
        Assert.Equal(expected: 0, actual: this._tools.Count("podman rate-limit-resume"));
        Assert.Contains(
            expected: "note: Claude error: You have hit your limit",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task AnIsErrorTheToolCannotReadIsTakenForAnErrorAsync()
    {
        this._tools.Answer(words: "podman result-is-error", status: 2, output: string.Empty);

        SessionAnswer answer = await this.RunAsync(cancellationToken: this.CancellationToken());

        Assert.Equal(expected: SessionAnswer.Died, actual: answer.Verdict);
        Assert.Equal(expected: 0, actual: this._tools.Count("state save-invocations"));
    }

    [Fact]
    public async Task AResultTextTheToolCannotReadStopsTheRunWithTheOutcomeRecordedAsync()
    {
        this._tools.Answer(words: "podman result-text", status: 2, output: string.Empty);

        SessionAnswer answer = await this.RunAsync(cancellationToken: this.CancellationToken());

        Assert.Equal(
            expected: "Claude's result could not be read: /opt/tool podman gave no answer",
            actual: answer.DieMessage
        );
        Assert.Equal(expected: 1, actual: this._tools.Count("state session-outcome"));
        Assert.Equal(expected: string.Empty, actual: answer.NoticeKind);
    }

    [Fact]
    public async Task ARunWithNoResultObjectDiesAsync()
    {
        this._tools.Answer(words: "podman result-object-check", status: 0, output: "false\n");

        SessionAnswer answer = await this.RunAsync(cancellationToken: this.CancellationToken());

        Assert.Equal(expected: "Claude did not return a result object", actual: answer.DieMessage);
        Assert.Empty(this._tools.Temporaries());
    }

    [Fact]
    public async Task PermissionDenialsAreWarnedAndHandedBackForTheNoticeAsync()
    {
        this._tools.Answer(words: "podman denials-summary", status: 0, output: "- Bash: git push\n- Write: a.txt\n");

        SessionAnswer answer = await this.RunAsync(cancellationToken: this.CancellationToken());

        Assert.Equal(expected: "- Bash: git push\n- Write: a.txt", actual: answer.DenialsSummary);
        Assert.Equal(expected: "2", actual: answer.DenialsCount);
        Assert.Contains(
            expected: "warn: Claude reported 2 permission denial(s) for acme/r1:\n- Bash: git push\n- Write: a.txt",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task AStalledSessionIsHandedBackForTheAlertAsync()
    {
        this._tools.Answer(words: "podman tool-denied-quit", status: 0, output: string.Empty);
        this._tools.Answer(words: "state session-outcome", status: 0, output: "stalled\n");

        SessionAnswer answer = await this.RunAsync(cancellationToken: this.CancellationToken());

        Assert.True(condition: answer.Stalled, userMessage: "stalled");
        Assert.Equal(expected: "All done", actual: answer.StalledText);
        Assert.Equal(expected: SessionAnswer.Completed, actual: answer.Verdict);
    }

    [Fact]
    public async Task AnOutcomeTheToolCannotJudgeIsNeitherRecordedNorAlertedAsync()
    {
        this._tools.Answer(words: "state session-outcome", status: 0, output: "maybe\n");

        SessionAnswer answer = await this.RunAsync(cancellationToken: this.CancellationToken());

        Assert.False(condition: answer.Stalled, userMessage: "no alert");
        Assert.Equal(expected: 0, actual: this._tools.Count("state append-session-denials"));
    }

    private void Errored(string apiStatus)
    {
        this._tools.Answer(words: "podman result-is-error", status: 0, output: "true\n");
        this._tools.Answer(words: "podman result-api-error-status", status: 0, output: apiStatus + "\n");
        this._tools.Answer(words: "podman result-error-text", status: 0, output: "You have hit your limit\n");
    }

    private ValueTask<SessionAnswer> RunAsync(CancellationToken cancellationToken)
    {
        return new Session(tools: this._tools, fingerprints: new FakeFingerprints()).RunAsync(
            SessionRequests.Issue(),
            cancellationToken: cancellationToken
        );
    }
}
