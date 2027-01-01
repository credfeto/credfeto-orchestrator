using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The tick's steps that ran the tool as a child run its command in this process (slice 134 of 140 of #252): every
// ToolProcess call (slice 138 of 140, part 2) whose program is this process's own executable runs the command here with
// the standard files bash gave the child, and answers its status and its stdout; another program is still started
[SupportedOSPlatform("linux")]
public sealed class SelfCommandsTests : TestBase
{
    private static readonly IReadOnlyList<ReadOnlyMemory<byte>> Environment =
    [
        "PATH=/usr/bin:/bin"u8.ToArray(),
        "ORCHESTRATOR_CFWF_MCP_URL=https://mcp.example/mcp"u8.ToArray(),
    ];

    private static byte[] Own => Encoding.UTF8.GetBytes(System.Environment.ProcessPath ?? "/proc/self/exe");

    [Fact]
    public void AReadRunsTheCommandInThisProcessWithItsArguments()
    {
        FakeSelfTool self = new(
            async (arguments, io) =>
            {
                string length = io.Input.Length.ToString(CultureInfo.InvariantCulture);
                string said = string.Join(separator: ' ', values: arguments) + "|" + length;
                await io.Output.WriteAsync(Encoding.UTF8.GetBytes(said), TestContext.Current.CancellationToken);

                return 3;
            }
        );
        Use(self);

        ChildOutput output = new PullRequestBlockedTools(0).ReadFromNull(
            path: Own,
            arguments: Arguments("state", "invocations", "--id", "7"),
            environment: Environment
        );

        Assert.Equal(expected: 3, actual: output.Status);
        Assert.True(condition: output.Started, userMessage: "The command ran");
        Assert.Equal(expected: "state invocations --id 7|0", actual: Encoding.UTF8.GetString(output.Output.Span));
        Assert.Single(self.Calls);
    }

    [Fact]
    public void TheCommandReadsTheVariablesOfTheChildsEnvironment()
    {
        string? seen = null;
        FakeSelfTool self = new(
            (_, io) =>
            {
                seen = io.Variable("ORCHESTRATOR_CFWF_MCP_URL");

                return ValueTask.FromResult(0);
            }
        );
        Use(self);

        int status = new PullRequestBlockedTools(0).RunFromNull(
            path: Own,
            arguments: Arguments("github", "whoami"),
            environment: Environment
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: "https://mcp.example/mcp", actual: seen);
    }

    [Fact]
    public void AnotherProgramIsStillStarted()
    {
        FakeSelfTool self = new((_, _) => ValueTask.FromResult(9));
        Use(self);

        ChildOutput output = new PullRequestBlockedTools(0).ReadFromNull(
            path: "/bin/echo"u8,
            arguments: ["echo"u8.ToArray(), "state"u8.ToArray()],
            environment: Environment
        );

        Assert.Equal(expected: 0, actual: output.Status);
        Assert.Equal(expected: "state\n", actual: Encoding.UTF8.GetString(output.Output.Span));
        Assert.Empty(self.Calls);
    }

    [Fact]
    public void ThePipedInputIsTheCommandsStdin()
    {
        FakeSelfTool self = new(
            async (_, io) =>
            {
                await io.Output.WriteAsync(io.Input, TestContext.Current.CancellationToken);
                await io.Error.WriteAsync(
                    buffer: "not captured".AsMemory(),
                    cancellationToken: TestContext.Current.CancellationToken
                );

                return 0;
            }
        );
        Use(self);

        ChildOutput output = new PullRequestBlockedNoticeTools(0).ReadFromInput(
            path: Own,
            arguments: Arguments("predicate", "pr-is-terminal"),
            environment: Environment,
            input: "{\"state\":\"OPEN\"}"u8.ToArray()
        );

        Assert.Equal(expected: "{\"state\":\"OPEN\"}", actual: Encoding.UTF8.GetString(output.Output.Span));
    }

