using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

public sealed class RunCommandRunnerTests : TestBase
{
    private static readonly string[] Options =
    [
        "--oneshot",
        "/o/oneshot",
        "--ignored-signals",
        "0000000000001000",
        "--blocked-signals",
        "0000000000000002",
        "--open-files",
        "1024",
        "--",
    ];

    [Fact]
    public static async Task CheckAnswersReadyAndChangesNothingAsync()
    {
        FakeProcessImage process = new();

        (int status, string output, string error) = await RunAsync(
            process: process,
            args: ["run", "check", .. Options, "--owner", "x"]
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: "ready\n", actual: output);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(
            expected: ["can-run " + Convert.ToHexStringLower("/o/oneshot"u8), "hard-limit"],
            actual: process.Calls
        );
    }

    [Fact]
    public static async Task ExecRestoresThenRunsOneshotWithItsArgumentBytesAsync()
    {
        FakeProcessImage process = new() { ExecErrno = 8 };
        byte[] notUtf8 = [0x61, 0xff, 0x62];
        string[] args = ["run", "exec", .. Options, "--owner", "\ufffd"];
        List<byte[]> raw =
        [
            Encoding.ASCII.GetBytes("/bin/tool"),
            .. args.SkipLast(1).Select(Encoding.UTF8.GetBytes),
            notUtf8,
        ];

        (int status, string output, string error) = await RunAsync(process: process, args: args, raw: raw);

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.Equal(expected: "run: /o/oneshot could not be run (errno 8)\n", actual: error);
        Assert.Equal(expected: "restore 1000 2 1024", actual: process.Calls[2]);
        Assert.Equal(expected: "exec", actual: process.Calls[3]);
        Assert.Equal(expected: "/o/oneshot"u8.ToArray(), actual: process.ExecPath);
        Assert.NotNull(process.ExecArguments);
        Assert.Equal(expected: 3, actual: process.ExecArguments.Count);
        Assert.Equal(expected: "/o/oneshot"u8.ToArray(), actual: process.ExecArguments[0]);
        Assert.Equal(expected: "--owner"u8.ToArray(), actual: process.ExecArguments[1]);
        Assert.Equal(expected: notUtf8, actual: process.ExecArguments[2]);
    }

    [Fact]
    public static async Task ExecWithNoArgumentsRunsOneshotAloneAsync()
    {
        FakeProcessImage process = new();

        (int status, _, _) = await RunAsync(process: process, args: ["run", "exec", .. Options]);

        Assert.Equal(expected: 1, actual: status);
        Assert.NotNull(process.ExecArguments);
        Assert.Single(process.ExecArguments);
    }

    [Fact]
    public static async Task ThePathIsReadAsBytesAsync()
    {
        FakeProcessImage process = new();
        byte[] path = [0x2f, 0x6f, 0xe9, 0x2f, 0x6f];
        string[] args = ["run", "exec", "--oneshot", "\ufffd", .. Options.Skip(2)];
        List<byte[]> raw = [.. args.Select(Encoding.UTF8.GetBytes)];
        raw[3] = path;

        (int status, _, _) = await RunAsync(process: process, args: args, raw: raw);

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(expected: path, actual: process.ExecPath);
        Assert.Equal(expected: "can-run 2f6fe92f6f", actual: process.Calls[0]);
    }

