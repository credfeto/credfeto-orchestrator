using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Discord.Tests;

public sealed class ProcessArgumentsTests : TestBase
{
    // /proc/<pid>/cmdline ends each argument with a NUL, so an empty argument is an empty entry
    [Theory]
    [InlineData("", "")]
    [InlineData("discord\0", "discord")]
    [InlineData("dotnet\0x.dll\0\0--title\0", "dotnet|x.dll||--title")]
    [InlineData("a\0b", "a|b")]
    public static void TheCommandLineSplitsAtEachNul(string commandLine, string expected)
    {
        IReadOnlyList<ReadOnlyMemory<byte>> arguments = ProcessArguments.Split(Encoding.UTF8.GetBytes(commandLine));

        Assert.Equal(
            expected: expected,
            actual: string.Join(
                separator: '|',
                values: arguments.Select(argument => Encoding.UTF8.GetString(argument.Span))
            )
        );
    }

    [Fact]
    public static void TheBytesAreKeptAsTheyAre()
    {
        IReadOnlyList<ReadOnlyMemory<byte>> arguments = ProcessArguments.Split(Convert.FromHexString("61ff00e28200"));

        Assert.Equal(expected: 2, actual: arguments.Count);
        Assert.Equal(expected: "61ff", actual: Convert.ToHexStringLower(arguments[0].Span));
        Assert.Equal(expected: "e282", actual: Convert.ToHexStringLower(arguments[1].Span));
    }

    // The tool runs on Linux, where the test host can read its own command line
    [Fact]
    public static void ThisProcessCanReadItsOwnCommandLine()
    {
        IReadOnlyList<ReadOnlyMemory<byte>>? arguments = ProcessArguments.ReadOwn();

        Assert.NotNull(arguments);
        Assert.NotEmpty(arguments);
    }
}
