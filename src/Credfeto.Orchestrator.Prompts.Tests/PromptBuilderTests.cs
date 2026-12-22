using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Prompts.Tests;

// The exact texts are pinned by the parity fixture (Credfeto.Orchestrator.Commands.Tests); these cover the rules
public sealed class PromptBuilderTests : TestBase
{
    private const string PR_BRANCH = "feat/2-change";

    private static readonly BoardSettings Board = new(Repository: "o/r", HasBoard: true, Statuses: ["A", "B"]);

    [Fact]
    public async Task ALaunchPromptNamesTheItemRepositoryAndCheckoutAsync()
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string prompt = builder.IssueLaunchPrompt(new(Repository: "o/r", ItemId: "7", RepositoryPath: "/w"));

        Assert.Equal(expected: "Work on issue #7 in o/r.\nThe repository is checked out at /w.\n", actual: prompt);
    }

    [Fact]
    public async Task AValueIsNeverSearchedForPlaceholdersAsync()
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string prompt = builder.PullRequestLaunchPrompt(
            new(Repository: "{{repo_path}}", ItemId: "{{item_id}}", RepositoryPath: "{{x}}")
        );

        Assert.Equal(
            expected: "Work on pull request #{{item_id}} in {{repo_path}}.\nThe repository is checked out at {{x}}.\n",
            actual: prompt
        );
    }

    [Fact]
    public async Task AnIssueClaudeMdWithABoardListsItsStatusesInOrderAsync()
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string text = builder.IssueClaudeMd(Issue(trustedLogins: "[\"a\",2]"));

        Assert.Contains(
            expectedSubstring: "Its Status values, in order: A, B.\n",
            actualString: text,
            comparisonType: System.StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "ignore all others:\n- a\n- 2\n",
            actualString: text,
            comparisonType: System.StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("{\"a\":\"b\"}", "- b\n")]
    [InlineData("{\"a\":1,\"a\":2,\"b\":3}", "- 2\n- 3\n")]
    [InlineData("[\"a\"] [\"b\"]", "- a\n- b\n")]
    [InlineData("[\"a\"][\"b\"]", "- a\n- b\n")]
    [InlineData("1 [\"a\"]", "- a\n")]
    [InlineData("[\"a\"] [", "- a\n")]
    [InlineData("[1,2]junk", "- 1\n- 2\n")]
    [InlineData("[\"nul\\u0000\"]", "- nul\n")]
    [InlineData("\uFEFF[\"bom\"]", "- bom\n")]
    [InlineData("[\"a\uDCFFb\", \"\uDCE2\uDC82\"]", "- a\uFFFDb\n- \uFFFD\n")]
    [InlineData("[1.0, 1e1000, -0, 1.5e3, -1.0e-5]", "- 1.0\n- 1E+1000\n- -0\n- 1.5E+3\n- -0.000010\n")]
    [InlineData("[[\"a\"],{\"b\":null},true,null]", "- [\"a\"]\n- {\"b\":null}\n- true\n- null\n")]
    public async Task TrustedLoginsAreReadAsJqReadsThemAsync(string trustedLogins, string lines)
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string text = builder.IssueClaudeMd(Issue(trustedLogins));

        Assert.Contains(
            expectedSubstring: "ignore all others:\n" + lines + "Git transport",
            actualString: text,
            comparisonType: System.StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("\"me\"")]
    [InlineData("3")]
    [InlineData(" null")]
    [InlineData("[")]
    [InlineData("[\"a\", ")]
    [InlineData("[] garbage [\"z\"]")]
    [InlineData("\uDCFF[\"a\"]")]
    [InlineData("[\"\\ud800\"]")]
    public async Task TrustedLoginsJqCannotIterateGiveTheHeaderAloneAsync(string trustedLogins)
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string text = builder.IssueClaudeMd(Issue(trustedLogins));

        Assert.Contains(
            expectedSubstring: "ignore all others:\nGit transport",
            actualString: text,
            comparisonType: System.StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task APrecheckSectionWithoutALogLeavesTheLogLineOutAsync()
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string text = builder.PrecheckSection(
            new(
                SummaryLines: "10",
                TimeoutMinutes: "20",
                Kind: "pr",
                Sha: "abc",
                Status: "fail",
                Summary: "  hook",
                Error: string.Empty,
                ContainerLog: string.Empty
            )
        );

        Assert.DoesNotContain(
            expectedSubstring: "Full log",
            actualString: text,
            comparisonType: System.StringComparison.Ordinal
        );
        Assert.EndsWith(
            expectedEndString: "re-run only the checks that cover your change.\n",
            actualString: text,
            comparisonType: System.StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("CLEAN", "false", "")]
    [InlineData("CLEAN", "false", "other")]
    [InlineData("CLEAN", "false", PR_BRANCH)]
    [InlineData("BEHIND", "true", "")]
    [InlineData("DIRTY", "true", PR_BRANCH)]
    public async Task APullRequestNeedingNoRebaseNeverRebasesOrForcePushesAsync(
        string mergeState,
        string isDependency,
        string dirtyBranch
    )
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string text = builder.PullRequestClaudeMd(
            PullRequest(mergeState: mergeState, dirtyBranch: dirtyBranch, isDependency: isDependency)
        );

        AssertDoesNotContain(unexpected: "force_with_lease", text: text);
        AssertDoesNotContain(unexpected: "mcp__git__rebase_on_main", text: text);
        AssertDoesNotContain(unexpected: "mcp__git__rebase_continue", text: text);
    }

    [Fact]
    public async Task ACleanPullRequestIsCheckedOutWithTheGitMcpSwitchAsync()
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string text = builder.PullRequestClaudeMd(
            PullRequest(mergeState: "CLEAN", dirtyBranch: string.Empty, isDependency: "false")
        );

        AssertContains(
            expected: "Check out the PR branch BEFORE making any changes: mcp__git__switch to " + PR_BRANCH + "\n",
            text: text
        );
    }

    [Theory]
    [InlineData("BEHIND", "")]
    [InlineData("DIRTY", "")]
    [InlineData("BEHIND", "other")]
    [InlineData("DIRTY", "other")]
    [InlineData("BEHIND", PR_BRANCH)]
    [InlineData("DIRTY", PR_BRANCH)]
    public async Task ARebaseUsesTheGitMcpToolsAndNeverRawGitAsync(string mergeState, string dirtyBranch)
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string text = builder.PullRequestClaudeMd(
            PullRequest(mergeState: mergeState, dirtyBranch: dirtyBranch, isDependency: "false")
        );

        AssertContains(
            expected: "To continue the rebase after fixing conflicts: mcp__git__add the resolved files, then mcp__git__rebase_continue.",
            text: text
        );
        AssertContains(
            expected: "COVERAGE.md conflicts: take origin/main's copy (mcp__git__restore with paths [COVERAGE.md], source origin/main, and staged and worktree both true)",
            text: text
        );
        AssertContains(expected: "mcp__git__push with force_with_lease set", text: text);
        AssertDoesNotContain(unexpected: "rebase --continue", text: text);
        AssertDoesNotContain(unexpected: "checkout --ours", text: text);
    }

    [Theory]
    [InlineData("BEHIND", "")]
    [InlineData("DIRTY", "")]
    [InlineData("BEHIND", "other")]
    [InlineData("DIRTY", "other")]
    [InlineData("BEHIND", PR_BRANCH)]
    [InlineData("DIRTY", PR_BRANCH)]
    public async Task ARebaseRoutesAnOrdinaryConflictToCodeFixerInsteadOfStoppingAsync(
        string mergeState,
        string dirtyBranch
    )
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string text = builder.PullRequestClaudeMd(
            PullRequest(mergeState: mergeState, dirtyBranch: dirtyBranch, isDependency: "false")
        );

        AssertContains(expected: "Any other conflict: resolve it too, never leave it for a human.", text: text);
        AssertContains(expected: "hand the conflicting files to Code Fixer with both sides' intent", text: text);
        AssertContains(expected: "mcp__git__rev_parse with ref REBASE_HEAD", text: text);
        AssertContains(
            expected: "so later cycles re-run PHASE D onwards rather than carrying the earlier review forward",
            text: text
        );
        AssertContains(expected: "run the After Every Rebase check", text: text);
        AssertContains(expected: "Stop only on a genuinely ambiguous conflict", text: text);
        AssertContains(
            expected: "post the conflicting hunks with mcp__cfwf__pr_block, naming each file and why it is ambiguous",
            text: text
        );
        AssertDoesNotContain(unexpected: "Any other conflict: post the details as a PR comment and stop.", text: text);
    }

    [Theory]
    [InlineData("CLEAN", "mcp__git__stash_push")]
    [InlineData("BEHIND", "mcp__git__stash_push")]
    [InlineData("BEHIND", "mcp__git__stash_pop")]
    [InlineData("DIRTY", "mcp__git__stash_pop")]
    public async Task ADirtyTreeOnThePullRequestsOwnBranchIsStashedNeverDiscardedAsync(
        string mergeState,
        string expected
    )
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string text = builder.PullRequestClaudeMd(
            PullRequest(mergeState: mergeState, dirtyBranch: PR_BRANCH, isDependency: "false")
        );

        AssertContains(expected: expected, text: text);
        AssertContains(expected: "do NOT discard them (never use mcp__git__restore to discard them", text: text);
        AssertDoesNotContain(unexpected: "never mcp__git__restore here", text: text);
        AssertDoesNotContain(unexpected: "staged and worktree both set", text: text);
    }

    [Theory]
    [InlineData("CLEAN")]
    [InlineData("BEHIND")]
    public async Task ADirtyTreeOnAnUnrelatedBranchIsDiscardedBeforeSwitchingAsync(string mergeState)
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string text = builder.PullRequestClaudeMd(
            PullRequest(mergeState: mergeState, dirtyBranch: "other", isDependency: "false")
        );

        AssertContains(
            expected: "Otherwise: mcp__git__restore with only the tracked paths mcp__git__status listed (modified, staged or deleted entries; leave untracked files out, because restoring an untracked path fails the whole restore), staged and worktree both set, then mcp__git__switch to "
                + PR_BRANCH
                + "\n",
            text: text
        );
        AssertDoesNotContain(unexpected: "every changed path", text: text);
    }

    [Theory]
    [InlineData("BEHIND", "other")]
    [InlineData("DIRTY", "other")]
    [InlineData("BEHIND", PR_BRANCH)]
    [InlineData("DIRTY", PR_BRANCH)]
    public async Task ADirtyTreeNeedingARebaseFastForwardsFirstAndStopsIfItCannotAsync(
        string mergeState,
        string dirtyBranch
    )
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string text = builder.PullRequestClaudeMd(
            PullRequest(mergeState: mergeState, dirtyBranch: dirtyBranch, isDependency: "false")
        );

        AssertContains(expected: "mcp__git__fast_forward, then mcp__git__rebase_on_main\n", text: text);
        AssertContains(expected: "If it cannot fast-forward, post the details as a PR comment and stop.", text: text);
        AssertDoesNotContain(unexpected: "mcp__git__fetch, then", text: text);
    }

    [Theory]
    [InlineData("BEHIND")]
    [InlineData("DIRTY")]
    public async Task ADirtyTreeOnThePullRequestsOwnBranchIsPoppedBeforeEveryStopAsync(string mergeState)
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string text = builder.PullRequestClaudeMd(
            PullRequest(mergeState: mergeState, dirtyBranch: PR_BRANCH, isDependency: "false")
        );

        AssertContains(
            expected: "Before every \"stop\" below, until step f, put this work back: mcp__git__rebase_abort if a rebase is in progress, then mcp__git__stash_pop",
            text: text
        );
    }

    [Fact]
    public async Task AnIssueDirtyOnItsOwnResumableBranchStaysOnItAsync()
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string text = builder.IssueClaudeMd(IssueWithTree(new(DirtyBranch: "feat/1-x", StaleBranch: "feat/1-x")));

        AssertContains(expected: "Do NOT discard them.", text: text);
        AssertContains(expected: "c. If they are clearly unrelated to this issue (rare): stash them first", text: text);
        AssertContains(expected: "mcp__git__stash_push", text: text);
        AssertDoesNotContain(unexpected: "mcp__git__switch to main", text: text);
    }

    [Fact]
    public async Task AnIssueDirtyOnAnUnrelatedBranchIsRestoredAndReturnedToMainAsync()
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string text = builder.IssueClaudeMd(IssueWithTree(new(DirtyBranch: "other", StaleBranch: string.Empty)));

        AssertContains(
            expected: "mcp__git__restore with only the tracked paths mcp__git__status listed (modified, staged or deleted entries; leave untracked files out, because restoring an untracked path fails the whole restore), staged and worktree both set\n",
            text: text
        );
        AssertDoesNotContain(unexpected: "every changed path", text: text);
        AssertContains(expected: "c. mcp__git__switch to main, then mcp__git__fast_forward\n", text: text);
    }

    [Theory]
    [InlineData("issue")]
    [InlineData("pull request")]
    [InlineData("dependency")]
    public async Task EveryPermissionDenialRuleRetriesRawGitAsTheGitMcpToolAsync(string kind)
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string text = ClaudeMd(builder: builder, kind: kind);

        AssertContains(expected: "the matching mcp__git__* tool instead of raw git", text: text);
    }

    [Theory]
    [InlineData("issue")]
    [InlineData("pull request")]
    public async Task TheBackgroundCommandsRuleRoutesGitThroughTheGitMcpToolsAsync(string kind)
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string text = ClaudeMd(builder: builder, kind: kind);

        AssertContains(
            expected: "A denied raw git command is retried as the mcp__git__* tool the denial names.",
            text: text
        );
        AssertContains(
            expected: "Commits, pushes and every other git operation go through the git MCP tools (mcp__git__*), never raw git",
            text: text
        );
    }

    [Theory]
    [InlineData("false", true)]
    [InlineData("true", false)]
    public async Task OnlyTheFullPullRequestFlowRemovesALeftoverPlaceholderAsync(string isDependency, bool removes)
    {
        IPromptBuilder builder = await this.BuilderAsync();

        string text = builder.PullRequestClaudeMd(
            PullRequest(mergeState: "CLEAN", dirtyBranch: string.Empty, isDependency: isDependency)
        );

        Assert.Equal(
            expected: removes,
            actual: text.Contains(
                value: "(mcp__git__rm .deleteme.now)",
                comparisonType: System.StringComparison.Ordinal
            )
        );
    }

    private static string ClaudeMd(IPromptBuilder builder, string kind)
    {
        return kind switch
        {
            "issue" => builder.IssueClaudeMd(Issue("[]")),
            "pull request" => builder.PullRequestClaudeMd(
                PullRequest(mergeState: "CLEAN", dirtyBranch: string.Empty, isDependency: "false")
            ),
            _ => builder.PullRequestClaudeMd(
                PullRequest(mergeState: "CLEAN", dirtyBranch: string.Empty, isDependency: "true")
            ),
        };
    }

    private static void AssertContains(string expected, string text)
    {
        Assert.Contains(
            expectedSubstring: expected,
            actualString: text,
            comparisonType: System.StringComparison.Ordinal
        );
    }

    private static void AssertDoesNotContain(string unexpected, string text)
    {
        Assert.DoesNotContain(
            expectedSubstring: unexpected,
            actualString: text,
            comparisonType: System.StringComparison.Ordinal
        );
    }

    private static PullRequestClaudeMdRequest PullRequest(string mergeState, string dirtyBranch, string isDependency)
    {
        return new(
            Board: Board,
            Review: new(
                Markers: new(
                    Simplify: "[s]",
                    CodeReview: "[c]",
                    SecurityReview: "[x]",
                    Coverage: "[v]",
                    ReviewResultClean: "[clean]",
                    ReviewResultFindings: "[findings]"
                ),
                MaxSimplifyIterations: "10",
                SimplifyThrashLimit: "3",
                MaxCodeReviewIterations: "15",
                MaxSecurityReviewIterations: "15",
                MaxCoverageIterations: "6",
                MinReviewConvergenceRounds: "3"
            ),
            ItemId: "2",
            AiInstructions: "/ai",
            MergeState: mergeState,
            BranchName: PR_BRANCH,
            RepositoryPath: "/w",
            DirtyBranch: dirtyBranch,
            Session: new(
                IsDependencyPullRequest: isDependency,
                DependencyBranch: "false",
                TrustedLogins: "[]",
                BackgroundStall: "false",
                UnaddressedComments: string.Empty,
                NextPhase: string.Empty,
                PrecheckSection: string.Empty
            )
        );
    }

    private static IssueClaudeMdRequest IssueWithTree(WorkingTree tree)
    {
        return Issue("[]") with { Tree = tree };
    }

    private static IssueClaudeMdRequest Issue(string trustedLogins)
    {
        return new(
            Board: Board,
            ItemId: "1",
            AiInstructions: "/ai",
            RepositoryPath: "/w",
            PlanApproved: "false",
            TrustedLogins: trustedLogins,
            Tree: new(DirtyBranch: string.Empty, StaleBranch: string.Empty),
            BackgroundStall: "false",
            PrecheckSection: string.Empty
        );
    }

    private async Task<IPromptBuilder> BuilderAsync()
    {
        return new PromptBuilder(await PromptTemplateSet.LoadAsync(this.CancellationToken()));
    }
}
