using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The stand-off check of main's direct pull-request path (slice 123 of ~132): require_trusted_logins' trusted-logins
// read and its warning, then pr_standoff_verdict: trusted_users_from's two jq programs (in this process since slice 131)
// and the tool's pr-standoff, with its warnings, answered with the verdict and the trusted logins
public sealed class PullRequestStandOffTests : TestBase
{
    private const string TOOL = "/opt/tool /opt/tool ";

    private const string LOGINS_READ =
        "read "
        + TOOL
        + "discovery trusted-logins --repo acme/r1 --owner acme --whitelist w1, w2 --creator prpixie --attempts 3 "
        + "--delay-secs 2";

    private const string STANDOFF = "input " + TOOL + "discovery pr-standoff --me bot --creator prpixie";

    private const string WITH_USERS = STANDOFF + " --trusted-users [\"a\",\"b\"]";

    private const string LOGINS = "[\"a\",\"b\"]";

    private const string JSON = "{\"n\":5}";

    private const string CANNOT_TELL = " - cannot tell who is developing the pull request";

    private static readonly string[] Reads = [LOGINS_READ, WITH_USERS];

    // Every read as bash runs it: the logins, then (the Apps and the logins through jq) the JSON into pr-standoff
    [Fact]
    public static void APullRequestNooneStandsOffIsWorked()
    {
        FakePullRequestStandOffTools tools = new();

        Assert.Equal(expected: @"standoff\0none\0" + LOGINS + @"\0", actual: Take(tools));
        Assert.Equal(expected: [.. Reads], actual: tools.Calls);
        Assert.Equal(expected: [JSON], actual: tools.Inputs);
    }

    [Theory]
    [InlineData("assigned\n", "assigned")]
    [InlineData("none\n", "none")]
    public static void TheToolsVerdictIsTheAnswer(string printed, string verdict)
    {
        FakePullRequestStandOffTools tools = new() { StandOff = FakePullRequestStandOffTools.Output(0, printed) };

        Assert.Equal(expected: @"standoff\0" + verdict + @"\0" + LOGINS + @"\0", actual: Take(tools));
        Assert.Equal(expected: [.. Reads], actual: tools.Calls);
    }

    // $(... && printf x): the newlines before the x are kept, so only the verdict and one newline read as one
    [Theory]
    [InlineData("none")]
    [InlineData("none\n\nx")]
    [InlineData("assigned\n\n\n")]
    [InlineData("")]
    [InlineData("None\n")]
    [InlineData("none \n")]
    [InlineData("\nnone\n")]
    [InlineData("blocked\n")]
    [InlineData("human-driven\n")]
    [InlineData("authorship-unknown\n")]
    public static void AnAnswerTheShellCannotReadIsUnknownAfterAWarning(string printed)
    {
        FakePullRequestStandOffTools tools = new() { StandOff = FakePullRequestStandOffTools.Output(0, printed) };

        Assert.Equal(expected: @"standoff\0authorship-unknown\0" + LOGINS + @"\0", actual: Take(tools));
        Assert.Equal(
            expected:
            [
                .. Reads,
                "warn /opt/tool discovery pr-standoff printed an answer the shell cannot read" + CANNOT_TELL,
            ],
            actual: tools.Calls
        );
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(127)]
    [InlineData(141)]
    public static void AFailingStandOffIsUnknownAfterAWarning(int status)
    {
        FakePullRequestStandOffTools tools = new() { StandOff = FakePullRequestStandOffTools.Output(status, "none\n") };

        Assert.Equal(expected: @"standoff\0authorship-unknown\0" + LOGINS + @"\0", actual: Take(tools));
        Assert.Equal(
            expected:
            [
                .. Reads,
                "warn /opt/tool discovery pr-standoff failed (exit "
                    + status.ToString(CultureInfo.InvariantCulture)
                    + ")"
                    + CANNOT_TELL,
            ],
            actual: tools.Calls
        );
    }

    // get_trusted_logins fails, or prints nothing $(...) keeps: require_trusted_logins' warning, nothing more run
    [Theory]
    [InlineData(1, LOGINS)]
    [InlineData(3, "")]
    [InlineData(0, "")]
    [InlineData(0, "\n\n")]
    public static void TrustedLoginsThatCannotBeReadAreNoTrustedLogins(int status, string printed)
    {
        FakePullRequestStandOffTools tools = new() { Logins = FakePullRequestStandOffTools.Output(status, printed) };

        Assert.Equal(expected: @"standoff\0no-trusted-logins\0\0", actual: Take(tools));
        Assert.Equal(
            expected:
            [
                LOGINS_READ,
                "warn Failed to fetch trusted collaborators for acme/r1 - skipping this item for now",
            ],
            actual: tools.Calls
        );
    }