    [Fact]
    public void AHereStringIsReadFromItsDescriptor()
    {
        FakeSelfTool self = new(
            async (_, io) =>
            {
                Assert.False(condition: io.InputInherited, userMessage: "A here-string is not this process's stdin");
                await io.Output.WriteAsync(io.Input, TestContext.Current.CancellationToken);

                return 0;
            }
        );
        Use(self);

        ChildOutput output = new PullRequestBlockedNoticeTools(0).ReadHereString(
            path: Own,
            arguments: Arguments("discord", "text"),
            environment: Environment,
            text: "hello"u8.ToArray()
        );

        Assert.Equal(expected: 0, actual: output.Status);
        Assert.Equal(expected: "hello\n", actual: Encoding.UTF8.GetString(output.Output.Span));
    }

    [Fact]
    public void ACommandWithStdinAsItWasInheritsThisProcesssStdin()
    {
        bool? inherited = null;
        int length = -1;
        FakeSelfTool self = new(
            (_, io) =>
            {
                inherited = io.InputInherited;
                length = io.Input.Length;

                return ValueTask.FromResult(0);
            }
        );
        Use(self);

        ChildOutput output = new PullRequestBlockedTools(0).ReadQuietly(
            path: Own,
            arguments: Arguments("state", "invocations"),
            environment: Environment
        );

        Assert.Equal(expected: 0, actual: output.Status);
        Assert.True(condition: inherited, userMessage: "The command's stdin is this process's");
        Assert.Equal(expected: 0, actual: length);
    }

    [Fact]
    public async Task StdoutGoesToTheFileOpenedForItAsync()
    {
        string directory = NewDirectory();

        try
        {
            string file = Path.Combine(directory, "fields");
            FakeSelfTool self = new(
                async (_, io) =>
                {
                    await io.Output.WriteAsync(io.Input, TestContext.Current.CancellationToken);

                    return 2;
                }
            );
            Use(self);

            int status = new PullRequestReadTools(blockedSignals: 0, time: TimeProvider.System).RunPipedToFile(
                path: Own,
                arguments: Arguments("discovery", "pr-fields"),
                environment: Environment,
                input: "pr"u8.ToArray(),
                file: Encoding.UTF8.GetBytes(file)
            );

            Assert.Equal(expected: 2, actual: status);
            Assert.Equal(
                expected: "pr",
                actual: await File.ReadAllTextAsync(path: file, cancellationToken: this.CancellationToken())
            );
        }
        finally
        {
            Directory.Delete(path: directory, recursive: true);
        }
    }

    [Fact]
    public async Task StdoutAndStderrGoToTheirFilesAsync()
    {
        string directory = NewDirectory();

        try
        {
            string output = Path.Combine(directory, "out");
            string errors = Path.Combine(directory, "err");
            FakeSelfTool self = new(
                async (_, io) =>
                {
                    await io.Output.WriteAsync("o"u8.ToArray(), TestContext.Current.CancellationToken);
                    await io.Error.WriteAsync(
                        buffer: "e".AsMemory(),
                        cancellationToken: TestContext.Current.CancellationToken
                    );
                    await io.Errors.WriteAsync("E"u8.ToArray(), TestContext.Current.CancellationToken);

                    return 0;
                }
            );
            Use(self);

            ChildOutput result = new PullRequestRestTools(blockedSignals: 0, time: TimeProvider.System).Shell(
                path: Own,
                arguments: Arguments("podman", "run-container"),
                environment: Environment,
                io: ShellIo.FromNull.WithFiles(output: output, errors: errors)
            );

            Assert.Equal(expected: 0, actual: result.Status);
            Assert.Equal(
                expected: "o",
                actual: await File.ReadAllTextAsync(path: output, cancellationToken: this.CancellationToken())
            );
            Assert.Equal(
                expected: "eE",
                actual: await File.ReadAllTextAsync(path: errors, cancellationToken: this.CancellationToken())
            );
        }
        finally
        {
            Directory.Delete(path: directory, recursive: true);
        }
    }

