using System;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// Each step of the per-item state directories on its own, against what GNU coreutils 9.12, findutils 4.11 and bash 5.3
// were seen to do on the same trees: chmod 0700, rmdir, ln -s, find -mindepth 1 -print -quit, and [ -L ], [ -d ] and
// [ -e ]. Root-owned files are reached through links to / and /usr, which the tests (not run as root) cannot change.
[SupportedOSPlatform("linux")]
[Collection(UmaskSerial.Name)]
public sealed class ShellDirectoryStepsTests : TestBase, IDisposable
{
    private const int BUILD_UMASK = 0x12;
    private const uint OWNER_ONLY = 0x1C0;

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("shell-directory-steps-");
    private readonly int _umask = NativeMethods.SetUmask(BUILD_UMASK);

    public void Dispose()
    {
        NativeMethods.SetUmask(this._umask);
        StateWritesTree.Remove(this._root);
    }

    [Theory]
    [InlineData(0x1ED, "0700")]
    [InlineData(0x0, "0700")]
    // A four-digit octal mode keeps a directory's set-user-ID and set-group-ID bits, and takes its sticky bit
    [InlineData(0x5ED, "2700")]
    [InlineData(0x3ED, "0700")]
    [InlineData(0xFFF, "6700")]
    public void ChangeModeOfADirectoryKeepsItsSetIdBits(int mode, string expected)
    {
        string directory = this.Path("d");
        Directory.CreateDirectory(directory);
        NativeMethods.ChangeMode(path: Bytes(directory), mode: mode);

        Assert.Null(ShellDirectorySteps.ChangeMode(mode: OWNER_ONLY, operands: [Bytes(directory)]));

        Assert.Equal(expected: expected, actual: Mode(directory, follow: false));
    }

    [Theory]
    [InlineData(0x9ED)]
    [InlineData(0x5ED)]
    [InlineData(0xFFF)]
    public void ChangeModeOfAFileTakesEveryOtherBit(int mode)
    {
        string file = this.Path("f");
        File.WriteAllText(path: file, contents: "x");
        NativeMethods.ChangeMode(path: Bytes(file), mode: mode);

        Assert.Null(ShellDirectorySteps.ChangeMode(mode: OWNER_ONLY, operands: [Bytes(file)]));

        Assert.Equal(expected: "0700", actual: Mode(file, follow: false));
    }

    [Fact]
    public void ChangeModeFollowsALinkAndChangesAFifo()
    {
        Directory.CreateDirectory(this.Path("d"));
        File.CreateSymbolicLink(path: this.Path("l"), pathToTarget: "d");
        NativeMethods.Fifo(this.Path("p"));

        Assert.Null(
            ShellDirectorySteps.ChangeMode(mode: OWNER_ONLY, operands: [Bytes(this.Path("l")), Bytes(this.Path("p"))])
        );

        Assert.Equal(expected: "0700", actual: Mode(this.Path("d"), follow: false));
        Assert.Equal(expected: "0700", actual: Mode(this.Path("p"), follow: false));
    }

    [Theory]
    [InlineData("dangling", "chmod: cannot operate on dangling symlink")]
    [InlineData("loop", "chmod: cannot access")]
    [InlineData("missing", "chmod: cannot access")]
    [InlineData("", "chmod: cannot access")]
    [InlineData("root", "chmod: changing permissions of")]
    [InlineData("usr", "chmod: changing permissions of")]
    public void ChangeModeFailsForOneOperandAndGoesOnToTheNext(string operand, string failure)
    {
        File.CreateSymbolicLink(path: this.Path("dangling"), pathToTarget: "nowhere");
        File.CreateSymbolicLink(path: this.Path("loop"), pathToTarget: "loop");
        File.CreateSymbolicLink(path: this.Path("root"), pathToTarget: "/");
        File.CreateSymbolicLink(path: this.Path("usr"), pathToTarget: "/usr");
        string after = this.Path("after");
        Directory.CreateDirectory(after);
        NativeMethods.ChangeMode(path: Bytes(after), mode: 0x1ED);
        byte[] path = operand.Length == 0 ? [] : Bytes(this.Path(operand));

        string? failed = ShellDirectorySteps.ChangeMode(mode: OWNER_ONLY, operands: [path, Bytes(after)]);

        Assert.NotNull(failed);
        Assert.StartsWith(expectedStartString: failure, actualString: failed, comparisonType: StringComparison.Ordinal);
        Assert.DoesNotContain(expectedSubstring: "\n", actualString: failed, comparisonType: StringComparison.Ordinal);
        Assert.Equal(expected: "0700", actual: Mode(after, follow: false));
    }

