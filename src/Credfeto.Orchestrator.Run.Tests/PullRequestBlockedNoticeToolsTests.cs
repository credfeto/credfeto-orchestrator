using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The notice's new commands and checks run for real (slice 122 of ~128): "$(command <<< text 2>/dev/null)" with the
// here-string and its newline on a pipe or, past the pipe's size, an unlinked temporary file, "$(command 2>/dev/null)",
// what is at a path, a directory a file may be created in, and the marker bash's printf with > writes
[SupportedOSPlatform("linux")]
public sealed class PullRequestBlockedNoticeToolsTests : TestBase
{
    private static readonly byte[] Shell = "/bin/sh"u8.ToArray();

    private static readonly IReadOnlyList<ReadOnlyMemory<byte>> Environment = ["PATH=/usr/bin:/bin"u8.ToArray()];

    [Fact]
    public static void AHereStringIsOnAPipeWithItsNewlineAndStderrDevNull()
    {
        ChildOutput output = new PullRequestBlockedNoticeTools(0).ReadHereString(
            path: Shell,
            arguments: Arguments("readlink /proc/$$/fd/0 | cut -c1-5; readlink /proc/$$/fd/2; cat; echo x >&2; exit 4"),
            environment: Environment,
            text: "{\"a\":1}"u8.ToArray()
        );

        Assert.Equal(expected: 4, actual: output.Status);
        Assert.Equal(expected: "pipe:\n/dev/null\n{\"a\":1}\n", actual: Encoding.UTF8.GetString(output.Output.Span));
    }

    // bash 5.3 puts a here-string past the pipe's size in an unlinked temporary file in the children's TMPDIR
    [Fact]
    public static void ALongHereStringIsAnUnlinkedTemporaryFile()
    {
        string directory = NewDirectory();

        try
        {
            IReadOnlyList<ReadOnlyMemory<byte>> environment =
            [
                "PATH=/usr/bin:/bin"u8.ToArray(),
                Encoding.UTF8.GetBytes("TMPDIR=" + directory),
            ];

            ChildOutput output = new PullRequestBlockedNoticeTools(0).ReadHereString(
                path: Shell,
                arguments: Arguments("readlink /proc/$$/fd/0; wc -c"),
                environment: environment,
                text: Encoding.UTF8.GetBytes(new string('x', 70000))
            );

            string[] lines = Encoding.UTF8.GetString(output.Output.Span).Split('\n');
            Assert.StartsWith(
                expectedStartString: directory + "/sh-thd.",
                actualString: lines[0],
                comparisonType: StringComparison.Ordinal
            );
            Assert.Equal(expected: "70001", actual: lines[1].Trim());
            Assert.Empty(System.IO.Directory.EnumerateFileSystemEntries(directory));
        }
        finally
        {
            System.IO.Directory.Delete(path: directory, recursive: true);
        }
    }

    [Fact]
    public static void ACaptureHasThisProcesssStdinAndStderrDevNull()
    {
        string own = new FileInfo("/proc/self/fd/0").LinkTarget ?? "";

        ChildOutput output = new PullRequestBlockedNoticeTools(0).Capture(
            path: Shell,
            arguments: Arguments("readlink /proc/$$/fd/0; readlink /proc/$$/fd/2; echo x >&2; exit 2"),
            environment: Environment
        );

        Assert.Equal(expected: 2, actual: output.Status);
        Assert.Equal(expected: own + "\n/dev/null\n", actual: Encoding.UTF8.GetString(output.Output.Span));
    }

    [Fact]
    public static void ACommandThatCannotRunGivesBashsStatus()
    {
        ChildOutput output = new PullRequestBlockedNoticeTools(0).ReadHereString(
            path: "/nonexistent/tool"u8,
            arguments: ["tool"u8.ToArray()],
            environment: Environment,
            text: "x"u8.ToArray()
        );

        Assert.Equal(expected: 127, actual: output.Status);
        Assert.False(condition: output.Started, userMessage: "not started");
    }

