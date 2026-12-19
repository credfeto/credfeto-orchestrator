using System.Collections.Generic;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

public sealed class RunCommandParserTests : TestBase
{
    private static readonly string[] Good =
    [
        "run",
        "exec",
        "--oneshot",
        "/opt/o/oneshot",
        "--ignored-signals",
        "0000000000001000",
        "--blocked-signals",
        "0000000000000000",
        "--open-files",
        "1024",
        "--",
        "--owner",
        "x",
    ];

    [Fact]
    public static void TheArgumentsAreRead()
    {
        RunCommand? command = RunCommandParser.Parse(args: Good, error: out string error);

        Assert.NotNull(command);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(
            expected: new RunCommand(
                Query: "exec",
                Oneshot: 3,
                Arguments: 11,
                IgnoredSignals: 0x1000,
                BlockedSignals: 0,
                OpenFiles: 1024
            ),
            actual: command
        );
    }

    [Fact]
    public static void TheOptionsMayComeInAnyOrderAndNoArgumentsFollow()
    {
        RunCommand? command = RunCommandParser.Parse(
            args:
            [
                "run",
                "check",
                "--open-files",
                "unlimited",
                "--blocked-signals",
                "1",
                "--oneshot",
                "o",
                "--ignored-signals",
                "ffffffffffffffff",
                "--",
            ],
            error: out _
        );

        Assert.NotNull(command);
        Assert.Equal(expected: "check", actual: command.Query);
        Assert.Equal(expected: 7, actual: command.Oneshot);
        Assert.Equal(expected: 11, actual: command.Arguments);
        Assert.Equal(expected: ulong.MaxValue, actual: command.IgnoredSignals);
        Assert.Equal(expected: 1UL, actual: command.BlockedSignals);
        Assert.Equal(expected: ulong.MaxValue, actual: command.OpenFiles);
    }

    [Fact]
    public static void EverythingAfterTheEndOfOptionsIsOneshots()
    {
        RunCommand? command = RunCommandParser.Parse(args: [.. Good, "--", "--oneshot", "x"], error: out _);

        Assert.NotNull(command);
        Assert.Equal(expected: 3, actual: command.Oneshot);
        Assert.Equal(expected: 11, actual: command.Arguments);
    }

    [Theory]
    [InlineData("run")]
    [InlineData("run|start")]
    [InlineData("state|exec")]
    [InlineData("run|exec|--oneshot|o|--ignored-signals|0|--blocked-signals|0|--open-files|1")]
    [InlineData("run|exec|--oneshot|o|--ignored-signals|0|--blocked-signals|0|--")]
    [InlineData("run|exec|--oneshot|o|--ignored-signals|0|--open-files|1|--")]
    [InlineData("run|exec|--oneshot|o|--blocked-signals|0|--open-files|1|--")]
    [InlineData("run|exec|--ignored-signals|0|--blocked-signals|0|--open-files|1|--")]
    [InlineData("run|exec|--oneshot||--ignored-signals|0|--blocked-signals|0|--open-files|1|--")]
    [InlineData("run|exec|--oneshot|o|--oneshot|o|--ignored-signals|0|--blocked-signals|0|--open-files|1|--")]
    [InlineData("run|exec|--oneshot|o|--ignored-signals|0|--blocked-signals|0|--open-files|1|--owner|x|--")]
    [InlineData("run|exec|--oneshot|o|--ignored-signals|0|--blocked-signals|0|--open-files")]
    [InlineData("run|exec|--oneshot|o|--ignored-signals|00000000000010000|--blocked-signals|0|--open-files|1|--")]
    [InlineData("run|exec|--oneshot|o|--ignored-signals||--blocked-signals|0|--open-files|1|--")]
    [InlineData("run|exec|--oneshot|o|--ignored-signals|1000A|--blocked-signals|0|--open-files|1|--")]
    [InlineData("run|exec|--oneshot|o|--ignored-signals|0x10|--blocked-signals|0|--open-files|1|--")]
    [InlineData("run|exec|--oneshot|o|--ignored-signals|0|--blocked-signals|g|--open-files|1|--")]
    [InlineData("run|exec|--oneshot|o|--ignored-signals|0|--blocked-signals| 1|--open-files|1|--")]
    [InlineData("run|exec|--oneshot|o|--ignored-signals|0|--blocked-signals|0|--open-files||--")]
    [InlineData("run|exec|--oneshot|o|--ignored-signals|0|--blocked-signals|0|--open-files|-1|--")]
    [InlineData("run|exec|--oneshot|o|--ignored-signals|0|--blocked-signals|0|--open-files|+1|--")]
    [InlineData("run|exec|--oneshot|o|--ignored-signals|0|--blocked-signals|0|--open-files|1 |--")]
    [InlineData("run|exec|--oneshot|o|--ignored-signals|0|--blocked-signals|0|--open-files|Unlimited|--")]
    [InlineData("run|exec|--oneshot|o|--ignored-signals|0|--blocked-signals|0|--open-files|18446744073709551615|--")]
    [InlineData("run|exec|--oneshot|o|--ignored-signals|0|--blocked-signals|0|--open-files|18446744073709551616|--")]
    [InlineData("run|exec|--oneshot|o|--ignored-signals|0|--blocked-signals|0|--open-files|\u0661|--")]
    public static void AnythingElseIsAUsageError(string joined)
    {
        IReadOnlyList<string> args = joined.Split('|');

        RunCommand? command = RunCommandParser.Parse(args: args, error: out string error);

        Assert.Null(command);
        Assert.False(condition: string.IsNullOrEmpty(error), userMessage: "a usage error says why");
    }

    [Theory]
    [InlineData("run|start", "unknown run command: start")]
    [InlineData("run|Check", "unknown run command: Check")]
    [InlineData("run|", "unknown run command: ")]
    public static void AnUnlistedCommandIsUnknown(string joined, string expected)
    {
        RunCommand? command = RunCommandParser.Parse(args: joined.Split('|'), error: out string error);

        Assert.Null(command);
        Assert.Equal(expected: expected, actual: error);
    }

    [Fact]
    public static void OnlyRunIsTheVerb()
    {
        Assert.True(condition: RunCommandParser.IsVerb(["run"]), userMessage: "run is the verb");
        Assert.False(condition: RunCommandParser.IsVerb(["Run"]), userMessage: "the verb is case-sensitive");
        Assert.False(condition: RunCommandParser.IsVerb([]), userMessage: "no arguments is no verb");
    }
}
