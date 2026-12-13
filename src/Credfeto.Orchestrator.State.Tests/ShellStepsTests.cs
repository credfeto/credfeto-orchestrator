using System;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// Each shell step on its own, against what GNU coreutils 9.12 and bash 5.3 were seen to do on the same trees: mkdir -p,
// the > and >> redirections, touch, rm -f and mv
[SupportedOSPlatform("linux")]
[Collection(UmaskSerial.Name)]
public sealed class ShellStepsTests : TestBase, IDisposable
{
    private const int BUILD_UMASK = 0x12;
    private static readonly DateTime OldTime = DateTime.UnixEpoch.AddSeconds(978307200);

    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("shell-steps-");
    private readonly int _umask = NativeMethods.SetUmask(BUILD_UMASK);

    public void Dispose()
    {
        NativeMethods.SetUmask(this._umask);
        StateWritesTree.Remove(this._root);
    }

    [Theory]
    [InlineData(0x12, "0755", "0755")]
    [InlineData(0x3F, "0700", "0700")]
    // A umask that takes the owner's write or search keeps them on the parents, so the rest can be made in them
    [InlineData(0xBF, "0700", "0500")]
    [InlineData(0x1FF, "0300", "0000")]
    public void MakeDirectoryParentsMakesEachMissingComponent(int umask, string parents, string last)
    {
        string path = this.Path("a/b/c");
        NativeMethods.SetUmask(umask);

        string? failure = ShellSteps.MakeDirectoryParents(Bytes(path));

        NativeMethods.SetUmask(BUILD_UMASK);
        Assert.Null(failure);
        Assert.Equal(expected: parents, actual: Mode(this.Path("a")));
        Assert.Equal(expected: parents, actual: Mode(this.Path("a/b")));
        Assert.Equal(expected: last, actual: Mode(path));
    }

    [Fact]
    public void MakeDirectoryParentsTakesAnExistingDirectoryOrALinkToOne()
    {
        Directory.CreateDirectory(this.Path("d"));
        File.CreateSymbolicLink(path: this.Path("l"), pathToTarget: "d");

        Assert.Null(ShellSteps.MakeDirectoryParents(Bytes(this.Path("d"))));
        Assert.Null(ShellSteps.MakeDirectoryParents(Bytes(this.Path("l"))));
        Assert.Null(ShellSteps.MakeDirectoryParents(Bytes(this.Path("l/x"))));
        Assert.True(condition: Directory.Exists(this.Path("d/x")), userMessage: "d/x was not made through the link");
    }

    [Theory]
    [InlineData("f")]
    [InlineData("f/x")]
    [InlineData("dangling")]
    [InlineData("loop")]
    public void MakeDirectoryParentsFailsOnAFileADanglingLinkOrALoop(string name)
    {
        File.WriteAllText(path: this.Path("f"), contents: "1\n");
        File.CreateSymbolicLink(path: this.Path("dangling"), pathToTarget: "missing");
        File.CreateSymbolicLink(path: this.Path("loop"), pathToTarget: "loop");

        Assert.NotNull(ShellSteps.MakeDirectoryParents(Bytes(this.Path(name))));
        Assert.False(
            condition: Directory.Exists(this.Path("missing")),
            userMessage: "a dangling link's target was made"
        );
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("-p", false)]
    [InlineData("-m700", false)]
    [InlineData("--v", false)]
    [InlineData("--help=", false)]
    // An operand led by a dash is read as options: --help and --version, however short, print and succeed
    [InlineData("--he", true)]
    [InlineData("--vers", true)]
    public static void MakeDirectoryParentsReadsADashAsMkdirDoes(string operand, bool succeeds)
    {
        Assert.Equal(expected: succeeds, actual: ShellSteps.MakeDirectoryParents(Bytes(operand)) is null);
    }

    [Fact]
    public void RedirectWritesInPlaceThroughAHardLink()
    {
        string file = this.Path("f");
        File.WriteAllText(path: file, contents: "old content\n");
        File.SetUnixFileMode(path: file, mode: UnixFileMode.UserRead | UnixFileMode.UserWrite);
        NativeMethods.HardLink(existing: file, path: this.Path("h"));

        Assert.Null(ShellSteps.Redirect(path: Bytes(this.Path("h")), content: "3\n"u8));

        Assert.Equal(expected: "3\n", actual: File.ReadAllText(file));
        Assert.Equal(expected: "0600", actual: Mode(file));
    }

