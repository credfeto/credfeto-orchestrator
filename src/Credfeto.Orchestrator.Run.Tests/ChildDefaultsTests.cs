using System;
using System.Globalization;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The commands run tick starts get the launcher's signal dispositions and open-files limit back (slice 128 of 128 of
// #252), read through a real child: the runtime ignores SIGPIPE in this test host too, and has raised the soft limit
[SupportedOSPlatform("linux")]
public sealed class ChildDefaultsTests : TestBase
{
    private const ulong SIGPIPE = 1UL << (13 - 1);

    private const ulong SIGHUP = 1UL << (1 - 1);

    [Fact]
    public async Task AChildGetsTheLaunchersDefaultSigpipeAndOpenFilesLimitAsync()
    {
        ulong[] limits = Limits();
        ulong wanted = Math.Min(val1: limits[1], val2: 4096);

        try
        {
            Assert.Null(ChildDefaults.Apply(ignoredSignals: 0, openFiles: wanted));

            (ulong ignored, string soft) = await this.ChildAsync();

            Assert.Equal(expected: 0UL, actual: ignored & SIGPIPE);
            Assert.Equal(expected: wanted.ToString(CultureInfo.InvariantCulture), actual: soft);
        }
        finally
        {
            Restore(limits);
        }
    }

    [Fact]
    public async Task ASignalTheLauncherIgnoredStaysIgnoredAsync()
    {
        ulong[] limits = Limits();

        try
        {
            Assert.Null(ChildDefaults.Apply(ignoredSignals: SIGPIPE | SIGHUP, openFiles: limits[0]));

            (ulong ignored, _) = await this.ChildAsync();

            Assert.Equal(expected: SIGPIPE, actual: ignored & SIGPIPE);
        }
        finally
        {
            Restore(limits);
        }
    }

    [Fact]
    public async Task WithoutTheLaunchersStateSigpipeIsTheDefaultAndTheLimitAtMostTheUsualOneAsync()
    {
        ulong[] limits = Limits();

        try
        {
            Assert.Null(ChildDefaults.Apply(ignoredSignals: null, openFiles: null));

            (ulong ignored, string soft) = await this.ChildAsync();

            Assert.Equal(expected: 0UL, actual: ignored & SIGPIPE);
            Assert.Equal(
                expected: Math.Min(val1: ChildDefaults.DefaultOpenFiles, val2: limits[1])
                    .ToString(CultureInfo.InvariantCulture),
                actual: soft
            );
        }
        finally
        {
            Restore(limits);
        }
    }

    [Fact]
    public void ALimitAboveTheHardOneIsRefused()
    {
        ulong[] limits = Limits();

        if (limits[1] == ulong.MaxValue)
        {
            return;
        }

        Assert.Equal(
            expected: $"the open-files limit {limits[1] + 1} is above the hard limit {limits[1]}",
            actual: ChildDefaults.Apply(ignoredSignals: 0, openFiles: limits[1] + 1)
        );
        Assert.Equal(expected: limits[0], actual: Limits()[0]);
    }

    // The signals the child ignores and its soft open-files limit, as it reads them itself
    private async Task<(ulong Ignored, string Soft)> ChildAsync()
    {
        TickTools tools = new(settings: TickCases.Settings(), log: new FakeBashLog(), time: TimeProvider.System);
        TickToolOutput output = await tools.CommandAsync(
            program: "sh",
            arguments: ["-c", "sed -n 's/^SigIgn:[[:space:]]*//p' /proc/self/status; ulimit -Sn"],
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 0, actual: output.Status);
        string[] lines = output.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(expected: 2, actual: lines.Length);

        return (
            ulong.Parse(s: lines[0], style: NumberStyles.AllowHexSpecifier, provider: CultureInfo.InvariantCulture),
            lines[1]
        );
    }

    private static ulong[] Limits()
    {
        (ulong Soft, ulong Hard)? limits = ChildDefaults.OpenFiles();
        Assert.NotNull(limits);

        return [limits.Value.Soft, limits.Value.Hard];
    }

    // This test host's own state back: nothing set back to the default in later children, its soft limit as it was
    private static void Restore(ulong[] limits)
    {
        Assert.Null(ChildDefaults.Apply(ignoredSignals: ChildDefaults.IgnoredHere(), openFiles: limits[0]));
        Assert.Equal(expected: 0UL, actual: ChildDefaults.DefaultSignals);
    }
}
