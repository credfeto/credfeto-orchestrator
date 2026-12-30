using System;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The tick runs the tool's own commands in its own process (slice 133 of 140 of #252) only when the tool is this
// process's executable and the command can be; otherwise it runs the tool as a child, as before
[SupportedOSPlatform("linux")]
public sealed class TickToolsSelfTests : TestBase
{
    private const string MCP_ENDPOINT = "https://mcp.example/mcp";

    [Fact]
    public async Task TheOwnExecutablesCommandRunsInThisProcessAsync()
    {
        string? endpoint = null;
        FakeSelfTool self = new(
            async (arguments, io) =>
            {
                endpoint = io.Variable("ORCHESTRATOR_CFWF_MCP_URL");
                byte[] said = Encoding.UTF8.GetBytes(string.Join(separator: ' ', values: arguments) + "|");
                await io.Output.WriteAsync(said, TestContext.Current.CancellationToken);
                await io.Output.WriteAsync(io.Input, TestContext.Current.CancellationToken);

                return 3;
            }
        );

        TickToolOutput output = await Tools(command: Environment.ProcessPath ?? "/proc/self/exe", self: self)
            .ToolAsync(
                call: new(["state", "invocations"]) { Input = "in", WithMcp = true },
                cancellationToken: this.CancellationToken()
            );

        Assert.Equal(expected: 3, actual: output.Status);
        Assert.Equal(expected: "state invocations|in", actual: output.Output);
        Assert.Equal(expected: MCP_ENDPOINT, actual: endpoint);
        Assert.Single(self.Calls);
    }

    [Fact]
    public async Task AnotherToolRunsAsAChildAsync()
    {
        FakeSelfTool self = new((_, _) => ValueTask.FromResult(0));

        TickToolOutput output = await Tools(command: "/bin/echo", self: self)
            .ToolAsync(call: new(["state", "invocations"]), cancellationToken: this.CancellationToken());

        Assert.Equal(expected: 0, actual: output.Status);
        Assert.Equal(expected: "state invocations\n", actual: output.Output);
        Assert.Empty(self.Calls);
    }

    [Fact]
    public async Task WithNoSelfToolTheToolRunsAsAChildAsync()
    {
        TickToolOutput output = await Tools(command: "/bin/echo", self: null)
            .ToolAsync(call: new(["a"]) { Quiet = true }, cancellationToken: this.CancellationToken());

        Assert.Equal(expected: "a\n", actual: output.Output);
    }

    [Fact]
    public async Task ACommandToAFileRunsInThisProcessWithStderrInTheFileAsync()
    {
        FakeSelfTool self = new(
            async (_, io) =>
            {
                await io.Output.WriteAsync("out "u8.ToArray(), TestContext.Current.CancellationToken);
                await io.Error.WriteAsync(
                    buffer: "err ".AsMemory(),
                    cancellationToken: TestContext.Current.CancellationToken
                );
                await io.Output.WriteAsync(io.Input, TestContext.Current.CancellationToken);

                return 1;
            }
        );
        string log = Path.Combine(Path.GetTempPath(), "self-tool-log-" + Guid.NewGuid().ToString("N"));

        try
        {
            await File.WriteAllTextAsync(path: log, contents: "before ", cancellationToken: this.CancellationToken());

            int status = await Tools(command: Environment.ProcessPath ?? "/proc/self/exe", self: self)
                .ToolToFileAsync(
                    arguments: ["precheck"],
                    input: "in"u8.ToArray(),
                    outputPath: log,
                    cancellationToken: this.CancellationToken()
                );

            Assert.Equal(expected: 1, actual: status);
            Assert.Equal(
                expected: "before out err in",
                actual: await File.ReadAllTextAsync(path: log, cancellationToken: this.CancellationToken())
            );
        }
        finally
        {
            File.Delete(log);
        }
    }

    private static TickTools Tools(string command, ISelfTool? self)
    {
        return new(
            settings: TickCases.Settings() with
            {
                OrchestratorCmd = command,
                OrchestratorCfwfMcpEndpoint = MCP_ENDPOINT,
            },
            log: new FakeBashLog(),
            time: TimeProvider.System,
            self: self
        );
    }
}