    [Fact]
    public void ChangeModeReportsEveryOperandThatFails()
    {
        File.CreateSymbolicLink(path: this.Path("root"), pathToTarget: "/");

        string? failed = ShellDirectorySteps.ChangeMode(
            mode: OWNER_ONLY,
            operands: [Bytes(this.Path("root")), Bytes(this.Path("missing"))]
        );

        Assert.Equal(expected: 2, actual: failed?.Split('\n').Length);
    }

    [Fact]
    public void RemoveDirectoryRemovesAnEmptyDirectoryWhateverItsMode()
    {
        string directory = this.Path("d");
        Directory.CreateDirectory(directory);
        NativeMethods.ChangeMode(path: Bytes(directory), mode: 0);

        Assert.Null(ShellDirectorySteps.RemoveDirectory(Bytes(directory + "/")));

        Assert.Null(Look(directory, follow: false));
    }

    [Theory]
    [InlineData("full")]
    [InlineData("full/.")]
    [InlineData("link/")]
    [InlineData("missing")]
    [InlineData("")]
    public void RemoveDirectoryFailsAsRmdirDoes(string path)
    {
        Directory.CreateDirectory(this.Path("full/sub"));
        Directory.CreateDirectory(this.Path("empty"));
        File.CreateSymbolicLink(path: this.Path("link"), pathToTarget: "empty");

        Assert.NotNull(ShellDirectorySteps.RemoveDirectory(path.Length == 0 ? [] : Bytes(this.Path(path))));

        Assert.NotNull(Look(this.Path("full/sub"), follow: false));
        Assert.NotNull(Look(this.Path("empty"), follow: false));
    }

    [Fact]
    public void SymbolicLinkMakesARelativeLink()
    {
        Assert.Null(ShellDirectorySteps.SymbolicLink(target: "Issue_5"u8, path: Bytes(this.Path("PullRequest_12"))));

        Assert.Equal(expected: "Issue_5", actual: new FileInfo(this.Path("PullRequest_12")).LinkTarget);
    }

    // ln -s makes the link inside a directory, or the directory a link leads to, named as the target
    [Theory]
    [InlineData("d")]
    [InlineData("l")]
    [InlineData("d/")]
    public void SymbolicLinkMakesTheLinkInsideADirectory(string destination)
    {
        Directory.CreateDirectory(this.Path("d"));
        File.CreateSymbolicLink(path: this.Path("l"), pathToTarget: "d");

        Assert.Null(ShellDirectorySteps.SymbolicLink(target: "Issue_5"u8, path: Bytes(this.Path(destination))));

        Assert.Equal(expected: "Issue_5", actual: new FileInfo(this.Path("d/Issue_5")).LinkTarget);
    }

    [Theory]
    [InlineData("Issue_5", "d")]
    [InlineData("Issue_5", "f")]
    [InlineData("Issue_5", "f/x")]
    [InlineData("Issue_5", "dangling/")]
    [InlineData("Issue_5", "missing/x")]
    [InlineData("Issue_5", "readonly/x")]
    [InlineData("Issue_5", "readonly")]
    [InlineData("", "new")]
    [InlineData("Issue_5", "")]
    public void SymbolicLinkFailsAsLnDoes(string target, string destination)
    {
        Directory.CreateDirectory(this.Path("d"));
        File.CreateSymbolicLink(path: this.Path("d/Issue_5"), pathToTarget: "elsewhere");
        File.WriteAllText(path: this.Path("f"), contents: "x");
        File.CreateSymbolicLink(path: this.Path("dangling"), pathToTarget: "nowhere");
        Directory.CreateDirectory(this.Path("readonly"));
        NativeMethods.ChangeMode(path: Bytes(this.Path("readonly")), mode: 0x16D);

        Assert.NotNull(
            ShellDirectorySteps.SymbolicLink(
                target: Bytes(target),
                path: destination.Length == 0 ? [] : Bytes(this.Path(destination))
            )
        );

        Assert.Equal(expected: "elsewhere", actual: new FileInfo(this.Path("d/Issue_5")).LinkTarget);
        Assert.Null(Look(this.Path("new"), follow: false));
        Assert.Null(Look(this.Path("readonly/Issue_5"), follow: false));
    }

