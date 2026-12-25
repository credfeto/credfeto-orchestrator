using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The stand-off check's commands run as real processes (slice 123 of ~132): "$(printf '%s' input | command)" with
// stderr this process's, the same with stderr /dev/null, and "$(command < /dev/null)"
[SupportedOSPlatform("linux")]
public sealed class PullRequestStandOffToolsTests : TestBase
{
    private const string FDS = "readlink /proc/$$/fd/0 | cut -c1-5; readlink /proc/$$/fd/2; ";

    private static readonly byte[] Shell = "/bin/sh"u8.ToArray();

    private static readonly IReadOnlyList<ReadOnlyMemory<byte>> Environment = ["PATH=/usr/bin:/bin"u8.ToArray()];

    [Fact]
    public static void AReadFromInputGetsTheInputOnAPipeWithThisProcesssStderr()
    {
        ChildOutput output = new PullRequestStandOffTools(0).ReadFromInput(
            path: Shell,
            arguments: Arguments(FDS + "cat; exit 4"),
            environment: Environment,
            input: "[\"a\"]"u8.ToArray()
        );

        Assert.Equal(expected: 4, actual: output.Status);
        Assert.Equal(
            expected: "pipe:\n" + OwnStandardError() + "\n[\"a\"]",
            actual: Encoding.UTF8.GetString(output.Output.Span)
        );
    }

    [Fact]
    public static void AQuietReadFromInputHasStderrDevNull()
    {
        ChildOutput output = new PullRequestStandOffTools(0).ReadFromInputQuietly(
            path: Shell,
            arguments: Arguments(FDS + "cat"),
            environment: Environment,
            input: "x\n"u8.ToArray()
        );

        Assert.Equal(expected: 0, actual: output.Status);
        Assert.Equal(expected: "pipe:\n/dev/null\nx\n", actual: Encoding.UTF8.GetString(output.Output.Span));
    }

    // A command that ends without reading its input: the writer stops, nothing is left waiting
    [Fact]
    public static void AReadFromInputThatReadsNothingEnds()
    {
        ChildOutput output = new PullRequestStandOffTools(0).ReadFromInput(
            path: Shell,
            arguments: Arguments("printf done"),
            environment: Environment,
            input: new byte[1024 * 1024]
        );

        Assert.Equal(expected: 0, actual: output.Status);
        Assert.Equal(expected: "done", actual: Encoding.UTF8.GetString(output.Output.Span));
    }

    [Fact]
    public static void AReadFromNullHasStdinDevNullAndThisProcesssStderr()
    {
        ChildOutput output = new PullRequestStandOffTools(0).ReadFromNull(
            path: Shell,
            arguments: Arguments("readlink /proc/$$/fd/0; readlink /proc/$$/fd/2; exit 1"),
            environment: Environment
        );

        Assert.Equal(expected: 1, actual: output.Status);
        Assert.Equal(
            expected: "/dev/null\n" + OwnStandardError() + "\n",
            actual: Encoding.UTF8.GetString(output.Output.Span)
        );
    }

    private static string OwnStandardError()
    {
        return new FileInfo("/proc/self/fd/2").LinkTarget ?? "(none)";
    }

    private static IReadOnlyList<ReadOnlyMemory<byte>> Arguments(string script)
    {
        return ["sh"u8.ToArray(), "-c"u8.ToArray(), Encoding.UTF8.GetBytes(script)];
    }
}
