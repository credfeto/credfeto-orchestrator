using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

public sealed class PodmanRunCommandParserTests : TestBase
{
    [Theory]
    [InlineData(
        "podman|run-container|--timeout|5400|--kill-after|60s|--logged-arguments|31|--status-file|/run/s",
        "5400",
        "60s",
        31,
        "/run/s",
        false
    )]
    [InlineData(
        "podman|run-container|--status-file|f|--dry-run|--logged-arguments|0|--kill-after||--timeout|--dry-run",
        "--dry-run",
        "",
        0,
        "f",
        true
    )]
    [InlineData(
        "podman|run-container|--dry-run|--timeout|0.5m|--kill-after|1s|--logged-arguments|007",
        "0.5m",
        "1s",
        7,
        "",
        true
    )]
    public static void RunContainerTakesItsOptionsInAnyOrder(
        string args,
        string timeout,
        string killAfter,
        int logged,
        string statusFile,
        bool dryRun
    )
    {
        PodmanWriteCommand? command = PodmanWriteCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.NotNull(command);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: PodmanWrite.RUN_CONTAINER, actual: command.Write);
        Assert.Equal(expected: dryRun, actual: command.DryRun);
        Assert.Equal(
            expected: new PodmanRunOptions(
                Timeout: timeout,
                KillAfter: killAfter,
                LoggedArguments: logged,
                StatusFile: statusFile
            ),
            actual: command.Run
        );
    }

    [Theory]
    [InlineData("podman|run-container", "podman run-container needs --timeout")]
    [InlineData(
        "podman|run-container|--timeout|5|--logged-arguments|1|--status-file|f",
        "podman run-container needs --kill-after"
    )]
    [InlineData(
        "podman|run-container|--timeout|5|--kill-after|1s|--status-file|f",
        "podman run-container needs --logged-arguments"
    )]
    [InlineData(
        "podman|run-container|--timeout|5|--kill-after|1s|--logged-arguments|1",
        "podman run-container needs --status-file"
    )]
    [InlineData("podman|run-container|--timeout", "--timeout needs a value")]
    [InlineData("podman|run-container|--timeout|1|--timeout|2", "--timeout given twice")]
    [InlineData("podman|run-container|--dry-run|--dry-run", "--dry-run given twice")]
    [InlineData("podman|run-container|--name|c", "unknown option '--name'")]
    [InlineData("podman|run-container|--hide-output", "unknown option '--hide-output'")]
    [InlineData("podman|run-container|run", "unknown option 'run'")]
    [InlineData(
        "podman|run-container|--timeout|5|--kill-after|1s|--logged-arguments||--dry-run",
        "--logged-arguments needs a count of arguments"
    )]
    [InlineData(
        "podman|run-container|--timeout|5|--kill-after|1s|--logged-arguments|-1|--dry-run",
        "--logged-arguments needs a count of arguments"
    )]
    [InlineData(
        "podman|run-container|--timeout|5|--kill-after|1s|--logged-arguments|1x|--dry-run",
        "--logged-arguments needs a count of arguments"
    )]
    [InlineData(
        "podman|run-container|--timeout|5|--kill-after|1s|--logged-arguments|1234567890|--dry-run",
        "--logged-arguments needs a count of arguments"
    )]
    [InlineData(
        "podman|run-container|--timeout|5|--kill-after|1s|--logged-arguments|٣|--dry-run",
        "--logged-arguments needs a count of arguments"
    )]
    public static void AnythingElseIsAUsageError(string args, string expected)
    {
        PodmanWriteCommand? command = PodmanWriteCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.Null(command);
        Assert.Equal(expected: expected, actual: error);
    }

    [Fact]
    public static void RunContainerIsAWriteTheToolLists()
    {
        Assert.True(
            condition: PodmanWriteCommandParser.IsWrite(["podman", "run-container"]),
            userMessage: "run-container is a podman write"
        );
        Assert.Contains(
            expected: "run-container",
            collection: PodmanWriteCommandParser.Names,
            comparer: StringComparer.Ordinal
        );
    }
}
