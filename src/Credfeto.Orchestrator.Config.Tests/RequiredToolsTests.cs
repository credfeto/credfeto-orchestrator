using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Config.Tests;

[SupportedOSPlatform("linux")]
public sealed class RequiredToolsTests : TestBase, IDisposable
{
    private static readonly string[] AllTools =
    [
        "curl",
        "jq",
        "podman",
        "gh",
        "git",
        "awk",
        "grep",
        "flock",
        "timeout",
        "sha256sum",
    ];

    private readonly string _root;

    public RequiredToolsTests()
    {
        this._root = Path.Combine(Path.GetTempPath(), "required-tools-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._root);
    }

    public void Dispose()
    {
        Directory.Delete(path: this._root, recursive: true);
    }

    [Fact]
    public async Task EveryToolFoundIsNothingMissingAsync()
    {
        string bin = await this.BinAsync("bin", AllTools);

        Assert.Equal(expected: string.Empty, actual: RequiredTools.FirstMissing(path: bin, home: null, refusal: out _));
    }

    [Fact]
    public async Task TheFirstMissingToolInBashOrderIsReportedAsync()
    {
        string bin = await this.BinAsync("bin", ["curl", "jq", "gh", "awk"]);

        Assert.Equal(expected: "podman", actual: RequiredTools.FirstMissing(path: bin, home: null, refusal: out _));
    }

    [Fact]
    public async Task EitherDigestToolWillDoAsync()
    {
        string first = await this.BinAsync("a", AllTools[..^1]);
        string second = await this.BinAsync("b", ["shasum"]);

        Assert.Equal(
            expected: string.Empty,
            actual: RequiredTools.FirstMissing(path: first + ":" + second, home: null, refusal: out _)
        );
        Assert.Equal(
            expected: RequiredTools.DigestTools,
            actual: RequiredTools.FirstMissing(path: first, home: null, refusal: out _)
        );
    }

    [Fact]
    public async Task AFileThatCannotRunStillCountsAsync()
    {
        string bin = await this.BinAsync("bin", AllTools);
        File.SetUnixFileMode(Path.Combine(bin, "git"), UnixFileMode.UserRead);

        Assert.Equal(expected: string.Empty, actual: RequiredTools.FirstMissing(path: bin, home: null, refusal: out _));
    }

    [Fact]
    public async Task ADirectoryOrADanglingLinkDoesNotCountAsync()
    {
        string bin = await this.BinAsync("bin", AllTools);
        File.Delete(Path.Combine(bin, "jq"));
        Directory.CreateDirectory(Path.Combine(bin, "jq"));
        File.Delete(Path.Combine(bin, "gh"));
        File.CreateSymbolicLink(path: Path.Combine(bin, "gh"), pathToTarget: "nowhere");

        Assert.Equal(expected: "jq", actual: RequiredTools.FirstMissing(path: bin, home: null, refusal: out _));
        Directory.Delete(Path.Combine(bin, "jq"));
        File.CreateSymbolicLink(path: Path.Combine(bin, "jq"), pathToTarget: Path.Combine(bin, "curl"));
        Assert.Equal(expected: "gh", actual: RequiredTools.FirstMissing(path: bin, home: null, refusal: out _));
    }

    [Fact]
    public async Task AFileThatCannotRunAfterADirectoryDoesNotCountAsync()
    {
        string first = await this.BinAsync("a", AllTools);
        string second = await this.BinAsync("b", AllTools);
        string third = await this.BinAsync("c", ["awk"]);
        File.Delete(Path.Combine(first, "awk"));
        Directory.CreateDirectory(Path.Combine(first, "awk"));
        File.SetUnixFileMode(Path.Combine(second, "awk"), UnixFileMode.UserRead);

        Assert.Equal(
            expected: "awk",
            actual: RequiredTools.FirstMissing(path: first + ":" + second, home: null, refusal: out _)
        );
        Assert.Equal(
            expected: string.Empty,
            actual: RequiredTools.FirstMissing(path: first + ":" + second + ":" + third, home: null, refusal: out _)
        );
        Assert.Equal(
            expected: string.Empty,
            actual: RequiredTools.FirstMissing(path: second + ":" + first, home: null, refusal: out _)
        );
    }

    [Fact]
    public static void AnUnsetPathFindsNothing()
    {
        Assert.Equal(expected: "curl", actual: RequiredTools.FirstMissing(path: null, home: null, refusal: out _));
    }

    [Theory]
    [InlineData("", ".")]
    [InlineData("/a::/b", "/a|.|/b")]
    [InlineData(":/a:", ".|/a|.")]
    [InlineData("~", "/home/u")]
    [InlineData("/a:~/bin", "/a|/home/u/bin")]
    [InlineData("/bin/~/x", "/bin/~/x")]
    public static void ThePathIsSplitAsBashSplitsIt(string path, string expected)
    {
        IReadOnlyList<string>? directories = RequiredTools.Directories(path: path, home: "/home/u", refusal: out _);

        Assert.NotNull(directories);
        Assert.Equal(expected: expected.Split('|'), actual: directories);
    }

    [Theory]
    [InlineData("~user/bin", "/home/u")]
    [InlineData("~+/bin", "/home/u")]
    [InlineData("/a:~-", "/home/u")]
    [InlineData("~/bin", null)]
    [InlineData("~/bin", "")]
    [InlineData("/a�", "/home/u")]
    public static void ATildeBashWouldExpandAnotherWayIsRefused(string path, string? home)
    {
        Assert.Null(RequiredTools.FirstMissing(path: path, home: home, refusal: out string refusal));
        Assert.NotEmpty(refusal);
    }

    [Fact]
    public async Task AnEmptyElementIsTheWorkingDirectoryAsync()
    {
        string bin = await this.BinAsync("bin", AllTools);
        string saved = Environment.CurrentDirectory;

        try
        {
            Environment.CurrentDirectory = bin;

            Assert.Equal(
                expected: string.Empty,
                actual: RequiredTools.FirstMissing(path: "/nonexistent:", home: null, refusal: out _)
            );
        }
        finally
        {
            Environment.CurrentDirectory = saved;
        }
    }

    private async Task<string> BinAsync(string name, IReadOnlyList<string> tools)
    {
        string bin = Path.Combine(this._root, name);
        Directory.CreateDirectory(bin);

        foreach (string tool in tools)
        {
            await File.WriteAllTextAsync(
                path: Path.Combine(bin, tool),
                contents: "#!/bin/sh\n",
                cancellationToken: this.CancellationToken()
            );
            File.SetUnixFileMode(
                path: Path.Combine(bin, tool),
                mode: UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
            );
        }

        return bin;
    }
}
