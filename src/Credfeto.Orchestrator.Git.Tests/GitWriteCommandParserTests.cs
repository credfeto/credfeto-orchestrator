using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Git.Tests;

public sealed class GitWriteCommandParserTests : TestBase
{
    [Theory]
    [InlineData("git|reset-origin-remote|--repo|/r|--url|u", GitWrite.RESET_ORIGIN_REMOTE, "", "u", "")]
    [InlineData("git|fetch-prune|--repo|/r", GitWrite.FETCH_PRUNE, "", "", "")]
    [InlineData("git|fetch-prune|--hide-errors|--repo|/r", GitWrite.FETCH_PRUNE, "", "", "hide")]
    [InlineData("git|checkout-branch|--repo|/r|--branch|main", GitWrite.CHECKOUT_BRANCH, "main", "", "")]
    [InlineData(
        "git|checkout-branch|--force|--repo|/r|--hide-errors|--branch|-q|--dry-run",
        GitWrite.CHECKOUT_BRANCH,
        "-q",
        "",
        "force,hide,dry"
    )]
    [InlineData("git|rebase-onto|--repo|/r|--upstream|origin/main", GitWrite.REBASE_ONTO, "", "origin/main", "")]
    [InlineData(
        "git|rebase-onto|--repo|/r|--upstream|origin/main|--abort-on-failure",
        GitWrite.REBASE_ONTO,
        "",
        "origin/main",
        "abort"
    )]
    [InlineData(
        "git|checkout-tracking-branch|--repo|/r|--branch|feat/1|--fallback|main|--dry-run",
        GitWrite.CHECKOUT_TRACKING_BRANCH,
        "feat/1",
        "main",
        "dry"
    )]
    [InlineData("git|checkout-branch|--repo||--branch|", GitWrite.CHECKOUT_BRANCH, "", "", "")]
    [InlineData("git|push-with-lease|--repo|/r", GitWrite.PUSH_WITH_LEASE, "", "", "")]
    [InlineData("git|push-with-lease|--dry-run|--repo|/r", GitWrite.PUSH_WITH_LEASE, "", "", "dry")]
    [InlineData("git|stash-push|--message|a: b|--repo|/r", GitWrite.STASH_PUSH, "", "a: b", "")]
    [InlineData("git|stash-push|--repo|/r|--message||--dry-run", GitWrite.STASH_PUSH, "", "", "dry")]
    [InlineData("git|stash-drop|--repo|/r|--ref|stash@{2}", GitWrite.STASH_DROP, "", "stash@{2}", "")]
    [InlineData("git|clone|--url|git@github.com:o/r.git|--repo|/w/r", GitWrite.CLONE, "", "git@github.com:o/r.git", "")]
    [InlineData("git|clone|--repo|/w/r|--url|u|--dry-run", GitWrite.CLONE, "", "u", "dry")]
    [InlineData("git|pull-ff-only|--repo|/w/rules", GitWrite.PULL_FAST_FORWARD, "", "", "")]
    [InlineData("git|pull-ff-only|--dry-run|--repo|/w/rules", GitWrite.PULL_FAST_FORWARD, "", "", "dry")]
    [InlineData("git|clean-ignored|--repo|/r", GitWrite.CLEAN_IGNORED, "", "", "")]
    [InlineData("git|clean-ignored|--dry-run|--repo|/r", GitWrite.CLEAN_IGNORED, "", "", "dry")]
    [InlineData("git|checkout-detached|--commit|0123abc|--repo|/r", GitWrite.CHECKOUT_DETACHED, "", "0123abc", "")]
    [InlineData("git|checkout-detached|--repo|/r|--commit||--dry-run", GitWrite.CHECKOUT_DETACHED, "", "", "dry")]
    [InlineData("git|restore-checkout|--repo|/r|--ref|main", GitWrite.RESTORE_CHECKOUT, "", "main", "")]
    [InlineData(
        "git|restore-checkout|--ref|0123abc|--repo|/r|--dry-run",
        GitWrite.RESTORE_CHECKOUT,
        "",
        "0123abc",
        "dry"
    )]
    public static void AWriteIsParsedWithItsOptions(
        string args,
        GitWrite write,
        string name,
        string value,
        string flags
    )
    {
        GitWriteCommand? command = GitWriteCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.NotNull(command);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: write, actual: command.Write);
        Assert.Equal(expected: name, actual: command.Name);
        Assert.Equal(expected: value, actual: command.Value);
        Assert.Equal(
            expected: new GitWriteFlags(
                Force: flags.Contains("force", System.StringComparison.Ordinal),
                HideErrors: flags.Contains("hide", System.StringComparison.Ordinal),
                AbortOnFailure: flags.Contains("abort", System.StringComparison.Ordinal),
                DryRun: flags.Contains("dry", System.StringComparison.Ordinal)
            ),
            actual: command.Flags
        );
    }

    [Theory]
    [InlineData("git", "expected: git <write>")]
    [InlineData("git|head-sha|--repo|/r", "expected: git <write>")]
    [InlineData("state|fetch-prune|--repo|/r", "expected: git <write>")]
    [InlineData("git|fetch-prune", "git fetch-prune needs --repo")]
    [InlineData("git|reset-origin-remote|--repo|/r", "git reset-origin-remote needs --url")]
    [InlineData("git|checkout-tracking-branch|--repo|/r|--branch|b", "git checkout-tracking-branch needs --fallback")]
    [InlineData("git|fetch-prune|--repo|/r|--force", "unknown option '--force'")]
    [InlineData("git|stash-push|--repo|/r", "git stash-push needs --message")]
    [InlineData("git|stash-drop|--repo|/r", "git stash-drop needs --ref")]
    [InlineData("git|push-with-lease|--repo|/r|--hide-errors", "unknown option '--hide-errors'")]
    [InlineData("git|stash-drop|--repo|/r|--ref|a|--ref|b", "--ref given twice")]
    [InlineData("git|clone|--repo|/r", "git clone needs --url")]
    [InlineData("git|clone|--url|u", "git clone needs --repo")]
    [InlineData("git|clone|--repo|/r|--url|u|--hide-errors", "unknown option '--hide-errors'")]
    [InlineData("git|pull-ff-only|--repo|/r|--force", "unknown option '--force'")]
    [InlineData("git|rebase-onto|--repo|/r|--upstream|u|--hide-errors", "unknown option '--hide-errors'")]
    [InlineData("git|clean-ignored|--repo|/r|--hide-errors", "unknown option '--hide-errors'")]
    [InlineData("git|checkout-detached|--repo|/r", "git checkout-detached needs --commit")]
    [InlineData("git|checkout-detached|--repo|/r|--ref|main", "unknown option '--ref'")]
    [InlineData("git|restore-checkout|--repo|/r", "git restore-checkout needs --ref")]
    [InlineData("git|restore-checkout|--repo|/r|--ref|main|--force", "unknown option '--force'")]
    [InlineData("git|fetch-prune|--repo", "--repo needs a value")]
    [InlineData("git|fetch-prune|--repo|/r|--repo|/s", "--repo given twice")]
    [InlineData("git|fetch-prune|--repo|/r|--dry-run|--dry-run", "--dry-run given twice")]
    public static void AMalformedWriteIsAUsageError(string args, string expected)
    {
        GitWriteCommand? command = GitWriteCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.Null(command);
        Assert.StartsWith(
            expectedStartString: expected,
            actualString: error,
            comparisonType: System.StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("git|fetch-prune", true)]
    [InlineData("git|checkout-tracking-branch|--repo", true)]
    [InlineData("git|head-sha", false)]
    [InlineData("git|clone", true)]
    [InlineData("git|pull-ff-only", true)]
    [InlineData("git|clean-ignored", true)]
    [InlineData("git|checkout-detached", true)]
    [InlineData("git|restore-checkout", true)]
    [InlineData("git", false)]
    [InlineData("podman|fetch-prune", false)]
    public static void OnlyTheWriteNamesAreWrites(string args, bool expected)
    {
        Assert.Equal(expected: expected, actual: GitWriteCommandParser.IsWrite(args.Split('|')));
    }

    [Fact]
    public static void TheNamesAreEveryWriteInOrdinalOrder()
    {
        Assert.Equal(
            expected: (
                "checkout-branch|checkout-detached|checkout-tracking-branch|clean-ignored|clone|fetch-prune|"
                + "pull-ff-only|push-with-lease|rebase-onto|reset-origin-remote|restore-checkout|stash-drop|stash-push"
            ).Split('|'),
            actual: GitWriteCommandParser.Names
        );
    }
}