    // The logins as $(...) keeps them: the trailing newlines gone
    [Fact]
    public static void TheLoginsLoseTheirTrailingNewlines()
    {
        FakePullRequestStandOffTools tools = new() { Logins = FakePullRequestStandOffTools.Output(0, "[\"x\"]\n\n") };

        Assert.Equal(expected: @"standoff\0none\0[""x""]\0", actual: Take(tools));
        Assert.Equal(expected: STANDOFF + " --trusted-users [\"x\"]", actual: tools.Calls[1]);
    }

    // trusted_users_from's jq -c over the logins (probed with jq 1.8.2): an array loses the strings that are an App's
    // login in ASCII lower case, a text that is not an array is printed as it is, each text compact on a line; text that
    // is not JSON leaves --trusted-users out, and none at all gives it empty
    [Theory]
    [InlineData("[\"a\",\"b\"]", " --trusted-users [\"a\",\"b\"]")]
    [InlineData(
        "[\"a\", \"Copilot-Pull-Request-Reviewer\", \"github-advanced-security[bot]\", 1, null, [\"x\"]]",
        " --trusted-users [\"a\",1,null,[\"x\"]]"
    )]
    [InlineData("[\"\u00c9t\u00e9\", \"COPILOT-PULL-REQUEST-REVIEWER\"]", " --trusted-users [\"\u00c9t\u00e9\"]")]
    [InlineData("\"s\"", " --trusted-users \"s\"")]
    [InlineData("{\"x\": 1} [ \"y\" ] 5", " --trusted-users {\"x\":1}\n[\"y\"]\n5")]
    [InlineData("  ", " --trusted-users ")]
    [InlineData("[\"a\"] nope", "")]
    [InlineData("[\"a\"", "")]
    public static void TheTrustedUsersAreTheLoginsWithoutTheApps(string logins, string given)
    {
        FakePullRequestStandOffTools tools = new() { Logins = FakePullRequestStandOffTools.Output(0, logins + "\n") };

        _ = Take(tools);
        Assert.Equal(expected: [LOGINS_READ, STANDOFF + given], actual: tools.Calls);
    }

