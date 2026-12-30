using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The tool's own commands run in this process (slice 133 of 140 of #252): the stdin, stdout, stderr, environment and
// status a command run in this process gets are those it would have had as a child
[SupportedOSPlatform("linux")]
public sealed class SelfToolRunTests : TestBase
{
    [Fact]
    public void AVariableIsTheFirstEntryForItsName()
    {
        Func<string, string?> variable = SelfToolRun.Variables(
            Block("A=1", "B=x=y", "A=2", "NOEQUALS", "=empty", "C=")
        );

        Assert.Equal(expected: "1", actual: variable("A"));
        Assert.Equal(expected: "x=y", actual: variable("B"));
        Assert.Equal(expected: string.Empty, actual: variable("C"));
        Assert.Null(variable("NOEQUALS"));
        Assert.Null(variable(string.Empty));
        Assert.Null(variable("D"));
    }

    [Fact]
    public async Task TheCommandGetsTheInputAndTheEnvironmentAsync()
    {
        string? seen = null;
        string? read = null;
        FakeSelfTool self = new(
            async (_, io) =>
            {
                seen = io.Variable("NAME");
                read = Encoding.UTF8.GetString(io.Input.Span);
                await io.Output.WriteAsync("out"u8.ToArray(), TestContext.Current.CancellationToken);

                return 0;
            }
        );

        ChildOutput output = await this.RunAsync(self: self, errors: SelfToolErrors.Own, ownError: TextWriter.Null);

        Assert.Equal(expected: "value", actual: seen);
        Assert.Equal(expected: "in", actual: read);
        Assert.Equal(expected: "out", actual: Encoding.UTF8.GetString(output.Output.Span));
        Assert.True(condition: output.Started, userMessage: "a command run in this process counts as started");
        Assert.Equal(expected: ["state", "invocations"], actual: self.Calls[0]);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(255, 255)]
    [InlineData(256, 0)]
    [InlineData(300, 44)]
    [InlineData(-1, 255)]
    public async Task TheStatusIsItsLowEightBitsAsync(int returned, int expected)
    {
        FakeSelfTool self = new((_, _) => ValueTask.FromResult(returned));

        ChildOutput output = await this.RunAsync(
            self: self,
            errors: SelfToolErrors.Discarded,
            ownError: TextWriter.Null
        );

        Assert.Equal(expected: expected, actual: output.Status);
    }

    [Fact]
    public async Task OwnErrorsGoToThisProcesssStderrAsync()
    {
        await using StringWriter own = new();

        ChildOutput output = await this.RunAsync(self: Interleaving(), errors: SelfToolErrors.Own, ownError: own);

        Assert.Equal(expected: "ac", actual: Encoding.UTF8.GetString(output.Output.Span));
        Assert.Equal(expected: "b", actual: own.ToString());
    }

    [Fact]
    public async Task DiscardedErrorsGoNowhereAsync()
    {
        await using StringWriter own = new();

        ChildOutput output = await this.RunAsync(self: Interleaving(), errors: SelfToolErrors.Discarded, ownError: own);

        Assert.Equal(expected: "ac", actual: Encoding.UTF8.GetString(output.Output.Span));
        Assert.Equal(expected: string.Empty, actual: own.ToString());
    }

    [Fact]
    public async Task MergedErrorsGoWithStdoutInTheOrderWrittenAsync()
    {
        await using StringWriter own = new();

        ChildOutput output = await this.RunAsync(self: Interleaving(), errors: SelfToolErrors.Output, ownError: own);

        Assert.Equal(expected: "abc", actual: Encoding.UTF8.GetString(output.Output.Span));
        Assert.Equal(expected: string.Empty, actual: own.ToString());
    }

    [Fact]
    public async Task MergedErrorBytesGoWithStdoutInTheOrderWrittenAsync()
    {
        await using StringWriter own = new();

        ChildOutput output = await this.RunAsync(
            self: ByteInterleaving(),
            errors: SelfToolErrors.Output,
            ownError: own
        );

        Assert.Equal(expected: "abcd", actual: Encoding.UTF8.GetString(output.Output.Span));
        Assert.Equal(expected: string.Empty, actual: own.ToString());
    }

    [Fact]
    public async Task DiscardedErrorBytesGoNowhereAsync()
    {
        await using StringWriter own = new();

        ChildOutput output = await this.RunAsync(
            self: ByteInterleaving(),
            errors: SelfToolErrors.Discarded,
            ownError: own
        );

        Assert.Equal(expected: "ad", actual: Encoding.UTF8.GetString(output.Output.Span));
        Assert.Equal(expected: string.Empty, actual: own.ToString());
    }

