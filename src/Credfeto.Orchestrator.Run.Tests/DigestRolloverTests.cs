using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The clock is 2025-12-17 19:33 UTC; TZ is UTC
public sealed class DigestRolloverTests : TestBase
{
    private const string DUE =
        "state digest-due --state-dir /state --owner acme --today 2025-12-17 --retention-days 30 --ctype C.UTF-8"
        + " --collate C.UTF-8";

    private const string PRUNE =
        "state prune-session-denials --state-dir /state --owner acme --today 2025-12-17 --retention-days 30";

    private const string CURL =
        "curl --silent --fail --max-time 5 -H Content-Type: application/json -d {\"payload\":1} ";

    private static readonly string[] Locked =
    [
        "mkdir -p /state/acme",
        "open /state/acme/.digest.lock at 10",
        "flock 10",
    ];

    [Fact]
    public async Task NothingDueSendsNothingAndPrunesNothingAsync()
    {
        FakeStartUpTools tools = Tools();

        FakeBashLog log = await this.RunAsync(tools: tools, owner: "acme");

        Assert.Equal(expected: [.. Locked, DUE, "close 10"], actual: tools.Calls);
        Assert.Empty(log.Lines);
    }

    [Fact]
    public async Task EachDayDueIsSentOldestFirstAndTheMarkerMovesAfterEachAsync()
    {
        FakeStartUpTools tools = Tools(due: "2025-12-15\n");
        tools.Files["/state/acme/session-denials.2025-12-16"] = [];

        FakeBashLog log = await this.RunAsync(tools: tools, owner: "acme");

        Assert.Equal(
            expected:
            [
                .. Locked,
                DUE,
                "state save-digest-marker --state-dir /state --owner acme --day 2025-12-16",
                "state session-denials-summary --file /state/acme/session-denials.2025-12-16",
                "state session-denials-summary --file /state/acme/session-denials.2025-12-15",
                "state save-digest-marker --state-dir /state --owner acme --day 2025-12-17",
                PRUNE,
                "close 10",
            ],
            actual: tools.Calls
        );
        Assert.Equal(
            expected: ["info Daily digest for acme: no session record for 2025-12-15 or 2025-12-14, nothing to send"],
            actual: log.Lines
        );
    }

    [Fact]
    public async Task ADayWithNoRecordNorTheDayBeforeSaysSoAndMovesTheMarkerAsync()
    {
        FakeStartUpTools tools = Tools(due: "2025-12-16\n");

        FakeBashLog log = await this.RunAsync(tools: tools, owner: "acme");

        Assert.Equal(
            expected: ["info Daily digest for acme: no session record for 2025-12-16 or 2025-12-15, nothing to send"],
            actual: log.Lines
        );
        Assert.Equal(
            expected:
            [
                .. Locked,
                DUE,
                "state save-digest-marker --state-dir /state --owner acme --day 2025-12-17",
                PRUNE,
                "close 10",
            ],
            actual: tools.Calls
        );
    }

    [Fact]
    public async Task ACatchUpSaysWhenTheLastDigestWentOutAsync()
    {
        FakeStartUpTools tools = Tools(due: "2025-12-16\ncatch-up 2025-10-01\n");

        FakeBashLog log = await this.RunAsync(tools: tools, owner: "acme");

        Assert.Equal(
            expected: "info Daily digest for acme: the last digest went out on 2025-10-01, catching up from 2025-12-16"
                + " only (SESSION_DENIALS_RETENTION_DAYS)",
            actual: log.Lines[0]
        );
    }

    [Fact]
    public async Task ADigestStateWithNoAnswerIsWarnedAboutAndTheOldFilesArePrunedAsync()
    {
        FakeStartUpTools tools = Tools();
        tools.State["digest-due"] = FakeStartUpTools.Answer(status: 3, output: "2025-12-16\n");

        FakeBashLog log = await this.RunAsync(tools: tools, owner: "acme");

        Assert.Equal(
            expected:
            [
                "warn " + LockValues.COMMAND + " state digest-due failed (exit 3); taking its answer as unknown",
                "warn Daily digest for acme: could not read the digest state for acme, skipping the digest this tick",
            ],
            actual: log.Lines
        );
        Assert.Equal(expected: [.. Locked, DUE, PRUNE, "close 10"], actual: tools.Calls);
    }

