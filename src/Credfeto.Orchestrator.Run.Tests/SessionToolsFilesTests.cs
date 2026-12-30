using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The session's file judgements made in the tool's own process (slice 130 of 141 of #252), on real files: what test
// says is at a path, the regular files find lists under a directory, transcript_item_idle's verdict, and the commands
// whose standard files a redirection used to set up (each started directly, no sh -c)
[SupportedOSPlatform("linux")]
public sealed class SessionToolsFilesTests : TestBase, IDisposable
{
    private static readonly DateTimeOffset Now = new(
        year: 2026,
        month: 12,
        day: 30,
        hour: 9,
        minute: 0,
        second: 0,
        offset: TimeSpan.Zero
    );

    private readonly string _root;

    private readonly FakeTimeProvider _time = new(Now);

    public SessionToolsFilesTests()
    {
        this._root = Directory.CreateTempSubdirectory("s130-").FullName;
    }

    public void Dispose()
    {
        Directory.Delete(path: this._root, recursive: true);
    }

    [Fact]
    public async Task WhatIsAtAPathIsJudgedAsTestJudgesItAsync()
    {
        SessionTools tools = this.Tools();
        string file = await this.WriteAsync("f", "x");
        string directory = Directory.CreateDirectory(this.Path("d")).FullName;
        string link = this.Path("l");
        File.CreateSymbolicLink(path: link, pathToTarget: file);
        string dangling = this.Path("dl");
        File.CreateSymbolicLink(path: dangling, pathToTarget: this.Path("nowhere"));
        string socketPath = this.Path("s");
        using Socket socket = new(
            addressFamily: AddressFamily.Unix,
            socketType: SocketType.Stream,
            protocolType: ProtocolType.Unspecified
        );
        socket.Bind(new UnixDomainSocketEndPoint(socketPath));

        Assert.Equal(expected: SessionPathKind.File, actual: tools.Kind(path: file, follow: false));
        Assert.Equal(expected: SessionPathKind.Directory, actual: tools.Kind(path: directory, follow: false));
        Assert.Equal(expected: SessionPathKind.Link, actual: tools.Kind(path: link, follow: false));
        Assert.Equal(expected: SessionPathKind.File, actual: tools.Kind(path: link, follow: true));
        Assert.Equal(expected: SessionPathKind.DanglingLink, actual: tools.Kind(path: dangling, follow: false));
        Assert.Equal(expected: SessionPathKind.Missing, actual: tools.Kind(path: dangling, follow: true));
        Assert.Equal(expected: SessionPathKind.Socket, actual: tools.Kind(path: socketPath, follow: true));
        Assert.Equal(expected: SessionPathKind.Other, actual: tools.Kind(path: "/dev/null", follow: true));
        Assert.Equal(expected: SessionPathKind.Missing, actual: tools.Kind(path: this.Path("none"), follow: true));
        Assert.Equal(expected: SessionPathKind.Missing, actual: tools.Kind(path: string.Empty, follow: false));
    }

    [Fact]
    public async Task TheFilesUnderADirectoryAreItsRegularFilesOutsideGitInOrdinalOrderAsync()
    {
        await this.WriteAsync("b", "1");
        await this.WriteAsync("A", "1");
        Directory.CreateDirectory(this.Path("sub/deeper"));
        await this.WriteAsync("sub/deeper/c", "1");
        await this.WriteAsync("sub/.hidden", "1");
        Directory.CreateDirectory(this.Path(".git/objects"));
        await this.WriteAsync(".git/objects/o", "1");
        await this.WriteAsync("sub/.git", "gitdir: elsewhere");
        File.CreateSymbolicLink(path: this.Path("link"), pathToTarget: this.Path("b"));
        Directory.CreateSymbolicLink(path: this.Path("linked-dir"), pathToTarget: this.Path("sub"));

        IReadOnlyList<string> files = this.Tools().Files(this._root);

        Assert.Equal(expected: ["A", "b", "sub/.hidden", "sub/deeper/c"], actual: files);
    }

    [Fact]
    public void AMissingDirectoryHasNoFiles()
    {
        Assert.Empty(this.Tools().Files(this.Path("none")));
    }

    [Fact]
    public void AnOldEmptyDirectoryIsIdle()
    {
        string directory = this.Folder("empty", age: TimeSpan.FromMinutes(31));

        Assert.Equal(
            expected: true,
            actual: this.Tools().Idle(directory: directory, minutes: 30, directoryTimeCounts: false)
        );
    }

    [Fact]
    public void ARecentEmptyDirectoryIsNotIdle()
    {
        string directory = this.Folder("empty", age: TimeSpan.FromMinutes(29));

        Assert.Equal(
            expected: false,
            actual: this.Tools().Idle(directory: directory, minutes: 30, directoryTimeCounts: false)
        );
    }

    [Fact]
    public async Task ARecentDirectoryWithOnlyOldFilesIsIdleUnlessItsOwnTimeCountsAsync()
    {
        string directory = this.Folder("item", age: TimeSpan.Zero);
        Aged(await this.WriteAsync("item/old", "x"), age: TimeSpan.FromHours(2));
        Aged(directory, age: TimeSpan.Zero);

        Assert.Equal(
            expected: true,
            actual: this.Tools().Idle(directory: directory, minutes: 30, directoryTimeCounts: false)
        );
        Assert.Equal(
            expected: false,
            actual: this.Tools().Idle(directory: directory, minutes: 30, directoryTimeCounts: true)
        );
    }

    [Fact]
    public async Task ARecentFileDeepInsideMakesTheDirectoryNotIdleAsync()
    {
        string directory = this.Folder("item", age: TimeSpan.Zero);
        Directory.CreateDirectory(this.Path("item/a/b"));
        Aged(await this.WriteAsync("item/old", "x"), age: TimeSpan.FromHours(2));
        Aged(await this.WriteAsync("item/a/b/new", "x"), age: TimeSpan.FromMinutes(5));
        Aged(directory, age: TimeSpan.FromHours(2));

        Assert.Equal(
            expected: false,
            actual: this.Tools().Idle(directory: directory, minutes: 30, directoryTimeCounts: false)
        );
    }

    [Fact]
    public void ExactlyTheWindowAgoIsStillRecentAndATickMoreIsNot()
    {
        string directory = this.Folder("edge", age: TimeSpan.FromMinutes(1));

        Assert.Equal(
            expected: false,
            actual: this.Tools().Idle(directory: directory, minutes: 1, directoryTimeCounts: true)
        );

        this._time.Advance(TimeSpan.FromTicks(1));

        Assert.Equal(
            expected: true,
            actual: this.Tools().Idle(directory: directory, minutes: 1, directoryTimeCounts: true)
        );
    }

    [Fact]
    public void AMissingDirectoryCannotBeJudged()
    {
        Assert.Null(this.Tools().Idle(directory: this.Path("none"), minutes: 30, directoryTimeCounts: false));
    }

    [Fact]
    public async Task AContainerRunWritesToItsOutputAndErrorFilesAndReadsItsArgumentsOnStdinAsync()
    {
        string command = await this.ScriptAsync(
            "tool",
            "#!/bin/sh\nprintf 'out %s %s\\n' \"$1\" \"$3\"; printf 'err\\n' >&2; tr '\\000' ' '\n"
        );
        string output = this.Path("run.out");
        string errors = this.Path("run.err");
        await File.WriteAllTextAsync(
            path: output,
            contents: "stale content longer than the new",
            cancellationToken: this.CancellationToken()
        );

        int status = this.Tools(command)
            .RunContainer(
                request: SessionRequests.PullRequest(("ORCHESTRATOR_CMD", command)),
                toolArguments: ["--flag"],
                podmanArguments: ["a", "b c"],
                outputFile: output,
                errorFile: errors
            );

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(
            expected: "out podman --flag\na b c ",
            actual: await File.ReadAllTextAsync(path: output, cancellationToken: this.CancellationToken())
        );
        Assert.Equal(
            expected: "err\n",
            actual: await File.ReadAllTextAsync(path: errors, cancellationToken: this.CancellationToken())
        );
    }

    [Fact]
    public async Task AGitHubReadCapturesItsOutputAndItsErrorsApartAsync()
    {
        string command = await this.ScriptAsync(
            "tool",
            "#!/bin/sh\nprintf '%s ' \"$@\"; printf 'warned\\n' >&2; exit 3\n"
        );

        SessionOutput read = this.Tools(command).GitHub(arguments: ["api", "x"], input: null);

        Assert.Equal(expected: 3, actual: read.Status);
        Assert.Equal(expected: "github-api api x ", actual: read.Text);
        Assert.Equal(expected: "warned\n", actual: read.Errors);
    }

    private SessionTools Tools(string command = "/nonexistent")
    {
        return new(answer: this.Path("answer"), command: command, mcpEndpoint: "http://mcp.invalid", time: this._time);
    }

    private string Path(string name)
    {
        return System.IO.Path.Combine(path1: this._root, path2: name);
    }

    private async ValueTask<string> WriteAsync(string name, string content)
    {
        string path = this.Path(name);
        await File.WriteAllTextAsync(
            path: path,
            contents: content,
            encoding: new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            cancellationToken: this.CancellationToken()
        );

        return path;
    }

    private async ValueTask<string> ScriptAsync(string name, string content)
    {
        string path = await this.WriteAsync(name, content);
        File.SetUnixFileMode(
            path: path,
            mode: UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        );

        return path;
    }

    private string Folder(string name, TimeSpan age)
    {
        string path = System.IO.Directory.CreateDirectory(this.Path(name)).FullName;
        Aged(path, age);

        return path;
    }

    private static void Aged(string path, TimeSpan age)
    {
        File.SetLastWriteTimeUtc(path: path, lastWriteTimeUtc: (Now - age).UtcDateTime);
    }
}
