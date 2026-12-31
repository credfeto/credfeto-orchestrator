using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

public sealed class GitHubCommandParserTests : TestBase
{
    [Theory]
    [InlineData("open-prs", GitHubRead.OPEN_PULL_REQUESTS)]
    [InlineData("open-pr-count", GitHubRead.OPEN_PULL_REQUEST_COUNT)]
    public static void APullRequestReadTakesTheRepositoryAndHead(string read, GitHubRead expected)
    {
        GitHubCommand? command = GitHubCommandParser.Parse(
            args: ["github", read, "--head", "fix/7-typo", "--repo", "org/repo"],
            error: out string error
        );

        Assert.Equal(
            expected: new GitHubCommand(Read: expected, Repository: "org/repo", Name: "fix/7-typo"),
            actual: command
        );
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Fact]
    public static void TheBranchReadTakesTheRepositoryAndBranch()
    {
        GitHubCommand? command = GitHubCommandParser.Parse(
            args: ["github", "branch-requires-status-checks", "--repo", "org/repo", "--branch", "release/1.0"],
            error: out string error
        );

        Assert.Equal(
            expected: new GitHubCommand(
                Read: GitHubRead.BRANCH_REQUIRES_STATUS_CHECKS,
                Repository: "org/repo",
                Name: "release/1.0"
            ),
            actual: command
        );
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public static void TheOwnPullRequestReadTakesTheRepositoryLoginsAndBlockedChoice(string value, bool expected)
    {
        GitHubCommand? command = GitHubCommandParser.Parse(
            args:
            [
                "github",
                "own-open-prs",
                "--creator",
                "app/prpixie",
                "--repo",
                "org/repo",
                "--include-blocked",
                value,
                "--me",
                "bot-user",
            ],
            error: out string error
        );

        Assert.Equal(
            expected: new GitHubCommand(
                Read: GitHubRead.OWN_OPEN_PULL_REQUESTS,
                Repository: "org/repo",
                Name: "bot-user",
                Creator: "app/prpixie",
                IncludeBlocked: expected
            ),
            actual: command
        );
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Fact]
    public static void BlockedPullRequestsAreLeftOutWhenNotSaid()
    {
        GitHubCommand? command = GitHubCommandParser.Parse(
            args: ["github", "own-open-prs", "--repo", "org/repo", "--me", "bot-user", "--creator", "app/prpixie"],
            error: out _
        );

        Assert.Equal(expected: false, actual: command?.IncludeBlocked);
    }

    [Fact]
    public static void TheCurrentLoginReadTakesNoOptions()
    {
        GitHubCommand? command = GitHubCommandParser.Parse(args: ["github", "whoami"], error: out string error);

        Assert.Equal(
            expected: new GitHubCommand(Read: GitHubRead.CURRENT_LOGIN, Repository: string.Empty, Name: string.Empty),
            actual: command
        );
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Fact]
    public static void TheRepositoryInvitationsReadTakesTheOwner()
    {
        GitHubCommand? command = GitHubCommandParser.Parse(
            args: ["github", "repo-invitations", "--owner", "credfeto"],
            error: out string error
        );

        Assert.Equal(
            expected: new GitHubCommand(
                Read: GitHubRead.REPOSITORY_INVITATIONS,
                Repository: string.Empty,
                Name: "credfeto"
            ),
            actual: command
        );
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Fact]
    public static void TheClosingIssuesReadTakesTheRepository()
    {
        GitHubCommand? command = GitHubCommandParser.Parse(
            args: ["github", "open-prs-closing-issues", "--repo", "org/repo"],
            error: out string error
        );

        Assert.Equal(
            expected: new GitHubCommand(
                Read: GitHubRead.OPEN_PULL_REQUESTS_WITH_CLOSING_ISSUES,
                Repository: "org/repo",
                Name: string.Empty
            ),
            actual: command
        );
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Theory]
    [InlineData("7", 7)]
    [InlineData("123456789", 123456789)]
    public static void TheOwnerReadTakesTheRepositoryPullRequestAndLogins(string value, int expected)
    {
        GitHubCommand? command = GitHubCommandParser.Parse(
            args: ["github", "pr-bot-owned", "--pr", value, "--repo", "org/repo", "--me", "bot", "--creator", "maker"],
            error: out string error
        );

        Assert.Equal(
            expected: new GitHubCommand(
                Read: GitHubRead.PULL_REQUEST_BOT_OWNED,
                Repository: "org/repo",
                Name: "bot",
                Creator: "maker",
                PullRequest: expected
            ),
            actual: command
        );
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Fact]
    public static void TheBehindByReadTakesTheRepositoryBaseAndHead()
    {
        GitHubCommand? command = GitHubCommandParser.Parse(
            args: ["github", "branch-behind-by", "--head", "fix/7-typo", "--repo", "org/repo", "--base", "main"],
            error: out string error
        );

        Assert.Equal(
            expected: new GitHubCommand(
                Read: GitHubRead.BRANCH_BEHIND_BY,
                Repository: "org/repo",
                Name: "fix/7-typo",
                Base: "main"
            ),
            actual: command
        );
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Theory]
    [InlineData("pr-review-comments", GitHubRead.PULL_REQUEST_REVIEW_COMMENTS)]
    [InlineData("pr-issue-comments", GitHubRead.PULL_REQUEST_ISSUE_COMMENTS)]
    [InlineData("pr-closing-issues", GitHubRead.PULL_REQUEST_CLOSING_ISSUES)]
    [InlineData("closing-issue-labels", GitHubRead.CLOSING_ISSUE_LABELS)]
    public static void ThePullRequestReadsTakeTheRepositoryAndPullRequest(string read, GitHubRead expected)
    {
        GitHubCommand? command = GitHubCommandParser.Parse(
            args: ["github", read, "--pr", "42", "--repo", "org/repo"],
            error: out string error
        );

        Assert.Equal(
            expected: new GitHubCommand(Read: expected, Repository: "org/repo", Name: string.Empty, PullRequest: 42),
            actual: command
        );
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Fact]
    public static void TheBoardItemsReadTakesTheRepository()
    {
        GitHubCommand? command = GitHubCommandParser.Parse(
            args: ["github", "board-items", "--repo", "org/repo"],
            error: out string error
        );

        Assert.Equal(
            expected: new GitHubCommand(Read: GitHubRead.BOARD_ITEMS, Repository: "org/repo", Name: string.Empty),
            actual: command
        );
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Theory]
    [InlineData("--pr", 42, 0)]
    [InlineData("--issue", 0, 42)]
    public static void TheBoardItemStatusReadTakesAPullRequestOrAnIssue(string option, int pullRequest, int issue)
    {
        GitHubCommand? command = GitHubCommandParser.Parse(
            args: ["github", "board-item-status", option, "42", "--repo", "org/repo"],
            error: out string error
        );

        Assert.Equal(
            expected: new GitHubCommand(
                Read: GitHubRead.BOARD_ITEM_STATUS,
                Repository: "org/repo",
                Name: string.Empty,
                PullRequest: pullRequest,
                Issue: issue
            ),
            actual: command
        );
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Theory]
    [InlineData("expected: github <read> [options], where <read> is open-prs,", "github")]
    [InlineData("expected: github <read> [options], where <read> is open-prs,", "gh|open-prs")]
    [InlineData("unknown github read 'pr-list'", "github|pr-list")]
    [InlineData("--repo needs a value", "github|open-prs|--head|main|--repo")]
    [InlineData("unknown option '--branch'", "github|open-prs|--branch|main")]
    [InlineData("unknown option '--head'", "github|branch-requires-status-checks|--head|main")]
    [InlineData("--repo is required", "github|open-prs|--head|main")]
    [InlineData("--repo is required", "github|open-prs|--repo||--head|main")]
    [InlineData("--head is required", "github|open-pr-count|--repo|org/repo")]
    [InlineData("--branch is required", "github|branch-requires-status-checks|--repo|org/repo|--branch|")]
    [InlineData("--me is required", "github|own-open-prs|--repo|org/repo|--creator|app/prpixie")]
    [InlineData("--creator is required", "github|own-open-prs|--repo|org/repo|--me|bot-user")]
    [InlineData("--creator is required", "github|own-open-prs|--repo|org/repo|--me|bot-user|--creator|")]
    [InlineData(
        "--include-blocked must be true or false",
        "github|own-open-prs|--repo|o/r|--me|a|--creator|b|--include-blocked|yes"
    )]
    [InlineData("unknown option '--head'", "github|own-open-prs|--repo|org/repo|--head|main")]
    [InlineData("unknown option '--me'", "github|open-prs|--repo|org/repo|--me|bot-user")]
    [InlineData("unknown option '--repo'", "github|whoami|--repo|org/repo")]
    [InlineData("--owner is required", "github|repo-invitations")]
    [InlineData("--owner is required", "github|repo-invitations|--owner|")]
    [InlineData("unknown option '--repo'", "github|repo-invitations|--repo|org/repo")]
    [InlineData("--repo is required", "github|open-prs-closing-issues")]
    [InlineData("unknown option '--head'", "github|open-prs-closing-issues|--repo|org/repo|--head|main")]
    [InlineData("--pr is required", "github|pr-bot-owned|--repo|org/repo|--me|bot|--creator|maker")]
    [InlineData("--me is required", "github|pr-bot-owned|--repo|org/repo|--pr|7|--creator|maker")]
    [InlineData("--creator is required", "github|pr-bot-owned|--repo|org/repo|--pr|7|--me|bot")]
    [InlineData("--pr must be a pull request number", "github|pr-closing-issues|--repo|org/repo|--pr|12a")]
    [InlineData("--pr must be a pull request number", "github|pr-closing-issues|--repo|org/repo|--pr|-3")]
    [InlineData("--pr must be a pull request number", "github|pr-closing-issues|--repo|org/repo|--pr|0")]
    [InlineData("--pr must be a pull request number", "github|pr-closing-issues|--repo|org/repo|--pr|012")]
    [InlineData("--pr must be a pull request number", "github|pr-closing-issues|--repo|org/repo|--pr|1234567890")]
    [InlineData("--pr must be a pull request number", "github|pr-closing-issues|--repo|org/repo|--pr| 7")]
    [InlineData("--base is required", "github|branch-behind-by|--repo|org/repo|--head|fix/7-typo")]
    [InlineData("--head is required", "github|branch-behind-by|--repo|org/repo|--base|main")]
    [InlineData("unknown option '--branch'", "github|branch-behind-by|--repo|org/repo|--branch|main")]
    [InlineData("--pr is required", "github|pr-review-comments|--repo|org/repo")]
    [InlineData("--repo is required", "github|pr-issue-comments|--pr|7")]
    [InlineData("--pr must be a pull request number", "github|pr-closing-issues|--repo|org/repo|--pr|7x")]
    [InlineData("unknown option '--head'", "github|closing-issue-labels|--repo|org/repo|--pr|7|--head|main")]
    [InlineData("--repo is required", "github|board-items")]
    [InlineData("unknown option '--pr'", "github|board-items|--repo|org/repo|--pr|7")]
    [InlineData("give exactly one of --pr and --issue", "github|board-item-status|--repo|org/repo")]
    [InlineData("give exactly one of --pr and --issue", "github|board-item-status|--repo|o/r|--pr|7|--issue|7")]
    [InlineData("--issue must be an issue or pull request number", "github|board-item-status|--repo|o/r|--issue|0")]
    [InlineData("--pr must be a pull request number", "github|board-item-status|--repo|o/r|--pr|7x")]
    public static void AnInvalidCommandIsRefused(string expectedError, string args)
    {
        // The arguments are given joined with '|', so an empty one can be given too
        GitHubCommand? command = GitHubCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.Null(command);
        Assert.StartsWith(
            expectedStartString: expectedError,
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }
}
