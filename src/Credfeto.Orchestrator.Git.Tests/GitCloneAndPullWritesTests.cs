using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Git.Tests;

public sealed class GitCloneAndPullWritesTests : TestBase
{
    private const string URL = "git@github.com:org/repo.git";
    private const string DRY_RUN = "credfeto-orchestrator: git: dry run: ";

    // The umask the tests give the writes: 022, which leaves the owner every bit
    private const int USUAL_UMASK = 18;

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(128)]
    public async Task CloningRunsGitCloneInNoRepositoryAndReturnsItsStatusAsync(int clone)
    {
        string directory = Path.Combine(path1: Path.GetTempPath(), path2: "orchestrator-clone-target");
        FakeGitWriteRunner git = new FakeGitWriteRunner().Returns(
            command: "clone " + URL + " " + directory,
            exitCode: clone
        );

        int status = await Writes(git: git, umask: null)
            .CloneAsync(url: URL, directory: directory, dryRun: null, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: clone, actual: status);
        Assert.Equal(expected: ["write clone " + URL + " " + directory], actual: git.Ran);
        Assert.Null(git.Repository);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(128)]
    public async Task PullingRunsAFastForwardOnlyPullAndReturnsGitsStatusAsync(int pull)
    {
        FakeGitWriteRunner git = new FakeGitWriteRunner().Returns(command: "pull --ff-only", exitCode: pull);

        int status = await new GitWrites(git).PullFastForwardAsync(
            repository: "/work/rules",
            dryRun: null,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: pull, actual: status);
        Assert.Equal(expected: ["write pull --ff-only"], actual: git.Ran);
        Assert.Equal(expected: "/work/rules", actual: git.Repository);
    }

    [Theory]
    [InlineData(USUAL_UMASK)]
    [InlineData(63)]
    [InlineData(0)]
    public async Task AMissingParentIsMadeBeforeTheCloneAsync(int umask)
    {
        string root = Scratch("made-" + umask.ToString(CultureInfo.InvariantCulture));

        try
        {
            string directory = root + "/a/b/clone";
            FakeGitWriteRunner git = new();

            int status = await Writes(git: git, umask: umask)
                .CloneAsync(url: URL, directory: directory, dryRun: null, cancellationToken: this.CancellationToken());

            Assert.Equal(expected: 0, actual: status);
            Assert.True(condition: Directory.Exists(root + "/a/b"), userMessage: "the parent was not made");
            Assert.False(condition: Directory.Exists(directory), userMessage: "the clone's own directory was made");
            Assert.Equal(expected: ["write clone " + URL + " " + directory], actual: git.Ran);
        }
        finally
        {
            Remove(root);
        }
    }

    [Theory]
    [InlineData(64)]
    [InlineData(128)]
    [InlineData(448)]
    [InlineData(null)]
    public async Task AMissingParentIsRefusedWhenTheUmaskTakesAwayTheOwnersBitsOrCannotBeReadAsync(int? umask)
    {
        string root = Scratch("umask-" + (umask?.ToString(CultureInfo.InvariantCulture) ?? "none"));
        FakeGitWriteRunner git = new();

        await Assert.ThrowsAsync<GitRefusedException>(async () =>
            await Writes(git: git, umask: umask)
                .CloneAsync(
                    url: URL,
                    directory: root + "/clone",
                    dryRun: null,
                    cancellationToken: this.CancellationToken()
                )
        );

        Assert.False(condition: Directory.Exists(root), userMessage: "the refused write made the parent");
        Assert.Empty(git.Ran);
    }

    [Fact]
    public async Task AParentThatExistsNeedsNoUmaskAsync()
    {
        FakeGitWriteRunner git = new();

        int status = await Writes(git: git, umask: null)
            .CloneAsync(url: URL, directory: "/clone", dryRun: null, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: ["write clone " + URL + " /clone"], actual: git.Ran);
    }

    [Fact]
    public async Task AParentThatCannotBeMadeIsRefusedWithoutCloningAsync()
    {
        string root = Scratch("file");

        try
        {
            Directory.CreateDirectory(root);
            await File.WriteAllTextAsync(
                path: root + "/file",
                contents: "not a directory",
                cancellationToken: this.CancellationToken()
            );
            FakeGitWriteRunner git = new();

            await Assert.ThrowsAsync<GitRefusedException>(async () =>
                await Writes(git: git, umask: USUAL_UMASK)
                    .CloneAsync(
                        url: URL,
                        directory: root + "/file/sub/clone",
                        dryRun: null,
                        cancellationToken: this.CancellationToken()
                    )
            );

            Assert.Empty(git.Ran);
        }
        finally
        {
            Remove(root);
        }
    }

    [Fact]
    public async Task ADryRunRefusesAParentUnderAFileAsTheWriteWouldAsync()
    {
        string root = Scratch("dry file");

        try
        {
            Directory.CreateDirectory(root);
            await File.WriteAllTextAsync(
                path: root + "/file",
                contents: "not a directory",
                cancellationToken: this.CancellationToken()
            );
            FakeGitWriteRunner git = new();
            await using StringWriter dryRun = new();

            await Assert.ThrowsAsync<GitRefusedException>(async () =>
                await Writes(git: git, umask: USUAL_UMASK)
                    .CloneAsync(
                        url: URL,
                        directory: root + "/file/clone",
                        dryRun: dryRun,
                        cancellationToken: this.CancellationToken()
                    )
            );

            Assert.Empty(git.Ran);
            Assert.Equal(expected: string.Empty, actual: dryRun.ToString());
        }
        finally
        {
            Remove(root);
        }
    }

    [Theory]
    [InlineData("/missing-orchestrator-parent/../x/clone")]
    [InlineData("/missing-orchestrator-parent/./clone")]
    public async Task AMissingParentWithADotNameIsRefusedAsync(string directory)
    {
        FakeGitWriteRunner git = new();

        await Assert.ThrowsAsync<GitRefusedException>(async () =>
            await Writes(git: git, umask: USUAL_UMASK)
                .CloneAsync(url: URL, directory: directory, dryRun: null, cancellationToken: this.CancellationToken())
        );

        Assert.Empty(git.Ran);
    }

    [Fact]
    public async Task ADryRunLogsTheMkdirTheCloneAndThePullAndChangesNothingAsync()
    {
        string root = Scratch("dry run");
        FakeGitWriteRunner git = new();
        StringBuilder log = new();
        GitWrites writes = Writes(git: git, umask: USUAL_UMASK);

        await using (StringWriter dryRun = new(log))
        {
            Assert.Equal(
                expected: 0,
                actual: await writes.CloneAsync(
                    url: URL,
                    directory: root + "/my clone",
                    dryRun: dryRun,
                    cancellationToken: this.CancellationToken()
                )
            );
            Assert.Equal(
                expected: 0,
                actual: await writes.PullFastForwardAsync(
                    repository: "/work/rules",
                    dryRun: dryRun,
                    cancellationToken: this.CancellationToken()
                )
            );
        }

        Assert.Empty(git.Ran);
        Assert.False(condition: Directory.Exists(root), userMessage: "the dry run made the parent");
        Assert.Equal(
            expected: DRY_RUN
                + "mkdir -p "
                + ShellQuoting.Quote(root)
                + "\n"
                + DRY_RUN
                + "git clone "
                + URL
                + " "
                + ShellQuoting.Quote(root + "/my clone")
                + "\n"
                + DRY_RUN
                + "git -C /work/rules pull --ff-only\n",
            actual: log.ToString().ReplaceLineEndings("\n")
        );
    }

    [Theory]
    [InlineData("", ".")]
    [InlineData("/", "/")]
    [InlineData("//", "/")]
    [InlineData("///", "/")]
    [InlineData("a", ".")]
    [InlineData("a/", ".")]
    [InlineData("a/b", "a")]
    [InlineData("a/b/", "a")]
    [InlineData("a//b", "a")]
    [InlineData("//a", "/")]
    [InlineData("/a", "/")]
    [InlineData("/a/", "/")]
    [InlineData("a/b//c//", "a/b")]
    [InlineData("/work/org/repo/rules", "/work/org/repo")]
    public static void TheParentIsWhatDirnamePrints(string path, string expected)
    {
        Assert.Equal(expected: expected, actual: CloneParent.Of(path));
    }

    [Theory]
    [InlineData("Umask:\t0022", 18)]
    [InlineData("Umask:\t0777", 511)]
    [InlineData("Umask: 7", 7)]
    [InlineData("Umask:\t", null)]
    [InlineData("Umask:\t0089", null)]
    [InlineData("Umask:\t00000", null)]
    [InlineData("Name:\tgit", null)]
    [InlineData(null, null)]
    public static void TheUmaskIsReadFromItsStatusLine(string? line, int? expected)
    {
        Assert.Equal(expected: expected, actual: ProcessUmask.Parse(line));
    }

    [Fact]
    public async Task TheProcessUmaskCanBeReadAsync()
    {
        int? umask = await ProcessUmask.ReadAsync(this.CancellationToken());

        Assert.NotNull(umask);
        Assert.InRange(actual: umask.Value, low: 0, high: 511);
    }

    private static GitWrites Writes(FakeGitWriteRunner git, int? umask)
    {
        return new(git: git, umask: _ => ValueTask.FromResult(umask));
    }

    // A directory under the temporary directory that is not there yet
    private static string Scratch(string name)
    {
        string root = Path.Combine(
            path1: Path.GetTempPath(),
            path2: "orchestrator-clone-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture) + "-" + name
        );
        Remove(root);

        return root;
    }

    private static void Remove(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(path: root, recursive: true);
        }
    }
}
