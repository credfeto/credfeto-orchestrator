using System;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// A container that failed before Claude ran (slice 127 of 128 of #252): never charged to the invocation budget; a fault
// of the host counted and Blocked at its limit, the GitHub SSH-auth refusal a likely outage, the entrypoint refusing the
// item's checkout recorded against the image, and a count that cannot be read recording nothing
public sealed class SessionInfraTests : TestBase
{
    private const string NAME_IN_USE = "Error: the container name \"orchestrator-acme\" is already in use";

    private readonly FakeSessionTools _tools = new();

    [Fact]
    public async Task ANameConflictIsCountedAndIsNotAnOutageAsync()
    {
        this.FailBeforeClaude(errors: NAME_IN_USE);
        this._tools.Answer(words: "state infra-failures", status: 0, output: "1");

        SessionAnswer answer = await this.RunAsync(cancellationToken: this.CancellationToken());

        Assert.Equal(expected: SessionAnswer.Infra, actual: answer.Verdict);
        Assert.Equal(expected: SessionAnswer.Counted, actual: answer.InfraKind);
        Assert.False(condition: answer.Outage, userMessage: "not GitHub's");
        Assert.Equal(
            expected: 1,
            actual: this._tools.Count(
                "state save-infra-failures --session-dir /state/sessions --type Issue --id 7 --count 2"
            )
        );
        Assert.Contains(
            expected: "warn: Issue #7 in acme/r1: agent container failed before Claude started (pre-flight/infra failure, 2/5) - not counted against the invocation budget",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(expected: 0, actual: this._tools.Count("state save-invocations"));
        Assert.Empty(this._tools.Temporaries());
    }

    [Fact]
    public async Task AHostFaultAtItsLimitIsBlockedAsync()
    {
        this.FailBeforeClaude(errors: NAME_IN_USE);
        this._tools.Answer(words: "state infra-failures", status: 0, output: "4");

        SessionAnswer answer = await this.RunAsync(cancellationToken: this.CancellationToken());

        Assert.Equal(expected: SessionAnswer.Blocked, actual: answer.InfraKind);
        Assert.StartsWith(
            expectedStartString: "This item's agent container has failed 5 times in a row before Claude could even start",
            actualString: answer.BlockedReason,
            comparisonType: System.StringComparison.Ordinal
        );
        Assert.Equal(
            expected: "agent container failed 5 times in a row before Claude could even start - marking Blocked",
            actual: answer.StatusReason
        );
    }

    [Fact]
    public async Task TheGitHubSshAuthRefusalIsALikelyOutageAsync()
    {
        this.FailBeforeClaude(errors: "pre-flight: SSH key is not authorized to access GitHub\n");

        SessionAnswer answer = await this.RunAsync(cancellationToken: this.CancellationToken());

        Assert.True(condition: answer.Outage, userMessage: "a likely GitHub outage");
        Assert.Equal(expected: SessionAnswer.Counted, actual: answer.InfraKind);
    }

    [Fact]
    public async Task TheEntrypointRefusingTheCheckoutIsRecordedAgainstTheImageAndNeverBlockedAsync()
    {
        this.FailBeforeClaude(errors: "global.json asks for an SDK the image lacks\n");
        this._tools.Answer(words: "podman image-sha", status: 0, output: "img1\n");
        this._tools.Answer(words: "state record-preflight-failure", status: 0, output: "img1 2\n");

        SessionAnswer answer = await this.RunAsync(cancellationToken: this.CancellationToken());

        Assert.Equal(expected: SessionAnswer.Preflight, actual: answer.InfraKind);
        Assert.False(condition: answer.Outage, userMessage: "the item's own checkout");
        Assert.Equal(
            expected: 1,
            actual: this._tools.Count(
                "state record-preflight-failure --session-dir /state/sessions --type Issue --id 7 --image img1 --head abc123"
            )
        );
        Assert.Contains(
            expected: "warn: Issue #7 in acme/r1: agent container failed its pre-flight on 'issue-7' (abc123) with image img1 - skipping it until the image or the branch changes; not Blocked and not counted against the invocation budget",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(
            expected: 1,
            actual: this._tools.Count(
                "state save-infra-failures --session-dir /state/sessions --type Issue --id 7 --count 1"
            )
        );
    }

    [Fact]
    public async Task ACountThatCannotBeReadRecordsNothingAsync()
    {
        this.FailBeforeClaude(errors: NAME_IN_USE);
        this._tools.Answer(words: "state infra-failures", status: 2, output: string.Empty);

        SessionAnswer answer = await this.RunAsync(cancellationToken: this.CancellationToken());

        Assert.Equal(expected: SessionAnswer.Unreadable, actual: answer.InfraKind);
        Assert.Equal(expected: 0, actual: this._tools.Count("state save-infra-failures"));
        Assert.Equal(expected: 0, actual: this._tools.Count("state record-preflight-failure"));
    }

    [Fact]
    public async Task ARunWithAResultIsASessionEvenWhenPodmanFailedAsync()
    {
        this._tools.ContainerStatus = 1;

        SessionAnswer answer = await this.RunAsync(cancellationToken: this.CancellationToken());

        Assert.Equal(expected: SessionAnswer.Completed, actual: answer.Verdict);
    }

    [Fact]
    public async Task AToolThatNeverStartedTheContainerIsAPreflightFailureAsync()
    {
        this._tools.ContainerStatus = null;
        this._tools.Result = string.Empty;

        SessionAnswer answer = await this.RunAsync(cancellationToken: this.CancellationToken());

        Assert.Equal(expected: SessionAnswer.Infra, actual: answer.Verdict);
        Assert.Contains(
            expected: "warn: /opt/tool podman run-container failed (exit 125); the run not done",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    private void FailBeforeClaude(string errors)
    {
        this._tools.ContainerStatus = 1;
        this._tools.Result = string.Empty;
        this._tools.ContainerErrors = errors;
    }

    private ValueTask<SessionAnswer> RunAsync(CancellationToken cancellationToken)
    {
        return new Session(tools: this._tools, fingerprints: new FakeFingerprints()).RunAsync(
            SessionRequests.Issue(),
            cancellationToken: cancellationToken
        );
    }
}