    // get_trusted_apps' jq -R -s over _trusted_app_lines: _split_login_list splits TRUSTED_APPS at each comma, trims
    // spaces (only) and leaves empty ones out (--apps only when not empty); the lines are the Apps less the creator
    [Theory]
    [InlineData("x", "[\"x\",\"y\"]", "[\"y\"]")]
    [InlineData(" x , ,y,, z ", "[\"x\",\"Y\",\"z\",\" x \",\"w\"]", "[\" x \",\"w\"]")]
    [InlineData(",", "[\"x\",\"\"]", "[\"x\",\"\"]")]
    [InlineData("  ", "[\"x\"]", "[\"x\"]")]
    [InlineData("a\tb ,c", "[\"a\\tb\",\"c\",\"a\"]", "[\"a\"]")]
    [InlineData("\tx\t , \ty", "[\"\\tx\\t\",\"\\ty\",\"x\"]", "[\"x\"]")]
    [InlineData("a,", "[\"a\",\"b\"]", "[\"b\"]")]
    [InlineData("Bot-X", "[\"bot-x\",\"BOT-X\",\"c\"]", "[\"c\"]")]
    [InlineData("prpixie,q", "[\"prpixie\",\"q\"]", "[\"prpixie\"]")]
    public static void TheAppsAreSplitAsBashSplitsThem(string apps, string logins, string users)
    {
        FakePullRequestStandOffTools tools = new() { Logins = FakePullRequestStandOffTools.Output(0, logins) };

        _ = Take(tools: tools, request: Request() with { Apps = Encoding.UTF8.GetBytes(apps) });
        Assert.EndsWith(
            expectedEndString: " --creator prpixie --apps " + apps + " --attempts 3 --delay-secs 2",
            actualString: tools.Calls[0],
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(expected: STANDOFF + " --trusted-users " + users, actual: tools.Calls[1]);
    }

    // ${PR_CREATOR_LOGIN:-prpixie} only for pr-standoff; the trusted-logins read and jq get it as it is (an empty
    // creator leaves every App in)
    [Fact]
    public static void AnEmptyCreatorIsTheDefaultOnlyForTheStandOff()
    {
        FakePullRequestStandOffTools tools = new();

        _ = Take(tools: tools, request: Request() with { Creator = Array.Empty<byte>() });
        Assert.Contains(
            expectedSubstring: " --creator  --attempts",
            actualString: tools.Calls[0],
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: " --creator prpixie",
            actualString: tools.Calls[1],
            comparisonType: StringComparison.Ordinal
        );
    }

    // What bash's $(...) would warn about, naming lib/github's path and line: only reads have run, so bash takes it
    [Theory]
    [InlineData("logins", 1)]
    [InlineData("standoff", 2)]
    public static void ANulInWhatACommandPrintedIsRefused(string which, int calls)
    {
        ChildOutput nul = FakePullRequestStandOffTools.Output(0, "[\"a\"]\0\n");
        FakePullRequestStandOffTools tools = new();

        if (Is(which, "logins"))
        {
            tools.Logins = nul;
        }
        else
        {
            tools.StandOff = FakePullRequestStandOffTools.Output(0, "none\0\n");
        }

        Assert.Equal(expected: @"standoff\0refused\0\0", actual: Take(tools));
        Assert.Equal(expected: [.. Reads.Take(calls)], actual: tools.Calls);
    }

    // A command bash could not start (an argument list over the kernel's limit): bash prints its own error, naming
    // lib/github's path and line, so the run refuses and bash runs the check itself
    [Theory]
    [InlineData("logins", 1)]
    [InlineData("standoff", 2)]
    public static void ACommandThatCouldNotBeStartedIsRefused(string which, int calls)
    {
        ChildOutput unstarted = new(Status: 126, Started: false, Output: ReadOnlyMemory<byte>.Empty);
        FakePullRequestStandOffTools tools = new();

        if (Is(which, "logins"))
        {
            tools.Logins = unstarted;
        }
        else
        {
            tools.StandOff = unstarted;
        }

        Assert.Equal(expected: @"standoff\0refused\0\0", actual: Take(tools));
        Assert.Equal(expected: [.. Reads.Take(calls)], actual: tools.Calls);
    }

    [Theory]
    [InlineData("pr_json=x")]
    [InlineData("trusted_logins=")]
    [InlineData("trusted_users=1")]
    [InlineData("trusted_args=1")]
    [InlineData("answer=1")]
    [InlineData("cmd_rc=0")]
    [InlineData("dotnet_logins=1")]
    [InlineData("user=1")]
    [InlineData("remainder=1")]
    [InlineData("count_error=1")]
    [InlineData("_PR_STANDOFF=none")]
    [InlineData("_TRUSTED_LOGINS_JSON=[]")]
    [InlineData("BASH_FUNC_printf%%=() {  :\n}")]
    [InlineData("BASH_FUNC_local%%=() {  :\n}")]
    public static void AnEnvironmentHoldingTheChecksNamesIsRefused(string entry)
    {
        FakePullRequestStandOffTools tools = new();
        IReadOnlyList<ReadOnlyMemory<byte>> environment = [.. Request().Environment, Encoding.UTF8.GetBytes(entry)];

        Assert.Equal(
            expected: @"standoff\0refused\0\0",
            actual: Take(tools: tools, request: Request() with { Environment = environment })
        );
        Assert.Empty(tools.Calls);
    }

    [Theory]
    [InlineData("BASH_FUNC_jq=x")]
    [InlineData("BASH_FUNC_jq%%=() {  :\n}")]
    [InlineData("BASH_FUNC_gh%%=() {  :\n}")]
    [InlineData("BASH_FUNC_%%=x")]
    [InlineData("PR_JSON=x")]
    [InlineData("users=1")]
    [InlineData("BASH_FUNC_tool%%=() {  :\n}")]
    public static void OtherEntriesAreNotRefused(string entry)
    {
        FakePullRequestStandOffTools tools = new();
        IReadOnlyList<ReadOnlyMemory<byte>> environment = [.. Request().Environment, Encoding.UTF8.GetBytes(entry)];

        Assert.Equal(
            expected: @"standoff\0none\0" + LOGINS + @"\0",
            actual: Take(tools: tools, request: Request() with { Environment = environment })
        );
    }

    // An exported function named as the tool runs in its place when bash finds it by name, not by its path
    [Theory]
    [InlineData("tool", "refused")]
    [InlineData("/opt/tool", "none")]
    public static void AFunctionNamedAsTheToolIsRefusedWhenTheToolIsNamed(string command, string verdict)
    {
        FakePullRequestStandOffTools tools = new();
        tools.Found["tool"] = "/opt/tool";
        PullRequestStandOffRequest request = Request() with
        {
            Command = Encoding.UTF8.GetBytes(command),
            Environment = [.. Request().Environment, "BASH_FUNC_tool%%=() {  :\n}"u8.ToArray()],
        };

        Assert.StartsWith(
            expectedStartString: @"standoff\0" + verdict + @"\0",
            actualString: Take(tools: tools, request: request),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("no tool")]
    [InlineData("another directory")]
    [InlineData("other files")]
    [InlineData("other settings")]
    [InlineData("no PATH")]
    [InlineData("PATH not UTF-8")]
    [InlineData("HOME not UTF-8")]
    [InlineData("Apps not ASCII")]
    public static void WhatBashMightRunOtherwiseIsRefused(string situation)
    {
        FakePullRequestStandOffTools tools = new()
        {
            SameDirectory = !Is(situation, "another directory"),
            SameFiles = !Is(situation, "other files"),
            Settings = !Is(situation, "other settings"),
            Runnable = !Is(situation, "no tool"),
        };

        PullRequestStandOffRequest request = situation switch
        {
            "no PATH" => Request() with { Path = null },
            "PATH not UTF-8" => Request() with { Path = new byte[] { 0x2f, 0xff } },
            "HOME not UTF-8" => Request() with { Home = new byte[] { 0x2f, 0xc3 } },
            "Apps not ASCII" => Request() with { Apps = "b\u00e9t[bot]"u8.ToArray() },
            _ => Request(),
        };

        Assert.Equal(expected: @"standoff\0refused\0\0", actual: Take(tools: tools, request: request));
        Assert.Empty(tools.Calls);
    }

    // The child's environment, "_" the command's path, and the trusted-logins read's temporary assignment after it, as
    // bash orders a command's environment
    [Fact]
    public static void EachCommandGetsTheChildsEnvironment()
    {
        FakePullRequestStandOffTools tools = new();

        _ = Take(tools);
        Assert.Equal(
            expected: ["ORCHESTRATOR_CFWF_MCP_URL=https://mcp.example/mcp", "LANG=C.UTF-8", "B=2", "_=/opt/tool"],
            actual: Texts(tools.Environments[0])
        );
        Assert.Equal(expected: ["LANG=C.UTF-8", "B=2", "_=/opt/tool"], actual: Texts(tools.Environments[1]));
    }

    private static string Take(FakePullRequestStandOffTools tools)
    {
        return Take(tools: tools, request: Request());
    }

    private static string Take(FakePullRequestStandOffTools tools, PullRequestStandOffRequest request)
    {
        byte[] json = Encoding.UTF8.GetBytes(JSON);
        byte[] answer = new PullRequestStandOff(tools).Take(request: request, json: json, child: 1);

        return Encoding
            .UTF8.GetString(answer)
            .Replace(oldValue: "\0", newValue: @"\0", comparisonType: StringComparison.Ordinal);
    }

    private static PullRequestStandOffRequest Request()
    {
        return new(
            Index: 0,
            Number: "5"u8.ToArray(),
            Repository: "acme/r1"u8.ToArray(),
            RepositoryFull: "acme/r1"u8.ToArray(),
            Owner: "acme"u8.ToArray(),
            Command: "/opt/tool"u8.ToArray(),
            McpUrl: "https://mcp.example/mcp"u8.ToArray(),
            Whitelist: "w1, w2"u8.ToArray(),
            Apps: Array.Empty<byte>(),
            Creator: "prpixie"u8.ToArray(),
            Attempts: "3"u8.ToArray(),
            Delay: "2"u8.ToArray(),
            Login: "bot"u8.ToArray(),
            Path: "/bin"u8.ToArray(),
            Home: "/home/x"u8.ToArray(),
            Environment: ["LANG=C.UTF-8"u8.ToArray(), "B=2"u8.ToArray()]
        );
    }

    private static bool Is(string value, string name)
    {
        return StringComparer.Ordinal.Equals(x: value, y: name);
    }

    private static IReadOnlyList<string> Texts(IReadOnlyList<ReadOnlyMemory<byte>> entries)
    {
        return [.. entries.Select(static e => Encoding.UTF8.GetString(e.Span))];
    }
}
