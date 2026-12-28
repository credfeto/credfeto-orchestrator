using System;
using System.Linq;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

public sealed class TickLoopTests : TestBase
{
    private const string PR = "PullRequest";

    private const string ISSUE = "Issue";

    private const string REPO = "acme/widgets";

    private const string NONE = "blocked: 0, unchanged: 0, repo-active: 0, not-open: 0, errors: 0, human-driven: 0";

    private const string SUMMARY = "success No actionable work items found across all priorities (";

    [Fact]
    public async Task AnEmptyListSendsTheEmptyNoWorkNoticeAndSucceedsAsync()
    {
        TickLoopRig rig = new();

        int status = await rig.RunAsync();

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: ["success No open work items found in priorities"], actual: rig.Log.Lines);
        Assert.Equal(expected: ["no-work acme none []"], actual: rig.Notices.Calls);
    }

    [Fact]
    public async Task EachBadGateWarnsAndCountsAnErrorAsync()
    {
        TickLoopRig rig = new();

        int status = await rig.RunAsync(
            ("x1", ISSUE, REPO, "bad-id"),
            ("2", "Thing", REPO, "bad-type"),
            ("3", ISSUE, "nope", "bad-repo")
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(
            expected:
            [
                "info Found 3 open work item(s) - scanning for actionable work...",
                "warn Non-numeric id from priorities API: x1 - skipping this item",
                "warn Unexpected itemType from priorities API: Thing - skipping this item",
                "warn Malformed repository from priorities API: nope - skipping this item",
                SUMMARY + "blocked: 0, unchanged: 0, repo-active: 0, not-open: 0, errors: 3, human-driven: 0)",
            ],
            actual: rig.Log.Lines
        );
        Assert.Empty(rig.Steps.Calls);
        Assert.Equal(expected: ["no-work acme counters "], actual: rig.Notices.Calls);
    }

    [Fact]
    public async Task ASkipSettingGateIsRecordedAndIgnoredEntriesAreWarnedOnceAsync()
    {
        TickLoopRig rig = new();

        int status = await rig.RunAsync(
            ignored: ["bogus"],
            items: [("1", ISSUE, REPO, "skip-setting"), ("2", PR, REPO, "skip-setting")]
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(
            expected:
            [
                "info Found 2 open work item(s) - scanning for actionable work...",
                "warn ORCHESTRATOR_SKIP_REPOS entry 'bogus' is not owner/name; ignoring it",
                "info Skipping Issue #1 in " + REPO + " - repository listed in ORCHESTRATOR_SKIP_REPOS",
                "info Skipping PullRequest #2 in " + REPO + " - repository listed in ORCHESTRATOR_SKIP_REPOS",
                SUMMARY + NONE + ")",
            ],
            actual: rig.Log.Lines
        );
        Assert.Equal(
            expected:
            [
                "no-work acme counters Issue 1 "
                    + REPO
                    + ": repository listed in ORCHESTRATOR_SKIP_REPOS|PullRequest 2 "
                    + REPO
                    + ": repository listed in ORCHESTRATOR_SKIP_REPOS",
            ],
            actual: rig.Notices.Calls
        );
    }

    [Fact]
    public async Task IgnoredEntriesAreNotWarnedWhenNoGateLetsAnItemThroughAsync()
    {
        TickLoopRig rig = new();

        await rig.RunAsync(ignored: ["bogus"], items: [("x", ISSUE, REPO, "bad-id")]);

        Assert.DoesNotContain(collection: rig.Log.Lines, filter: static line =>
            line.Contains("bogus", StringComparison.Ordinal)
        );
    }

    [Theory]
    [InlineData("unchanged", "blocked: 0, unchanged: 1, repo-active: 0, not-open: 0, errors: 0, human-driven: 0")]
    [InlineData("blocked", "blocked: 1, unchanged: 0, repo-active: 0, not-open: 0, errors: 0, human-driven: 0")]
    [InlineData("not-open", "blocked: 0, unchanged: 0, repo-active: 0, not-open: 1, errors: 0, human-driven: 0")]
    [InlineData("error", "blocked: 0, unchanged: 0, repo-active: 0, not-open: 0, errors: 1, human-driven: 0")]
    [InlineData("human-driven", "blocked: 0, unchanged: 0, repo-active: 0, not-open: 0, errors: 0, human-driven: 1")]
    [InlineData("", NONE)]
    public static async Task APullRequestSkipCountsItsCounterAndRecordsItsReasonAsync(string counter, string summary)
    {
        TickLoopRig rig = new();
        rig.Steps.PullRequestPath = TickLoopRig.Answers(
            TickLoopRig.Skip(counter: counter, type: PR, id: "5", reason: "why", mark: "0", blocked: "")
        );

        int status = await rig.RunAsync(("5", PR, REPO, "ok"));

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(
            expected:
            [
                "info Found 1 open work item(s) - scanning for actionable work...",
                "info Checking PullRequest #5 in " + REPO + " (priority 1)...",
                SUMMARY + summary + ")",
            ],
            actual: rig.Log.Lines
        );
        Assert.Equal(expected: ["no-work acme counters PullRequest 5 " + REPO + ": why"], actual: rig.Notices.Calls);
        Assert.Equal(expected: ["pr-path direct 5"], actual: rig.Steps.Calls);
    }

    [Fact]
    public async Task ASkipAsksForItsBlockedNoticeAsync()
    {
        TickLoopRig rig = new();
        rig.Steps.PullRequestPath = TickLoopRig.Answers(
            TickLoopRig.Skip(counter: "blocked", type: PR, id: "5", reason: "", mark: "0", blocked: ISSUE)
        );

        await rig.RunAsync(("5", PR, REPO, "ok"));

        Assert.Equal(expected: ["blocked Issue 5 " + REPO, "no-work acme counters "], actual: rig.Notices.Calls);
    }

    [Fact]
    public async Task AMarkedRepositorySkipsALaterIssueInItButNotInAnotherAsync()
    {
        TickLoopRig rig = new();
        rig.Steps.PullRequestPath = TickLoopRig.Answers(
            TickLoopRig.Skip(counter: "", type: PR, id: "5", reason: "", mark: "1", blocked: ""),
            TickLoopRig.NoPullRequest("7")
        );

        await rig.RunAsync(("5", PR, REPO, "ok"), ("6", ISSUE, REPO, "ok"), ("7", ISSUE, "acme/other", "ok"));

        Assert.Equal(expected: [REPO], actual: rig.Loop.SkipRepos);
        Assert.Contains(
            expected: "info Skipping Issue #6 in " + REPO + " - repo already has active work",
            collection: rig.Log.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expected: "warn "
                + TickLoopRig.TOOL
                + " run issue-path gave no usable answer for Issue #7 in acme/other"
                + " - skipping this item for now",
            collection: rig.Log.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(expected: 1, actual: rig.Loop.Counters.ActiveRepo);
        Assert.Equal(expected: 1, actual: rig.Loop.Counters.Error);
        Assert.Equal(
            expected: ["pr-path direct 5", "pr-path pivot 7", "resolve-login", "issue-path"],
            actual: rig.Steps.Calls
        );
        Assert.Equal(expected: "steward", actual: rig.Run.GhMe);
    }

    [Theory]
    [InlineData(PR, "PR")]
    [InlineData(ISSUE, ISSUE)]
    public static async Task AnUnusablePullRequestPathAnswerWarnsCountsAndMarksTheRepositoryAsync(
        string type,
        string noun
    )
    {
        TickLoopRig rig = new();

        await rig.RunAsync(("5", type, REPO, "ok"));

        Assert.Contains(
            expected: "warn "
                + TickLoopRig.TOOL
                + " run pr-path gave no usable answer for "
                + noun
                + " #5 in "
                + REPO
                + " - skipping this item for now",
            collection: rig.Log.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(expected: [REPO], actual: rig.Loop.SkipRepos);
        Assert.Equal(expected: 1, actual: rig.Loop.Counters.Error);
    }

    [Fact]
    public async Task ADiedPullRequestPathEndsTheTickWithItsMessageAsync()
    {
        TickLoopRig rig = new();
        rig.Steps.PullRequestPath = TickLoopRig.Answers(TickLoopRig.Died(type: PR, id: "5", reason: "session-dir"));

        TickDiedException died = await Assert.ThrowsAsync<TickDiedException>(async () =>
            await rig.RunAsync(("5", PR, REPO, "ok"))
        );

        Assert.Equal(expected: "Failed to create session directory: /s/" + REPO, actual: died.Message);
        Assert.DoesNotContain(collection: rig.Notices.Calls, filter: static call =>
            call.StartsWith("no-work", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task ABoardThatCouldNotBeConvertedSkipsTheItemAsAnErrorAsync()
    {
        TickLoopRig rig = new();
        rig.Board.ConversionFails.Add(REPO);

        await rig.RunAsync(("5", PR, REPO, "ok"));

        Assert.Contains(
            expected: "info Skipping PullRequest #5 in " + REPO + " - its Workflow board could not be converted",
            collection: rig.Log.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(expected: 1, actual: rig.Loop.Counters.Error);
        Assert.Empty(rig.Steps.Calls);
    }

    [Fact]
    public async Task InfraFailuresMakeTheTickExitNonZeroAsync()
    {
        TickLoopRig rig = new();
        rig.Loop.Counters.InfraFailure = 2;

        int status = await rig.RunAsync(("x", PR, REPO, "bad-id"));

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(
            expected: "warn 2 item(s) had an agent container fail before Claude started - exiting non-zero so the"
                + " unit's OnFailure= handler reports it",
            actual: rig.Log.Lines[^1]
        );
    }

    [Fact]
    public async Task AnUnusableWorkStepAnswerSkipsTheItemAsync()
    {
        TickLoopRig rig = new();
        rig.Steps.PullRequestPath = TickLoopRig.Answers(TickLoopRig.Work(type: PR, id: "5", openPr: "", state: "OPEN"));

        int status = await rig.RunAsync(("5", PR, REPO, "ok"));

        Assert.Equal(expected: 0, actual: status);
        Assert.Contains(
            expected: "warn "
                + TickLoopRig.TOOL
                + " run work-prepare gave no usable answer for PullRequest #5 in "
                + REPO
                + " - skipping this item for now",
            collection: rig.Log.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(expected: ["pr-path direct 5", "work-prepare"], actual: rig.Steps.Calls);
        Assert.Equal(expected: 1, actual: rig.Loop.Counters.Error);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(125, true)]
    public static async Task ASessionWithoutAUsableAnswerWarnsWhenItsSecretsWereNotRemovedAsync(int status, bool warned)
    {
        TickLoopRig rig = SessionRig();
        rig.Steps.SecretsRemovalStatus = status;

        await rig.RunAsync(("5", PR, REPO, "ok"));

        Assert.Contains(
            expected: "remove-secrets orchestrator-acme",
            collection: rig.Steps.Calls,
            comparer: StringComparer.Ordinal
        );
        string warning =
            "warn "
            + TickLoopRig.TOOL
            + " podman remove-secrets failed (exit "
            + status.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + "); the secrets' removal not done";
        Assert.Equal(
            expected: warned,
            actual: rig.Log.Lines.Exists(line => StringComparer.Ordinal.Equals(x: line, y: warning))
        );
    }

    [Fact]
    public async Task ASessionThatOnlyStartedWarnsWhenItsSecretsWereNotRemovedThenEndsTheTickAsync()
    {
        TickLoopRig rig = SessionRig();
        rig.Steps.SessionRun = static _ => ["session", "started"];
        rig.Steps.SecretsRemovalStatus = 127;

        _ = await Assert.ThrowsAsync<TickDiedException>(async () => await rig.RunAsync(("5", PR, REPO, "ok")));

        Assert.Contains(
            expected: "warn "
                + TickLoopRig.TOOL
                + " podman remove-secrets failed (exit 127); the secrets' removal not done",
            collection: rig.Log.Lines,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task ADiedWorkStepEndsTheTickWithItsMessageAsync()
    {
        TickLoopRig rig = new();
        rig.Steps.PullRequestPath = TickLoopRig.Answers(TickLoopRig.Work(type: PR, id: "5", openPr: "", state: "OPEN"));
        rig.Steps.WorkStep = static (step, _) =>
            [step, "died", "0", "0", "0", "", "the image could not be pulled", .. Enumerable.Repeat("", 9)];

        TickDiedException died = await Assert.ThrowsAsync<TickDiedException>(async () =>
            await rig.RunAsync(("5", PR, REPO, "ok"))
        );

        Assert.Equal(expected: "the image could not be pulled", actual: died.Message);
    }

    [Fact]
    public async Task AnIssuePivotsIntoItsOpenPullRequestAsync()
    {
        TickLoopRig rig = new();
        rig.Steps.PullRequestPath = TickLoopRig.Answers(
            TickLoopRig.Work(type: ISSUE, id: "6", openPr: "7", state: "OPEN")
        );

        await rig.RunAsync(("6", ISSUE, REPO, "ok"));

        Assert.Contains(
            expected: "info PR #7 in "
                + REPO
                + " does not close any Issue in the repository, so its transcripts and"
                + " CodeGraph index are not linked to an Issue's",
            collection: rig.Log.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expected: "warn "
                + TickLoopRig.TOOL
                + " run work-prepare gave no usable answer for PullRequest #7 in "
                + REPO
                + " - skipping this item for now",
            collection: rig.Log.Lines,
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(expected: ["pr-path pivot 6", "work-prepare"], actual: rig.Steps.Calls);
    }

    [Fact]
    public void TheRepositoryContextHoldsItsDirectoriesAndClearsTheTrustedLogins()
    {
        TickLoopRig rig = new();
        rig.Run.TrustedLoginsJson = "[\"someone\"]";

        TickRepository repository = rig.Loop.SetRepoContext(REPO);

        Assert.Equal(
            expected: new(
                Owner: "acme",
                Repo: "widgets",
                RepoFull: REPO,
                RepoWorkDir: "/w/" + REPO + "/repo",
                RulesDir: "/w/" + REPO + "/rules",
                SessionBaseDir: "/s/" + REPO,
                ClaudeStateDir: "/s/" + REPO + "/claude",
                OrchestratorCacheDir: "/s/" + REPO + "/orchestrator-cache"
            ),
            actual: repository
        );
        Assert.Empty(rig.Run.TrustedLoginsJson);
    }

    // A pull request whose work steps all carry on, so the tick reaches its session
    private static TickLoopRig SessionRig()
    {
        TickLoopRig rig = new();
        rig.Steps.PullRequestPath = TickLoopRig.Answers(TickLoopRig.Work(type: PR, id: "5", openPr: "", state: "OPEN"));
        rig.Steps.WorkStep = static (step, _) =>
            [step, "continue", "0", "0", "0", "", "", .. Enumerable.Repeat(element: "", count: 9)];

        return rig;
    }
}
