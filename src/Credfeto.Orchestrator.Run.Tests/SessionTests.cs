using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// A work item's session and the steps after it (slice 127 of 128 of #252): a session that ran is accounted for as main
// accounted for it, the container gets the arguments, mounts and secrets lib/podman gave it, and nothing made for the
// container outlives the run
public sealed class SessionTests : TestBase
{
    private const string CLAUDE_SECRET = "claude-oauth-orchestrator-acme";

    private readonly FakeSessionTools _tools = new();

    [Fact]
    public async Task ACompletedIssueSessionSavesItsCountersAndFingerprintAndSaysSoAsync()
    {
        SessionAnswer answer = await this.RunAsync(
            SessionRequests.Issue(),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: SessionAnswer.Completed, actual: answer.Verdict);
        Assert.Contains(
            expected: "success: Completed one workflow phase for Issue #7 in acme/r1",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(
            expected: 1,
            actual: this._tools.Count(
                "state save-invocations --session-dir /state/sessions --type Issue --id 7 --total 3 --idle 0"
            )
        );
        Assert.True(condition: this._tools.HasFile("/state/sessions/Issue_7.fingerprint"), userMessage: "fingerprint");
        Assert.Equal(expected: 1, actual: this._tools.Count("git clean-ignored --repo /work/r1"));
        Assert.Equal(
            expected: 1,
            actual: this._tools.Count(
                "state clear --session-dir /state/sessions --type Issue --id 7 --kind infra-failures"
            )
        );
    }

    [Fact]
    public async Task AnIdleIssueAdvanceChargesItsIdleCountAsync()
    {
        _ = await this.RunAsync(
            SessionRequests.Issue(("ISSUE_IDLE_ADVANCE", "1"), ("ISSUE_INVOCATION_IDLE", "2")),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(
            expected: 1,
            actual: this._tools.Count(
                "state save-invocations --session-dir /state/sessions --type Issue --id 7 --total 3 --idle 3"
            )
        );
    }

    [Fact]
    public async Task TheContainerRunsClaudeAfterTheImageWithThePromptLastAsync()
    {
        _ = await this.RunAsync(SessionRequests.Issue(), cancellationToken: this.CancellationToken());

        int image = this._tools.RunArguments.FindIndex(word =>
            StringComparer.Ordinal.Equals(x: word, y: "registry.example/agent:latest")
        );
        Assert.True(condition: image > 0, userMessage: "the image follows the run options");
        Assert.Equal(
            expected: ["--model", "opusplan", "--print", "--output-format", "json", "--permission-mode", "dontAsk"],
            actual: this._tools.RunArguments.Skip(image + 1).Take(7),
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(expected: "--", actual: this._tools.RunArguments[^2]);
        Assert.Equal(expected: "Do the work", actual: this._tools.RunArguments[^1]);
        Assert.Equal(expected: "run", actual: this._tools.RunArguments[0]);
        Assert.Contains(
            expected: "--memory=8g",
            collection: this._tools.RunArguments,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task TheOwnerTokenOnlyReachesPodmanAsASecretAndIsRemovedAfterTheRunAsync()
    {
        _ = await this.RunAsync(SessionRequests.Issue(), cancellationToken: this.CancellationToken());

        Assert.Equal(expected: [(CLAUDE_SECRET, SessionRequests.TOKEN)], actual: this._tools.Created);
        Assert.DoesNotContain(this._tools.Calls, call =>
            call.Contains(value: SessionRequests.TOKEN, comparisonType: StringComparison.Ordinal)
        );
        Assert.DoesNotContain(this._tools.Lines, line =>
            line.Contains(value: SessionRequests.TOKEN, comparisonType: StringComparison.Ordinal)
        );
        Assert.DoesNotContain(this._tools.RunArguments, word =>
            word.Contains(value: SessionRequests.TOKEN, comparisonType: StringComparison.Ordinal)
        );
        Assert.Contains(
            expected: CLAUDE_SECRET + ",type=env,target=CLAUDE_CODE_OAUTH_TOKEN",
            collection: this._tools.RunArguments,
            comparer: StringComparer.Ordinal
        );
        int run = this._tools.Calls.FindIndex(call =>
            call.StartsWith(value: "podman run-container", comparisonType: StringComparison.Ordinal)
        );
        int removed = this._tools.Calls.FindLastIndex(call =>
            StringComparer.Ordinal.Equals(x: call, y: "podman remove-secrets --name " + CLAUDE_SECRET)
        );
        Assert.True(condition: removed > run, userMessage: "the secret is removed after the run");
    }

    [Fact]
    public async Task TheEnterpriseAndKnowledgeBaseTokensAreRootOnlyMountedSecretsAsync()
    {
        _ = await this.RunAsync(
            SessionRequests.Issue(("GH_ENTERPRISE_TOKEN", "ghe-value"), ("KB_MCP_TOKEN", "kb-value")),
            cancellationToken: this.CancellationToken()
        );

        Assert.Contains(
            expected: ("gh-enterprise-token-orchestrator-acme", "ghe-value"),
            collection: this._tools.Created
        );
        Assert.Contains(expected: ("kb-mcp-token-orchestrator-acme", "kb-value"), collection: this._tools.Created);
        Assert.Contains(
            expected: "gh-enterprise-token-orchestrator-acme,type=mount,target=gh-token,uid=0,gid=0,mode=0400",
            collection: this._tools.RunArguments,
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expected: "kb-mcp-token-orchestrator-acme,type=mount,target=kb-mcp-token,uid=0,gid=0,mode=0400",
            collection: this._tools.RunArguments,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task EverySecretIsRemovedFirstEvenWithNoTokenAndTheOldNamesAreSweptAsync()
    {
        _ = await this.RunAsync(
            SessionRequests.Issue(("OWNER_TOKEN", string.Empty)),
            cancellationToken: this.CancellationToken()
        );

        Assert.Empty(this._tools.Created);
        Assert.Equal(
            expected: 1,
            actual: this._tools.Count("podman remove-secrets --name claude-oauth-acme --name gh-enterprise-token")
        );
        Assert.Equal(
            expected: 1,
            actual: this._tools.Count("podman remove-secrets --name kb-mcp-token-orchestrator-acme")
        );
        Assert.DoesNotContain(
            expected: "--secret",
            collection: this._tools.RunArguments,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task NoTemporaryFileOrDirectoryOutlivesACompletedRunAsync()
    {
        _ = await this.RunAsync(SessionRequests.Issue(), cancellationToken: this.CancellationToken());

        Assert.Empty(this._tools.Temporaries());
    }

    [Fact]
    public async Task ATimedOutSessionDiesWithItsNoticeRecordedAndLeavesNothingBehindAsync()
    {
        this._tools.ContainerStatus = 124;

        SessionAnswer answer = await this.RunAsync(
            SessionRequests.Issue(),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: SessionAnswer.Died, actual: answer.Verdict);
        Assert.Equal(
            expected: "Agent container orchestrator-acme timed out after 90 minutes",
            actual: answer.DieMessage
        );
        Assert.Equal(expected: "claude-error", actual: answer.NoticeKind);
        Assert.Equal(
            expected: 1,
            actual: this._tools.Count("podman remove-container --name orchestrator-acme --hide-output")
        );
        Assert.Equal(expected: 1, actual: this._tools.Count("state session-outcome"));
        Assert.True(
            condition: this._tools.Count("podman remove-secrets --name " + CLAUDE_SECRET) >= 2,
            userMessage: "removed before it was made and again on the way out"
        );
        Assert.Empty(this._tools.Temporaries());
        Assert.Equal(expected: 0, actual: this._tools.Count("state save-invocations"));
    }

    [Fact]
    public async Task TheStartedMarkComesBeforeTheContainerAndNeverForAPromptTooLongAsync()
    {
        _ = await this.RunAsync(SessionRequests.Issue(), cancellationToken: this.CancellationToken());
        Assert.True(condition: this._tools.Started, userMessage: "marked before the run");

        FakeSessionTools tools = new();
        tools.Answer(words: "prompt check-length", status: 3, output: "200001\n");
        SessionAnswer answer = await new Session(tools: tools, fingerprints: new FakeFingerprints()).RunAsync(
            SessionRequests.Issue(),
            cancellationToken: this.CancellationToken()
        );

        Assert.False(condition: tools.Started, userMessage: "nothing started");
        Assert.Equal(
            expected: "Prompt is too long: 200001 characters exceeds limit of 100000",
            actual: answer.DieMessage
        );
        Assert.Equal(expected: "Prompt is too long: 200001 characters (max 100000)", actual: answer.NoticeText);
        Assert.Equal(expected: 0, actual: tools.Count("podman"));
    }

    [Fact]
    public async Task ALeftoverRunningContainerStopsTheLaunchAsync()
    {
        this._tools.Answer(words: "podman container-exists", status: 0, output: string.Empty);
        this._tools.Answer(words: "podman container-running", status: 0, output: string.Empty);

        SessionAnswer answer = await this.RunAsync(
            SessionRequests.Issue(),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(
            expected: "Container orchestrator-acme already exists and is running - remove it manually before running",
            actual: answer.DieMessage
        );
        Assert.False(condition: this._tools.Started, userMessage: "no run");
    }

    [Fact]
    public async Task ASecretFileUntrackedInTheCheckoutIsMaskedAndATrackedOneIsNotAsync()
    {
        this._tools.RepositoryFiles.AddRange(["config/.env", "keys/server.pem", ".env.example", "src/a.cs"]);
        this._tools.Answer(words: "git -C /work/r1 ls-files -z", status: 0, output: "keys/server.pem\0src/a.cs\0");

        _ = await this.RunAsync(SessionRequests.Issue(), cancellationToken: this.CancellationToken());

        Assert.Contains(
            expected: "/dev/null:/workspace/config/.env:ro",
            collection: this._tools.RunArguments,
            comparer: StringComparer.Ordinal
        );
        Assert.DoesNotContain(
            expected: "/dev/null:/workspace/keys/server.pem:ro",
            collection: this._tools.RunArguments,
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expected: "warn: Masking secret-bearing files in the agent container: config/.env",
            collection: this._tools.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task AMissingSecretPatternListStopsTheLaunchAsync()
    {
        _ = this._tools.Delete("/secrets/secret-files");

        SessionAnswer answer = await this.RunAsync(
            SessionRequests.Issue(),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(
            expected: "Secret file pattern list /secrets/secret-files is missing or unreadable",
            actual: answer.DieMessage
        );
        Assert.Empty(this._tools.Temporaries());
    }

    private ValueTask<SessionAnswer> RunAsync(SessionRequest request, CancellationToken cancellationToken)
    {
        return new Session(tools: this._tools, fingerprints: new FakeFingerprints()).RunAsync(
            request,
            cancellationToken: cancellationToken
        );
    }
}
