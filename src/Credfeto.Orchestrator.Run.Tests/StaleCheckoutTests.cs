using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

public sealed class StaleCheckoutTests : TestBase
{
    private const string COMMAND = "/s/bin/current/Credfeto.Orchestrator.Cmd";

    private const string ONESHOT_DIR = "/o";

    private const string STALE =
        "warn This checkout is 3 commit(s) behind origin/main \u2014 the self-update step did not converge "
        + "(see ai/local/debugging.instructions.md State Inventory #1)";

    private const string STATE_FILE = "/state/.self_update_stale_acme.state";

    private const string CURL_ARGS =
        "curl --silent --fail --max-time 5 -H Content-Type: application/json -d {\"payload\":1} ";

    private const string PAYLOAD =
        "discord payload self-update-stale --title Self-Update Stale [acme] --head-sha abc --behind 3";

    private const string RECORD = "record /state " + STATE_FILE + " 1766000000\n";

    [Fact]
    public async Task WithoutTheUnitsMarkTheCheckoutIsNotAskedAboutAsync()
    {
        FakeStartUpTools tools = Tools(webhook: "https://a");
        tools.Variables.Clear();

        (bool carryOn, FakeBashLog log) = await this.RunAsync(tools);

        Assert.True(condition: carryOn, userMessage: "the run carries on");
        Assert.DoesNotContain(collection: tools.Calls, filter: IsBehind);
        Assert.Equal(expected: ["info oneshot version: abc", "info Fetching priorities from ..."], actual: log.Lines);
    }

    [Fact]
    public async Task AnEmptyMarkIsNoMarkAsync()
    {
        FakeStartUpTools tools = Tools(webhook: "https://a");
        tools.Variables["ORCHESTRATOR_SELF_UPDATE_MANAGED"] = string.Empty;

        (bool carryOn, _) = await this.RunAsync(tools);

        Assert.True(condition: carryOn, userMessage: "the run carries on");
        Assert.DoesNotContain(collection: tools.Calls, filter: IsBehind);
    }

