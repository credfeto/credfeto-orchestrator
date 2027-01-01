using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The ssh-add -q preload runs in this process (slice 138 of 140) with the agent socket the environment bash gave
// ssh-add held: none, or one nothing listens at, is ssh-add's exit 2
[SupportedOSPlatform("linux")]
public sealed class StartUpToolsPreloadTests : TestBase
{
    [Fact]
    public async Task NoSocketInTheEnvironmentIsUnreachableAsync()
    {
        Assert.Equal(expected: 2, actual: await PreloadAsync([]));
    }

    [Fact]
    public async Task ASocketNothingListensAtIsUnreachableAsync()
    {
        Assert.Equal(
            expected: 2,
            actual: await PreloadAsync(["SSH_AUTH_SOCK=/nonexistent/s138/agent.sock"u8.ToArray()])
        );
    }

    private static async Task<int> PreloadAsync(IReadOnlyList<ReadOnlyMemory<byte>> environment)
    {
        StartUpTools tools = new(getVariable: static _ => null, environment: () => environment, error: TextWriter.Null);

        return await tools.PreloadSshKeysAsync(
            settings: EnvSettings.None,
            cancellationToken: TestContext.Current.CancellationToken
        );
    }
}
