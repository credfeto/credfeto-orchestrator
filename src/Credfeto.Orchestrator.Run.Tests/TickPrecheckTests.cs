using System;
using System.Linq;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// prepare_precheck_section for the tick (slice 128 of 128 of #252): the result cached by SHA, the run on a detached
// checkout put back afterwards, and the section for each status
public sealed class TickPrecheckTests : TestBase
{
    private const string SHA = "0123abcd";

    private const string CACHE = TickCases.SESSION_DIR + "/pr-5.precheck";

    private const string FAILING_LOG = "PRECHECK START\nlint....Failed\n- hook id: lint\nbad line\n";

    [Fact]
    public async Task OffIsAnEmptySectionAsync()
    {
        FakeTickTools tools = Ready();

        TickPrecheck result = await this.PrecheckAsync(
            tools: tools,
            settings: TickCases.Settings() with
            {
                PrecheckTimeoutMinutes = "0",
            },
            sha: SHA
        );

        Assert.Equal(
            expected: new(Section: string.Empty, SessionLog: string.Empty, RestoreFailed: false),
            actual: result
        );
        Assert.Empty(tools.Calls);
    }

    [Fact]
    public async Task NoShaIsAnEmptySectionAsync()
    {
        FakeTickTools tools = Ready();

        TickPrecheck result = await this.PrecheckAsync(tools: tools, settings: TickCases.Settings(), sha: string.Empty);

        Assert.Equal(expected: string.Empty, actual: result.Section);
        Assert.Empty(tools.Calls);
    }

    [Fact]
    public async Task ACachedResultIsNotRunAgainAsync()
    {
        FakeTickTools tools = Ready();
        tools.Answer(prefix: "tool state precheck-result", status: 0, output: "fail\n");
        tools.FileTexts[CACHE + ".summary"] = "  - cached-hook\n";
        tools.FileTexts[CACHE + ".log"] = "old log";

        TickPrecheck result = await this.PrecheckAsync(tools: tools, settings: TickCases.Settings(), sha: SHA);

        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.Contains("run-container", StringComparison.Ordinal)
        );
        Assert.Contains(
            collection: tools.Lines,
            expected: "info pre-commit-check result for pr-5 at " + SHA + " is cached (fail), not running it again",
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "cached-hook",
            actualString: result.Section,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(expected: CACHE + ".log", actual: result.SessionLog);
    }

