using System;
using System.IO;
using System.Runtime.Versioning;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Config.Tests;

[SupportedOSPlatform("linux")]
public sealed class DiskSpaceTests : TestBase, IDisposable
{
    private readonly string _root;

    public DiskSpaceTests()
    {
        this._root = Path.Combine(Path.GetTempPath(), "disk-space-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._root);
    }

    public void Dispose()
    {
        Directory.Delete(path: this._root, recursive: true);
    }

    [Theory]
    [InlineData(4096UL, 10UL, "40")]
    [InlineData(512UL, 3UL, "2")]
    [InlineData(1UL, 1UL, "1")]
    [InlineData(1UL, 1025UL, "2")]
    [InlineData(1024UL, 7UL, "7")]
    [InlineData(4096UL, 0UL, "0")]
    [InlineData(0UL, 5UL, "0")]
    [InlineData(1048576UL, 4611686018427387904UL, "4722366482869645213696")]
    public static void AvailableBlocksAreShownInKibibytesRoundedUp(ulong blockSize, ulong available, string expected)
    {
        Assert.Equal(expected: expected, actual: DiskSpace.Kibibytes(blockSize: blockSize, available: available));
    }

    [Theory]
    [InlineData(9223372036854775808UL)]
    [InlineData(18446744073709551614UL)]
    [InlineData(18446744073709551615UL)]
    public static void ACountDfShowsAsNegativeOrUnknownIsNoNumber(ulong available)
    {
        Assert.Null(DiskSpace.Kibibytes(blockSize: 4096, available: available));
    }

    [Fact]
    public void AWorkDirectoryIsAskedAbout()
    {
        Assert.Equal(expected: this._root, actual: DiskSpace.CheckPath(work: this._root, home: "/home/u"));
    }

    [Fact]
    public void AnEmptyWorkAsksAboutHome()
    {
        Assert.Equal(expected: this._root, actual: DiskSpace.CheckPath(work: string.Empty, home: this._root));
    }

    [Fact]
    public void AWorkThatIsNotThereAsksAboutHome()
    {
        Assert.Equal(
            expected: "/home/u",
            actual: DiskSpace.CheckPath(work: Path.Combine(this._root, "missing"), home: "/home/u")
        );
    }

    [Fact]
    public void AWorkThatIsAFileAsksAboutHome()
    {
        string file = Path.Combine(this._root, "file");
        File.WriteAllText(path: file, contents: string.Empty);

        Assert.Equal(expected: "/home/u", actual: DiskSpace.CheckPath(work: file, home: "/home/u"));
    }

    [Fact]
    public void AWorkLinkToADirectoryIsAskedAbout()
    {
        string link = Path.Combine(this._root, "link");
        File.CreateSymbolicLink(path: link, pathToTarget: this._root);

        Assert.Equal(expected: link, actual: DiskSpace.CheckPath(work: link, home: "/home/u"));
    }

    [Fact]
    public void AWorkLinkToNothingAsksAboutHome()
    {
        string link = Path.Combine(this._root, "dangling");
        File.CreateSymbolicLink(path: link, pathToTarget: Path.Combine(this._root, "missing"));

        Assert.Equal(expected: "/home/u", actual: DiskSpace.CheckPath(work: link, home: "/home/u"));
    }

    [Fact]
    public void ADirectoryHasANumber()
    {
        string? available = DiskSpace.AvailableKibibytes(this._root);

        Assert.NotNull(available);
        Assert.Matches(expectedRegexPattern: "^[0-9]+$", actualString: available);
    }

    [Fact]
    public void AFileHasTheNumberOfItsFileSystem()
    {
        string file = Path.Combine(this._root, "file");
        File.WriteAllText(path: file, contents: string.Empty);

        Assert.Matches(expectedRegexPattern: "^[0-9]+$", actualString: DiskSpace.AvailableKibibytes(file));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/nonexistent/disk-space")]
    public static void NothingThereHasNoNumber(string path)
    {
        Assert.Null(DiskSpace.AvailableKibibytes(path));
    }
}