    [Fact]
    public void StderrWithStdoutIsMergedInOrder()
    {
        FakeSelfTool self = new(
            async (_, io) =>
            {
                await io.Output.WriteAsync("1"u8.ToArray(), TestContext.Current.CancellationToken);
                await io.Error.WriteAsync(
                    buffer: "2".AsMemory(),
                    cancellationToken: TestContext.Current.CancellationToken
                );
                await io.Errors.WriteAsync("3"u8.ToArray(), TestContext.Current.CancellationToken);

                return 0;
            }
        );
        Use(self);

        ChildOutput result = new PullRequestRestTools(blockedSignals: 0, time: TimeProvider.System).Shell(
            path: Own,
            arguments: Arguments("git", "status"),
            environment: Environment,
            io: ShellIo.Of(input: ShellInput.Null, output: ShellOutput.Capture, errors: ShellErrors.Output)
        );

        Assert.Equal(expected: "123", actual: Encoding.UTF8.GetString(result.Output.Span));
    }

    [Fact]
    public void AFileThatCannotBeOpenedRunsNothing()
    {
        FakeSelfTool self = new((_, _) => ValueTask.FromResult(0));
        Use(self);

        ChildOutput result = new PullRequestRestTools(blockedSignals: 0, time: TimeProvider.System).Shell(
            path: Own,
            arguments: Arguments("podman", "run-container"),
            environment: Environment,
            io: ShellIo.FromNull.WithFiles(output: null, errors: "/nonexistent-s134/dir/err")
        );

        Assert.NotEqual(expected: 0, actual: result.Status);
        Assert.Empty(self.Calls);
    }

    [Fact]
    public void AnUnhandledExceptionIsReportedAsTheRuntimeReportsIt()
    {
        FakeSelfTool self = new((_, _) => throw new InvalidOperationException("broken"));
        Use(self);

        ChildOutput result = new PullRequestRestTools(blockedSignals: 0, time: TimeProvider.System).Shell(
            path: Own,
            arguments: Arguments("state", "mark"),
            environment: Environment,
            io: ShellIo.Of(input: ShellInput.Null, output: ShellOutput.Capture, errors: ShellErrors.Output)
        );

        Assert.Equal(expected: 134, actual: result.Status);
        Assert.StartsWith(
            expectedStartString: "Unhandled exception. System.InvalidOperationException: broken",
            actualString: Encoding.UTF8.GetString(result.Output.Span),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public void TheStatusIsItsLowEightBits()
    {
        FakeSelfTool self = new((_, _) => ValueTask.FromResult(258));
        Use(self);

        int status = new PullRequestBlockedTools(0).RunFromNull(
            path: Own,
            arguments: Arguments("state", "mark"),
            environment: Environment
        );

        Assert.Equal(expected: 2, actual: status);
    }

    [Fact]
    public void ACommandStoppedByTheShutdownEndsAsSigtermWould()
    {
        using CancellationTokenSource stopped = new();
        stopped.Cancel();
        FakeSelfTool self = new(
            async (_, _) =>
            {
                await Task.Delay(millisecondsDelay: 1, cancellationToken: stopped.Token);

                return 0;
            }
        );
        SelfCommands.Use(self: self, cancellationToken: stopped.Token);

        int status = new PullRequestBlockedTools(0).RunFromNull(
            path: Own,
            arguments: Arguments("state", "mark"),
            environment: Environment
        );

        Assert.Equal(expected: 143, actual: status);
    }

    private static void Use(ISelfTool self)
    {
        SelfCommands.Use(self: self, cancellationToken: TestContext.Current.CancellationToken);
    }

    private static IReadOnlyList<ReadOnlyMemory<byte>> Arguments(params string[] words)
    {
        List<ReadOnlyMemory<byte>> arguments = [Own];

        foreach (string word in words)
        {
            arguments.Add(Encoding.UTF8.GetBytes(word));
        }

        return arguments;
    }

    private static string NewDirectory()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "s134-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        return directory;
    }
}