    [Fact]
    public async Task TheCommandGetsTheEnvironmentBlockAsync()
    {
        IReadOnlyList<ReadOnlyMemory<byte>>? seen = null;
        FakeSelfTool self = new(
            (_, io) =>
            {
                seen = io.Environment;

                return ValueTask.FromResult(0);
            }
        );

        await this.RunAsync(self: self, errors: SelfToolErrors.Discarded, ownError: TextWriter.Null);

        Assert.NotNull(seen);
        ReadOnlyMemory<byte> entry = Assert.Single(seen);
        Assert.Equal(expected: "NAME=value", actual: Encoding.UTF8.GetString(entry.Span));
    }

    [Fact]
    public async Task AnUnhandledExceptionIsReportedWithTheAbortStatusAsync()
    {
        await using StringWriter own = new();
        FakeSelfTool self = new((_, _) => throw new InvalidOperationException("broken"));

        ChildOutput output = await this.RunAsync(self: self, errors: SelfToolErrors.Own, ownError: own);

        Assert.Equal(expected: 134, actual: output.Status);
        Assert.StartsWith(
            expectedStartString: "Unhandled exception. System.InvalidOperationException: broken",
            actualString: own.ToString(),
            comparisonType: StringComparison.Ordinal
        );
    }

    [Fact]
    public Task ACancelledCommandIsNotAnUnhandledExceptionAsync()
    {
        FakeSelfTool self = new((_, _) => throw new OperationCanceledException());

        return Assert.ThrowsAsync<OperationCanceledException>(() =>
            this.RunAsync(self: self, errors: SelfToolErrors.Own, ownError: TextWriter.Null).AsTask()
        );
    }

    [Fact]
    public void ThisProcesssExecutableIsItsOwn()
    {
        Assert.True(condition: SelfToolRun.IsOwnExecutable("/proc/self/exe"), userMessage: "/proc/self/exe");
        Assert.True(
            condition: SelfToolRun.IsOwnExecutable(Environment.ProcessPath ?? "/proc/self/exe"),
            userMessage: "the process path"
        );
    }

    [Fact]
    public void AnotherFileIsNotItsOwn()
    {
        string copy = Path.Combine(Path.GetTempPath(), "self-tool-" + Guid.NewGuid().ToString("N"));

        try
        {
            File.Copy(sourceFileName: Environment.ProcessPath ?? "/proc/self/exe", destFileName: copy);

            Assert.False(condition: SelfToolRun.IsOwnExecutable(copy), userMessage: "a copy is another file");
            Assert.False(condition: SelfToolRun.IsOwnExecutable("/bin/sh"), userMessage: "another program");
            Assert.False(condition: SelfToolRun.IsOwnExecutable(copy + ".missing"), userMessage: "a missing file");
        }
        finally
        {
            File.Delete(copy);
        }
    }

    // Writes "a" to stdout, "b" to stderr, then "c" to stdout
    private static FakeSelfTool Interleaving()
    {
        return new(
            async (_, io) =>
            {
                await io.Output.WriteAsync("a"u8.ToArray(), TestContext.Current.CancellationToken);
                await io.Error.WriteAsync(
                    buffer: "b".AsMemory(),
                    cancellationToken: TestContext.Current.CancellationToken
                );
                await io.Output.WriteAsync("c"u8.ToArray(), TestContext.Current.CancellationToken);

                return 0;
            }
        );
    }

    // Writes "a" to stdout, "b" as error text, "c" as error bytes (a program the command starts), then "d" to stdout
    private static FakeSelfTool ByteInterleaving()
    {
        return new(
            async (_, io) =>
            {
                await io.Output.WriteAsync("a"u8.ToArray(), TestContext.Current.CancellationToken);
                await io.Error.WriteAsync(
                    buffer: "b".AsMemory(),
                    cancellationToken: TestContext.Current.CancellationToken
                );
                await io.Error.FlushAsync(TestContext.Current.CancellationToken);
                await io.Errors.WriteAsync("c"u8.ToArray(), TestContext.Current.CancellationToken);
                await io.Output.WriteAsync("d"u8.ToArray(), TestContext.Current.CancellationToken);

                return 0;
            }
        );
    }

    private ValueTask<ChildOutput> RunAsync(FakeSelfTool self, SelfToolErrors errors, TextWriter ownError)
    {
        return SelfToolRun.RunAsync(
            self: self,
            arguments: ["state", "invocations"],
            environment: Block("NAME=value"),
            input: "in"u8.ToArray(),
            errors: errors,
            ownError: ownError,
            cancellationToken: this.CancellationToken()
        );
    }

    private static IReadOnlyList<ReadOnlyMemory<byte>> Block(params string[] entries)
    {
        List<ReadOnlyMemory<byte>> block = [];

        foreach (string entry in entries)
        {
            block.Add(Encoding.UTF8.GetBytes(entry));
        }

        return block;
    }
}
