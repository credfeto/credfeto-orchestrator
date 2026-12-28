using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

public sealed class TickRunnerTests : TestBase
{
    private const string SOCKET = "/run/agent.sock";

    [Fact]
    public async Task UnusableArgumentsDieAndStillStopTheSshAgentAsync()
    {
        FakeStartUpTools tools = new();
        FakeTickLoopLog log = new();

        int status = await Runner(tools: tools, log: log)
            .RunAsync(args: ["run", "tick", "--colour", "red"], cancellationToken: this.CancellationToken());

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(expected: ["die Unknown argument: --colour"], actual: log.Lines);
        Assert.Equal(expected: ["stop " + SOCKET + " " + Environment.UserName], actual: tools.Calls);
    }

    [Fact]
    public async Task AStartUpThatStopsEndsTheTickWithItsStatusAndStopsTheSshAgentAsync()
    {
        FakeStartUpTools tools = new() { RequiredTools = FakeStartUpTools.Answer(status: 3, output: "") };
        FakeTickLoopLog log = new();
        bool composed = false;

        int status = await Runner(tools: tools, log: log, components: (_, _) =>
            {
                composed = true;

                return Components();
            })
            .RunAsync(args: ["run", "tick", "--checkout-dir", "/c"], cancellationToken: this.CancellationToken());

        Assert.Equal(expected: 1, actual: status);
        Assert.False(condition: composed, userMessage: "nothing is composed before the start-up passes");
        Assert.Single(collection: tools.Calls, predicate: static call =>
            call.StartsWith(value: "stop ", comparisonType: StringComparison.Ordinal)
        );
        Assert.Equal(expected: "stop " + SOCKET + " " + Environment.UserName, actual: tools.Calls[^1]);
        Assert.Empty(log.Lines);
    }

    [Fact]
    public async Task TheLaunchersSignalsAndLimitReachTheChildDefaultsBeforeTheStartUpAsync()
    {
        FakeStartUpTools tools = new() { RequiredTools = FakeStartUpTools.Answer(status: 3, output: "") };
        FakeTickLoopLog log = new();
        List<string> applied = [];

        int status = await Runner(tools: tools, log: log, childDefaults: (ignored, openFiles) =>
            {
                applied.Add($"{ignored:x} {openFiles} {tools.Calls.Count}");

                return null;
            })
            .RunAsync(
                args: ["run", "tick", "--checkout-dir", "/c", "--ignored-signals", "1000", "--open-files", "2048"],
                cancellationToken: this.CancellationToken()
            );

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(expected: ["1000 2048 0"], actual: applied);
    }

    [Fact]
    public async Task ChildDefaultsThatCannotBeSetDieBeforeTheStartUpAsync()
    {
        FakeStartUpTools tools = new();
        FakeTickLoopLog log = new();

        int status = await Runner(tools: tools, log: log, childDefaults: static (_, _) => "the limit is too high")
            .RunAsync(args: ["run", "tick", "--checkout-dir", "/c"], cancellationToken: this.CancellationToken());

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(
            expected:
            [
                "die Cannot give the commands this tick runs the launcher's signals and limits: the limit is too high",
            ],
            actual: log.Lines
        );
        Assert.Equal(expected: ["stop " + SOCKET + " " + Environment.UserName], actual: tools.Calls);
    }

    private static TickComponents Components()
    {
        return new(
            Board: new FakeTickLoopBoard(),
            Notices: new FakeTickLoopNotices(),
            Blocked: new FakeTickLoopBlocked(),
            Checks: new FakeTickLoopChecks()
        );
    }

    private static TickRunner Runner(
        FakeStartUpTools tools,
        FakeTickLoopLog log,
        Func<TickSettings, TickRunState, TickComponents>? components = null,
        Func<ulong?, ulong?, string?>? childDefaults = null
    )
    {
        Dictionary<string, string> variables = new(StringComparer.Ordinal)
        {
            ["HOME"] = "/h",
            ["SSH_AUTH_SOCK"] = SOCKET,
        };

        return new(
            parts: new(
                StartUp: new(tools: tools, log: new FakeBashLog()),
                Tools: tools,
                Log: log,
                Variable: name => variables.GetValueOrDefault(name),
                IsExecutable: static _ => false,
                Steps: static (_, _) => new FakeTickLoopSteps(),
                UseEnvironment: static (_, _, _) => { }
            )
            {
                ChildDefaults = childDefaults,
            },
            components: components ?? (static (_, _) => Components())
        );
    }
}