    [Fact]
    public async Task ADayBeforeTodayThatCannotBeWorkedOutSkipsTheDigestAndPrunesAsync()
    {
        FakeStartUpTools tools = Tools();
        tools.State["digest-due"] = FakeStartUpTools.Answer(status: 1, output: string.Empty);

        FakeBashLog log = await this.RunAsync(tools: tools, owner: "acme");

        Assert.Equal(
            expected: ["warn Daily digest for acme: could not work out the day before 2025-12-17, skipping the digest"],
            actual: log.Lines
        );
        Assert.Equal(expected: [.. Locked, DUE, PRUNE, "close 10"], actual: tools.Calls);
    }

    [Fact]
    public async Task ADayDateCannotWorkOutPrintsDatesLineAndStopsAsync()
    {
        FakeStartUpTools tools = Tools(due: "2025-12-0x\n");

        FakeBashLog log = await this.RunAsync(tools: tools, owner: "acme");

        Assert.Equal(
            expected:
            [
                "text date: invalid date ‘2025-12-0x -1 day’\n",
                "warn Daily digest for acme: could not work out the day before 2025-12-0x, will retry on the next tick",
            ],
            actual: log.Lines
        );
        Assert.Equal(expected: [.. Locked, DUE, PRUNE, "close 10"], actual: tools.Calls);
    }

    [Fact]
    public async Task AMarkerThatCannotBeWrittenStopsTheDaysAsync()
    {
        FakeStartUpTools tools = Tools(due: "2025-12-15\n");
        tools.State["save-digest-marker"] = FakeStartUpTools.Answer(status: 1, output: string.Empty);

        FakeBashLog log = await this.RunAsync(tools: tools, owner: "acme");

        Assert.Equal(
            expected:
            [
                "info Daily digest for acme: no session record for 2025-12-15 or 2025-12-14, nothing to send",
                "warn "
                    + LockValues.COMMAND
                    + " state save-digest-marker failed (exit 1); taking the state change as not made",
                "warn Failed to write the daily digest marker /state/acme/last-digest-sent: the digest may be sent"
                    + " again, stopping here until the next tick",
            ],
            actual: log.Lines
        );
        Assert.Equal(
            expected:
            [
                .. Locked,
                DUE,
                "state save-digest-marker --state-dir /state --owner acme --day 2025-12-16",
                PRUNE,
                "close 10",
            ],
            actual: tools.Calls
        );
    }

    [Fact]
    public async Task WhatAStateWritePrintsGoesToStandardOutputAsync()
    {
        FakeStartUpTools tools = Tools(due: "2025-12-16\n");
        tools.State["prune-session-denials"] = FakeStartUpTools.Answer(status: 0, output: "pruned\n");

        FakeBashLog log = await this.RunAsync(tools: tools, owner: "acme");

        Assert.Equal(expected: "out pruned\n", actual: log.Lines[^1]);
    }

