using System.IO;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Git.Tests;

public sealed class GitWriteCommandRunnerTests : TestBase
{
    [Fact]
    public async Task AWriteExitsWithTheStatusItsShellFunctionReturnsAsync()
    {
        FakeGitWriteRunner git = new FakeGitWriteRunner().Returns(command: "fetch --prune origin", exitCode: 128);
        await using StringWriter error = new();

        int status = await new GitWriteCommandRunner(git).RunAsync(
            args: ["git", "fetch-prune", "--repo", "/r", "--hide-errors"],
            error: error,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 128, actual: status);
        Assert.Equal(expected: ["write-quiet fetch --prune origin"], actual: git.Ran);
        Assert.Equal(expected: "/r", actual: git.Repository);
        Assert.Equal(expected: string.Empty, actual: error.ToString());
    }

    [Fact]
    public async Task ADryRunLogsOnStderrAndExitsZeroAsync()
    {
        FakeGitWriteRunner git = new FakeGitWriteRunner().Returns(command: "checkout -f main", exitCode: 1);
        await using StringWriter error = new();

        int status = await new GitWriteCommandRunner(git).RunAsync(
            args: ["git", "checkout-branch", "--repo", "/r", "--branch", "main", "--force", "--dry-run"],
            error: error,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Empty(git.Ran);
        Assert.Equal(
            expected: "credfeto-orchestrator: git: dry run: git -C /r checkout -f main\n",
            actual: error.ToString().ReplaceLineEndings("\n")
        );
    }

    [Fact]
    public async Task ADryRunPushIsLoggedAndNothingIsSentAsync()
    {
        FakeGitWriteRunner git = new();
        await using StringWriter error = new();

        int status = await new GitWriteCommandRunner(git).RunAsync(
            args: ["git", "push-with-lease", "--repo", "/r", "--dry-run"],
            error: error,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Empty(git.Ran);
        Assert.Equal(
            expected: "credfeto-orchestrator: git: dry run: git -C /r push --force-with-lease\n",
            actual: error.ToString().ReplaceLineEndings("\n")
        );
    }

    [Theory]
    [InlineData("git|push-with-lease|--repo|/r", "push --force-with-lease", "write push --force-with-lease")]
    [InlineData(
        "git|stash-drop|--repo|/r|--ref|stash@{1}",
        "stash drop -q stash@{1}",
        "write-silent stash drop -q stash@{1}"
    )]
    public async Task APushOrStashDropExitsWithGitsStatusAsync(string args, string command, string ran)
    {
        FakeGitWriteRunner git = new FakeGitWriteRunner().Returns(command: command, exitCode: 1);
        await using StringWriter error = new();

        int status = await new GitWriteCommandRunner(git).RunAsync(
            args: args.Split('|'),
            error: error,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(expected: [ran], actual: git.Ran);
        Assert.Equal(expected: string.Empty, actual: error.ToString());
    }

    [Fact]
    public async Task ADryRunCloneLogsTheMkdirAndTheCloneWithoutAnyGitAsync()
    {
        FakeGitWriteRunner git = new();
        await using StringWriter error = new();

        int status = await new GitWriteCommandRunner(git).RunAsync(
            args: ["git", "clone", "--repo", "/clone", "--url", "u", "--dry-run"],
            error: error,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Empty(git.Ran);
        Assert.Equal(
            expected: "credfeto-orchestrator: git: dry run: mkdir -p /\n"
                + "credfeto-orchestrator: git: dry run: git clone u /clone\n",
            actual: error.ToString().ReplaceLineEndings("\n")
        );
    }

    [Theory]
    [InlineData("git|clone|--repo|/clone|--url|u", "clone u /clone", "write clone u /clone")]
    [InlineData("git|pull-ff-only|--repo|/r", "pull --ff-only", "write pull --ff-only")]
    public async Task ACloneOrPullExitsWithGitsStatusAsync(string args, string command, string ran)
    {
        FakeGitWriteRunner git = new FakeGitWriteRunner().Returns(command: command, exitCode: 128);
        await using StringWriter error = new();

        int status = await new GitWriteCommandRunner(git).RunAsync(
            args: args.Split('|'),
            error: error,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 128, actual: status);
        Assert.Equal(expected: [ran], actual: git.Ran);
        Assert.Equal(expected: string.Empty, actual: error.ToString());
    }

    [Theory]
    [InlineData("git|clean-ignored|--repo|/r", "clean -fdX", "write clean -fdX")]
    [InlineData(
        "git|checkout-detached|--repo|/r|--commit|0123abc",
        "checkout -q --detach 0123abc",
        "write-quiet checkout -q --detach 0123abc"
    )]
    public async Task ACleanOrDetachedCheckoutExitsWithGitsStatusAsync(string args, string command, string ran)
    {
        FakeGitWriteRunner git = new FakeGitWriteRunner().Returns(command: command, exitCode: 128);
        await using StringWriter error = new();

        int status = await new GitWriteCommandRunner(git).RunAsync(
            args: args.Split('|'),
            error: error,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 128, actual: status);
        Assert.Equal(expected: [ran], actual: git.Ran);
        Assert.Equal(expected: "/r", actual: git.Repository);
        Assert.Equal(expected: string.Empty, actual: error.ToString());
    }

    [Fact]
    public async Task ARestoreExitsWithTheStatusOfItsCheckoutAsync()
    {
        FakeGitWriteRunner git = new FakeGitWriteRunner()
            .Returns(command: "reset -q --hard", exitCode: 128)
            .Returns(command: "checkout -q main", exitCode: 1);
        await using StringWriter error = new();

        int status = await new GitWriteCommandRunner(git).RunAsync(
            args: ["git", "restore-checkout", "--repo", "/r", "--ref", "main"],
            error: error,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(
            expected: ["write-quiet reset -q --hard", "write-quiet clean -q -fdX", "write-quiet checkout -q main"],
            actual: git.Ran
        );
        Assert.Equal(expected: string.Empty, actual: error.ToString());
    }

    [Fact]
    public async Task ADryRunCleanIsLoggedAndNothingIsRemovedAsync()
    {
        FakeGitWriteRunner git = new();
        await using StringWriter error = new();

        int status = await new GitWriteCommandRunner(git).RunAsync(
            args: ["git", "clean-ignored", "--repo", "/r", "--dry-run"],
            error: error,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Empty(git.Ran);
        Assert.Equal(
            expected: "credfeto-orchestrator: git: dry run: git -C /r clean -fdX\n",
            actual: error.ToString().ReplaceLineEndings("\n")
        );
    }

    [Theory]
    [InlineData("git|fetch-prune|--repo|")]
    [InlineData("git|clean-ignored|--repo|")]
    [InlineData("git|checkout-detached|--repo|/r|--commit|a\uFFFD")]
    [InlineData("git|restore-checkout|--repo||--ref|main")]
    [InlineData("git|push-with-lease|--repo|")]
    [InlineData("git|clone|--repo||--url|u")]
    [InlineData("git|clone|--repo|/clone|--url|u\uFFFD")]
    [InlineData("git|clone|--repo|/proc/version/clone|--url|u")]
    [InlineData("git|pull-ff-only|--repo|")]
    [InlineData("git|stash-push|--repo|/r|--message|m\uFFFD")]
    [InlineData("git|checkout-branch|--repo|/r|--branch|b\uFFFDx")]
    [InlineData("git|reset-origin-remote|--repo|/r\uFFFD|--url|u")]
    public async Task AWriteItCannotDoExactlyAsBashIsRefusedWithoutRunningGitAsync(string args)
    {
        FakeGitWriteRunner git = new();
        await using StringWriter error = new();

        int status = await new GitWriteCommandRunner(git).RunAsync(
            args: args.Split('|'),
            error: error,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: GitWriteCommandRunner.Refused, actual: status);
        Assert.Empty(git.Ran);
        Assert.StartsWith(
            expectedStartString: "credfeto-orchestrator: git: ",
            actualString: error.ToString(),
            comparisonType: System.StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task AMalformedWriteIsAUsageErrorAsync()
    {
        FakeGitWriteRunner git = new();
        await using StringWriter error = new();

        int status = await new GitWriteCommandRunner(git).RunAsync(
            args: ["git", "fetch-prune"],
            error: error,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: GitWriteCommandRunner.Usage, actual: status);
        Assert.Empty(git.Ran);
        Assert.Contains(
            expectedSubstring: "Usage: credfeto-orchestrator git reset-origin-remote",
            actualString: error.ToString(),
            comparisonType: System.StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task GitThatCannotBeRunFailsTheWriteAsync()
    {
        GitWriteCommandRunner runner = new(
            new GitProcessRunner(
                executable: "/no/such/git-for-the-writes-test",
                workingDirectory: null,
                environment: new System.Collections.Generic.Dictionary<string, string?>(System.StringComparer.Ordinal),
                discardErrors: false
            )
        );
        await using StringWriter error = new();

        int status = await runner.RunAsync(
            args: ["git", "fetch-prune", "--repo", "/r"],
            error: error,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: GitWriteCommandRunner.Failed, actual: status);
    }
}