    [Fact]
    public async Task AFailingRunIsCachedWithItsSummaryAndTheCheckoutPutBackAsync()
    {
        FakeTickTools tools = Ready();
        tools.RunLog = FAILING_LOG;
        tools.RunStatus = 1;

        TickPrecheck result = await this.PrecheckAsync(tools: tools, settings: TickCases.Settings(), sha: SHA);

        Assert.Equal(expected: "  - lint\n      bad line", actual: tools.FileTexts[CACHE + ".summary"]);
        Assert.Equal(expected: FAILING_LOG, actual: tools.FileTexts[CACHE + ".log"]);
        Assert.False(tools.FileTexts.ContainsKey(CACHE + ".log.tmp"), userMessage: "temporary log moved");
        Assert.Contains(
            collection: tools.Calls,
            expected: "tool state save-precheck-result --session-dir "
                + TickCases.SESSION_DIR
                + " --key pr-5 --sha "
                + SHA
                + " --status fail",
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            collection: tools.Calls,
            expected: "tool git checkout-detached --repo " + TickCases.WORK_DIR + " --commit " + SHA,
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(
            expected: "tool git restore-checkout --repo " + TickCases.WORK_DIR + " --ref main",
            actual: tools.Calls[^2]
        );
        Assert.Contains(
            expectedSubstring: "lint",
            actualString: result.Section,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(expected: CACHE + ".log", actual: result.SessionLog);
        Assert.False(condition: result.RestoreFailed, userMessage: "restored");
        Assert.Contains(
            collection: tools.RunInput.Split('\0'),
            expected: "ORCHESTRATOR_PRECHECK=1",
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task ATimedOutRunIsCachedWithTheTailAsync()
    {
        FakeTickTools tools = Ready();
        tools.RunLog = "PRECHECK START\nstill going\n";
        tools.RunStatus = 124;

        TickPrecheck result = await this.PrecheckAsync(tools: tools, settings: TickCases.Settings(), sha: SHA);

        Assert.Equal(expected: "      PRECHECK START\n      still going", actual: tools.FileTexts[CACHE + ".summary"]);
        Assert.Contains(collection: tools.Calls, filter: static call =>
            call.EndsWith("--status timeout", StringComparison.Ordinal)
        );
        Assert.Contains(
            collection: tools.Lines,
            expected: "warn pre-commit-check timed out after 10 minutes for pr-5 at "
                + SHA
                + "; the session carries on without a result",
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "did not finish on " + SHA + " within 10 minutes",
            actualString: result.Section,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "      still going",
            actualString: result.Section,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ARunThatNeverStartedIsAnErrorAndNotCachedAsync()
    {
        FakeTickTools tools = Ready();
        tools.RunLog = "image entrypoint broke\n";
        tools.RunStatus = 2;

        TickPrecheck result = await this.PrecheckAsync(tools: tools, settings: TickCases.Settings(), sha: SHA);

        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.Contains("save-precheck-result", StringComparison.Ordinal)
        );
        Assert.False(tools.FileTexts.ContainsKey(CACHE + ".log.tmp"), userMessage: "temporary log removed");
        Assert.Equal(expected: string.Empty, actual: result.SessionLog);
        Assert.Contains(
            collection: tools.Lines,
            expected: "warn pre-commit-check could not run for pr-5 at "
                + SHA
                + ": pre-commit-check did not start in the agent image (exit"
                + " 2); the session carries on without a result",
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "could not run on "
                + SHA
                + " (pre-commit-check did not start in the agent image (exit 2))",
            actualString: result.Section,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ACommitNotInTheCloneIsAnErrorWithoutARunAsync()
    {
        FakeTickTools tools = Ready();
        tools.Answer(prefix: "git -C " + TickCases.WORK_DIR + " cat-file", status: 1);

        TickPrecheck result = await this.PrecheckAsync(tools: tools, settings: TickCases.Settings(), sha: SHA);

        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.StartsWith("tool git", StringComparison.Ordinal)
        );
        Assert.Contains(
            collection: tools.Lines,
            expected: "warn pre-commit-check could not run for pr-5 at "
                + SHA
                + ": commit "
                + SHA
                + " is not in the orchestrator's clone; the session carries on without a result",
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "the pre-check could not run on "
                + SHA
                + " (commit "
                + SHA
                + " is not in the orchestrator's clone)",
            actualString: result.Section,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AFailedRestoreIsReportedAsync()
    {
        FakeTickTools tools = Ready();
        tools.RunLog = "PRECHECK START\nall fine\n";
        tools.RunStatus = 0;
        tools.Answer(prefix: "tool git restore-checkout", status: 1);

        TickPrecheck result = await this.PrecheckAsync(tools: tools, settings: TickCases.Settings(), sha: SHA);

        Assert.True(condition: result.RestoreFailed, userMessage: "restore failed");
        Assert.Contains(
            collection: tools.Lines,
            expected: "warn Failed to return acme/widgets to main after the pre-check",
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            collection: tools.Lines,
            expected: "info pre-commit-check passed for pr-5 at " + SHA,
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(expected: string.Empty, actual: tools.FileTexts[CACHE + ".summary"]);
        Assert.Contains(
            expectedSubstring: "Passed: every hook passed on " + SHA,
            actualString: result.Section,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task ARunningContainerEndsTheTickAfterTheNoticeAsync()
    {
        FakeTickTools tools = Ready();
        tools.Answer(prefix: "tool podman container-exists", status: 0);
        tools.Answer(prefix: "tool podman container-running", status: 0);
        FakeTickNotices notices = new();

        _ = await Assert.ThrowsAsync<TickDiedException>(async () =>
            await this.PrecheckAsync(tools: tools, settings: TickCases.Settings(), sha: SHA, notices: notices)
        );

        Assert.Equal(
            expected: "died claude-error Container orchestrator-acme already exists and is running - remove it manually"
                + " before running",
            actual: notices.Sent.Single()
        );
    }

    [Fact]
    public async Task AMissingMountSourceEndsOnlyTheCheckWithoutARunAsync()
    {
        FakeTickTools tools = Ready();
        tools.MissingPaths.Add(TickCases.Repository.RulesDir);

        TickPrecheck result = await this.PrecheckAsync(tools: tools, settings: TickCases.Settings(), sha: SHA);

        Assert.Contains(
            collection: tools.Lines,
            expected: "die Bind-mount source does not exist: " + TickCases.Repository.RulesDir,
            comparer: StringComparer.Ordinal
        );
        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.StartsWith("tool podman run-container", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(collection: tools.Lines, filter: static line =>
            line.StartsWith("info Running pre-commit-check", StringComparison.Ordinal)
        );
        Assert.Contains(collection: tools.Calls, filter: static call =>
            call.StartsWith("tool podman has-container", StringComparison.Ordinal)
        );
        Assert.Contains(
            expectedSubstring: "(pre-commit-check did not start in the agent image (exit 1))",
            actualString: result.Section,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task TheAgentSocketMountedWhenItIsASocketPassesTheCheckAsync()
    {
        FakeTickTools tools = Ready();
        tools.Variables["SSH_AUTH_SOCK"] = "/run/agent.sock";
        tools.Sockets.Add("/run/agent.sock");
        tools.RunLog = "PRECHECK START\nall fine\n";
        tools.RunStatus = 0;

        TickPrecheck result = await this.PrecheckAsync(tools: tools, settings: TickCases.Settings(), sha: SHA);

        Assert.Contains(
            expectedSubstring: "/run/agent.sock:/tmp/ssh-agent.sock:ro",
            actualString: tools.RunInput,
            comparisonType: StringComparison.Ordinal
        );
        Assert.DoesNotContain(collection: tools.Lines, filter: static line =>
            line.StartsWith("die ", StringComparison.Ordinal)
        );
        Assert.Contains(
            expectedSubstring: "Passed: every hook passed on " + SHA,
            actualString: result.Section,
            comparisonType: StringComparison.Ordinal
        );
    }

    // A clean clone on main, no leftover container, the image already pulled and one secret pattern
    private static FakeTickTools Ready()
    {
        FakeTickTools tools = new();
        tools.Answer(prefix: "git -C " + TickCases.WORK_DIR + " symbolic-ref", status: 0, output: "main\n");
        tools.Answer(prefix: "tool podman container-exists", status: 1);
        tools.Answer(prefix: "tool podman has-container", status: 1);
        tools.FileTexts["/secrets/secret-files"] = "*.pem\n";

        return tools;
    }

    private async Task<TickPrecheck> PrecheckAsync(
        FakeTickTools tools,
        TickSettings settings,
        string sha,
        FakeTickNotices? notices = null
    )
    {
        TickRunState run = new() { ImagePulledThisRun = true };

        return await new TickItemChecks(
            settings: settings,
            run: run,
            notices: notices ?? new(),
            tools: tools
        ).PrecheckAsync(
            repository: TickCases.Repository,
            kind: "pr",
            key: "pr-5",
            sha: sha,
            itemType: "PullRequest",
            itemId: "5",
            cancellationToken: this.CancellationToken()
        );
    }
}
