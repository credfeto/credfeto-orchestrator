using System;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// preflight_failure_still_applies, pull_agent_image_once and get_trusted_logins for the tick (slice 128 of 128 of
// #252)
public sealed class TickItemChecksTests : TestBase
{
    private const string RECORD = TickCases.SESSION_DIR + "/PullRequest_5.preflight-failure";

    private const string IMAGE_SHA = "tool podman image-sha";

    [Fact]
    public async Task NoRecordIsNoParkAsync()
    {
        FakeTickTools tools = new();

        Assert.False(await this.StillAppliesAsync(tools: tools, run: new(), head: "abc"), userMessage: "no record");
        Assert.Empty(tools.Calls);
    }

    [Theory]
    [InlineData("sha1 abc 2", true)]
    [InlineData("sha1 abc 3", true)]
    [InlineData("sha1 abc 1", false)]
    public async Task TheRecordParksTheItemOnceItReachesTheLimitAsync(string record, bool parked)
    {
        FakeTickTools tools = Parked(record);

        Assert.Equal(expected: parked, actual: await this.StillAppliesAsync(tools: tools, run: new(), head: "abc"));
        Assert.DoesNotContain(collection: tools.Calls, expected: ClearCall(), comparer: StringComparer.Ordinal);
    }

    [Fact]
    public async Task AnEmptyHeadMatchesARecordOfNoHeadAsync()
    {
        Assert.True(
            await this.StillAppliesAsync(tools: Parked("sha1 - 2"), run: new(), head: string.Empty),
            userMessage: "no head"
        );
    }