    [Theory]
    [InlineData(1, "")]
    [InlineData(128, "5\n")]
    [InlineData(129, "")]
    [InlineData(0, "0\n")]
    [InlineData(0, "")]
    [InlineData(0, "-2\n")]
    public async Task ACountThatIsNotAboveZeroCarriesOnSilentlyAsync(int status, string output)
    {
        FakeStartUpTools tools = Tools(
            webhook: "https://a",
            behind: FakeStartUpTools.Answer(status: status, output: output)
        );

        (bool carryOn, FakeBashLog log) = await this.RunAsync(tools);

        Assert.True(condition: carryOn, userMessage: "the run carries on");
        Assert.Equal(expected: ["info oneshot version: abc", "info Fetching priorities from ..."], actual: log.Lines);
        Assert.Equal(expected: "behind /o", actual: tools.UpToLock[^3]);
        Assert.Equal(expected: "config disk-space --work /w --home /h", actual: tools.UpToLock[^1]);
        Assert.StartsWith(
            expectedStartString: "config validate ",
            actualString: tools.UpToLock[^2],
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(125)]
    public async Task NoAnswerIsWarnedAboutAndCarriesOnAsync(int status)
    {
        FakeStartUpTools tools = Tools(
            webhook: "https://a",
            behind: FakeStartUpTools.Answer(status: status, output: "4\n")
        );

        (bool carryOn, FakeBashLog log) = await this.RunAsync(tools);

        Assert.True(condition: carryOn, userMessage: "the run carries on");
        Assert.Equal(
            expected: "warn "
                + COMMAND
                + " git commits-behind gave no answer (exit "
                + status.ToString(CultureInfo.InvariantCulture)
                + "); treating it as unreadable",
            actual: log.Lines[^2]
        );
    }

    [Fact]
    public async Task ABehindCheckoutWithoutAWebhookWarnsAndStopsAsync()
    {
        FakeStartUpTools tools = Tools(webhook: null);

        (bool carryOn, FakeBashLog log) = await this.RunAsync(tools);

        Assert.False(condition: carryOn, userMessage: "the run stops");
        Assert.Equal(expected: ["info oneshot version: abc", STALE], actual: log.Lines);
        Assert.Equal(expected: "behind /o", actual: tools.UpToLock[^1]);
    }

    [Fact]
    public async Task ABehindCheckoutSendsTheNoticeAndRecordsItAsync()
    {
        FakeStartUpTools tools = Tools(webhook: "https://a");

        (bool carryOn, FakeBashLog log) = await this.RunAsync(tools);

        Assert.False(condition: carryOn, userMessage: "the run stops");
        Assert.Equal(expected: ["info oneshot version: abc", STALE], actual: log.Lines);
        Assert.Equal(
            expected: ["behind /o", PAYLOAD, CURL_ARGS + "https://a >null", RECORD],
            actual: tools.UpToLock[^4..]
        );
    }

    [Fact]
    public async Task WithoutAnOwnerTheNoticeIsGlobalAsync()
    {
        FakeStartUpTools tools = Tools(webhook: "https://a");

        (bool carryOn, _) = await this.RunAsync(tools: tools, owner: string.Empty);

        Assert.False(condition: carryOn, userMessage: "the run stops");
        Assert.Equal(
            expected:
            [
                "discord payload self-update-stale --title Self-Update Stale --head-sha abc --behind 3",
                CURL_ARGS + "https://a >null",
                "record /state /state/.self_update_stale__global.state 1766000000\n",
            ],
            actual: tools.UpToLock[^3..]
        );
    }

    [Fact]
    public async Task APinnedRunNamesTheCheckoutsCommitAsync()
    {
        FakeStartUpTools tools = Tools(webhook: "https://a");
        tools.Git["/k"] = FakeStartUpTools.Answer(status: 0, output: "def\n");
        tools.Git[ONESHOT_DIR] = FakeStartUpTools.Answer(status: 0, output: "abc\n");

        (bool carryOn, _) = await this.RunAsync(tools: tools, checkout: "/k");

        Assert.False(condition: carryOn, userMessage: "the run stops");
        Assert.Contains(
            expected: PAYLOAD.Replace("abc", "def", StringComparison.Ordinal),
            collection: tools.Calls,
            comparer: StringComparer.Ordinal
        );
    }

    [Theory]
    [InlineData("1765999000\n", false)]
    [InlineData("1765996401", false)]
    [InlineData("1765996400\n", true)]
    [InlineData("  1765999999 \t\nx\n", false)]
    [InlineData("1766999999\n", false)]
    [InlineData("176599\u00009900\n", false)]
    [InlineData("", true)]
    [InlineData("x1765999999\n", true)]
    [InlineData("1765 999999\n", true)]
    [InlineData("\n1765999999\n", true)]
    [InlineData("0\n", true)]
    [InlineData("99999999999999999999\n", false)]
    public async Task TheNoticeIsSentAtMostOnceAnHourAsync(string recorded, bool sent)
    {
        FakeStartUpTools tools = Tools(webhook: "https://a");
        tools.Files[STATE_FILE] = Encoding.UTF8.GetBytes(recorded);

        (bool carryOn, FakeBashLog log) = await this.RunAsync(tools);

        Assert.False(condition: carryOn, userMessage: "the run stops");
        Assert.Equal(expected: ["info oneshot version: abc", STALE], actual: log.Lines);
        Assert.Equal(expected: sent, actual: tools.Calls.Contains(value: RECORD, comparer: StringComparer.Ordinal));
        Assert.Equal(expected: sent, actual: tools.Calls.Contains(value: PAYLOAD, comparer: StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("08\n")]
    [InlineData("0019\n")]
    public async Task ATimeBashsArithmeticFailsOnSendsNothingAsync(string recorded)
    {
        FakeStartUpTools tools = Tools(webhook: "https://a");
        tools.Files[STATE_FILE] = Encoding.UTF8.GetBytes(recorded);

        (bool carryOn, FakeBashLog log) = await this.RunAsync(tools);

        Assert.False(condition: carryOn, userMessage: "the run stops");
        Assert.Equal(
            expected:
            [
                "info oneshot version: abc",
                STALE,
                "warn Discord: the time in " + STATE_FILE + " is not a number bash can read; not sending the notice",
            ],
            actual: log.Lines
        );
        Assert.Equal(expected: "behind /o", actual: tools.UpToLock[^1]);
    }

    [Fact]
    public async Task APayloadTheToolCannotBuildIsWarnedAboutAndNothingIsSentAsync()
    {
        FakeStartUpTools tools = Tools(webhook: "https://a", discord: FakeStartUpTools.Answer(status: 3, output: ""));

        (bool carryOn, FakeBashLog log) = await this.RunAsync(tools);

        Assert.False(condition: carryOn, userMessage: "the run stops");
        Assert.Equal(
            expected:
            [
                "info oneshot version: abc",
                STALE,
                "warn " + COMMAND + " discord payload self-update-stale failed (exit 3)",
                "warn Discord: failed to build self-update-stale payload",
            ],
            actual: log.Lines
        );
        Assert.Equal(expected: PAYLOAD, actual: tools.UpToLock[^1]);
    }

    [Fact]
    public async Task ThePayloadLosesItsTrailingNewlinesAndNulsAsync()
    {
        FakeStartUpTools tools = Tools(
            webhook: "https://a",
            discord: FakeStartUpTools.Answer(status: 0, output: "{\"p\"\0:1}\n\n")
        );

        _ = await this.RunAsync(tools);

        Assert.Equal(
            expected: "curl --silent --fail --max-time 5 -H Content-Type: application/json -d {\"p\":1} "
                + "https://a >null",
            actual: tools.UpToLock[^2]
        );
    }

    [Theory]
    [InlineData("https://a https://b\thttps://c", "7,0,22", true, "1 of 3,3 of 3")]
    [InlineData("https://a\t\thttps://b", "6,6", false, "1 of 2,2 of 2")]
    [InlineData(" https://a ", "6", false, "")]
    [InlineData("https://a", "0", true, "-")]
    public async Task EachTargetIsPostedToAndAFailedOneWarnedAboutByPositionAsync(
        string webhook,
        string statuses,
        bool recorded,
        string failures
    )
    {
        FakeStartUpTools tools = Tools(webhook: webhook);

        int[] codes = [.. statuses.Split(',').Select(static code => int.Parse(code, CultureInfo.InvariantCulture))];

        foreach (int code in codes)
        {
            tools.CurlStatuses.Enqueue(code);
        }

        (_, FakeBashLog log) = await this.RunAsync(tools);

        List<string> expected = ["info oneshot version: abc", STALE];

        if (failures.Length == 0)
        {
            expected.Add("warn Discord webhook notification failed");
        }
        else if (!StringComparer.Ordinal.Equals(x: failures, y: "-"))
        {
            foreach (string failure in failures.Split(','))
            {
                expected.Add("warn Discord webhook notification failed (target " + failure + ")");
            }
        }

        Assert.Equal(expected: expected, actual: log.Lines);
        Assert.Equal(expected: codes.Length, actual: tools.CurlExports.Count);
        Assert.Equal(expected: recorded, actual: tools.Calls.Contains(value: RECORD, comparer: StringComparer.Ordinal));
    }

    [Fact]
    public async Task AWebhookOfOnlyWhiteSpaceBuildsThePayloadAndPostsNothingAsync()
    {
        FakeStartUpTools tools = Tools(webhook: " \t ");

        (_, FakeBashLog log) = await this.RunAsync(tools);

        Assert.Equal(expected: ["info oneshot version: abc", STALE], actual: log.Lines);
        Assert.Equal(expected: PAYLOAD, actual: tools.UpToLock[^1]);
    }

    [Fact]
    public async Task TheLastWebhookSetWinsAndCurlGetsTheExportsAsync()
    {
        FakeStartUpTools tools = Tools(
            webhook: null,
            env: "set DISCORD_WEBHOOK_URL=https://old\nexport GH_HOST=h=1\nset DISCORD_WEBHOOK_URL=https://new\n"
                + "export GH_TOKEN=t\n"
        );

        _ = await this.RunAsync(tools);

        Assert.Contains(
            expected: CURL_ARGS + "https://new >null",
            collection: tools.Calls,
            comparer: StringComparer.Ordinal
        );
        Assert.Equal(
            expected: "GH_HOST=h=1|GH_TOKEN=t",
            actual: string.Join(
                separator: '|',
                values: tools.CurlExports[0].Select(static e => e.Name + "=" + Encoding.UTF8.GetString(e.Value.Span))
            )
        );
    }

    [Fact]
    public async Task ALaterEmptyWebhookClearsItAsync()
    {
        FakeStartUpTools tools = Tools(
            webhook: null,
            env: "set DISCORD_WEBHOOK_URL=https://a\nset DISCORD_WEBHOOK_URL=\n"
        );

        (bool carryOn, _) = await this.RunAsync(tools);

        Assert.False(condition: carryOn, userMessage: "the run stops");
        Assert.Equal(expected: "behind /o", actual: tools.UpToLock[^1]);
    }

    private static bool IsBehind(string call)
    {
        return call.StartsWith(value: "behind", comparisonType: StringComparison.Ordinal);
    }

    private static FakeStartUpTools Tools(
        string? webhook,
        ToolAnswer? behind = null,
        ToolAnswer? discord = null,
        string env = ""
    )
    {
        FakeStartUpTools tools = new()
        {
            Behind = behind ?? FakeStartUpTools.Answer(status: 0, output: "3\n"),
            Discord = discord ?? FakeStartUpTools.Answer(status: 0, output: "{\"payload\":1}\n"),
            Env = FakeStartUpTools.Answer(
                status: 0,
                output: (webhook is null ? string.Empty : "set DISCORD_WEBHOOK_URL=" + webhook + "\n") + env
            ),
        };
        tools.Variables["ORCHESTRATOR_SELF_UPDATE_MANAGED"] = "1";
        tools.Git[ONESHOT_DIR] = FakeStartUpTools.Answer(status: 0, output: "abc\n");

        return tools;
    }

    private async Task<(bool CarryOn, FakeBashLog Log)> RunAsync(
        FakeStartUpTools tools,
        string owner = "acme",
        string checkout = ONESHOT_DIR
    )
    {
        FakeBashLog log = new();
        StartUpValues values = new(
            Command: Encoding.UTF8.GetBytes(COMMAND),
            EnvFile: Encoding.UTF8.GetBytes("/c/.env"),
            OneshotDirectory: ONESHOT_DIR,
            CheckoutDirectory: checkout,
            OneshotDirectoryBytes: Encoding.UTF8.GetBytes(ONESHOT_DIR),
            CheckoutDirectoryBytes: Encoding.UTF8.GetBytes(checkout),
            User: "me",
            StateDirectory: "/state",
            Owner: owner,
            Path: "/p",
            Home: "/h",
            SshAuthSock: null,
            ConfigDirectory: "/c",
            ConfigDirectoryBytes: Encoding.UTF8.GetBytes("/c"),
            SshAuthSockBytes: null,
            BlockedSignals: 0,
            Work: "/w",
            RetentionDays: "30"
        );
        StartUpOutcome outcome = await new StartUpChecks(tools: tools, log: log).RunAsync(
            values: values,
            cancellationToken: this.CancellationToken()
        );

        return (outcome.StopStatus is null, log);
    }
}
