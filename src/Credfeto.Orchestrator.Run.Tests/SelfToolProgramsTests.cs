using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// What a program a command run in this process starts gets (slice 133 of 140 of #252): the command's environment on
// top of this process's, and the program found on the command's PATH as the command's child would have found it
[SupportedOSPlatform("linux")]
public sealed class SelfToolProgramsTests : TestBase, IDisposable
{
    private readonly string _directory = Path.Combine(
        path1: Path.GetTempPath(),
        path2: "self-tool-programs-" + Guid.NewGuid().ToString("N")
    );

    public SelfToolProgramsTests()
    {
        Directory.CreateDirectory(this._directory);
    }

    public void Dispose()
    {
        Directory.Delete(path: this._directory, recursive: true);
    }

    [Fact]
    public void TheBlocksNamesAreSetAndThisProcesssOthersRemoved()
    {
        Dictionary<string, string> block = new(StringComparer.Ordinal) { ["A"] = "1", ["B"] = string.Empty };

        IReadOnlyDictionary<string, string?> overrides = SelfToolPrograms.Overrides(
            variable: name => block.GetValueOrDefault(name),
            blockNames: ["A", "B"],
            ownNames: ["A", "OWN"]
        );

        Assert.Equal(expected: 3, actual: overrides.Count);
        Assert.Equal(expected: "1", actual: overrides["A"]);
        Assert.Equal(expected: string.Empty, actual: overrides["B"]);
        Assert.Null(overrides["OWN"]);
    }

    [Fact]
    public void ThisProcesssPathLeavesTheNameForProcessToResolve()
    {
        Func<string, string> program = SelfToolPrograms.Resolver(Environment.GetEnvironmentVariable);

        Assert.Equal(expected: "git", actual: program("git"));
    }

    [Fact]
    public async Task AProgramIsFoundOnTheCommandsPathAsync()
    {
        string empty = Path.Combine(path1: this._directory, path2: "empty");
        string bin = Path.Combine(path1: this._directory, path2: "bin");
        Directory.CreateDirectory(empty);
        Directory.CreateDirectory(bin);
        string tool = await this.ExecutableAsync(directory: bin, name: "self-tool-program-stand-in");
        Func<string, string> program = SelfToolPrograms.Resolver(name =>
            StringComparer.Ordinal.Equals(x: name, y: "PATH") ? empty + ":" + bin : null
        );

        Assert.Equal(expected: tool, actual: program("self-tool-program-stand-in"));
        Assert.Equal(expected: "/usr/bin/env", actual: program("/usr/bin/env"));
    }

    [Fact]
    public async Task AFileWithoutAnExecuteBitIsPassedOverAsync()
    {
        string first = Path.Combine(path1: this._directory, path2: "first");
        string second = Path.Combine(path1: this._directory, path2: "second");
        Directory.CreateDirectory(first);
        Directory.CreateDirectory(second);
        await File.WriteAllTextAsync(
            path: Path.Combine(path1: first, path2: "self-tool-program-stand-in"),
            contents: string.Empty,
            cancellationToken: this.CancellationToken()
        );
        File.SetUnixFileMode(
            path: Path.Combine(path1: first, path2: "self-tool-program-stand-in"),
            mode: UnixFileMode.UserRead | UnixFileMode.UserWrite
        );
        string tool = await this.ExecutableAsync(directory: second, name: "self-tool-program-stand-in");
        Func<string, string> program = SelfToolPrograms.Resolver(name =>
            StringComparer.Ordinal.Equals(x: name, y: "PATH") ? first + ":" + second : null
        );

        Assert.Equal(expected: tool, actual: program("self-tool-program-stand-in"));
    }

    [Fact]
    public void AProgramNotOnTheCommandsPathIsNeverFoundOnThisProcesss()
    {
        Func<string, string> program = SelfToolPrograms.Resolver(name =>
            StringComparer.Ordinal.Equals(x: name, y: "PATH") ? this._directory : null
        );

        string resolved = program("sh");

        Assert.Equal(expected: Path.Combine(path1: Directory.GetCurrentDirectory(), path2: "sh"), actual: resolved);
    }

    private async Task<string> ExecutableAsync(string directory, string name)
    {
        string path = Path.Combine(path1: directory, path2: name);
        await File.WriteAllTextAsync(path: path, contents: "#!/bin/sh\n", cancellationToken: this.CancellationToken());
        File.SetUnixFileMode(
            path: path,
            mode: UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        );

        return path;
    }
}