    [Fact]
    public async Task ASummaryThatFailsIsWarnedAboutAndTheMarkerStaysAsync()
    {
        FakeStartUpTools tools = Tools(due: "2025-12-16\n");
        tools.Files["/state/acme/session-denials.2025-12-16"] = [];
        tools.State["session-denials-summary"] = FakeStartUpTools.Answer(status: 1, output: string.Empty);

        FakeBashLog log = await this.RunAsync(tools: tools, owner: "acme");

        Assert.Equal(
            expected:
            [
                "warn Daily digest for acme: failed to summarise /state/acme/session-denials.2025-12-16, will retry on"
                    + " the next tick",
            ],
            actual: log.Lines
        );
        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.Contains("save-digest-marker", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task WithAWebhookTheDigestIsBuiltAndPostedAsync()
    {
        FakeStartUpTools tools = Tools(due: "2025-12-16\n");
        tools.Files["/state/acme/session-denials.2025-12-15"] = [];
        tools.State["session-denials-summary"] = FakeStartUpTools.Answer(status: 0, output: "{\"s\":1}\n");

        FakeBashLog log = await this.RunAsync(
            tools: tools,
            owner: "acme",
            settings: Settings(permissions: "https://p")
        );

        Assert.Empty(log.Lines);
        Assert.Equal(
            expected:
            [
                "discord payload daily-digest --owner acme --day 2025-12-16 --summary {\"s\":1} --previous {\"s\":1}",
                CURL + "https://p >null",
                "state save-digest-marker --state-dir /state --owner acme --day 2025-12-17",
            ],
            actual: tools.Calls.GetRange(index: 6, count: 3)
        );
    }

    [Fact]
    public async Task AnEmptySummaryIsPassedAsNullAndThePermissionsWebhookFallsBackToTheMainOneAsync()
    {
        FakeStartUpTools tools = Tools(due: "2025-12-16\n");
        tools.Files["/state/acme/session-denials.2025-12-16"] = [];

        _ = await this.RunAsync(tools: tools, owner: "acme", settings: Settings(main: "https://m"));

        Assert.Contains(collection: tools.Calls, filter: static call =>
            StringComparer.Ordinal.Equals(
                x: call,
                y: "discord payload daily-digest --owner acme --day 2025-12-16 --summary null --previous null"
            )
        );
        Assert.Contains(collection: tools.Calls, filter: static call =>
            StringComparer.Ordinal.Equals(x: call, y: CURL + "https://m >null")
        );
    }

    [Fact]
    public async Task APostThatFailsIsWarnedAboutAndTheMarkerStaysAsync()
    {
        FakeStartUpTools tools = Tools(due: "2025-12-16\n");
        tools.Files["/state/acme/session-denials.2025-12-16"] = [];
        tools.CurlStatuses.Enqueue(22);

        FakeBashLog log = await this.RunAsync(tools: tools, owner: "acme", settings: Settings(main: "https://m"));

        Assert.Equal(
            expected:
            [
                "warn Discord webhook notification failed",
                "warn Discord daily digest notification failed: will retry on the next run",
                "warn Daily digest for acme: sending the digest for 2025-12-16 failed, will retry on the next tick",
            ],
            actual: log.Lines
        );
        Assert.DoesNotContain(collection: tools.Calls, filter: static call =>
            call.Contains("save-digest-marker", StringComparison.Ordinal)
        );
        Assert.Equal(expected: PRUNE, actual: tools.Calls[^2]);
    }

    [Fact]
    public async Task APayloadThatFailsIsWarnedAboutTwiceAsync()
    {
        FakeStartUpTools tools = new() { Discord = FakeStartUpTools.Answer(status: 4, output: string.Empty) };
        Prepare(tools: tools, due: "2025-12-16\n");
        tools.Files["/state/acme/session-denials.2025-12-16"] = [];

        FakeBashLog log = await this.RunAsync(tools: tools, owner: "acme", settings: Settings(main: "https://m"));

        Assert.Equal(
            expected:
            [
                "warn " + LockValues.COMMAND + " discord payload daily-digest failed (exit 4)",
                "warn Discord: failed to build daily digest payload",
                "warn Daily digest for acme: sending the digest for 2025-12-16 failed, will retry on the next tick",
            ],
            actual: log.Lines
        );
    }

    [Fact]
    public async Task ADigestLockThatCannotBeOpenedSkipsTheDigestAsync()
    {
        FakeStartUpTools tools = Tools(due: "2025-12-16\n");
        tools.Unopenable.Add("/state/acme/.digest.lock");

        FakeBashLog log = await this.RunAsync(tools: tools, owner: "acme");

        Assert.Equal(
            expected:
            [
                "warn Daily digest for acme: could not open the digest lock /state/acme/.digest.lock, skipping the digest"
                    + " this tick",
            ],
            actual: log.Lines
        );
        Assert.Equal(expected: ["mkdir -p /state/acme", "open /state/acme/.digest.lock at 10"], actual: tools.Calls);
    }

    [Fact]
    public async Task AnOwnerDirectoryThatCannotBeMadeSkipsTheDigestAsync()
    {
        FakeStartUpTools tools = Tools(due: "2025-12-16\n");
        tools.Unmakeable.Add("/state/acme");

        FakeBashLog log = await this.RunAsync(tools: tools, owner: "acme");

        Assert.Single(log.Lines);
        Assert.Equal(expected: ["mkdir -p /state/acme"], actual: tools.Calls);
    }

    [Theory]
    [InlineData(11, "")]
    [InlineData(9, "text flock: 10: Bad file descriptor\n")]
    public async Task ADigestLockAnotherRunHoldsLeavesTheDigestToItAsync(int error, string first)
    {
        FakeStartUpTools tools = Tools(due: "2025-12-16\n");
        tools.LockErrors[10] = error;

        FakeBashLog log = await this.RunAsync(tools: tools, owner: "acme");

        Assert.Equal(
            expected:
            [
                .. (first.Length == 0 ? Array.Empty<string>() : [first]),
                "info Daily digest for acme: another run holds the digest lock, leaving the digest to it",
            ],
            actual: log.Lines
        );
        Assert.Equal(expected: [.. Locked, "close 10"], actual: tools.Calls);
    }

    [Fact]
    public async Task TheDigestLockIsOnTheLowestDescriptorFromTenBashHasNotOpenAsync()
    {
        FakeStartUpTools tools = Tools();
        tools.Descriptors[10] = DescriptorUse.INHERITED;

        _ = await this.RunAsync(tools: tools, owner: "acme");

        Assert.Equal(
            expected: ["mkdir -p /state/acme", "open /state/acme/.digest.lock at 11", "flock 11"],
            actual: tools.Calls.GetRange(index: 0, count: 3)
        );
        Assert.Equal(expected: "close 11", actual: tools.Calls[^1]);
    }

    [Fact]
    public async Task WithStandardErrorOpenTheDigestLockSkipsTheDescriptorBashSavesItOnAsync()
    {
        FakeStartUpTools tools = Tools();
        tools.Descriptors[2] = DescriptorUse.INHERITED;
        tools.Descriptors[11] = DescriptorUse.INHERITED;

        _ = await this.RunAsync(tools: tools, owner: "acme");

        // 10 holds bash's copy of descriptor 2 for the { ...; } 2>/dev/null, 11 is open: the lock goes on 12
        Assert.Equal(expected: "open /state/acme/.digest.lock at 12", actual: tools.Calls[1]);
    }

    [Fact]
    public async Task ADigestDescriptorTheRuntimeHasOpenedSinceIsNotTakenOverAsync()
    {
        FakeStartUpTools tools = Tools();
        tools.Descriptors[10] = DescriptorUse.RUNTIME;

        _ = await this.RunAsync(tools: tools, owner: "acme");

        Assert.Equal(expected: "open /state/acme/.digest.lock", actual: tools.Calls[1]);
    }

    [Theory]
    [InlineData("C", "B a b")]
    [InlineData("C.UTF-8", "B a b")]
    public async Task WithNoOwnerEachRecordingOwnerIsDoneInGlobOrderAsync(string locale, string expected)
    {
        FakeStartUpTools tools = Tools();
        tools.Variables["LANG"] = locale;
        tools.Directories["/state"] = [".hidden", "locks", "a", "B", "b", "file", "empty"];
        tools.Directories["/state/.hidden"] = ["session-denials.2025-12-16"];
        tools.Directories["/state/locks"] = ["_global.lock"];
        tools.Directories["/state/a"] = ["session-denials.2025-12-16"];
        tools.Directories["/state/B"] = ["session-denials."];
        tools.Directories["/state/b"] = ["last-digest-sent", "session-denials.x"];
        tools.Directories["/state/empty"] = [];

        _ = await this.RunAsync(tools: tools, owner: string.Empty);

        Assert.Equal(
            expected: expected,
            actual: string.Join(
                separator: ' ',
                values: tools
                    .Calls.Where(static call => call.StartsWith("mkdir -p ", StringComparison.Ordinal))
                    .Select(static call => call["mkdir -p /state/".Length..])
            )
        );
    }

    private static FakeStartUpTools Tools(string due = "")
    {
        FakeStartUpTools tools = new();
        Prepare(tools: tools, due: due);

        return tools;
    }

    private static void Prepare(FakeStartUpTools tools, string due)
    {
        tools.Variables["TZ"] = "UTC";
        tools.Variables["LANG"] = "C.UTF-8";
        tools.State["digest-due"] = FakeStartUpTools.Answer(status: 0, output: due);
    }

    private static EnvSettings Settings(string main = "", string permissions = "")
    {
        List<EnvExport> sets = [];

        if (permissions.Length != 0)
        {
            sets.Add(new(Name: "DISCORD_WEBHOOK_URL_PERMISSIONS", Value: Encoding.UTF8.GetBytes(permissions)));
        }

        return new(WebhookUrl: Encoding.UTF8.GetBytes(main), Exports: [], Sets: sets);
    }

    private async Task<FakeBashLog> RunAsync(FakeStartUpTools tools, string owner, EnvSettings? settings = null)
    {
        FakeBashLog log = new();
        await new DigestRollover(tools: tools, log: log).RunAsync(
            values: LockValues.For(owner: owner),
            settings: settings ?? EnvSettings.None,
            cancellationToken: this.CancellationToken()
        );

        return log;
    }
}