    [Fact]
    public void RedirectThroughADanglingLinkMakesItsTarget()
    {
        File.CreateSymbolicLink(path: this.Path("l"), pathToTarget: "target");

        Assert.Null(ShellSteps.Redirect(path: Bytes(this.Path("l")), content: "1\n"u8));

        Assert.Equal(expected: "1\n", actual: File.ReadAllText(this.Path("target")));
        Assert.Equal(expected: "0644", actual: Mode(this.Path("target")));
    }

    [Theory]
    [InlineData("d")]
    [InlineData("missing/f")]
    [InlineData("f/x")]
    public void RedirectFailsOnADirectoryOrAMissingParent(string name)
    {
        Directory.CreateDirectory(this.Path("d"));
        File.WriteAllText(path: this.Path("f"), contents: "1\n");

        Assert.NotNull(ShellSteps.Redirect(path: Bytes(this.Path(name)), content: "2\n"u8));
        Assert.Equal(expected: "1\n", actual: File.ReadAllText(this.Path("f")));
    }

    [Fact]
    public void RedirectRefusesAFifoWithNoReader()
    {
        NativeMethods.Fifo(this.Path("p"));
        File.CreateSymbolicLink(path: this.Path("l"), pathToTarget: "p");

        Assert.Throws<StateRefusedException>(() => ShellSteps.Redirect(path: Bytes(this.Path("p")), content: "1\n"u8));
        Assert.Throws<StateRefusedException>(() => ShellSteps.Redirect(path: Bytes(this.Path("l")), content: "1\n"u8));
    }

    [Fact]
    public void AppendAddsToTheEndOfAFileThroughAHardLink()
    {
        string file = this.Path("f");
        File.WriteAllText(path: file, contents: "one\n");
        File.SetUnixFileMode(path: file, mode: UnixFileMode.UserRead | UnixFileMode.UserWrite);
        NativeMethods.HardLink(existing: file, path: this.Path("h"));

        Assert.Null(ShellSteps.Append(path: Bytes(this.Path("h")), content: "two\n"u8));

        Assert.Equal(expected: "one\ntwo\n", actual: File.ReadAllText(file));
        Assert.Equal(expected: "0600", actual: Mode(file));
    }

    [Fact]
    public void AppendMakesAMissingFileUnderTheUmaskAndFollowsADanglingLink()
    {
        File.CreateSymbolicLink(path: this.Path("l"), pathToTarget: "target");

        Assert.Null(ShellSteps.Append(path: Bytes(this.Path("new")), content: "1\n"u8));
        Assert.Null(ShellSteps.Append(path: Bytes(this.Path("l")), content: "2\n"u8));

        Assert.Equal(expected: "1\n", actual: File.ReadAllText(this.Path("new")));
        Assert.Equal(expected: "0644", actual: Mode(this.Path("new")));
        Assert.Equal(expected: "2\n", actual: File.ReadAllText(this.Path("target")));
        Assert.True(condition: Look(this.Path("l")) is { IsSymbolicLink: true }, userMessage: "the link was replaced");
    }

    [Theory]
    [InlineData("d")]
    [InlineData("missing/f")]
    [InlineData("f/x")]
    [InlineData("ro")]
    public void AppendFailsAsBashsAppendFails(string name)
    {
        Directory.CreateDirectory(this.Path("d"));
        File.WriteAllText(path: this.Path("f"), contents: "1\n");
        File.WriteAllText(path: this.Path("ro"), contents: "kept\n");
        File.SetUnixFileMode(path: this.Path("ro"), mode: UnixFileMode.UserRead);

        string? failure = ShellSteps.Append(path: Bytes(this.Path(name)), content: "2\n"u8);

        Assert.StartsWith(expectedStartString: ">> ", actualString: failure, comparisonType: StringComparison.Ordinal);
        Assert.Equal(expected: "1\n", actual: File.ReadAllText(this.Path("f")));
        Assert.Equal(expected: "kept\n", actual: File.ReadAllText(this.Path("ro")));
    }