    // Anything at a path, a link not followed; a directory a file may be created in, following links
    [Fact]
    public static void WhatIsAtAPathIsSeenAsTheRedirectionWouldSeeIt()
    {
        string directory = NewDirectory();

        try
        {
            string none = Path.Combine(directory, "none");
            File.CreateSymbolicLink(path: Path.Combine(directory, "dangling"), pathToTarget: none);
            File.CreateSymbolicLink(path: Path.Combine(directory, "dirlink"), pathToTarget: directory);
            File.WriteAllBytes(path: Path.Combine(directory, "file"), bytes: []);
            PullRequestBlockedNoticeTools tools = new(0);

            Assert.True(
                condition: tools.Exists(Encoding.UTF8.GetBytes(directory + "/dangling")),
                userMessage: "dangling"
            );
            Assert.False(condition: tools.Exists(Encoding.UTF8.GetBytes(none)), userMessage: "none");
            Assert.True(condition: tools.IsWritableDirectory(Encoding.UTF8.GetBytes(directory)), userMessage: "dir");
            Assert.True(
                condition: tools.IsWritableDirectory(Encoding.UTF8.GetBytes(directory + "/dirlink")),
                userMessage: "dirlink"
            );
            Assert.False(
                condition: tools.IsWritableDirectory(Encoding.UTF8.GetBytes(directory + "/file")),
                userMessage: "file"
            );
            Assert.False(condition: tools.IsWritableDirectory(Encoding.UTF8.GetBytes(none)), userMessage: "missing");
            Assert.True(condition: tools.IsRegularFile(Encoding.UTF8.GetBytes(directory + "/file")), userMessage: "f");
        }
        finally
        {
            System.IO.Directory.Delete(path: directory, recursive: true);
        }
    }

    // printf '%s\n' "blocked" > marker: created, or an existing file truncated and written
    [Fact]
    public static void TheMarkerIsWrittenAsBashWritesIt()
    {
        string directory = NewDirectory();

        try
        {
            string marker = Path.Combine(directory, "PullRequest_5.blocked");
            PullRequestBlockedNoticeTools tools = new(0);

            tools.WriteMarker(Encoding.UTF8.GetBytes(marker));
            Assert.Equal(expected: "blocked\n", actual: File.ReadAllText(marker));

            File.WriteAllText(path: marker, contents: "a much longer text than the marker\n");
            tools.WriteMarker(Encoding.UTF8.GetBytes(marker));
            Assert.Equal(expected: "blocked\n", actual: File.ReadAllText(marker));

            tools.WriteMarker(Encoding.UTF8.GetBytes(directory + "/missing/marker"));
            Assert.False(condition: File.Exists(directory + "/missing/marker"), userMessage: "not created");
        }
        finally
        {
            System.IO.Directory.Delete(path: directory, recursive: true);
        }
    }

    // A command of bash's process substitution (the board listing's page read) has SIGINT and SIGQUIT ignored, the
    // card's read (a plain $(...)) has them as this process gives them; this process ignores them again no more than
    // it did (its caught signals are not compared: other tests running beside this one may have the runtime catch more)
    [Fact]
    public async Task TheListingsPageReadIgnoresInterruptsAsAProcessSubstitutionsCommandsAsync()
    {
        PullRequestBlockedNoticeTools tools = new(0);
        ulong before = await this.IgnoredInterruptsAsync();
        IReadOnlyList<ReadOnlyMemory<byte>> arguments = Arguments(
            "cat > /dev/null; grep ^SigIgn: /proc/$$/status | cut -f2"
        );

        ChildOutput asynchronous = tools.ReadFromInputAsynchronously(
            path: Shell,
            arguments: arguments,
            environment: Environment,
            input: "{}"u8.ToArray()
        );
        ChildOutput plain = tools.ReadFromInput(
            path: Shell,
            arguments: arguments,
            environment: Environment,
            input: "{}"u8.ToArray()
        );

        ulong ignored = Bits(asynchronous);
        ulong own = Bits(plain);
        Assert.Equal(expected: 0x6UL, actual: ignored & 0x6UL);
        Assert.Equal(expected: own | 0x6UL, actual: ignored);
        ulong after = await this.IgnoredInterruptsAsync();
        Assert.Equal(expected: before, actual: after);
    }

    // Which of SIGINT and SIGQUIT this process ignores
    private async Task<ulong> IgnoredInterruptsAsync()
    {
        string status = await File.ReadAllTextAsync(
            path: "/proc/self/status",
            cancellationToken: this.CancellationToken()
        );
        string line = status.Split('\n').First(static line => line.StartsWith("SigIgn:", StringComparison.Ordinal));

        return Convert.ToUInt64(value: line["SigIgn:".Length..].Trim(), fromBase: 16) & 0x6UL;
    }

    private static ulong Bits(ChildOutput output)
    {
        Assert.Equal(expected: 0, actual: output.Status);

        return Convert.ToUInt64(value: Encoding.ASCII.GetString(output.Output.Span).Trim(), fromBase: 16);
    }

    private static IReadOnlyList<ReadOnlyMemory<byte>> Arguments(string script)
    {
        return ["sh"u8.ToArray(), "-c"u8.ToArray(), Encoding.UTF8.GetBytes(script), "sh"u8.ToArray()];
    }

    private static string NewDirectory()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "s122-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(directory);

        return directory;
    }
}
