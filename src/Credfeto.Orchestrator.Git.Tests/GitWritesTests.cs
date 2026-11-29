using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Git.Tests;

public sealed class GitWritesTests : TestBase
{
    private const string REPO = "/work/repo";
    private const string URL = "git@github.com:org/repo.git";
    private const string CONFIG_LIST = "config --local --name-only --list";

    private const string DRY_RUN = "credfeto-orchestrator: git: dry run: ";

    private static readonly GitWriteFlags Plain = new(
        Force: false,
        HideErrors: false,
        AbortOnFailure: false,
        DryRun: false
    );

    [Fact]
    public async Task ResettingTheOriginRemoteDropsTheUrlRewritesThenWritesTheOneUrlAsync()
    {
        string repository = this.RepositoryWithGitDirectory();
        FakeGitWriteRunner git = new FakeGitWriteRunner()
            .Returns(
                command: CONFIG_LIST,
                exitCode: 0,
                output: "core.bare\nurl.https://x/.insteadof\n\nurl.ssh://M/.pushinsteadof\nurl.y.insteadOfx\n"
            )
            .Returns(command: "config remote.origin.url " + URL, exitCode: 5);

        int status = await new GitWrites(git).ResetOriginRemoteAsync(
            repository: repository,
            url: URL,
            dryRun: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(
            expected:
            [
                "read " + CONFIG_LIST,
                "write-quiet config --local --unset-all url.https://x/.insteadof",
                "write-quiet config --local --unset-all url.ssh://M/.pushinsteadof",
                "write-quiet config --unset-all remote.origin.url",
                "write config remote.origin.url " + URL,
                "write-quiet config --unset-all remote.origin.pushurl",
            ],
            actual: git.Ran
        );
        Assert.Equal(expected: repository, actual: git.Repository);
    }

    [Fact]
    public async Task ResettingTheOriginRemoteOfACheckoutWithoutAGitDirectoryLeavesTheRewritesAloneAsync()
    {
        FakeGitWriteRunner git = new();

        int status = await new GitWrites(git).ResetOriginRemoteAsync(
            repository: Path.Combine(path1: Path.GetTempPath(), path2: "no-such-dir-for-git-writes"),
            url: URL,
            dryRun: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(
            expected:
            [
                "write-quiet config --unset-all remote.origin.url",
                "write config remote.origin.url " + URL,
                "write-quiet config --unset-all remote.origin.pushurl",
            ],
            actual: git.Ran
        );
    }

    [Theory]
    [InlineData("url.https://caf\u00E9/.insteadof\n")]
    [InlineData("core.x\nurl.a\tb.insteadof\n")]
    [InlineData("url.a\u007f.insteadof\n")]
    public async Task ResettingTheOriginRemoteRefusesConfigNamesThatAreNotPrintableAsciiBeforeChangingAnythingAsync(
        string names
    )
    {
        FakeGitWriteRunner git = new FakeGitWriteRunner().Returns(command: CONFIG_LIST, exitCode: 0, output: names);

        await Assert.ThrowsAsync<GitRefusedException>(async () =>
            await new GitWrites(git).ResetOriginRemoteAsync(
                repository: this.RepositoryWithGitDirectory(),
                url: URL,
                dryRun: null,
                cancellationToken: this.CancellationToken()
            )
        );

        Assert.Equal(expected: ["read " + CONFIG_LIST], actual: git.Ran);
    }

    [Fact]
    public async Task ResettingTheOriginRemoteTakesWhatTheListPrintedWhateverItsStatusAsync()
    {
        FakeGitWriteRunner git = new FakeGitWriteRunner().Returns(
            command: CONFIG_LIST,
            exitCode: 128,
            output: "url.a.insteadof\n"
        );

        await new GitWrites(git).ResetOriginRemoteAsync(
            repository: this.RepositoryWithGitDirectory(),
            url: URL,
            dryRun: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Contains(
            expected: "write-quiet config --local --unset-all url.a.insteadof",
            collection: git.Ran,
            comparer: StringComparer.Ordinal
        );
    }

    [Theory]
    [InlineData(false, "write fetch --prune origin")]
    [InlineData(true, "write-quiet fetch --prune origin")]
    public async Task FetchingPrunesOriginAndReturnsGitsStatusAsync(bool hideErrors, string ran)
    {
        FakeGitWriteRunner git = new FakeGitWriteRunner().Returns(command: "fetch --prune origin", exitCode: 128);

        int status = await new GitWrites(git).FetchPruneAsync(
            repository: REPO,
            hideErrors: hideErrors,
            dryRun: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 128, actual: status);
        Assert.Equal(expected: [ran], actual: git.Ran);
    }

    [Theory]
    [InlineData(false, false, "write checkout main")]
    [InlineData(true, false, "write checkout -f main")]
    [InlineData(false, true, "write-quiet checkout main")]
    [InlineData(true, true, "write-quiet checkout -f main")]
    public async Task CheckingOutABranchRunsCheckoutAndReturnsGitsStatusAsync(bool force, bool hideErrors, string ran)
    {
        FakeGitWriteRunner git = new FakeGitWriteRunner()
            .Returns(command: "checkout main", exitCode: 1)
            .Returns(command: "checkout -f main", exitCode: 1);

        int status = await new GitWrites(git).CheckoutBranchAsync(
            repository: REPO,
            branch: "main",
            flags: Plain with
            {
                Force = force,
                HideErrors = hideErrors,
            },
            dryRun: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(expected: [ran], actual: git.Ran);
    }

    [Theory]
    [InlineData(0, false, 0, "write rebase origin/main")]
    [InlineData(1, false, 1, "write rebase origin/main")]
    [InlineData(128, false, 128, "write rebase origin/main")]
    [InlineData(0, true, 0, "write rebase origin/main")]
    [InlineData(1, true, 1, "write rebase origin/main|write-quiet rebase --abort")]
    [InlineData(128, true, 1, "write rebase origin/main|write-quiet rebase --abort")]
    public async Task RebasingReturnsGitsStatusOrAbortsAFailureAsync(
        int rebase,
        bool abortOnFailure,
        int expected,
        string ran
    )
    {
        FakeGitWriteRunner git = new FakeGitWriteRunner()
            .Returns(command: "rebase origin/main", exitCode: rebase)
            .Returns(command: "rebase --abort", exitCode: 128);

        int status = await new GitWrites(git).RebaseOntoAsync(
            repository: REPO,
            upstream: "origin/main",
            abortOnFailure: abortOnFailure,
            dryRun: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: expected, actual: status);
        Assert.Equal(expected: ran.Split('|'), actual: git.Ran);
    }

    [Theory]
    [InlineData(0, 0, "write checkout -B feat/1-x --track origin/feat/1-x")]
    [InlineData(1, 1, "write checkout -B feat/1-x --track origin/feat/1-x|write-quiet checkout -f main")]
    [InlineData(128, 1, "write checkout -B feat/1-x --track origin/feat/1-x|write-quiet checkout -f main")]
    public async Task TrackingABranchFallsBackToTheForcedFallbackWhenItFailsAsync(
        int checkout,
        int expected,
        string ran
    )
    {
        FakeGitWriteRunner git = new FakeGitWriteRunner()
            .Returns(command: "checkout -B feat/1-x --track origin/feat/1-x", exitCode: checkout)
            .Returns(command: "checkout -f main", exitCode: 1);

        int status = await new GitWrites(git).CheckoutTrackingBranchAsync(
            repository: REPO,
            branch: "feat/1-x",
            fallback: "main",
            dryRun: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: expected, actual: status);
        Assert.Equal(expected: ran.Split('|'), actual: git.Ran);
    }

    [Fact]
    public async Task ADryRunLogsEveryCommandIncludingTheConditionalOnesAndChangesNothingAsync()
    {
        FakeGitWriteRunner git = new FakeGitWriteRunner().Returns(command: "rebase origin/main", exitCode: 1);
        StringBuilder log = new();
        GitWrites writes = new(git);

        await using (StringWriter dryRun = new(log))
        {
            Assert.Equal(
                expected: 0,
                actual: await writes.RebaseOntoAsync(
                    repository: "/work/my repo",
                    upstream: "origin/main",
                    abortOnFailure: true,
                    dryRun: dryRun,
                    cancellationToken: this.CancellationToken()
                )
            );
            Assert.Equal(
                expected: 0,
                actual: await writes.CheckoutTrackingBranchAsync(
                    repository: REPO,
                    branch: "it's",
                    fallback: "main",
                    dryRun: dryRun,
                    cancellationToken: this.CancellationToken()
                )
            );
        }

        Assert.Empty(git.Ran);
        Assert.Equal(
            expected: DRY_RUN
                + "git -C '/work/my repo' rebase origin/main\n"
                + DRY_RUN
                + "if that fails: git -C '/work/my repo' rebase --abort 2> /dev/null\n"
                + DRY_RUN
                + @"git -C /work/repo checkout -B 'it'\''s' --track 'origin/it'\''s'"
                + "\n"
                + DRY_RUN
                + "if that fails: git -C /work/repo checkout -f main 2> /dev/null\n",
            actual: log.ToString().ReplaceLineEndings("\n")
        );
    }

    [Fact]
    public async Task ADryRunOfTheOriginResetStillReadsTheConfigNamesItWouldUnsetAsync()
    {
        string repository = this.RepositoryWithGitDirectory();
        FakeGitWriteRunner git = new FakeGitWriteRunner().Returns(
            command: CONFIG_LIST,
            exitCode: 0,
            output: "url.x.insteadof\n"
        );
        StringBuilder log = new();

        await using (StringWriter dryRun = new(log))
        {
            await new GitWrites(git).ResetOriginRemoteAsync(
                repository: repository,
                url: URL,
                dryRun: dryRun,
                cancellationToken: this.CancellationToken()
            );
        }

        Assert.Equal(expected: ["read " + CONFIG_LIST], actual: git.Ran);
        string prefix = DRY_RUN + "git -C " + ShellQuoting.Quote(repository) + " ";
        Assert.Equal(
            expected: prefix
                + "config --local --unset-all url.x.insteadof 2> /dev/null\n"
                + prefix
                + "config --unset-all remote.origin.url 2> /dev/null\n"
                + prefix
                + "config remote.origin.url "
                + URL
                + "\n"
                + prefix
                + "config --unset-all remote.origin.pushurl 2> /dev/null\n",
            actual: log.ToString().ReplaceLineEndings("\n")
        );
    }

    private string RepositoryWithGitDirectory()
    {
        string repository = Path.Combine(path1: Path.GetTempPath(), path2: "git-writes-" + this.GetType().Name);
        Directory.CreateDirectory(Path.Combine(path1: repository, path2: ".git"));

        return repository;
    }
}