    [Fact]
    public void AppendRefusesAFifoWithNoReader()
    {
        NativeMethods.Fifo(this.Path("p"));

        StateRefusedException refused = Assert.Throws<StateRefusedException>(() =>
            ShellSteps.Append(path: Bytes(this.Path("p")), content: "1\n"u8)
        );

        Assert.Contains(
            expectedSubstring: ">>",
            actualString: refused.Message,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public void TouchMakesAMissingFileUnderTheUmask()
    {
        Assert.Null(ShellSteps.Touch(Bytes(this.Path("f"))));

        Assert.Equal(expected: "0644", actual: Mode(this.Path("f")));
        Assert.Empty(File.ReadAllBytes(this.Path("f")));
    }

    [Theory]
    [InlineData("d")]
    [InlineData("p")]
    [InlineData("readonly")]
    [InlineData("link")]
    // Whatever it cannot open for writing, touch still sets the times of by name: a directory, a FIFO with no reader, a
    // read-only file of the user's own
    public void TouchSetsTheTimesOfWhatItCannotWrite(string name)
    {
        Directory.CreateDirectory(this.Path("d"));
        NativeMethods.Fifo(this.Path("p"));
        File.WriteAllText(path: this.Path("readonly"), contents: "1\n");
        File.SetUnixFileMode(path: this.Path("readonly"), mode: UnixFileMode.UserRead);
        File.CreateSymbolicLink(path: this.Path("link"), pathToTarget: "readonly");
        string target = this.Path(StringComparer.Ordinal.Equals(x: name, y: "link") ? "readonly" : name);
        File.SetLastWriteTimeUtc(path: target, lastWriteTimeUtc: OldTime);

        Assert.Null(ShellSteps.Touch(Bytes(this.Path(name))));

        Assert.NotEqual(expected: OldTime, actual: File.GetLastWriteTimeUtc(target));
    }

    [Theory]
    [InlineData("missing/f")]
    [InlineData("f/x")]
    public void TouchFailsWhereNothingCanBeMade(string name)
    {
        File.WriteAllText(path: this.Path("f"), contents: "1\n");

        Assert.NotNull(ShellSteps.Touch(Bytes(this.Path(name))));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("missing/f")]
    // A part of the path that is a file is as good as nothing there
    [InlineData("f/x")]
    [InlineData("f")]
    [InlineData("dangling")]
    public void RemoveForcedRemovesAFileOrALinkAndTakesNothingThereAsDone(string name)
    {
        File.WriteAllText(path: this.Path("f"), contents: "1\n");
        File.CreateSymbolicLink(path: this.Path("dangling"), pathToTarget: "missing");

        Assert.Null(ShellSteps.RemoveForced(Bytes(this.Path(name))));

        Assert.Null(Look(this.Path(name)));
    }

    [Fact]
    public void RemoveForcedRemovesALinkNotItsTarget()
    {
        File.WriteAllText(path: this.Path("f"), contents: "1\n");
        File.CreateSymbolicLink(path: this.Path("l"), pathToTarget: "f");

        Assert.Null(ShellSteps.RemoveForced(Bytes(this.Path("l"))));

        Assert.Equal(expected: ["f"], actual: this.Names());
    }

    [Fact]
    public void RemoveForcedFailsOnADirectory()
    {
        Directory.CreateDirectory(this.Path("d"));

        string? failure = ShellSteps.RemoveForced(Bytes(this.Path("d")));

        Assert.NotNull(failure);
        Assert.Contains(expectedSubstring: "Is a directory", actualString: failure, StringComparison.Ordinal);
        Assert.True(condition: Directory.Exists(this.Path("d")), userMessage: "the directory was removed");
    }

    [Theory]
    [InlineData("rename")]
    [InlineData("over")]
    [InlineData("into")]
    [InlineData("link-to-source")]
    public void MoveRenamesOrMovesIntoADirectory(string tree)
    {
        File.WriteAllText(path: this.Path("s"), contents: "new\n");
        string destination = this.Path("t");
        string moved = destination;

        switch (tree)
        {
            case "over":
                File.WriteAllText(path: destination, contents: "old\n");

                break;
            case "into":
                Directory.CreateDirectory(destination);
                moved = this.Path("t/s");

                break;
            case "link-to-source":
                // A destination that is a link to the source is replaced by it
                File.CreateSymbolicLink(path: destination, pathToTarget: "s");

                break;
        }

        Assert.Null(ShellSteps.Move(source: Bytes(this.Path("s")), destination: Bytes(destination)));

        Assert.Equal(expected: "new\n", actual: File.ReadAllText(moved));
        Assert.Null(UnixFiles.Status(this.Path("s")));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("hard-link")]
    [InlineData("directory-in-the-way")]
    [InlineData("into-itself")]
    public void MoveFailsAsMvDoes(string tree)
    {
        File.WriteAllText(path: this.Path("s"), contents: "new\n");
        string source = this.Path("s");
        string destination = this.Path("t");

        switch (tree)
        {
            case "missing":
                source = this.Path("missing");

                break;
            case "hard-link":
                // Two names of one file are the same file
                NativeMethods.HardLink(existing: source, path: destination);

                break;
            case "directory-in-the-way":
                Directory.CreateDirectory(this.Path("t/s"));

                break;
            case "into-itself":
                // A link to the directory holding the source: the destination would be the source itself
                File.CreateSymbolicLink(path: destination, pathToTarget: ".");

                break;
        }

        string[] before = this.Names();

        Assert.NotNull(ShellSteps.Move(source: Bytes(source), destination: Bytes(destination)));

        Assert.Equal(expected: before, actual: this.Names());
    }

    [Fact]
    public void MoveAcrossDevicesCopiesTheFileWithItsModeAndTimes()
    {
        DirectoryInfo shared = new("/dev/shm");
        Assert.SkipWhen(
            condition: !shared.Exists || Device("/dev/shm") == Device(this._root.FullName),
            reason: "no file system other than the temporary directory's to move to"
        );
        DirectoryInfo other = shared.CreateSubdirectory("shell-steps-" + Guid.NewGuid().ToString("N"));

        try
        {
            string source = other.FullName + "/s";
            File.WriteAllText(path: source, contents: "new\n");
            File.SetUnixFileMode(path: source, mode: UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.SetLastWriteTimeUtc(path: source, lastWriteTimeUtc: OldTime);
            File.WriteAllText(path: this.Path("t"), contents: "old\n");

            Assert.Null(ShellSteps.Move(source: Bytes(source), destination: Bytes(this.Path("t"))));

            Assert.Equal(expected: "new\n", actual: File.ReadAllText(this.Path("t")));
            Assert.Equal(expected: "0600", actual: Mode(this.Path("t")));
            Assert.Equal(expected: OldTime, actual: File.GetLastWriteTimeUtc(this.Path("t")));
            Assert.False(condition: File.Exists(source), userMessage: "the source is still there");
        }
        finally
        {
            StateWritesTree.Remove(other);
        }
    }

    [Theory]
    [InlineData("a/b/c", "a/b")]
    [InlineData("a/b/", "a")]
    [InlineData("/a", "/")]
    [InlineData("a", ".")]
    [InlineData("//a//b//", "//a")]
    public static void DirectoryNameIsWhatDirnamePrints(string path, string expected)
    {
        Assert.Equal(expected: expected, actual: Encoding.UTF8.GetString(ShellSteps.DirectoryName(Bytes(path))));
    }

    private string Path(string name)
    {
        return this._root.FullName + "/" + name;
    }

    private string[] Names()
    {
        return
        [
            .. this
                ._root.EnumerateFileSystemInfos("*", SearchOption.AllDirectories)
                .Select(this.Relative)
                .Order(StringComparer.Ordinal),
        ];
    }

    private string Relative(FileSystemInfo entry)
    {
        return entry.FullName[(this._root.FullName.Length + 1)..];
    }

    private static byte[] Bytes(string text)
    {
        return Encoding.UTF8.GetBytes(text);
    }

    private static string Mode(string path)
    {
        UnixFileStatus status = UnixFiles.Status(path) ?? throw new FileNotFoundException(path);

        return StateWritesParityFixture.Mode(status.Permissions);
    }

    // lstat, null when there is nothing there (or a part of the path is not a directory)
    private static ShellFileStatus? Look(string path)
    {
        return UnixFiles.StatusAt(directory: UnixFiles.WorkingDirectory, path: Bytes(path), follow: false, out _);
    }

    private static ulong Device(string path)
    {
        ShellFileStatus status = UnixFiles.StatusAt(
            directory: UnixFiles.WorkingDirectory,
            path: Bytes(path),
            follow: true,
            out _
        ) ?? throw new DirectoryNotFoundException(path);

        return ((ulong)status.DeviceMajor << 32) | status.DeviceMinor;
    }
}
