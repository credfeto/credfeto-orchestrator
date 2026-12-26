using System;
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
                OpenFiles: 1024,
                StartUp: null
            ),
            actual: command
        );
    }

    // --child (slice 117 of ~123) takes no value, anywhere among the options, once; after "--" it is oneshot's
    [Fact]
    public static void ChildIsReadWhereverItIsAmongTheOptions()
    {
        string[] first = ["run", "exec", "--child", .. Good[2..]];
        string[] middle = [.. Good[..4], "--child", .. Good[4..]];

        RunCommand? before = RunCommandParser.Parse(args: first, error: out string beforeError);
        RunCommand? among = RunCommandParser.Parse(args: middle, error: out string amongError);

        Assert.NotNull(before);
        Assert.NotNull(among);
        Assert.True(condition: before.Child, userMessage: "--child first");
        Assert.True(condition: among.Child, userMessage: "--child among the options");
        Assert.Equal(expected: string.Empty, actual: beforeError);
        Assert.Equal(expected: string.Empty, actual: amongError);
        Assert.Equal(expected: 12, actual: before.Arguments);
    }

    [Fact]
    public static void WithoutChildTheCommandIsNotAChild()
    {
        RunCommand? command = RunCommandParser.Parse(args: Good, error: out _);

        Assert.NotNull(command);
        Assert.False(condition: command.Child, userMessage: "no --child");
    }

    [Fact]
    public static void ChildGivenTwiceIsAUsageError()
    {
        RunCommand? command = RunCommandParser.Parse(
            args: ["run", "check", "--child", "--child", .. Good[2..]],
            error: out string error
        );

        Assert.Null(command);
        Assert.Equal(expected: "--child given more than once", actual: error);
    }

    // --loop (slice 118 of ~123) takes no value, once, and needs --child and --start-up
    [Fact]
    public static void LoopIsReadWithChildAndStartUp()
    {
        RunCommand? command = RunCommandParser.Parse(
            args: ["run", "exec", "--loop", "--child", .. InAnyOrder[2..]],
            error: out string error
        );

        Assert.Equal(expected: string.Empty, actual: error);
        Assert.NotNull(command);
        Assert.True(condition: command.Loop, userMessage: "--loop");
        Assert.True(condition: command.Child, userMessage: "--child");
    }

    [Fact]
    public static void WithoutLoopTheCommandDoesNotDriveTheLoop()
    {
        RunCommand? command = RunCommandParser.Parse(args: ["run", "exec", "--child", .. Good[2..]], error: out _);

        Assert.NotNull(command);
        Assert.False(condition: command.Loop, userMessage: "no --loop");
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public static void LoopWithoutChildOrStartUpIsAUsageError(bool child, bool startUp)
    {
        string[] args =
        [
            "run",
            "check",
            "--loop",
            .. child ? new[] { "--child" } : [],
            .. startUp ? InAnyOrder[2..] : Good[2..],
        ];

        RunCommand? command = RunCommandParser.Parse(args: args, error: out string error);

        Assert.Null(command);
        Assert.Equal(expected: "--loop needs --child and --start-up", actual: error);
    }

    [Fact]
    public static void LoopGivenTwiceIsAUsageError()
    {
        RunCommand? command = RunCommandParser.Parse(
            args: ["run", "check", "--loop", "--loop", "--child", .. Good[2..]],
            error: out string error
        );

        Assert.Null(command);
        Assert.Equal(expected: "--loop given more than once", actual: error);
    }

    // --pr-read (slice 119 of ~126) takes no value, once, and needs --loop
    [Fact]
    public static void PrReadIsReadWithTheLoop()
    {
        RunCommand? command = RunCommandParser.Parse(
            args: ["run", "exec", "--pr-read", "--loop", "--child", .. InAnyOrder[2..]],
            error: out string error
        );

        Assert.Equal(expected: string.Empty, actual: error);
        Assert.NotNull(command);
        Assert.True(condition: command.PrRead, userMessage: "--pr-read");
        Assert.True(condition: command.Loop, userMessage: "--loop");
    }

    [Fact]
    public static void WithoutPrReadTheRunReadsNoPullRequest()
    {
        RunCommand? command = RunCommandParser.Parse(
            args: ["run", "exec", "--loop", "--child", .. InAnyOrder[2..]],
            error: out _
        );

        Assert.NotNull(command);
        Assert.False(condition: command.PrRead, userMessage: "no --pr-read");
    }

    [Fact]
    public static void PrReadWithoutTheLoopIsAUsageError()
    {
        RunCommand? command = RunCommandParser.Parse(
            args: ["run", "check", "--pr-read", "--child", .. InAnyOrder[2..]],
            error: out string error
        );

        Assert.Null(command);
        Assert.Equal(expected: "--pr-read needs --loop", actual: error);
    }

    [Fact]
    public static void PrReadGivenTwiceIsAUsageError()
    {
        RunCommand? command = RunCommandParser.Parse(
            args: ["run", "check", "--pr-read", "--pr-read", "--loop", "--child", .. InAnyOrder[2..]],
            error: out string error
        );

        Assert.Null(command);
        Assert.Equal(expected: "--pr-read given more than once", actual: error);
    }

    // --pr-blocked (slice 120 of ~127) takes no value, once, and needs --pr-read
    [Fact]
    public static void PrBlockedIsReadWithThePullRequestRead()
    {
        RunCommand? command = RunCommandParser.Parse(
            args: ["run", "exec", "--pr-blocked", "--pr-read", "--loop", "--child", .. InAnyOrder[2..]],
            error: out string error
        );

        Assert.Equal(expected: string.Empty, actual: error);
        Assert.NotNull(command);
        Assert.True(condition: command.PrBlocked, userMessage: "--pr-blocked");
        Assert.True(condition: command.PrRead, userMessage: "--pr-read");
    }

    [Fact]
    public static void WithoutPrBlockedTheRunTakesNoBlockedStep()
    {
        RunCommand? command = RunCommandParser.Parse(
            args: ["run", "exec", "--pr-read", "--loop", "--child", .. InAnyOrder[2..]],
            error: out _
        );

        Assert.NotNull(command);
        Assert.False(condition: command.PrBlocked, userMessage: "no --pr-blocked");
    }

    [Fact]
    public static void PrBlockedWithoutThePullRequestReadIsAUsageError()
    {
        RunCommand? command = RunCommandParser.Parse(
            args: ["run", "check", "--pr-blocked", "--loop", "--child", .. InAnyOrder[2..]],
            error: out string error
        );

        Assert.Null(command);
        Assert.Equal(expected: "--pr-blocked needs --pr-read", actual: error);
    }

    [Fact]
    public static void PrBlockedGivenTwiceIsAUsageError()
    {
        RunCommand? command = RunCommandParser.Parse(
            args:
            [
                "run",
                "check",
                "--pr-blocked",
                "--pr-read",
                "--pr-blocked",
                "--loop",
                "--child",
                .. InAnyOrder[2..],
            ],
            error: out string error
        );

        Assert.Null(command);
        Assert.Equal(expected: "--pr-blocked given more than once", actual: error);
    }

    // --pr-blocked-side (slice 121 of ~128) takes no value, once, and needs --pr-blocked
    [Fact]
    public static void PrBlockedSideIsReadWithTheBlockedStep()
    {
        RunCommand? command = RunCommandParser.Parse(
            args:
            [
                "run",
                "exec",
                "--pr-blocked-side",
                "--pr-blocked",
                "--pr-read",
                "--loop",
                "--child",
                .. InAnyOrder[2..],
            ],
            error: out string error
        );

        Assert.Equal(expected: string.Empty, actual: error);
        Assert.NotNull(command);
        Assert.True(condition: command.PrBlockedSide, userMessage: "--pr-blocked-side");
        Assert.True(condition: command.PrBlocked, userMessage: "--pr-blocked");
    }

    [Fact]
    public static void WithoutPrBlockedSideTheRunTakesNoBlockedSide()
    {
        RunCommand? command = RunCommandParser.Parse(
            args: ["run", "exec", "--pr-blocked", "--pr-read", "--loop", "--child", .. InAnyOrder[2..]],
            error: out _
        );

        Assert.NotNull(command);
        Assert.False(condition: command.PrBlockedSide, userMessage: "no --pr-blocked-side");
    }

    [Fact]
    public static void PrBlockedSideWithoutTheBlockedStepIsAUsageError()
    {
        RunCommand? command = RunCommandParser.Parse(
            args: ["run", "check", "--pr-blocked-side", "--pr-read", "--loop", "--child", .. InAnyOrder[2..]],
            error: out string error
        );

        Assert.Null(command);
        Assert.Equal(expected: "--pr-blocked-side needs --pr-blocked", actual: error);
    }

    [Fact]
    public static void PrBlockedSideGivenTwiceIsAUsageError()
    {
        RunCommand? command = RunCommandParser.Parse(
            args:
            [
                "run",
                "check",
                "--pr-blocked-side",
                "--pr-blocked",
                "--pr-blocked-side",
                "--pr-read",
                "--loop",
                "--child",
                .. InAnyOrder[2..],
            ],
            error: out string error
        );

        Assert.Null(command);
        Assert.Equal(expected: "--pr-blocked-side given more than once", actual: error);
    }

    // --pr-blocked-notice (slice 122 of ~128) takes no value, once, and needs --pr-blocked-side
    [Fact]
    public static void PrBlockedNoticeIsReadWithTheBlockedSide()
    {
        RunCommand? command = RunCommandParser.Parse(
            args:
            [
                "run",
                "exec",
                "--pr-blocked-notice",
                "--pr-blocked-side",
                "--pr-blocked",
                "--pr-read",
                "--loop",
                "--child",
                .. InAnyOrder[2..],
            ],
            error: out string error
        );

        Assert.Equal(expected: string.Empty, actual: error);
        Assert.NotNull(command);
        Assert.True(condition: command.PrBlockedNotice, userMessage: "--pr-blocked-notice");
        Assert.True(condition: command.PrBlockedSide, userMessage: "--pr-blocked-side");
    }

    [Fact]
    public static void WithoutPrBlockedNoticeTheRunTakesNoNotice()
    {
        RunCommand? command = RunCommandParser.Parse(
            args:
            [
                "run",
                "exec",
                "--pr-blocked-side",
                "--pr-blocked",
                "--pr-read",
                "--loop",
                "--child",
                .. InAnyOrder[2..],
            ],
            error: out _
        );

        Assert.NotNull(command);
        Assert.False(condition: command.PrBlockedNotice, userMessage: "no --pr-blocked-notice");
    }

    [Fact]
    public static void PrBlockedNoticeWithoutTheBlockedSideIsAUsageError()
    {
        RunCommand? command = RunCommandParser.Parse(
            args:
            [
                "run",
                "check",
                "--pr-blocked-notice",
                "--pr-blocked",
                "--pr-read",
                "--loop",
                "--child",
                .. InAnyOrder[2..],
            ],
            error: out string error
        );

        Assert.Null(command);
        Assert.Equal(expected: "--pr-blocked-notice needs --pr-blocked-side", actual: error);
    }

    [Fact]
    public static void PrBlockedNoticeGivenTwiceIsAUsageError()
    {
        RunCommand? command = RunCommandParser.Parse(
            args:
            [
                "run",
                "check",
                "--pr-blocked-notice",
                "--pr-blocked-side",
                "--pr-blocked-notice",
                "--pr-blocked",
                "--pr-read",
                "--loop",
                "--child",
                .. InAnyOrder[2..],
            ],
            error: out string error
        );

        Assert.Null(command);
        Assert.Equal(expected: "--pr-blocked-notice given more than once", actual: error);
    }

    // --pr-standoff (slice 123 of ~132) takes no value, once, and needs --pr-blocked, not the Blocked side
    [Fact]
    public static void PrStandOffIsReadWithTheBlockedStep()
    {
        RunCommand? command = RunCommandParser.Parse(
            args:
            [
                "run",
                "exec",
                "--pr-standoff",
                "--pr-blocked",
                "--pr-read",
                "--loop",
                "--child",
                .. InAnyOrder[2..],
            ],
            error: out string error
        );

        Assert.Equal(expected: string.Empty, actual: error);
        Assert.NotNull(command);
        Assert.True(condition: command.PrStandOff, userMessage: "--pr-standoff");
        Assert.False(condition: command.PrBlockedSide, userMessage: "no --pr-blocked-side");
    }

    [Fact]
    public static void WithoutPrStandOffTheRunTakesNoStandOff()
    {
        RunCommand? command = RunCommandParser.Parse(
            args:
            [
                "run",
                "exec",
                "--pr-blocked-notice",
                "--pr-blocked-side",
                "--pr-blocked",
                "--pr-read",
                "--loop",
                "--child",
                .. InAnyOrder[2..],
            ],
            error: out _
        );

        Assert.NotNull(command);
        Assert.False(condition: command.PrStandOff, userMessage: "no --pr-standoff");
    }

    [Fact]
    public static void PrStandOffWithoutTheBlockedStepIsAUsageError()
    {
        RunCommand? command = RunCommandParser.Parse(
            args: ["run", "check", "--pr-standoff", "--pr-read", "--loop", "--child", .. InAnyOrder[2..]],
            error: out string error
        );

        Assert.Null(command);
        Assert.Equal(expected: "--pr-standoff needs --pr-blocked", actual: error);
    }

    [Fact]
    public static void PrStandOffGivenTwiceIsAUsageError()
    {
        RunCommand? command = RunCommandParser.Parse(
            args:
            [
                "run",
                "check",
                "--pr-standoff",
                "--pr-blocked",
                "--pr-standoff",
                "--pr-read",
                "--loop",
                "--child",
                .. InAnyOrder[2..],
            ],
            error: out string error
        );

        Assert.Null(command);
        Assert.Equal(expected: "--pr-standoff given more than once", actual: error);
    }

    // --issue-path (slice 125 of 128) takes no value, once, and needs --loop
    [Fact]
    public static void IssuePathIsReadWithTheLoop()
    {
        RunCommand? command = RunCommandParser.Parse(
            args: ["run", "exec", "--issue-path", "--loop", "--child", .. InAnyOrder[2..]],
            error: out string error
        );

        Assert.Equal(expected: string.Empty, actual: error);
        Assert.NotNull(command);
        Assert.True(condition: command.IssuePath, userMessage: "--issue-path");
    }

    [Fact]
    public static void WithoutIssuePathTheRunTakesNoIssuePath()
    {
        RunCommand? command = RunCommandParser.Parse(
            args: ["run", "exec", "--loop", "--child", .. InAnyOrder[2..]],
            error: out _
        );

        Assert.NotNull(command);
        Assert.False(condition: command.IssuePath, userMessage: "no --issue-path");
    }

    [Fact]
    public static void IssuePathWithoutTheLoopIsAUsageError()
    {
        RunCommand? command = RunCommandParser.Parse(
            args: ["run", "check", "--issue-path", "--child", .. InAnyOrder[2..]],
            error: out string error
        );

        Assert.Null(command);
        Assert.Equal(expected: "--issue-path needs --loop", actual: error);
    }

    [Fact]
    public static void IssuePathGivenTwiceIsAUsageError()
    {
        RunCommand? command = RunCommandParser.Parse(
            args: ["run", "exec", "--issue-path", "--issue-path", "--loop", "--child", .. InAnyOrder[2..]],
            error: out string error
        );

        Assert.Null(command);
        Assert.Equal(expected: "--issue-path given more than once", actual: error);
    }

    // --pr-rest (slice 124 of ~128) takes no value, once, and needs --pr-standoff
    [Fact]
    public static void PrRestIsReadWithTheStandOffCheck()
    {
        RunCommand? command = RunCommandParser.Parse(
            args:
            [
                "run",
                "exec",
                "--pr-rest",
                "--pr-standoff",
                "--pr-blocked",
                "--pr-read",
                "--loop",
                "--child",
                .. InAnyOrder[2..],
            ],
            error: out string error
        );

        Assert.Equal(expected: string.Empty, actual: error);
        Assert.NotNull(command);
        Assert.True(condition: command.PrRest, userMessage: "--pr-rest");
        Assert.True(condition: command.PrStandOff, userMessage: "--pr-standoff");
    }

    [Fact]
    public static void WithoutPrRestTheRunTakesNoRest()
    {
        RunCommand? command = RunCommandParser.Parse(
            args:
            [
                "run",
                "exec",
                "--pr-standoff",
                "--pr-blocked",
                "--pr-read",
                "--loop",
                "--child",
                .. InAnyOrder[2..],
            ],
            error: out _
        );

        Assert.NotNull(command);
        Assert.False(condition: command.PrRest, userMessage: "no --pr-rest");
    }

    [Fact]
    public static void PrRestWithoutTheStandOffCheckIsAUsageError()
    {
        RunCommand? command = RunCommandParser.Parse(
            args: ["run", "check", "--pr-rest", "--pr-blocked", "--pr-read", "--loop", "--child", .. InAnyOrder[2..]],
            error: out string error
        );

        Assert.Null(command);
        Assert.Equal(expected: "--pr-rest needs --pr-standoff", actual: error);
    }

    [Fact]
    public static void PrRestGivenTwiceIsAUsageError()
    {
        RunCommand? command = RunCommandParser.Parse(
            args:
            [
                "run",
                "check",
                "--pr-rest",
                "--pr-standoff",
                "--pr-rest",
                "--pr-blocked",
                "--pr-read",
                "--loop",
                "--child",
                .. InAnyOrder[2..],
            ],
            error: out string error
        );

        Assert.Null(command);
        Assert.Equal(expected: "--pr-rest given more than once", actual: error);
    }

    [Fact]
    public static void LoopIsListedForBothCommands()
    {
        Assert.Contains(
            expected: "check --loop",
            collection: RunCommandParser.OptionNames,
            comparer: StringComparer.Ordinal
        );
        Assert.Contains(
            expected: "exec --loop",
            collection: RunCommandParser.OptionNames,
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public static void ChildAfterTheEndOfOptionsIsOneshotsArgument()
    {
        RunCommand? command = RunCommandParser.Parse(args: [.. Good, "--child"], error: out _);

        Assert.NotNull(command);
        Assert.False(condition: command.Child, userMessage: "--child after --");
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

    private const string BASE = "run|exec|--oneshot|o|--ignored-signals|0|--blocked-signals|0|--open-files|1";

    private const string START_UP =
        "|--start-up|--command|c|--env-file|e|--oneshot-dir|d|--checkout-dir|k|--user|u|--state-dir|s"
        + "|--config-dir|g|--work|w|--retention-days|30"
        + GITHUB;

    private const string GITHUB = "|--status-url|u|--mcp-url|m|--login-attempts|3|--login-delay|2" + QUEUE;

    private const string QUEUE = "|--priorities-url|p|--priorities-attempts|3|--priorities-delay|2";

    private const string START_UP_BEFORE_QUEUE =
        "|--start-up|--command|c|--env-file|e|--oneshot-dir|d|--checkout-dir|k|--user|u|--state-dir|s"
        + "|--config-dir|g|--work|w|--retention-days|30|--status-url|u|--mcp-url|m|--login-attempts|3|--login-delay|2";

    private static readonly string[] InAnyOrder =
    [
        "run",
        "exec",
        "--user",
        "",
        "--start-up",
        "--oneshot",
        "o",
        "--path",
        "/p",
        "--checkout-dir",
        "/k",
        "--ignored-signals",
        "0",
        "--command",
        "/t",
        "--blocked-signals",
        "0",
        "--env-file",
        "/e",
        "--open-files",
        "1",
        "--oneshot-dir",
        "/d",
        "--ssh-auth-sock",
        "/s",
        "--owner",
        "acme",
        "--state-dir",
        "/st",
        "--config-dir",
        "/g",
        "--work",
        "",
        "--retention-days",
        "30",
        "--status-url",
        "https://s",
        "--component",
        "Git Operations",
        "--mcp-url",
        "",
        "--component",
        "Issues",
        "--login-attempts",
        "3",
        "--login-delay",
        "0",
        "--serious-impact",
        "major",
        "--outage-status",
        "major_outage",
        "--priorities-delay",
        "0",
        "--priorities-url",
        "",
        "--priorities-attempts",
        "1",
        "--",
        "--owner",
        "x",
    ];

    [Fact]
    public static void TheStartUpValuesAreIndexedInAnyOrder()
    {
        RunCommand? command = RunCommandParser.Parse(args: InAnyOrder, error: out string error);

        Assert.NotNull(command);
        Assert.Equal(expected: string.Empty, actual: error);
        StartUpOptions? options = command.StartUp;
        Assert.NotNull(options);
        Assert.Equal(expected: [38, 42], actual: options.Components);
        Assert.Equal(expected: [48], actual: options.SeriousImpacts);
        Assert.Equal(expected: [50], actual: options.OutageStatuses);
        Assert.Equal(
            expected: new StartUpOptions(
                Command: 14,
                EnvFile: 18,
                OneshotDirectory: 22,
                CheckoutDirectory: 10,
                User: 3,
                StateDirectory: 28,
                Owner: 26,
                Path: 8,
                Home: null,
                SshAuthSock: 24,
                ConfigDirectory: 30,
                Work: 32,
                RetentionDays: 34
            )
            {
                StatusUrl = 36,
                McpUrl = 40,
                LoginAttempts = 44,
                LoginDelay = 46,
                PrioritiesUrl = 54,
                PrioritiesAttempts = 56,
                PrioritiesDelay = 52,
                Components = options.Components,
                SeriousImpacts = options.SeriousImpacts,
                OutageStatuses = options.OutageStatuses,
            },
            actual: options
        );
        Assert.Equal(expected: 58, actual: command.Arguments);
    }

    [Fact]
    public static void WithoutStartUpThereAreNoStartUpValues()
    {
        RunCommand? command = RunCommandParser.Parse(args: (BASE + "|--").Split('|'), error: out _);

        Assert.NotNull(command);
        Assert.Null(command.StartUp);
    }

    [Theory]
    [InlineData(BASE + START_UP + "|--", true)]
    [InlineData(BASE + START_UP + "|--home||--path||--ssh-auth-sock||--", true)]
    [InlineData(
        BASE
            + "|--start-up|--command|c|--env-file|e|--oneshot-dir|d|--checkout-dir|k|--user||--state-dir"
            + "|s|--config-dir|g|--work|w|--retention-days|30"
            + GITHUB
            + "|--",
        true
    )]
    [InlineData(
        BASE + "|--start-up|--env-file|e|--oneshot-dir|d|--checkout-dir|k|--user|u|--state-dir|s|--config-dir|g|--",
        false
    )]
    [InlineData(
        BASE + "|--start-up|--command|c|--oneshot-dir|d|--checkout-dir|k|--user|u|--state-dir|s|--config-dir|g|--",
        false
    )]
    [InlineData(
        BASE + "|--start-up|--command|c|--env-file|e|--checkout-dir|k|--user|u|--state-dir|s|--config-dir|g|--",
        false
    )]
    [InlineData(
        BASE + "|--start-up|--command|c|--env-file|e|--oneshot-dir|d|--user|u|--state-dir|s|--config-dir|g|--",
        false
    )]
    [InlineData(
        BASE + "|--start-up|--command|c|--env-file|e|--oneshot-dir|d|--checkout-dir|k|--state-dir|s|--config-dir|g|--",
        false
    )]
    [InlineData(
        BASE
            + "|--start-up|--command||--env-file|e|--oneshot-dir|d|--checkout-dir|k|--user|u|--state-dir"
            + "|s|--config-dir|g|--",
        false
    )]
    [InlineData(
        BASE
            + "|--start-up|--command|c|--env-file||--oneshot-dir|d|--checkout-dir|k|--user|u|--state-dir"
            + "|s|--config-dir|g|--",
        false
    )]
    [InlineData(
        BASE
            + "|--start-up|--command|c|--env-file|e|--oneshot-dir||--checkout-dir|k|--user|u|--state-dir"
            + "|s|--config-dir|g|--",
        false
    )]
    [InlineData(
        BASE
            + "|--start-up|--command|c|--env-file|e|--oneshot-dir|d|--checkout-dir||--user|u|--state-dir"
            + "|s|--config-dir|g|--",
        false
    )]
    [InlineData(BASE + START_UP + "|--start-up|--", false)]
    [InlineData(BASE + START_UP + "|--user|v|--", false)]
    [InlineData(BASE + START_UP + "|--path|a|--path|b|--", false)]
    [InlineData(BASE + START_UP + "|--owner|acme|--", true)]
    [InlineData(BASE + START_UP + "|--owner||--", false)]
    [InlineData(BASE + START_UP + "|--owner|a|--owner|b|--", false)]
    [InlineData(BASE + START_UP + "|--state-dir|t|--", false)]
    [InlineData(BASE + START_UP + "|--work|v|--", false)]
    [InlineData(
        BASE
            + "|--start-up|--command|c|--env-file|e|--oneshot-dir|d|--checkout-dir|k|--user|u|--state-dir"
            + "|s|--config-dir|g|--",
        false
    )]
    [InlineData(
        BASE
            + "|--start-up|--command|c|--env-file|e|--oneshot-dir|d|--checkout-dir|k|--user|u|--state-dir"
            + "|s|--config-dir|g|--work||--",
        false
    )]
    [InlineData(
        BASE
            + "|--start-up|--command|c|--env-file|e|--oneshot-dir|d|--checkout-dir|k|--user|u|--state-dir"
            + "|s|--config-dir|g|--work||--retention-days|30"
            + GITHUB
            + "|--",
        true
    )]
    [InlineData(
        BASE
            + "|--start-up|--command|c|--env-file|e|--oneshot-dir|d|--checkout-dir|k|--user|u|--state-dir"
            + "|s|--config-dir|g|--work||--retention-days||--",
        false
    )]
    [InlineData(BASE + "|--retention-days|30|--", false)]
    [InlineData(BASE + "|--status-url|u|--", false)]
    [InlineData(BASE + "|--component|c|--", false)]
    [InlineData(BASE + "|--serious-impact|major|--", false)]
    [InlineData(BASE + "|--outage-status|major_outage|--", false)]
    [InlineData(BASE + START_UP + "|--component|a|--component|a|--serious-impact|b|--outage-status|c|--", true)]
    [InlineData(BASE + START_UP + "|--component||--", true)]
    [InlineData(BASE + START_UP + "|--component|--", false)]
    [InlineData(BASE + START_UP + "|--status-url|v|--", false)]
    [InlineData(BASE + START_UP + "|--mcp-url|v|--", false)]
    [InlineData(
        BASE
            + "|--start-up|--command|c|--env-file|e|--oneshot-dir|d|--checkout-dir|k|--user|u|--state-dir"
            + "|s|--config-dir|g|--work||--retention-days|30|--status-url||--mcp-url||--login-attempts|3"
            + "|--login-delay|0"
            + QUEUE
            + "|--",
        true
    )]
    [InlineData(
        BASE
            + "|--start-up|--command|c|--env-file|e|--oneshot-dir|d|--checkout-dir|k|--user|u|--state-dir"
            + "|s|--config-dir|g|--work||--retention-days|30|--mcp-url|m|--login-attempts|3|--login-delay|0"
            + QUEUE
            + "|--",
        false
    )]
    [InlineData(
        BASE
            + "|--start-up|--command|c|--env-file|e|--oneshot-dir|d|--checkout-dir|k|--user|u|--state-dir"
            + "|s|--config-dir|g|--work||--retention-days|30|--status-url|u|--login-attempts|3|--login-delay|0"
            + QUEUE
            + "|--",
        false
    )]
    [InlineData(
        BASE
            + "|--start-up|--command|c|--env-file|e|--oneshot-dir|d|--checkout-dir|k|--user|u|--state-dir"
            + "|s|--config-dir|g|--work||--retention-days|30|--status-url|u|--mcp-url|m|--login-delay|0"
            + QUEUE
            + "|--",
        false
    )]
    [InlineData(
        BASE
            + "|--start-up|--command|c|--env-file|e|--oneshot-dir|d|--checkout-dir|k|--user|u|--state-dir"
            + "|s|--config-dir|g|--work||--retention-days|30|--status-url|u|--mcp-url|m|--login-attempts|3"
            + QUEUE
            + "|--",
        false
    )]
    [InlineData(
        BASE
            + "|--start-up|--command|c|--env-file|e|--oneshot-dir|d|--checkout-dir|k|--user|u|--state-dir"
            + "|s|--config-dir|g|--work||--retention-days|30|--status-url|u|--mcp-url|m|--login-attempts|"
            + "|--login-delay|0"
            + QUEUE
            + "|--",
        false
    )]
    [InlineData(
        BASE
            + "|--start-up|--command|c|--env-file|e|--oneshot-dir|d|--checkout-dir|k|--user|u|--state-dir"
            + "|s|--config-dir|g|--work||--retention-days|30|--status-url|u|--mcp-url|m|--login-attempts|3"
            + "|--login-delay|"
            + QUEUE
            + "|--",
        false
    )]
    [InlineData(BASE + START_UP_BEFORE_QUEUE + "|--priorities-attempts|3|--priorities-delay|2|--", false)]
    [InlineData(BASE + START_UP_BEFORE_QUEUE + "|--priorities-url|p|--priorities-delay|2|--", false)]
    [InlineData(BASE + START_UP_BEFORE_QUEUE + "|--priorities-url|p|--priorities-attempts|3|--", false)]
    [InlineData(
        BASE + START_UP_BEFORE_QUEUE + "|--priorities-url||--priorities-attempts|3|--priorities-delay|2|--",
        true
    )]
    [InlineData(
        BASE + START_UP_BEFORE_QUEUE + "|--priorities-url|p|--priorities-attempts||--priorities-delay|2|--",
        false
    )]
    [InlineData(
        BASE + START_UP_BEFORE_QUEUE + "|--priorities-url|p|--priorities-attempts|3|--priorities-delay||--",
        false
    )]
    [InlineData(BASE + START_UP + "|--priorities-url|q|--", false)]
    [InlineData(BASE + "|--priorities-url|p|--", false)]
    [InlineData(BASE + "|--work|w|--", false)]
    [InlineData(BASE + "|--start-up|--command|c|--env-file|e|--oneshot-dir|d|--checkout-dir|k|--user|u|--", false)]
    [InlineData(
        BASE + "|--start-up|--command|c|--env-file|e|--oneshot-dir|d|--checkout-dir|k|--user|u|--state-dir||--",
        false
    )]
    [InlineData(BASE + "|--state-dir|s|--config-dir|g|--", false)]
    [InlineData(BASE + "|--owner|o|--", false)]
    [InlineData(BASE + "|--command|c|--", false)]
    [InlineData(BASE + "|--path|p|--", false)]
    [InlineData(BASE + "|--ssh-auth-sock|s|--", false)]
    [InlineData(BASE + START_UP + "|--other|x|--", false)]
    [InlineData(BASE + START_UP, false)]
    public static void TheStartUpOptionsAreCheckedWhole(string joined, bool parsed)
    {
        RunCommand? command = RunCommandParser.Parse(args: joined.Split('|'), error: out string error);

        Assert.Equal(expected: parsed, actual: command is not null);
        Assert.Equal(expected: parsed, actual: error.Length == 0);
    }

    [Fact]
    public static void TheStartUpOptionsAreListedForBothCommands()
    {
        Assert.Equal(
            expected:
            [
                "check --child",
                "check --component",
                "check --config-dir",
                "check --issue-path",
                "check --login-attempts",
                "check --login-delay",
                "check --loop",
                "check --mcp-url",
                "check --outage-status",
                "check --owner",
                "check --priorities-attempts",
                "check --priorities-delay",
                "check --priorities-url",
                "check --pr-blocked",
                "check --pr-blocked-notice",
                "check --pr-blocked-side",
                "check --pr-read",
                "check --pr-rest",
                "check --pr-standoff",
                "check --retention-days",
                "check --serious-impact",
                "check --start-up",
                "check --state-dir",
                "check --status-url",
                "check --work",
                "exec --child",
                "exec --component",
                "exec --config-dir",
                "exec --issue-path",
                "exec --login-attempts",
                "exec --login-delay",
                "exec --loop",
                "exec --mcp-url",
                "exec --outage-status",
                "exec --owner",
                "exec --priorities-attempts",
                "exec --priorities-delay",
                "exec --priorities-url",
                "exec --pr-blocked",
                "exec --pr-blocked-notice",
                "exec --pr-blocked-side",
                "exec --pr-read",
                "exec --pr-rest",
                "exec --pr-standoff",
                "exec --retention-days",
                "exec --serious-impact",
                "exec --start-up",
                "exec --state-dir",
                "exec --status-url",
                "exec --work",
            ],
            actual: RunCommandParser.OptionNames
        );
    }
}
