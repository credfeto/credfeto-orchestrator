using System.IO;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Git.Tests;

public sealed class GitCleanAndPrecheckWritesTests : TestBase
{
    private const string REPO = "/work/repo";
    private const string COMMIT = "0123456789abcdef0123456789abcdef01234567";
    private const string DRY_RUN = "credfeto-orchestrator: git: dry run: ";

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(128)]
    public async Task CleaningRunsCleanWithItsOutputShownAndReturnsGitsStatusAsync(int clean)
    {
        FakeGitWriteRunner git = new FakeGitWriteRunner().Returns(command: "clean -fdX", exitCode: clean);

        int status = await new GitWrites(git).CleanIgnoredAsync(
            repository: REPO,
            dryRun: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: clean, actual: status);
        Assert.Equal(expected: ["write clean -fdX"], actual: git.Ran);
        Assert.Equal(expected: REPO, actual: git.Repository);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(128)]
    public async Task ADetachedCheckoutHidesGitsErrorsAndReturnsItsStatusAsync(int checkout)
    {
        FakeGitWriteRunner git = new FakeGitWriteRunner().Returns(
            command: "checkout -q --detach " + COMMIT,
            exitCode: checkout
        );

        int status = await new GitWrites(git).CheckoutDetachedAsync(
            repository: REPO,
            commit: COMMIT,
            dryRun: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: checkout, actual: status);
        Assert.Equal(expected: ["write-quiet checkout -q --detach " + COMMIT], actual: git.Ran);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(128, 128, 0)]
    [InlineData(0, 0, 1)]
    [InlineData(128, 1, 128)]
    public async Task ARestoreResetsAndCleansWhateverTheyReturnAndReturnsTheCheckoutsStatusAsync(
        int reset,
        int clean,
        int checkout
    )
    {
        FakeGitWriteRunner git = new FakeGitWriteRunner()
            .Returns(command: "reset -q --hard", exitCode: reset)
            .Returns(command: "clean -q -fdX", exitCode: clean)
            .Returns(command: "checkout -q feat/1-x", exitCode: checkout);

        int status = await new GitWrites(git).RestoreCheckoutAsync(
            repository: REPO,
            reference: "feat/1-x",
            dryRun: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: checkout, actual: status);
        Assert.Equal(
            expected: ["write-quiet reset -q --hard", "write-quiet clean -q -fdX", "write-quiet checkout -q feat/1-x"],
            actual: git.Ran
        );
    }

    [Fact]
    public async Task ADryRunLogsTheCleanTheDetachedCheckoutAndTheRestoreAndRunsNoGitAsync()
    {
        FakeGitWriteRunner git = new();
        StringBuilder log = new();
        GitWrites writes = new(git);

        await using (StringWriter dryRun = new(log))
        {
            Assert.Equal(
                expected: 0,
                actual: await writes.CleanIgnoredAsync(
                    repository: "/work/my repo",
                    dryRun: dryRun,
                    cancellationToken: this.CancellationToken()
                )
            );
            Assert.Equal(
                expected: 0,
                actual: await writes.CheckoutDetachedAsync(
                    repository: REPO,
                    commit: COMMIT,
                    dryRun: dryRun,
                    cancellationToken: this.CancellationToken()
                )
            );
            Assert.Equal(
                expected: 0,
                actual: await writes.RestoreCheckoutAsync(
                    repository: REPO,
                    reference: "it's",
                    dryRun: dryRun,
                    cancellationToken: this.CancellationToken()
                )
            );
        }

        Assert.Empty(git.Ran);
        Assert.Equal(
            expected: DRY_RUN
                + "git -C '/work/my repo' clean -fdX\n"
                + DRY_RUN
                + "git -C /work/repo checkout -q --detach "
                + COMMIT
                + " 2> /dev/null\n"
                + DRY_RUN
                + "git -C /work/repo reset -q --hard 2> /dev/null\n"
                + DRY_RUN
                + "git -C /work/repo clean -q -fdX 2> /dev/null\n"
                + DRY_RUN
                + @"git -C /work/repo checkout -q 'it'\''s' 2> /dev/null"
                + "\n",
            actual: log.ToString().ReplaceLineEndings("\n")
        );
    }
}
