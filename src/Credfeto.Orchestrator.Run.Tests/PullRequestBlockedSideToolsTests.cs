using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The Blocked side's new commands run as real processes (slice 121 of ~128): "$(printf '%s' input | command
// 2>/dev/null)", "$(command < /dev/null 2> /dev/null)", "$(cat <<EOF ... EOF)" with the here-document on a pipe or,
// past the pipe's size, an unlinked temporary file, and [ -f ]
[SupportedOSPlatform("linux")]
public sealed class PullRequestBlockedSideToolsTests : TestBase
{
    private static readonly byte[] Shell = "/bin/sh"u8.ToArray();

    private static readonly IReadOnlyList<ReadOnlyMemory<byte>> Environment = ["PATH=/usr/bin:/bin"u8.ToArray()];

    [Fact]
    public static void AReadFromInputGetsTheInputOnAPipeWithStderrDevNull()
    {
        ChildOutput output = new PullRequestBlockedSideTools(0).ReadFromInput(
            path: Shell,
            arguments: Arguments("readlink /proc/$$/fd/0 | cut -c1-5; readlink /proc/$$/fd/2; cat; echo x >&2; exit 3"),
            environment: Environment,
            input: "{\"a\":1}\n"u8.ToArray()
        );

        Assert.Equal(expected: 3, actual: output.Status);
        Assert.Equal(expected: "pipe:\n/dev/null\n{\"a\":1}\n", actual: Encoding.UTF8.GetString(output.Output.Span));
    }

    // A command that ends without reading its input: the writer stops, nothing is left waiting
    [Fact]
    public static void AReadFromInputThatReadsNothingEnds()
    {
        byte[] input = new byte[1024 * 1024];

        ChildOutput output = new PullRequestBlockedSideTools(0).ReadFromInput(
            path: Shell,
            arguments: Arguments("printf done"),
            environment: Environment,
            input: input
        );

        Assert.Equal(expected: 0, actual: output.Status);
        Assert.Equal(expected: "done", actual: Encoding.UTF8.GetString(output.Output.Span));
    }

    [Fact]
    public static void AReadFromInputOfACommandThatCannotRunGivesBashsStatus()
    {
        ChildOutput output = new PullRequestBlockedSideTools(0).ReadFromInput(
            path: "/nonexistent/tool"u8,
            arguments: ["tool"u8.ToArray()],
            environment: Environment,
            input: "{}"u8.ToArray()
        );

        Assert.Equal(expected: 127, actual: output.Status);
        Assert.False(condition: output.Started, userMessage: "not started");
    }

    [Fact]
    public static void AQuietReadHasStdinAndStderrDevNull()
    {
        ChildOutput output = new PullRequestBlockedSideTools(0).ReadQuietly(
            path: Shell,
            arguments: Arguments("readlink /proc/$$/fd/0; readlink /proc/$$/fd/2; echo x >&2; exit 1"),
            environment: Environment
        );

        Assert.Equal(expected: 1, actual: output.Status);
        Assert.Equal(expected: "/dev/null\n/dev/null\n", actual: Encoding.UTF8.GetString(output.Output.Span));
    }

    // bash 5.3 puts a here-document that fits the pipe on a pipe
    [Fact]
    public static void AShortHereDocumentIsOnAPipe()
    {
        ChildOutput output = new PullRequestBlockedSideTools(0).ReadHereDocument(
            path: Shell,
            arguments: Arguments("readlink /proc/$$/fd/0 | cut -c1-5; cat"),
            environment: Environment,
            body: "body `x`\n"u8.ToArray()
        );

        Assert.Equal(expected: 0, actual: output.Status);
        Assert.Equal(expected: "pipe:\nbody `x`\n", actual: Encoding.UTF8.GetString(output.Output.Span));
    }