    [Fact]
    public static async Task ADotnetCommandLineLinesUpWithTheArgumentsAsync()
    {
        FakeProcessImage process = new();
        string[] args = ["run", "check", .. Options];
        List<byte[]> raw =
        [
            Encoding.ASCII.GetBytes("dotnet"),
            Encoding.ASCII.GetBytes("x.dll"),
            .. args.Select(Encoding.UTF8.GetBytes),
        ];

        (int status, string output, _) = await RunAsync(process: process, args: args, raw: raw);

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: "ready\n", actual: output);
    }

    [Theory]
    [InlineData("check")]
    [InlineData("exec")]
    public static async Task AUsageErrorChangesNothingAsync(string query)
    {
        FakeProcessImage process = new();

        (int status, string output, string error) = await RunAsync(
            process: process,
            args: ["run", query, "--oneshot", "o"]
        );

        Assert.Equal(expected: 2, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.StartsWith(expectedStartString: "run: ", actualString: error, comparisonType: StringComparison.Ordinal);
        Assert.Empty(process.Calls);
    }

    [Theory]
    [InlineData("check")]
    [InlineData("exec")]
    public static async Task APathThatCannotBeRunIsRefusedAsync(string query)
    {
        FakeProcessImage process = new() { CannotRunAnswer = "is a directory" };

        (int status, string output, string error) = await RunAsync(process: process, args: ["run", query, .. Options]);

        Assert.Equal(expected: 3, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.Equal(expected: "run: /o/oneshot: is a directory\n", actual: error);
        Assert.Single(process.Calls);
    }

    [Theory]
    [InlineData("check")]
    [InlineData("exec")]
    public static async Task AnUnreadableHardLimitIsRefusedAsync(string query)
    {
        FakeProcessImage process = new() { HardLimit = null };

        (int status, string output, string error) = await RunAsync(process: process, args: ["run", query, .. Options]);

        Assert.Equal(expected: 3, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.Equal(expected: "run: the open-files limit cannot be read\n", actual: error);
        Assert.DoesNotContain(collection: process.Calls, filter: static call =>
            StringComparer.Ordinal.Equals(x: call, y: "exec")
        );
    }

    [Theory]
    [InlineData("check", 1023UL)]
    [InlineData("exec", 1023UL)]
    [InlineData("check", 0UL)]
    public static async Task ASoftLimitAboveTheHardOneIsRefusedAsync(string query, ulong hard)
    {
        FakeProcessImage process = new() { HardLimit = hard };

        (int status, string output, string error) = await RunAsync(process: process, args: ["run", query, .. Options]);

        Assert.Equal(expected: 3, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.Equal(expected: $"run: the open-files limit 1024 is above the hard limit {hard}\n", actual: error);
        Assert.Equal(expected: 2, actual: process.Calls.Count);
    }

    [Fact]
    public static async Task AnUnlimitedSoftLimitNeedsAnUnlimitedHardOneAsync()
    {
        string[] args = ["run", "check", .. Options];
        args[9] = "unlimited";

        (int refused, _, _) = await RunAsync(process: new() { HardLimit = 1 << 20 }, args: args);
        (int ready, _, _) = await RunAsync(process: new() { HardLimit = ulong.MaxValue }, args: args);

        Assert.Equal(expected: 3, actual: refused);
        Assert.Equal(expected: 0, actual: ready);
    }

    [Fact]
    public static async Task AStateThatCannotBeRestoredIsNotRunAsync()
    {
        FakeProcessImage process = new() { RestoreAnswer = "signal 13 could not be set to default" };

        (int status, _, string error) = await RunAsync(process: process, args: ["run", "exec", .. Options]);

        Assert.Equal(expected: 3, actual: status);
        Assert.Equal(expected: "run: signal 13 could not be set to default\n", actual: error);
        Assert.DoesNotContain(collection: process.Calls, filter: static call =>
            StringComparer.Ordinal.Equals(x: call, y: "exec")
        );
    }

    [Fact]
    public static async Task ACommandLineThatCannotBeReadIsRefusedAsync()
    {
        FakeProcessImage process = new();
        RunCommandRunner runner = new(process: process, rawArguments: static () => null, startUp: Unused());
        using StringWriter output = new();
        using StringWriter error = new();

        int status = await runner.RunAsync(
            args: ["run", "exec", .. Options],
            output: output,
            error: error,
            cancellationToken: global::System.Threading.CancellationToken.None
        );

        Assert.Equal(expected: 3, actual: status);
        Assert.Equal(expected: "run: the command line could not be read\n", actual: error.ToString());
        Assert.Empty(process.Calls);
    }

    [Fact]
    public static async Task ACommandLineThatDoesNotMatchTheArgumentsIsRefusedAsync()
    {
        FakeProcessImage process = new();
        string[] args = ["run", "exec", .. Options];
        List<byte[]> raw = [.. args.Select(Encoding.UTF8.GetBytes)];
        raw[3] = Encoding.ASCII.GetBytes("/other");

        (int status, _, string error) = await RunAsync(process: process, args: args, raw: raw);

        Assert.Equal(expected: 3, actual: status);
        Assert.Equal(expected: "run: the command line could not be read\n", actual: error);
        Assert.Empty(process.Calls);
    }

    [Fact]
    public static async Task AShorterCommandLineIsRefusedAsync()
    {
        FakeProcessImage process = new();
        string[] args = ["run", "exec", .. Options];

        (int status, _, _) = await RunAsync(
            process: process,
            args: args,
            raw: [.. args.Skip(1).Select(Encoding.UTF8.GetBytes)]
        );

        Assert.Equal(expected: 3, actual: status);
        Assert.Empty(process.Calls);
    }

    private static readonly string[] StartUp =
    [
        "--start-up",
        "--command",
        "/t/tool",
        "--env-file",
        "/c/.env",
        "--oneshot-dir",
        "/o",
        "--checkout-dir",
        "/o",
        "--user",
        "me",
        "--ssh-auth-sock",
        "/run/agent",
        "--state-dir",
        "/state",
        "--owner",
        "acme",
        "--config-dir",
        "/c",
        "--work",
        "/w",
        "--retention-days",
        "30",
        "--status-url",
        "file:///s/summary.json",
        "--mcp-url",
        "https://mcp/mcp",
        "--login-attempts",
        "3",
        "--login-delay",
        "2",
        "--component",
        "Git Operations",
        "--component",
        "Issues",
        "--serious-impact",
        "major",
        "--outage-status",
        "major_outage",
        "--priorities-url",
        "file:///f/feed.json",
        "--priorities-attempts",
        "3",
        "--priorities-delay",
        "2",
    ];

    [Fact]
    public static async Task CheckWithStartUpOnlyAnswersReadyAsync()
    {
        FakeProcessImage process = new();
        FakeStartUpTools tools = new();

        (int status, string output, _) = await RunAsync(
            process: process,
            args: ["run", "check", .. StartUp, .. Options],
            tools: tools
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: "ready\n", actual: output);
        Assert.Empty(tools.Calls);
    }

    [Theory]
    [InlineData("check", 6)]
    [InlineData("check", 8)]
    [InlineData("exec", 6)]
    [InlineData("exec", 8)]
    public static async Task ADirectoryThatIsNotUtf8IsRefusedAsync(string query, int index)
    {
        FakeProcessImage process = new();
        FakeStartUpTools tools = new();
        string[] args = ["run", query, .. StartUp, .. Options];
        args[index + 2] = "/\ufffd";
        List<byte[]> raw = [Encoding.ASCII.GetBytes("tool"), .. args.Select(Encoding.UTF8.GetBytes)];
        raw[index + 3] = [0x2f, 0xff];

        (int status, string output, string error) = await RunAsync(
            process: process,
            args: args,
            raw: raw,
            tools: tools
        );

        Assert.Equal(expected: 3, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.Equal(expected: "run: the oneshot or checkout directory is not UTF-8\n", actual: error);
        Assert.DoesNotContain(collection: process.Calls, filter: IsRestore);
        Assert.Equal(
            expected: StringComparer.Ordinal.Equals(x: query, y: "exec") ? ["stop /run/agent me"] : [],
            actual: tools.Calls
        );
    }

    [Theory]
    [InlineData("check", 30, "0")]
    [InlineData("check", 30, "x")]
    [InlineData("exec", 30, "1234567890")]
    [InlineData("exec", 30, "-1")]
    [InlineData("check", 30, "\u0663")]
    [InlineData("check", 32, "-1")]
    [InlineData("exec", 32, "1.5")]
    [InlineData("check", 32, "1234567890")]
    [InlineData("exec", 32, "\uff11")]
    public static async Task ALoginRetryValueThatIsNotAPlainNumberKeepsTheTickInBashAsync(
        string query,
        int index,
        string value
    )
    {
        FakeProcessImage process = new();
        FakeStartUpTools tools = new();
        string[] args = ["run", query, .. StartUp, .. Options];
        args[index] = value;

        (int status, string output, string error) = await RunAsync(process: process, args: args, tools: tools);

        Assert.Equal(expected: 3, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.Equal(expected: "run: the login retry count or delay is not a plain decimal number\n", actual: error);
        Assert.DoesNotContain(collection: process.Calls, filter: IsRestore);
    }

    [Theory]
    [InlineData("check", "--priorities-attempts", "0")]
    [InlineData("exec", "--priorities-attempts", "x")]
    [InlineData("check", "--priorities-attempts", "1234567890")]
    [InlineData("check", "--priorities-attempts", "\u0663")]
    [InlineData("exec", "--priorities-delay", "-1")]
    [InlineData("check", "--priorities-delay", " 2")]
    [InlineData("check", "--priorities-delay", "\uff12")]
    public static async Task APrioritiesRetryValueThatIsNotAPlainNumberKeepsTheTickInBashAsync(
        string query,
        string option,
        string value
    )
    {
        FakeProcessImage process = new();
        FakeStartUpTools tools = new();
        string[] args = ["run", query, .. StartUp, .. Options];
        int index = Array.IndexOf(array: args, value: option) + 1;
        args[index] = value;

        (int status, string output, string error) = await RunAsync(process: process, args: args, tools: tools);

        Assert.Equal(expected: 3, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.Equal(
            expected: "run: the priorities retry count or delay is not a plain decimal number\n",
            actual: error
        );
        Assert.DoesNotContain(collection: process.Calls, filter: IsRestore);
    }

    [Fact]
    public static async Task AWorkQueueThatCannotBeHandedBackIsNotNamedAsync()
    {
        FakeProcessImage process = new();
        FakeStartUpTools tools = new() { HandBackDescriptor = -1 };

        (int status, _, _) = await RunAsync(
            process: process,
            args: ["run", "exec", .. StartUp, .. Options],
            tools: tools
        );

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(expected: "setenv ORCHESTRATOR_RUN_GH_ME=steward", actual: process.Calls[^4]);
        Assert.Equal(expected: "unsetenv ORCHESTRATOR_RUN_WORK_QUEUE", actual: process.Calls[^3]);
    }

    [Fact]
    public static async Task AWorkQueueThatEndsTheRunStopsTheAgentAndRunsNoOneshotAsync()
    {
        FakeProcessImage process = new();
        FakeStartUpTools tools = new();
        tools.ToolAnswers["discovery work-queue"] = new([FakeStartUpTools.Answer(status: 3, output: string.Empty)]);

        (int status, _, string error) = await RunAsync(
            process: process,
            args: ["run", "exec", .. StartUp, .. Options],
            tools: tools
        );

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: "stop /run/agent me", actual: tools.Calls[^1]);
        Assert.DoesNotContain(collection: process.Calls, filter: static call =>
            call.StartsWith(value: "setenv", comparisonType: StringComparison.Ordinal)
            || StringComparer.Ordinal.Equals(x: call, y: "exec")
        );
    }

    [Theory]
    [InlineData("check", 30, "1")]
    [InlineData("check", 30, "999999999")]
    [InlineData("check", 32, "0")]
    [InlineData("check", 32, "000000007")]
    [InlineData("check", 44, "1")]
    [InlineData("check", 46, "0")]
    [InlineData("check", 46, "07")]
    public static async Task APlainRetryValueIsTakenAsync(string query, int index, string value)
    {
        FakeProcessImage process = new();
        FakeStartUpTools tools = new();
        string[] args = ["run", query, .. StartUp, .. Options];
        args[index] = value;

        (int status, string output, _) = await RunAsync(process: process, args: args, tools: tools);

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: "ready\n", actual: output);
    }

    [Theory]
    [InlineData("skip down\n", 0)]
    [InlineData("other\n", 1)]
    public static async Task AGateThatStopsTheRunStopsTheAgentAndRunsNoOneshotAsync(string answer, int expected)
    {
        FakeProcessImage process = new();
        FakeStartUpTools tools = new();
        tools.ToolAnswers["discovery github-gate"] = new([FakeStartUpTools.Answer(status: 0, output: answer)]);

        (int status, _, _) = await RunAsync(
            process: process,
            args: ["run", "exec", .. StartUp, .. Options],
            tools: tools
        );

        Assert.Equal(expected: expected, actual: status);
        Assert.Equal(expected: "stop /run/agent me", actual: tools.Calls[^1]);
        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.StartsWith(value: "tool github", comparisonType: StringComparison.Ordinal)
        );
        Assert.DoesNotContain(collection: process.Calls, filter: static call =>
            call.StartsWith(value: "setenv", comparisonType: StringComparison.Ordinal)
            || StringComparer.Ordinal.Equals(x: call, y: "exec")
        );
    }

    [Fact]
    public static async Task ALoginThatCannotBeFoundIsHandedOnEmptyAsync()
    {
        FakeProcessImage process = new() { ExecErrno = 2 };
        FakeStartUpTools tools = new();
        tools.ToolAnswers["github whoami"] = new([FakeStartUpTools.Answer(status: 1, output: string.Empty)]);

        (int status, _, _) = await RunAsync(
            process: process,
            args: ["run", "exec", .. StartUp, .. Options],
            tools: tools
        );

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(expected: "setenv ORCHESTRATOR_RUN_LOCKED=1", actual: process.Calls[^5]);
        Assert.Equal(expected: "setenv ORCHESTRATOR_RUN_GH_ME=", actual: process.Calls[^4]);
        Assert.Equal(expected: "setenv ORCHESTRATOR_RUN_WORK_QUEUE=10", actual: process.Calls[^3]);
    }

    [Theory]
    [InlineData("check")]
    [InlineData("exec")]
    public static async Task AConfigDirectoryThatIsNotUtf8IsRefusedAsync(string query)
    {
        const int index = 18;
        FakeProcessImage process = new();
        FakeStartUpTools tools = new();
        string[] args = ["run", query, .. StartUp, .. Options];
        args[index + 2] = "/�";
        List<byte[]> raw = [Encoding.ASCII.GetBytes("tool"), .. args.Select(Encoding.UTF8.GetBytes)];
        raw[index + 3] = [0x2f, 0xff];

        (int status, string output, string error) = await RunAsync(
            process: process,
            args: args,
            raw: raw,
            tools: tools
        );

        Assert.Equal(expected: 3, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.Equal(expected: "run: the config directory is not UTF-8\n", actual: error);
        Assert.DoesNotContain(collection: process.Calls, filter: IsRestore);
        Assert.Equal(
            expected: StringComparer.Ordinal.Equals(x: query, y: "exec") ? ["stop /run/agent me"] : [],
            actual: tools.Calls
        );
    }

    // Children of the checks are waited for one by one; with SIGCHLD ignored the kernel reaps them first
    [Theory]
    [InlineData("check", "0000000000010000")]
    [InlineData("exec", "0000000000010000")]
    [InlineData("check", "0000000000011002")]
    [InlineData("exec", "ffffffffffffffff")]
    public static async Task IgnoredSigchldIsRefusedWithTheStartUpChecksAsync(string query, string ignored)
    {
        FakeProcessImage process = new();
        FakeStartUpTools tools = new();
        string[] args = ["run", query, .. StartUp, .. Options];
        args[Array.IndexOf(array: args, value: "--ignored-signals") + 1] = ignored;

        (int status, string output, string error) = await RunAsync(process: process, args: args, tools: tools);

        Assert.Equal(expected: 3, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.Equal(expected: "run: SIGCHLD is ignored\n", actual: error);
        Assert.DoesNotContain(collection: process.Calls, filter: IsRestore);
        Assert.DoesNotContain(collection: tools.Calls, filter: static c =>
            c.StartsWith(value: "config ", comparisonType: StringComparison.Ordinal)
        );
    }

    [Fact]
    public static async Task IgnoredSigchldIsOnlyRefusedWithTheStartUpChecksAsync()
    {
        FakeProcessImage process = new();
        string[] args = ["run", "check", .. Options];
        args[Array.IndexOf(array: args, value: "--ignored-signals") + 1] = "0000000000010000";

        (int status, string output, _) = await RunAsync(process: process, args: args);

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: "ready\n", actual: output);
    }

    [Theory]
    [InlineData("check", 14)]
    [InlineData("check", 16)]
    [InlineData("exec", 14)]
    [InlineData("exec", 16)]
    public static async Task AStateDirectoryOrOwnerThatIsNotUtf8IsRefusedAsync(string query, int index)
    {
        FakeProcessImage process = new();
        FakeStartUpTools tools = new();
        string[] args = ["run", query, .. StartUp, .. Options];
        args[index + 2] = "a\ufffd";
        List<byte[]> raw = [Encoding.ASCII.GetBytes("tool"), .. args.Select(Encoding.UTF8.GetBytes)];
        raw[index + 3] = [0x61, 0xfe];

        (int status, string output, string error) = await RunAsync(
            process: process,
            args: args,
            raw: raw,
            tools: tools
        );

        Assert.Equal(expected: 3, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.Equal(expected: "run: the state directory or the owner is not UTF-8\n", actual: error);
        Assert.DoesNotContain(collection: process.Calls, filter: IsRestore);
        Assert.Equal(
            expected: StringComparer.Ordinal.Equals(x: query, y: "exec") ? ["stop /run/agent me"] : [],
            actual: tools.Calls
        );
    }

    [Fact]
    public static async Task ACheckRefusesARunLockTheToolCannotTakeAsBashDoesAsync()
    {
        FakeStartUpTools tools = new();
        tools.Variables["LANGUAGE"] = "de";

        (int status, string output, string error) = await RunAsync(
            process: new(),
            args: ["run", "check", .. StartUp, .. Options],
            tools: tools
        );

        Assert.Equal(expected: 3, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.Equal(expected: "run: LANGUAGE is set\n", actual: error);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static async Task AnExecThatCannotTakeTheRunLockAsBashDoesLeavesItAndTheDigestToBashAsync(bool refused)
    {
        FakeProcessImage process = new() { ExecErrno = 2 };
        FakeStartUpTools tools = new();
        tools.Git["/o"] = FakeStartUpTools.Answer(status: 0, output: "abc\n");

        if (refused)
        {
            tools.Variables["LANGUAGE"] = "de";
        }
        else
        {
            tools.Unopenable.Add("/state/locks/acme.lock");
        }

        _ = await RunAsync(
            process: process,
            args: ["run", "exec", .. StartUp, .. Options, "--owner", "x"],
            tools: tools
        );

        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.StartsWith("flock", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.StartsWith("state ", StringComparison.Ordinal)
        );
        Assert.Equal(
            expected: refused ? 0 : 2,
            actual: tools.Calls.Count(static call => call.Contains("/state/locks", StringComparison.Ordinal))
        );
        Assert.Equal(expected: "setenv ORCHESTRATOR_RUN_LOCKED=0", actual: process.Calls[^4]);
        Assert.Equal(expected: "unsetenv ORCHESTRATOR_RUN_WORK_QUEUE", actual: process.Calls[^3]);
        Assert.DoesNotContain(collection: process.Calls, filter: static call =>
            call.StartsWith(value: "setenv ORCHESTRATOR_RUN_GH_ME", comparisonType: StringComparison.Ordinal)
        );
        Assert.Equal(expected: "exec", actual: process.Calls[^1]);
    }

    [Fact]
    public static async Task ExecWithStartUpChecksThenRunsOneshotAsync()
    {
        FakeProcessImage process = new() { ExecErrno = 2 };
        FakeStartUpTools tools = new();
        tools.Git["/o"] = FakeStartUpTools.Answer(status: 0, output: "abc\n");

        (int status, _, string error) = await RunAsync(
            process: process,
            args: ["run", "exec", .. StartUp, .. Options, "--owner", "x"],
            tools: tools
        );

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(expected: "run: /o/oneshot could not be run (errno 2)\n", actual: error);
        Assert.Equal(
            expected:
            [
                "config required-tools",
                "config env",
                "git /o rev-parse --short HEAD",
                "config validate --config-dir /c --uid 1000 --owner acme --missing GIT_USER_NAME"
                    + " --missing GIT_USER_EMAIL --missing GIT_SIGNING_KEY",
                "config disk-space --work /w --home ",
                "mkdir -p /state/locks",
                "open /state/locks/acme.lock at 9",
                "flock 9",
                "mkdir -p /state/acme",
                "open /state/acme/.digest.lock at 10",
                "flock 10",
                "state digest-due --state-dir /state --owner acme --today 2025-12-17 --retention-days 30 --ctype "
                    + " --collate ",
                "close 10",
                "tool discovery github-gate --url file:///s/summary.json --component Git Operations --component Issues"
                    + " --serious-impact major --outage-status major_outage",
                "tool github repo-invitations --owner acme",
                "tool github whoami",
                "$(mktemp)",
                "tool discovery work-queue --url file:///f/feed.json --user steward --owner acme --skip-repos "
                    + " --attempts 3 --delay-secs 2 >/tmp/tmp.q",
                "hand-back /tmp/tmp.q",
                "rm -f /tmp/tmp.q",
                "keep 10",
                "stop /run/agent me",
            ],
            actual: tools.Calls
        );
        Assert.Equal(expected: "setenv ORCHESTRATOR_RUN_LOCKED=1", actual: process.Calls[^5]);
        Assert.Equal(expected: "setenv ORCHESTRATOR_RUN_GH_ME=steward", actual: process.Calls[^4]);
        Assert.Equal(expected: "setenv ORCHESTRATOR_RUN_WORK_QUEUE=10", actual: process.Calls[^3]);
        Assert.Equal(expected: "exec", actual: process.Calls[^1]);
        Assert.Contains(collection: process.Calls, filter: static call =>
            StringComparer.Ordinal.Equals(x: call, y: "setenv ORCHESTRATOR_RUN_CGROUP_PARENT=")
        );
    }

    [Fact]
    public static async Task AFailedStartUpCheckStopsTheAgentAndNeverRunsOneshotAsync()
    {
        FakeProcessImage process = new();
        FakeStartUpTools tools = new() { RequiredTools = FakeStartUpTools.Answer(status: 0, output: "missing jq\n") };

        (int status, string output, string error) = await RunAsync(
            process: process,
            args: ["run", "exec", .. StartUp, .. Options],
            tools: tools
        );

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: ["config required-tools", "stop /run/agent me"], actual: tools.Calls);
        Assert.Contains(collection: process.Calls, filter: IsRestore);
        Assert.DoesNotContain(collection: process.Calls, filter: static call =>
            StringComparer.Ordinal.Equals(x: call, y: "exec")
        );
    }

    [Fact]
    public static async Task ExecWithoutStartUpChecksNothingAndStopsNothingAsync()
    {
        FakeProcessImage process = new() { ExecErrno = 2 };
        FakeStartUpTools tools = new();

        (int status, _, _) = await RunAsync(process: process, args: ["run", "exec", .. Options], tools: tools);

        Assert.Equal(expected: 1, actual: status);
        Assert.Empty(tools.Calls);
    }

    [Theory]
    [InlineData("check")]
    [InlineData("exec")]
    public static async Task ACgroupThatIsNotUtf8KeepsTheTickInBashAsync(string query)
    {
        FakeProcessImage process = new();
        FakeStartUpTools tools = new();
        tools.Readable["/proc/self/cgroup"] = [0x30, 0x3a, 0x3a, 0x2f, 0xff, 0x0a];

        (int status, string output, string error) = await RunAsync(
            process: process,
            args: ["run", query, .. StartUp, .. Options],
            tools: tools
        );

        Assert.Equal(expected: 3, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.Equal(expected: "run: the process's cgroup is not UTF-8\n", actual: error);
        Assert.DoesNotContain(collection: process.Calls, filter: IsRestore);
    }

    [Fact]
    public static async Task ExecHandsTheCgroupParentToOneshotAsync()
    {
        FakeProcessImage process = new() { ExecErrno = 2 };
        FakeStartUpTools tools = new();
        tools.Readable["/proc/self/cgroup"] = "0::/system.slice/o.service/0\n"u8.ToArray();

        (int status, _, _) = await RunAsync(
            process: process,
            args: ["run", "exec", .. StartUp, .. Options],
            tools: tools
        );

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(
            expected: "setenv ORCHESTRATOR_RUN_CGROUP_PARENT=/system.slice/o.service",
            actual: process.Calls[^6]
        );
        Assert.Equal(expected: "exec", actual: process.Calls[^1]);
    }

    [Theory]
    [InlineData("1\n", 0)]
    [InlineData("x\n", 1)]
    public static async Task ADiskSpaceGuardThatStopsTheRunStopsTheAgentAndRunsNoOneshotAsync(
        string available,
        int expected
    )
    {
        FakeProcessImage process = new();
        FakeStartUpTools tools = new() { DiskSpace = FakeStartUpTools.Answer(status: 0, output: available) };

        (int status, _, _) = await RunAsync(
            process: process,
            args: ["run", "exec", .. StartUp, .. Options],
            tools: tools
        );

        Assert.Equal(expected: expected, actual: status);
        Assert.Equal(expected: "stop /run/agent me", actual: tools.Calls[^1]);
        Assert.DoesNotContain(collection: process.Calls, filter: static call =>
            call.StartsWith(value: "setenv", comparisonType: StringComparison.Ordinal)
            || StringComparer.Ordinal.Equals(x: call, y: "exec")
        );
    }

    [Fact]
    public static async Task ACgroupParentThatCannotBeSetLosesTheTickAsync()
    {
        FakeProcessImage process = new() { SetVariableAnswer = "no memory" };

        (int status, _, string error) = await RunAsync(
            process: process,
            args: ["run", "exec", .. StartUp, .. Options],
            tools: new FakeStartUpTools()
        );

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(expected: "run: no memory\n", actual: error);
        Assert.DoesNotContain(collection: process.Calls, filter: static call =>
            StringComparer.Ordinal.Equals(x: call, y: "exec")
        );
    }

    // --child (slice 117 of ~123): spawned as the exec would have run it, waited for, ended as it ended
    [Fact]
    public static async Task ChildRunsOneshotWaitsForItAndEndsWithItsStatusAsync()
    {
        FakeProcessImage process = new() { WaitAnswer = 3 << 8 };

        (int status, string output, string error) = await RunAsync(
            process: process,
            args: ["run", "exec", "--child", .. Options, "--owner", "acme"]
        );

        Assert.Equal(expected: 3, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(
            expected:
            [
                "can-run " + Convert.ToHexStringLower("/o/oneshot"u8),
                "hard-limit",
                "unsetenv ORCHESTRATOR_RUN_LOOP",
                "restore 1000 2 1024",
                "spawn 2",
                "wait 4321",
                "end-as 300",
            ],
            actual: process.Calls
        );
        Assert.Equal(expected: "/o/oneshot"u8.ToArray(), actual: process.SpawnPath);
        Assert.NotNull(process.SpawnArguments);
        Assert.Equal(
            expected: ["/o/oneshot"u8.ToArray(), "--owner"u8.ToArray(), "acme"u8.ToArray()],
            actual: process.SpawnArguments
        );
        Assert.Equal(expected: 0x7780ea07UL, actual: process.Forwarded);
    }

    [Fact]
    public static async Task ChildEndedByASignalEndsTheRunByItAsync()
    {
        FakeProcessImage process = new() { WaitAnswer = 15 };

        (int status, _, string error) = await RunAsync(process: process, args: ["run", "exec", "--child", .. Options]);

        Assert.Equal(expected: 143, actual: status);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: "end-as f", actual: process.Calls[^1]);
    }

    [Fact]
    public static async Task ASignalBashIgnoredIsNotSentOnAsync()
    {
        FakeProcessImage process = new();
        string[] args = ["run", "exec", "--child", .. Options];
        args[6] = "0000000000004001";

        (int status, _, _) = await RunAsync(process: process, args: args);

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: 0x7780aa06UL, actual: process.Forwarded);
    }

    [Fact]
    public static async Task AChildThatCannotBeStartedIsNotWaitedForAsync()
    {
        FakeProcessImage process = new() { SpawnAnswer = -13 };

        (int status, _, string error) = await RunAsync(process: process, args: ["run", "exec", "--child", .. Options]);

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(expected: "run: /o/oneshot could not be run (errno 13)\n", actual: error);
        Assert.Equal(expected: "spawn 2", actual: process.Calls[^1]);
    }

    [Fact]
    public static async Task AChildThatCannotBeWaitedForEndsTheRunAsync()
    {
        FakeProcessImage process = new() { WaitAnswer = -10 };

        (int status, _, string error) = await RunAsync(process: process, args: ["run", "exec", "--child", .. Options]);

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(expected: "run: /o/oneshot could not be waited for (errno 10)\n", actual: error);
        Assert.DoesNotContain(collection: process.Calls, filter: static call =>
            call.StartsWith(value: "end-as", comparisonType: StringComparison.Ordinal)
        );
    }

    [Fact]
    public static async Task AChildAfterTheStartUpGetsTheWorkQueueAndKeepsTheAgentAsync()
    {
        FakeProcessImage process = new() { WaitAnswer = 1 << 8 };
        FakeStartUpTools tools = new();

        (int status, _, _) = await RunAsync(
            process: process,
            args: ["run", "exec", "--child", .. StartUp, .. Options],
            tools: tools
        );

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(expected: "setenv ORCHESTRATOR_RUN_WORK_QUEUE=10", actual: process.Calls[^7]);
        Assert.Equal(expected: "unsetenv ORCHESTRATOR_RUN_LOOP", actual: process.Calls[^6]);
        Assert.Equal(expected: "restore 1000 2 1024", actual: process.Calls[^5]);
        Assert.Equal(expected: "spawn 2", actual: process.Calls[^4]);
        Assert.Equal(expected: "close 10", actual: process.Calls[^3]);
        Assert.Equal(expected: "wait 4321", actual: process.Calls[^2]);
        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.StartsWith(value: "stop ", comparisonType: StringComparison.Ordinal)
        );
    }

    [Fact]
    public static async Task AChildAfterTheStartUpThatCannotBeStartedStopsTheAgentAsync()
    {
        FakeProcessImage process = new() { SpawnAnswer = -2 };
        FakeStartUpTools tools = new();

        (int status, _, _) = await RunAsync(
            process: process,
            args: ["run", "exec", "--child", .. StartUp, .. Options],
            tools: tools
        );

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(expected: "close 10", actual: process.Calls[^1]);
        Assert.Equal(expected: "stop /run/agent me", actual: tools.Calls[^1]);
    }

    [Theory]
    [InlineData("check")]
    [InlineData("exec")]
    public static async Task AChildIsNotRunWithSigchldIgnoredAsync(string query)
    {
        FakeProcessImage process = new();
        string[] args = ["run", query, "--child", .. Options];
        args[6] = "0000000000010000";

        (int status, string output, string error) = await RunAsync(process: process, args: args);

        Assert.Equal(expected: 3, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.Equal(expected: "run: SIGCHLD is ignored\n", actual: error);
        Assert.Empty(process.Calls);
    }

    // --loop (slice 118 of ~123): the child is told where the loop's channel is, and the wait drives its loop over the
    // items of the work queue the start-up read
    [Fact]
    public static async Task ALoopChildGetsTheChannelAndTheWaitDrivesItsLoopAsync()
    {
        FakeProcessImage process = new() { WaitAnswer = 0 };
        FakeStartUpTools tools = new();
        tools.ToolAnswers["discovery work-queue"] = new([FakeStartUpTools.Answer(status: 0, output: TwoItems)]);

        (int status, _, string error) = await RunAsync(
            process: process,
            args: ["run", "exec", "--child", "--loop", .. StartUp, .. Options],
            tools: tools
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: "loop-channel", actual: process.Calls[^7]);
        Assert.Equal(expected: "setenv ORCHESTRATOR_RUN_LOOP=5:8", actual: process.Calls[^6]);
        Assert.Equal(expected: "restore 1000 2 1024", actual: process.Calls[^5]);
        Assert.Equal(expected: "spawn 2", actual: process.Calls[^4]);
        Assert.Equal(expected: "close 10", actual: process.Calls[^3]);
        Assert.Equal(expected: "wait 4321 loop", actual: process.Calls[^2]);
        Assert.NotNull(process.Loop);
        Assert.Equal(expected: process.Channel, actual: process.Loop.Channel);
        Assert.Equal(
            expected: "item\\00\\0item\\01\\0end\\0",
            actual: Escaped(process.Loop.Skeleton.Take("next\00\0next\01\0next\02\0"u8))
        );
    }

    [Fact]
    public static async Task ALoopChildWithNoWorkQueueHandedBackGetsNoChannelAsync()
    {
        FakeProcessImage process = new();
        FakeStartUpTools tools = new() { HandBackDescriptor = -1 };

        (int status, _, _) = await RunAsync(
            process: process,
            args: ["run", "exec", "--child", "--loop", .. StartUp, .. Options],
            tools: tools
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.DoesNotContain(expected: "loop-channel", collection: process.Calls, comparer: StringComparer.Ordinal);
        Assert.Contains(
            expected: "unsetenv ORCHESTRATOR_RUN_LOOP",
            collection: process.Calls,
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(expected: "wait 4321", actual: process.Calls[^2]);
        Assert.Null(process.Loop);
    }

    [Fact]
    public static async Task ALoopChildWhoseChannelCannotBeMadeRunsWithoutItAsync()
    {
        FakeProcessImage process = new() { Channel = null };

        (int status, _, string error) = await RunAsync(
            process: process,
            args: ["run", "exec", "--child", "--loop", .. StartUp, .. Options],
            tools: new FakeStartUpTools()
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: "loop-channel", actual: process.Calls[^7]);
        Assert.Equal(expected: "unsetenv ORCHESTRATOR_RUN_LOOP", actual: process.Calls[^6]);
        Assert.Equal(expected: "wait 4321", actual: process.Calls[^2]);
    }

    [Fact]
    public static async Task ALoopChannelThatCannotBeNamedStopsTheRunBeforeTheChildAsync()
    {
        FakeProcessImage process = new() { SetVariableAnswer = "no room" };
        FakeStartUpTools tools = new();

        (int status, _, string error) = await RunAsync(
            process: process,
            args: ["run", "exec", "--child", "--loop", .. StartUp, .. Options],
            tools: tools
        );

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(expected: "run: no room\n", actual: error);
        Assert.DoesNotContain(collection: process.Calls, filter: static call =>
            call.StartsWith(value: "spawn", comparisonType: StringComparison.Ordinal)
        );
    }

    // Two items, no ignored entries: ok, 2, the list, 0, four fields an item, a gate an item
    private const string TwoItems = "ok\02\0[]\00\01\0Issue\0a/b\01\02\0PullRequest\0a/c\02\0ok\0bad-id\0";

    private static string Escaped(byte[]? bytes)
    {
        return bytes is null
            ? "(null)"
            : Encoding
                .ASCII.GetString(bytes)
                .Replace(oldValue: "\0", newValue: "\\0", comparisonType: StringComparison.Ordinal);
    }

    [Fact]
    public static async Task WithoutChildExecStillReplacesTheProcessAsync()
    {
        FakeProcessImage process = new();

        (int status, _, _) = await RunAsync(process: process, args: ["run", "exec", .. Options]);

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(expected: "exec", actual: process.Calls[^1]);
        Assert.DoesNotContain(collection: process.Calls, filter: static call =>
            call.StartsWith(value: "spawn", comparisonType: StringComparison.Ordinal)
        );
    }

    private static bool IsRestore(string call)
    {
        return call.StartsWith(value: "restore", comparisonType: StringComparison.Ordinal);
    }

    // Start-up checks for a command line the runner refuses before any check
    private static StartUpChecks Unused()
    {
        return new(tools: new FakeStartUpTools(), log: new FakeBashLog());
    }

    private static async Task<(int Status, string Output, string Error)> RunAsync(
        FakeProcessImage process,
        string[] args,
        IReadOnlyList<byte[]>? raw = null,
        FakeStartUpTools? tools = null
    )
    {
        IReadOnlyList<ReadOnlyMemory<byte>> line =
        [
            .. (raw ?? [Encoding.ASCII.GetBytes("tool"), .. args.Select(Encoding.UTF8.GetBytes)]).Select(
                static bytes => new ReadOnlyMemory<byte>(bytes)
            ),
        ];
        RunCommandRunner runner = new(
            process: process,
            rawArguments: () => line,
            startUp: new(tools: tools ?? new FakeStartUpTools(), log: new FakeBashLog())
        );
        using StringWriter output = new();
        using StringWriter error = new();

        int status = await runner.RunAsync(
            args: args,
            output: output,
            error: error,
            cancellationToken: global::System.Threading.CancellationToken.None
        );

        return (status, output.ToString(), error.ToString());
    }
}