    [Theory]
    [InlineData("empty", false)]
    [InlineData("full", true)]
    [InlineData("dot", true)]
    [InlineData("file", false)]
    [InlineData("link", false)]
    [InlineData("missing", true)]
    [InlineData("usr", false)]
    public void FindsAnythingIsWhatFindPrintsOrFailsOn(string path, bool expected)
    {
        Directory.CreateDirectory(this.Path("empty"));
        Directory.CreateDirectory(this.Path("full/sub"));
        Directory.CreateDirectory(this.Path("dot"));
        File.WriteAllText(path: this.Path("dot/.x"), contents: string.Empty);
        File.WriteAllText(path: this.Path("file"), contents: "x");
        File.CreateSymbolicLink(path: this.Path("link"), pathToTarget: "full");
        File.CreateSymbolicLink(path: this.Path("usr"), pathToTarget: "/usr");

        Assert.Equal(expected: expected, actual: ShellDirectorySteps.FindsAnything(Bytes(this.Path(path))));
    }

    // A directory find cannot open (no read permission, or no search permission on the way) fails it; one it can read
    // but not search is listed
    [Theory]
    [InlineData(0x0, false, true)]
    [InlineData(0x40, false, true)]
    [InlineData(0x80, false, true)]
    [InlineData(0xC0, false, true)]
    [InlineData(0x100, false, false)]
    [InlineData(0x100, true, true)]
    [InlineData(0x140, false, false)]
    [InlineData(0x180, false, false)]
    [InlineData(0x180, true, true)]
    public void FindsAnythingInADirectoryItCannotReadAsFindDoes(int mode, bool full, bool expected)
    {
        string directory = this.Path("d");
        Directory.CreateDirectory(directory);

        if (full)
        {
            File.WriteAllText(path: directory + "/a", contents: string.Empty);
        }

        NativeMethods.ChangeMode(path: Bytes(directory), mode: mode);

        Assert.Equal(expected: expected, actual: ShellDirectorySteps.FindsAnything(Bytes(directory)));
    }

    [Theory]
    [InlineData("d", false, true, true)]
    [InlineData("d/", false, true, true)]
    [InlineData("l", true, true, true)]
    [InlineData("l/", false, true, true)]
    [InlineData("dangling", true, false, false)]
    [InlineData("dangling/", false, false, false)]
    [InlineData("loop", true, false, false)]
    [InlineData("loop/", false, false, false)]
    [InlineData("f", false, false, true)]
    [InlineData("f/", false, false, false)]
    [InlineData("p", false, false, true)]
    [InlineData("missing", false, false, false)]
    public void TheTestsAreBashs(string path, bool link, bool directory, bool exists)
    {
        Directory.CreateDirectory(this.Path("d"));
        File.CreateSymbolicLink(path: this.Path("l"), pathToTarget: "d");
        File.CreateSymbolicLink(path: this.Path("dangling"), pathToTarget: "nowhere");
        File.CreateSymbolicLink(path: this.Path("loop"), pathToTarget: "loop");
        File.WriteAllText(path: this.Path("f"), contents: "x");
        NativeMethods.Fifo(this.Path("p"));
        byte[] bytes = Bytes(this.Path(path));

        Assert.Equal(
            expected: (link, directory, exists),
            actual: (
                ShellDirectorySteps.IsSymbolicLink(bytes),
                ShellDirectorySteps.IsDirectory(bytes),
                ShellDirectorySteps.Exists(bytes)
            )
        );
    }

    [Fact]
    public void TheTestsTakeAnEmptyPathAsNothing()
    {
        Assert.False(condition: ShellDirectorySteps.IsSymbolicLink([]), userMessage: "[ -L '' ]");
        Assert.False(condition: ShellDirectorySteps.IsDirectory([]), userMessage: "[ -d '' ]");
        Assert.False(condition: ShellDirectorySteps.Exists([]), userMessage: "[ -e '' ]");
    }

    private string Path(string name)
    {
        return this._root.FullName + "/" + name;
    }

    private static byte[] Bytes(string text)
    {
        return Encoding.UTF8.GetBytes(text);
    }

    private static ShellFileStatus? Look(string path, bool follow)
    {
        return UnixFiles.StatusAt(directory: UnixFiles.WorkingDirectory, path: Bytes(path), follow: follow, out _);
    }

    private static string Mode(string path, bool follow)
    {
        ShellFileStatus status = Look(path, follow) ?? throw new FileNotFoundException(path);

        return StateWritesParityFixture.Mode(status.Permissions);
    }
}