    // and a longer one in an unlinked temporary file in the children's TMPDIR
    [Fact]
    public static void ALongHereDocumentIsAnUnlinkedTemporaryFile()
    {
        string directory = NewDirectory();

        try
        {
            string body = new('x', 70000);
            IReadOnlyList<ReadOnlyMemory<byte>> environment =
            [
                "PATH=/usr/bin:/bin"u8.ToArray(),
                Encoding.UTF8.GetBytes("TMPDIR=" + directory),
            ];

            ChildOutput output = new PullRequestBlockedSideTools(0).ReadHereDocument(
                path: Shell,
                arguments: Arguments("readlink /proc/$$/fd/0; wc -c"),
                environment: environment,
                body: Encoding.UTF8.GetBytes(body)
            );

            string[] lines = Encoding.UTF8.GetString(output.Output.Span).Split('\n');
            Assert.StartsWith(
                expectedStartString: directory + "/sh-thd.",
                actualString: lines[0],
                comparisonType: StringComparison.Ordinal
            );
            Assert.EndsWith(
                expectedEndString: " (deleted)",
                actualString: lines[0],
                comparisonType: StringComparison.Ordinal
            );
            Assert.Equal(expected: "70000", actual: lines[1].Trim());
            Assert.Empty(System.IO.Directory.EnumerateFileSystemEntries(directory));
        }
        finally
        {
            System.IO.Directory.Delete(path: directory, recursive: true);
        }
    }

    // [ -f ]: a regular file, following links; a directory, a FIFO, a dangling link or nothing is not one
    [Fact]
    public static void ARegularFileIsOneFollowingLinks()
    {
        string directory = NewDirectory();

        try
        {
            string file = Path.Combine(directory, "file");
            File.WriteAllBytes(path: file, bytes: []);
            File.CreateSymbolicLink(path: Path.Combine(directory, "link"), pathToTarget: file);
            string none = Path.Combine(directory, "none");
            File.CreateSymbolicLink(path: Path.Combine(directory, "dangling"), pathToTarget: none);
            System.IO.Directory.CreateDirectory(Path.Combine(directory, "dir"));
            PullRequestBlockedSideTools tools = new(0);

            Assert.True(condition: tools.IsRegularFile(Encoding.UTF8.GetBytes(file)), userMessage: "file");
            Assert.True(
                condition: tools.IsRegularFile(Encoding.UTF8.GetBytes(directory + "/link")),
                userMessage: "link"
            );
            Assert.False(
                condition: tools.IsRegularFile(Encoding.UTF8.GetBytes(directory + "/dangling")),
                userMessage: "dangling"
            );
            Assert.False(
                condition: tools.IsRegularFile(Encoding.UTF8.GetBytes(directory + "/dir")),
                userMessage: "dir"
            );
            Assert.False(condition: tools.IsRegularFile(Encoding.UTF8.GetBytes(none)), userMessage: "none");
        }
        finally
        {
            System.IO.Directory.Delete(path: directory, recursive: true);
        }
    }

    // info's line as lib/core prints it, coloured only for a terminal
    [Fact]
    public static void InfosLineIsLibCoresLine()
    {
        Assert.Equal(
            expected: "\n\u2192 a b\n",
            actual: Encoding.UTF8.GetString(BashLog.InfoLine(message: "a b"u8, terminal: false))
        );
        Assert.Equal(
            expected: "\n\u001b[32m\u2192\u001b[0m a b\n",
            actual: Encoding.UTF8.GetString(BashLog.InfoLine(message: "a b"u8, terminal: true))
        );
    }

    private static IReadOnlyList<ReadOnlyMemory<byte>> Arguments(string script, params string[] values)
    {
        return
        [
            "sh"u8.ToArray(),
            "-c"u8.ToArray(),
            Encoding.UTF8.GetBytes(script),
            "sh"u8.ToArray(),
            .. values.Select(static v => (ReadOnlyMemory<byte>)Encoding.UTF8.GetBytes(v)),
        ];
    }

    private static string NewDirectory()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "s121-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(directory);

        return directory;
    }
}