    [Fact]
    public async Task ANewImageClearsTheRecordWithALineAsync()
    {
        FakeTickTools tools = Parked("sha0 abc 2");

        Assert.False(await this.StillAppliesAsync(tools: tools, run: new(), head: "abc"), userMessage: "moved");
        Assert.Contains(collection: tools.Calls, expected: ClearCall(), comparer: StringComparer.Ordinal);
        Assert.Contains(
            collection: tools.Lines,
            expected: "info PullRequest #5 in acme/widgets: agent image is now"
                + " sha1 (pre-flight failed on sha0) - trying"
                + " again",
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task ANewHeadClearsTheRecordWithALineAsync()
    {
        FakeTickTools tools = Parked("sha1 abc 2");

        Assert.False(await this.StillAppliesAsync(tools: tools, run: new(), head: "def"), userMessage: "moved");
        Assert.Contains(collection: tools.Calls, expected: ClearCall(), comparer: StringComparer.Ordinal);
        Assert.Contains(
            collection: tools.Lines,
            expected: "info PullRequest #5 in acme/widgets: checkout head is now"
                + " def (pre-flight failed on abc) - trying"
                + " again",
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task AnImageShaThatCannotBeReadKeepsTheItemParkedAsync()
    {
        FakeTickTools tools = Parked("sha1 abc 2");
        tools.Answer(prefix: IMAGE_SHA, status: 2);

        Assert.True(await this.StillAppliesAsync(tools: tools, run: new(), head: "abc"), userMessage: "parked");
        Assert.Contains(
            collection: tools.Lines,
            expected: "warn PullRequest #5 in acme/widgets: could not read the agent image's SHA - taking it as the one"
                + " the pre-flight failed on",
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task AnImageWithNoShaIsNoParkAsync()
    {
        FakeTickTools tools = Parked("sha1 abc 2");
        tools.Answer(prefix: IMAGE_SHA, status: 1);

        Assert.False(await this.StillAppliesAsync(tools: tools, run: new(), head: "abc"), userMessage: "no sha");
    }

    [Fact]
    public async Task TheImageIsPulledOnceARunAsync()
    {
        FakeTickTools tools = Parked("sha1 abc 2");
        TickRunState run = new();

        _ = await this.StillAppliesAsync(tools: tools, run: run, head: "abc");
        _ = await this.StillAppliesAsync(tools: tools, run: run, head: "abc");

        Assert.True(condition: run.ImagePulledThisRun, userMessage: "pulled");
        Assert.Single(tools.Calls, static call =>
            call.StartsWith("tool podman pull-image", System.StringComparison.Ordinal)
        );
        Assert.Contains(
            collection: tools.Lines,
            expected: "info Image registry/agent:latest already pulled this run - not re-pulling",
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task APullWithNoBaselineIsRecordedWithoutANoticeAsync()
    {
        FakeTickTools tools = new();
        tools.Answer(prefix: "tool state pull-duration-baseline", status: 0, output: "0\n");
        FakeTickNotices notices = new();
        TickItemChecks checks = new(settings: TickCases.Settings(), run: new(), notices: notices, tools: tools);

        await checks.PullImageOnceAsync(
            repository: TickCases.Repository,
            itemType: "PullRequest",
            itemId: "5",
            cancellationToken: this.CancellationToken()
        );

        Assert.Empty(notices.Sent);
        Assert.Contains(
            collection: tools.Calls,
            expected: "tool state record-pull-duration --state-dir /state --owner acme --duration 0 --history-size 10",
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task AFailedPullFallsBackToTheCachedImageAsync()
    {
        FakeTickTools tools = Parked("sha1 abc 2");
        tools.Answer(prefix: "tool podman pull-image", status: 1);
        TickRunState run = new();

        Assert.True(await this.StillAppliesAsync(tools: tools, run: run, head: "abc"), userMessage: "parked");
        Assert.False(condition: run.ImagePulledThisRun, userMessage: "not pulled");
        Assert.Contains(
            collection: tools.Lines,
            expected: "warn Failed to pull registry/agent:latest - falling back to the cached local image",
            comparer: StringComparer.Ordinal
        );
    }

    [Fact]
    public async Task AFailedPullWithNoCachedImageEndsTheTickAfterTheNoticeAsync()
    {
        FakeTickTools tools = Parked("sha1 abc 2");
        tools.Answer(prefix: "tool podman pull-image", status: 1);
        tools.Answer(prefix: "tool podman image-exists", status: 1);
        FakeTickNotices notices = new();
        TickItemChecks checks = new(settings: TickCases.Settings(), run: new(), notices: notices, tools: tools);

        TickDiedException died = await Assert.ThrowsAsync<TickDiedException>(async () =>
            await checks.PreflightFailureStillAppliesAsync(
                repository: TickCases.Repository,
                itemType: "PullRequest",
                itemId: "5",
                headSha: "abc",
                cancellationToken: this.CancellationToken()
            )
        );

        const string failed = "Failed to pull registry/agent:latest and no cached local image is available";
        Assert.Equal(expected: failed, actual: died.Message);
        Assert.Equal(expected: ["died pull-failed " + failed], actual: notices.Sent);
    }

    [Fact]
    public async Task TrustedLoginsThatCannotBeReadAreNullAndNotKeptAsync()
    {
        FakeTickTools tools = new();
        tools.Answer(prefix: "mcp tool discovery trusted-logins", status: 1);
        TickRunState run = new();
        TickItemChecks checks = new(
            settings: TickCases.Settings(),
            run: run,
            notices: new FakeTickNotices(),
            tools: tools
        );

        Assert.Null(await checks.TrustedLoginsAsync(repository: TickCases.Repository, this.CancellationToken()));
        Assert.Null(await checks.TrustedLoginsAsync(repository: TickCases.Repository, this.CancellationToken()));
        Assert.Equal(expected: 2, actual: tools.Calls.Count);
        Assert.Equal(expected: string.Empty, actual: run.TrustedLoginsJson);
    }

    [Fact]
    public async Task EmptyTrustedLoginsAreNullAsync()
    {
        FakeTickTools tools = new();
        tools.Answer(prefix: "mcp tool discovery trusted-logins", status: 0, output: "\n");
        TickItemChecks checks = new(
            settings: TickCases.Settings(),
            run: new(),
            notices: new FakeTickNotices(),
            tools: tools
        );

        Assert.Null(await checks.TrustedLoginsAsync(repository: TickCases.Repository, this.CancellationToken()));
    }

    [Fact]
    public async Task TrustedLoginsAreReadOnceARepositoryAsync()
    {
        FakeTickTools tools = new();
        tools.Answer(prefix: "mcp tool discovery trusted-logins", status: 0, output: "[\"helper\"]\n");
        TickRunState run = new();
        TickItemChecks checks = new(
            settings: TickCases.Settings() with
            {
                TrustedApps = "app1",
            },
            run: run,
            notices: new FakeTickNotices(),
            tools: tools
        );

        Assert.Equal(
            expected: "[\"helper\"]",
            actual: await checks.TrustedLoginsAsync(repository: TickCases.Repository, this.CancellationToken())
        );
        Assert.Equal(
            expected: "[\"helper\"]",
            actual: await checks.TrustedLoginsAsync(repository: TickCases.Repository, this.CancellationToken())
        );
        Assert.Equal(
            expected:
            [
                "mcp tool discovery trusted-logins --repo acme/widgets --owner acme --whitelist helper --creator bot"
                    + " --apps app1 --attempts 3 --delay-secs 2",
            ],
            actual: tools.Calls
        );
        Assert.Equal(expected: "[\"helper\"]", actual: run.TrustedLoginsJson);
    }

    private static FakeTickTools Parked(string record)
    {
        FakeTickTools tools = new();
        tools.FileTexts[RECORD] = record + "\n";
        tools.Answer(prefix: IMAGE_SHA, status: 0, output: "sha1\n");

        return tools;
    }

    private static string ClearCall()
    {
        return "tool state clear --session-dir "
            + TickCases.SESSION_DIR
            + " --type PullRequest --id 5 --kind preflight-failure";
    }

    private ValueTask<bool> StillAppliesAsync(FakeTickTools tools, TickRunState run, string head)
    {
        return new TickItemChecks(
            settings: TickCases.Settings(),
            run: run,
            notices: new FakeTickNotices(),
            tools: tools
        ).PreflightFailureStillAppliesAsync(
            repository: TickCases.Repository,
            itemType: "PullRequest",
            itemId: "5",
            headSha: head,
            cancellationToken: this.CancellationToken()
        );
    }
}
