using System.IO;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Git.Tests;

public sealed class GitPushAndStashWritesTests : TestBase
{
    private const string REPO = "/work/repo";
    private const string USER_EMAIL = "config user.email";
    private const string MESSAGE = "orchestrator-autostash main 2026-01-01T00:00:00Z: dirty tree on unowned branch";
    private const string IDENTITY = "-c user.name=orchestrator -c user.email=orchestrator@localhost ";
    private const string DRY_RUN = "credfeto-orchestrator: git: dry run: ";

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(128)]
    public async Task PushingWithALeaseRunsPushAndReturnsGitsStatusAsync(int push)
    {
        FakeGitWriteRunner git = new FakeGitWriteRunner().Returns(command: "push --force-with-lease", exitCode: push);

        int status = await new GitWrites(git).PushWithLeaseAsync(
            repository: REPO,
            dryRun: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: push, actual: status);
        Assert.Equal(expected: ["write push --force-with-lease"], actual: git.Ran);
        Assert.Equal(expected: REPO, actual: git.Repository);
    }

    [Theory]
    [InlineData(0, "")]
    [InlineData(1, IDENTITY)]
    [InlineData(128, IDENTITY)]
    public async Task StashingGivesTheStashAnIdentityOnlyWhenNoUserEmailIsSetAsync(int config, string identity)
    {
        FakeGitWriteRunner git = new FakeGitWriteRunner()
            .Returns(command: USER_EMAIL, exitCode: config, output: "someone@example.com\n")
            .Returns(command: identity + "stash push --include-untracked -m " + MESSAGE, exitCode: 1);

        int status = await new GitWrites(git).StashPushAsync(
            repository: REPO,
            message: MESSAGE,
            dryRun: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(
            expected:
            [
                "read " + USER_EMAIL,
                "write-no-output " + identity + "stash push --include-untracked -m " + MESSAGE,
            ],
            actual: git.Ran
        );
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(128)]
    public async Task DroppingAStashHidesGitsOutputAndReturnsItsStatusAsync(int drop)
    {
        FakeGitWriteRunner git = new FakeGitWriteRunner().Returns(command: "stash drop -q stash@{2}", exitCode: drop);

        int status = await new GitWrites(git).StashDropAsync(
            repository: REPO,
            stash: "stash@{2}",
            dryRun: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: drop, actual: status);
        Assert.Equal(expected: ["write-silent stash drop -q stash@{2}"], actual: git.Ran);
    }

    [Fact]
    public async Task ADryRunLogsThePushAndTheStashWritesWithTheirRedirectionsAndOnlyReadsAsync()
    {
        FakeGitWriteRunner git = new();
        StringBuilder log = new();
        GitWrites writes = new(git);

        await using (StringWriter dryRun = new(log))
        {
            Assert.Equal(
                expected: 0,
                actual: await writes.PushWithLeaseAsync(
                    repository: "/work/my repo",
                    dryRun: dryRun,
                    cancellationToken: this.CancellationToken()
                )
            );
            Assert.Equal(
                expected: 0,
                actual: await writes.StashPushAsync(
                    repository: REPO,
                    message: "it's $HOME",
                    dryRun: dryRun,
                    cancellationToken: this.CancellationToken()
                )
            );
            Assert.Equal(
                expected: 0,
                actual: await writes.StashDropAsync(
                    repository: REPO,
                    stash: "stash@{3}",
                    dryRun: dryRun,
                    cancellationToken: this.CancellationToken()
                )
            );
        }

        Assert.Equal(expected: ["read " + USER_EMAIL], actual: git.Ran);
        Assert.Equal(
            expected: DRY_RUN
                + "git -C '/work/my repo' push --force-with-lease\n"
                + DRY_RUN
                + "git -C /work/repo "
                + IDENTITY
                + @"stash push --include-untracked -m 'it'\''s $HOME' > /dev/null"
                + "\n"
                + DRY_RUN
                + "git -C /work/repo stash drop -q 'stash@{3}' > /dev/null 2>&1\n",
            actual: log.ToString().ReplaceLineEndings("\n")
        );
    }
}
