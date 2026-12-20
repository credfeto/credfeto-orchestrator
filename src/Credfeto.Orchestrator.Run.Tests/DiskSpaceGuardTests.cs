using System;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

public sealed class DiskSpaceGuardTests : TestBase
{
    private const string COMMAND = "/s/bin/current/Credfeto.Orchestrator.Cmd";

    private const string ASK = "config disk-space --work /w --home /h";

    private const string SKIPPED = "warn Insufficient disk space — skipping all work this cycle";

    private const string STATE = "/state/.low_disk_space_acme.state";

    [Theory]
    [InlineData("10485760\n")]
    [InlineData("10485760")]
    [InlineData("99999999999\n\n")]
    public async Task EnoughSpaceCarriesOnSayingNothingAsync(string available)
    {
        FakeStartUpTools tools = new() { DiskSpace = FakeStartUpTools.Answer(status: 0, output: available) };

        (int? stopped, FakeBashLog log) = await this.RunAsync(tools: tools, webhook: "https://h/x");

        Assert.Null(stopped);
        Assert.Equal(expected: [ASK], actual: tools.Calls);
        Assert.Empty(log.Lines);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n")]
    [InlineData("\0")]
    public async Task NoNumberWarnsAndCarriesOnAsync(string available)
    {
        FakeStartUpTools tools = new() { DiskSpace = FakeStartUpTools.Answer(status: 0, output: available) };

        (int? stopped, FakeBashLog log) = await this.RunAsync(tools: tools, webhook: "https://h/x");

        Assert.Null(stopped);
        Assert.Equal(expected: ["warn Could not determine available disk space — proceeding"], actual: log.Lines);
    }

    [Theory]
    [InlineData(3, "", " config disk-space gave no answer")]
    [InlineData(2, "1\n", " config disk-space gave no answer")]
    [InlineData(0, "12 \n", " config disk-space printed a line oneshot does not apply")]
    [InlineData(0, "1\n2\n", " config disk-space printed a line oneshot does not apply")]
    [InlineData(0, "-1\n", " config disk-space printed a line oneshot does not apply")]
    public async Task AnAnswerOneshotCannotUseDiesAsync(int status, string output, string why)
    {
        FakeStartUpTools tools = new() { DiskSpace = FakeStartUpTools.Answer(status: status, output: output) };

        (int? stopped, FakeBashLog log) = await this.RunAsync(tools: tools, webhook: string.Empty);

        Assert.Equal(expected: 1, actual: stopped);
        Assert.Equal(expected: ["die Could not read the available disk space: " + COMMAND + why], actual: log.Lines);
    }

    [Fact]
    public async Task LowSpaceWithoutAWebhookWarnsAndSkipsTheTickAsync()
    {
        FakeStartUpTools tools = new() { DiskSpace = FakeStartUpTools.Answer(status: 0, output: "10485759\n") };

        (int? stopped, FakeBashLog log) = await this.RunAsync(tools: tools, webhook: string.Empty);

        Assert.Equal(expected: 0, actual: stopped);
        Assert.Equal(expected: [ASK], actual: tools.Calls);
        Assert.Equal(expected: [SKIPPED], actual: log.Lines);
    }

    [Fact]
    public async Task LowSpaceAsksAgainAndSendsTheNoticeAsync()
    {
        FakeStartUpTools tools = new();
        tools.DiskSpaceAnswers.Enqueue(FakeStartUpTools.Answer(status: 0, output: "1000\n"));
        tools.DiskSpaceAnswers.Enqueue(FakeStartUpTools.Answer(status: 0, output: "3221225472\n"));

        (int? stopped, FakeBashLog log) = await this.RunAsync(tools: tools, webhook: "https://h/x", owner: "acme");

        Assert.Equal(expected: 0, actual: stopped);
        Assert.Equal(expected: ASK, actual: tools.Calls[0]);
        Assert.Equal(expected: ASK, actual: tools.Calls[1]);
        Assert.Equal(
            expected: "discord payload low-disk-space --title Low Disk Space [acme] --available 3072 --minimum 10",
            actual: tools.Calls[2]
        );
        Assert.StartsWith(
            expectedStartString: "curl ",
            actualString: tools.Calls[3],
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(expected: "record /state " + STATE + " 1766000000\n", actual: tools.Calls[^1]);
        Assert.Equal(expected: [SKIPPED], actual: log.Lines);
    }

    [Fact]
    public async Task ASecondReadWithNoNumberSendsNoughtAsync()
    {
        FakeStartUpTools tools = new();
        tools.DiskSpaceAnswers.Enqueue(FakeStartUpTools.Answer(status: 0, output: "1\n"));
        tools.DiskSpaceAnswers.Enqueue(FakeStartUpTools.Answer(status: 0, output: string.Empty));

        (int? stopped, _) = await this.RunAsync(tools: tools, webhook: "https://h/x");

        Assert.Equal(expected: 0, actual: stopped);
        Assert.Equal(
            expected: "discord payload low-disk-space --title Low Disk Space --available 0 --minimum 10",
            actual: tools.Calls[2]
        );
    }

    [Fact]
    public async Task ASecondReadThatDiesEndsTheRunWithoutTheWarningAsync()
    {
        FakeStartUpTools tools = new();
        tools.DiskSpaceAnswers.Enqueue(FakeStartUpTools.Answer(status: 0, output: "1\n"));
        tools.DiskSpaceAnswers.Enqueue(FakeStartUpTools.Answer(status: 3, output: string.Empty));

        (int? stopped, FakeBashLog log) = await this.RunAsync(tools: tools, webhook: "https://h/x");

        Assert.Equal(expected: 1, actual: stopped);
        Assert.Equal(expected: 2, actual: tools.Calls.Count);
        Assert.Equal(
            expected: ["die Could not read the available disk space: " + COMMAND + " config disk-space gave no answer"],
            actual: log.Lines
        );
    }

    [Fact]
    public async Task ARecentNoticeIsNotSentAgainAsync()
    {
        FakeStartUpTools tools = new() { DiskSpace = FakeStartUpTools.Answer(status: 0, output: "5\n") };
        tools.Files[STATE] = "1765999000\n"u8.ToArray();

        (int? stopped, FakeBashLog log) = await this.RunAsync(tools: tools, webhook: "https://h/x", owner: "acme");

        Assert.Equal(expected: 0, actual: stopped);
        Assert.Equal(expected: [ASK, ASK], actual: tools.Calls);
        Assert.Equal(expected: [SKIPPED], actual: log.Lines);
    }

    [Fact]
    public async Task ARecordedTimeBashCannotReadEndsTheRunAsync()
    {
        FakeStartUpTools tools = new() { DiskSpace = FakeStartUpTools.Answer(status: 0, output: "5\n") };
        tools.Files[STATE] = "0019\n"u8.ToArray();

        (int? stopped, FakeBashLog log) = await this.RunAsync(tools: tools, webhook: "https://h/x", owner: "acme");

        Assert.Equal(expected: 1, actual: stopped);
        Assert.DoesNotContain(collection: log.Lines, filter: static line =>
            StringComparer.Ordinal.Equals(x: line, y: SKIPPED)
        );
    }

    [Theory]
    [InlineData("10485760", true)]
    [InlineData("10485759", false)]
    [InlineData("9223372036854775807", true)]
    [InlineData("9223372036854775808", false)]
    [InlineData("0", false)]
    public static void EnoughIsAtLeastTheMinimumAndTooGreatANumberIsNot(string available, bool enough)
    {
        Assert.Equal(expected: enough, actual: DiskSpaceGuard.IsEnough(Encoding.ASCII.GetBytes(available)));
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("1048575", 0)]
    [InlineData("1048576", 1)]
    [InlineData("10485759", 9)]
    [InlineData("9223372036854775808", -8796093022208)]
    public static void TheGibibytesAreBashsArithmetic(string available, long expected)
    {
        Assert.Equal(expected: expected, actual: DiskSpaceGuard.Gibibytes(Encoding.ASCII.GetBytes(available)));
    }

    private async Task<(int? Stopped, FakeBashLog Log)> RunAsync(
        FakeStartUpTools tools,
        string webhook,
        string owner = ""
    )
    {
        FakeBashLog log = new();
        StartUpValues values = new(
            Command: Encoding.UTF8.GetBytes(COMMAND),
            EnvFile: Encoding.UTF8.GetBytes("/c/.env"),
            OneshotDirectory: "/o",
            CheckoutDirectory: "/o",
            OneshotDirectoryBytes: Encoding.UTF8.GetBytes("/o"),
            CheckoutDirectoryBytes: Encoding.UTF8.GetBytes("/o"),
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
        int? stopped = await new DiskSpaceGuard(tools: tools, log: log).RunAsync(
            values: values,
            settings: new(WebhookUrl: Encoding.UTF8.GetBytes(webhook), Exports: [], Sets: []),
            cancellationToken: this.CancellationToken()
        );

        return (stopped, log);
    }
}
