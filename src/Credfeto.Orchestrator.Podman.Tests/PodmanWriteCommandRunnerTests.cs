using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

public sealed class PodmanWriteCommandRunnerTests : TestBase
{
    [Theory]
    [InlineData("podman|remove-container|--name|orchestrator-org", 0, 0, "rm -f orchestrator-org")]
    [InlineData(
        "podman|remove-container|--name|orchestrator-org|--hide-output",
        0,
        0,
        "rm -f orchestrator-org (hidden)"
    )]
    [InlineData("podman|remove-container|--name|c", 1, 1, "rm -f c")]
    [InlineData("podman|remove-container|--name|c", 2, 1, "rm -f c")]
    [InlineData("podman|remove-container|--name|c", 125, 1, "rm -f c")]
    [InlineData("podman|remove-container|--name|c", 137, 1, "rm -f c")]
    [InlineData("podman|remove-container|--name|", 1, 1, "rm -f ")]
    [InlineData("podman|pull-image|--image|ghcr.io/credfeto/agent:latest", 0, 0, "pull ghcr.io/credfeto/agent:latest")]
    [InlineData("podman|pull-image|--image|i", 1, 1, "pull i")]
    [InlineData("podman|pull-image|--image|i", 2, 1, "pull i")]
    [InlineData("podman|pull-image|--image|i", 125, 1, "pull i")]
    [InlineData("podman|pull-image|--image|i", 137, 1, "pull i")]
    [InlineData("podman|pull-image|--image|", 125, 1, "pull ")]
    [InlineData("podman|prune-images", 0, 0, "image prune --force (hidden)")]
    [InlineData("podman|prune-images", 1, 0, "image prune --force (hidden)")]
    [InlineData("podman|prune-images", 125, 0, "image prune --force (hidden)")]
    [InlineData("podman|prune-images", 137, 0, "image prune --force (hidden)")]
    [InlineData("podman|remove-secrets|--name|s", 0, 0, "secret rm s (hidden)")]
    [InlineData("podman|remove-secrets|--name|a|--name|b c|--name|", 1, 0, "secret rm a b c  (hidden)")]
    [InlineData("podman|remove-secrets|--name|s", 125, 0, "secret rm s (hidden)")]
    [InlineData("podman|remove-secrets|--name|s", 137, 0, "secret rm s (hidden)")]
    [InlineData("podman|create-secret|--name|s", 0, 0, "secret create s -")]
    [InlineData("podman|create-secret|--name|s", 1, 1, "secret create s -")]
    [InlineData("podman|create-secret|--name|s", 125, 1, "secret create s -")]
    [InlineData("podman|create-secret|--name|", 125, 1, "secret create  -")]
    public async Task EachWriteRunsPodmanAndReturnsTheFunctionsStatusAsync(
        string args,
        int podmanStatus,
        int expected,
        string ran
    )
    {
        FakePodmanWriteRunner podman = new() { Status = podmanStatus };

        (int status, string error) = await this.RunAsync(podman: podman, args: args);

        Assert.Equal(expected: expected, actual: status);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: [ran], actual: podman.Ran);
    }

    [Theory]
    [InlineData("podman|remove-container|--name|orchestrator-org|--dry-run", "podman rm -f orchestrator-org")]
    [InlineData(
        "podman|remove-container|--name|orchestrator-org|--hide-output|--dry-run",
        "podman rm -f orchestrator-org > /dev/null 2>&1"
    )]
    [InlineData("podman|remove-container|--name|it's a name|--dry-run", @"podman rm -f 'it'\''s a name'")]
    [InlineData("podman|remove-container|--name||--dry-run", "podman rm -f ''")]
    [InlineData("podman|remove-container|--name|caf\u00E9|--dry-run", "podman rm -f 'caf\u00E9'")]
    [InlineData(
        "podman|pull-image|--image|ghcr.io/credfeto/agent:latest|--dry-run",
        "podman pull ghcr.io/credfeto/agent:latest"
    )]
    [InlineData("podman|pull-image|--dry-run|--image|a b", "podman pull 'a b'")]
    [InlineData("podman|pull-image|--image||--dry-run", "podman pull ''")]
    [InlineData("podman|prune-images|--dry-run", "podman image prune --force > /dev/null 2>&1")]
    [InlineData(
        "podman|remove-secrets|--name|claude-oauth-org|--name|gh-enterprise-token|--dry-run",
        "podman secret rm claude-oauth-org gh-enterprise-token > /dev/null 2>&1"
    )]
    [InlineData("podman|remove-secrets|--dry-run|--name|it's", @"podman secret rm 'it'\''s' > /dev/null 2>&1")]
    [InlineData("podman|create-secret|--name|claude-oauth-org|--dry-run", "podman secret create claude-oauth-org -")]
    [InlineData("podman|create-secret|--name||--dry-run", "podman secret create '' -")]
    public async Task ADryRunOnlyLogsTheCommandAsync(string args, string logged)
    {
        FakePodmanWriteRunner podman = new() { Status = 1 };

        (int status, string error) = await this.RunAsync(podman: podman, args: args);

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: PodmanWrites.DryRunPrefix + logged + "\n", actual: error);
        Assert.Empty(podman.Ran);
    }

    [Theory]
    [InlineData("podman|remove-container|--name|orchestrator-\uFFFD")]
    [InlineData("podman|remove-container|--name|orchestrator-\uFFFD|--dry-run")]
    [InlineData("podman|pull-image|--image|agent-\uFFFD")]
    [InlineData("podman|pull-image|--image|agent-\uFFFD|--dry-run")]
    [InlineData("podman|remove-secrets|--name|a|--name|secret-\uFFFD")]
    [InlineData("podman|remove-secrets|--name|secret-\uFFFD|--dry-run")]
    [InlineData("podman|create-secret|--name|secret-\uFFFD")]
    [InlineData("podman|create-secret|--name|secret-\uFFFD|--dry-run")]
    public async Task AnArgumentThatIsNotUtf8IsRefusedAsync(string args)
    {
        FakePodmanWriteRunner podman = new();

        (int status, string error) = await this.RunAsync(podman: podman, args: args);

        Assert.Equal(expected: PodmanWriteCommandRunner.Refused, actual: status);
        Assert.Equal(expected: "credfeto-orchestrator: podman: an argument is not UTF-8\n", actual: error);
        Assert.Empty(podman.Ran);
    }

    [Fact]
    public async Task AUsageErrorPrintsTheUsageAsync()
    {
        FakePodmanWriteRunner podman = new();

        (int status, string error) = await this.RunAsync(podman: podman, args: "podman|remove-container");

        Assert.Equal(expected: PodmanWriteCommandRunner.Usage, actual: status);
        Assert.StartsWith(
            expectedStartString: "credfeto-orchestrator: podman remove-container needs --name\n",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "Usage: credfeto-orchestrator podman remove-container --name <name>",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Empty(podman.Ran);
    }

    [Theory]
    [InlineData("podman|remove-container|--name|c")]
    [InlineData("podman|pull-image|--image|i")]
    [InlineData("podman|prune-images")]
    [InlineData("podman|remove-secrets|--name|s")]
    [InlineData("podman|create-secret|--name|s")]
    public async Task APodmanThatCannotRunExits125Async(string args)
    {
        FakePodmanWriteRunner podman = new() { Failure = new PodmanException("podman could not be started: missing") };

        (int status, string error) = await this.RunAsync(podman: podman, args: args);

        Assert.Equal(expected: PodmanWriteCommandRunner.Failed, actual: status);
        Assert.Equal(expected: "credfeto-orchestrator: podman: podman could not be started: missing\n", actual: error);
    }

    [Fact]
    public async Task ACancelledWriteExits130Async()
    {
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();
        FakePodmanWriteRunner podman = new();
        await using StringWriter error = new();

        int status = await new PodmanWriteCommandRunner(podman).RunAsync(
            args: ["podman", "remove-container", "--name", "c"],
            error: error,
            cancellationToken: cancelled.Token
        );

        Assert.Equal(expected: PodmanWriteCommandRunner.Cancelled, actual: status);
        Assert.Empty(podman.Ran);
    }

    private async Task<(int Status, string Error)> RunAsync(FakePodmanWriteRunner podman, string args)
    {
        await using StringWriter error = new();

        int status = await new PodmanWriteCommandRunner(podman).RunAsync(
            args: args.Split('|'),
            error: error,
            cancellationToken: this.CancellationToken()
        );

        return (status, error.ToString());
    }
}
