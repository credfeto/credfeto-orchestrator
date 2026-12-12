using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

public sealed class StateCommandRunnerTests : TestBase
{
    [Fact]
    public async Task AUsageErrorPrintsTheUsageAsync()
    {
        await using StringWriter error = new(CultureInfo.InvariantCulture);
        await using MemoryStream output = new();

        int status = await Runner()
            .RunAsync(
                args: ["state", "rate-limit"],
                output: output,
                error: error,
                cancellationToken: this.CancellationToken()
            );

        Assert.Equal(expected: StateCommandRunner.Usage, actual: status);
        Assert.Contains(
            expectedSubstring: "Usage: credfeto-orchestrator state",
            actualString: error.ToString(),
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(expected: 0, actual: output.Length);
    }

    [Fact]
    public async Task AnArgumentThatWasNotUtf8IsRefusedAsync()
    {
        await using StringWriter error = new(CultureInfo.InvariantCulture);
        await using MemoryStream output = new();

        int status = await Runner()
            .RunAsync(
                args: ["state", "rate-limit", "--state-dir", "/nowhere", "--owner", "bad\uFFFD"],
                output: output,
                error: error,
                cancellationToken: this.CancellationToken()
            );

        Assert.Equal(expected: StateCommandRunner.Refused, actual: status);
        Assert.Equal(
            expected: "credfeto-orchestrator: state: an argument is not UTF-8" + Environment.NewLine,
            actual: error.ToString()
        );
    }

    [Fact]
    public async Task AMissingFileIsAnsweredAsync()
    {
        await using StringWriter error = new(CultureInfo.InvariantCulture);
        await using MemoryStream output = new();

        int status = await Runner()
            .RunAsync(
                args: ["state", "invocations", "--session-dir", "/nowhere", "--type", "Issue", "--id", "7"],
                output: output,
                error: error,
                cancellationToken: this.CancellationToken()
            );

        Assert.Equal(expected: StateQueries.Answered, actual: status);
        Assert.Equal(expected: "0 0"u8.ToArray(), actual: output.ToArray());
        Assert.Equal(expected: string.Empty, actual: error.ToString());
    }

    [Fact]
    public async Task ANulByteIsDroppedWithAWarningAsync()
    {
        DirectoryInfo session = Directory.CreateTempSubdirectory("state-runner-");

        try
        {
            await File.WriteAllBytesAsync(
                path: session.FullName + "/PullRequest_7.env-unblocks",
                bytes: "\u00b2\0\n"u8.ToArray(),
                cancellationToken: this.CancellationToken()
            );
            await using StringWriter error = new(CultureInfo.InvariantCulture);
            await using MemoryStream output = new();

            int status = await Runner()
                .RunAsync(
                    args:
                    [
                        "state",
                        "env-unblock-attempts",
                        "--session-dir",
                        session.FullName,
                        "--id",
                        "7",
                        "--ctype",
                        "en_US.UTF-8",
                        "--collate",
                        "en_US.UTF-8",
                    ],
                    output: output,
                    error: error,
                    cancellationToken: this.CancellationToken()
                );

            Assert.Equal(expected: StateQueries.Answered, actual: status);
            Assert.Equal(expected: "\u00b2"u8.ToArray(), actual: output.ToArray());
            Assert.Equal(
                expected: "credfeto-orchestrator: state: warning: ignored a NUL byte in "
                    + session.FullName
                    + "/PullRequest_7.env-unblocks, as bash's command substitution does"
                    + Environment.NewLine,
                actual: error.ToString()
            );
        }
        finally
        {
            session.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("en_US.UTF-8", StateQueries.Answered)]
    [InlineData("C.UTF-8", StateQueries.Stale)]
    public async Task TheRateLimitTakesTheCallersLocaleAsync(string locale, int expected)
    {
        DirectoryInfo state = Directory.CreateTempSubdirectory("state-runner-");

        try
        {
            Directory.CreateDirectory(state.FullName + "/owner");
            await File.WriteAllBytesAsync(
                path: state.FullName + "/owner/rate-limit",
                bytes: "\u00b2\n"u8.ToArray(),
                cancellationToken: this.CancellationToken()
            );
            await using StringWriter error = new(CultureInfo.InvariantCulture);
            await using MemoryStream output = new();

            int status = await Runner()
                .RunAsync(
                    args:
                    [
                        "state",
                        "rate-limit",
                        "--state-dir",
                        state.FullName,
                        "--owner",
                        "owner",
                        "--ctype",
                        locale,
                        "--collate",
                        locale,
                    ],
                    output: output,
                    error: error,
                    cancellationToken: this.CancellationToken()
                );

            Assert.Equal(expected: expected, actual: status);
            Assert.Equal(expected: 0, actual: output.Length);
            Assert.Equal(expected: string.Empty, actual: error.ToString());
        }
        finally
        {
            state.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task ALastDiagnosticNulByteIsDroppedWithAWarningAsync()
    {
        DirectoryInfo session = Directory.CreateTempSubdirectory("state-runner-");

        try
        {
            await File.WriteAllBytesAsync(
                path: session.FullName + "/Issue_7.last-diagnostic",
                bytes: "a\0b\n\n"u8.ToArray(),
                cancellationToken: this.CancellationToken()
            );
            await using StringWriter error = new(CultureInfo.InvariantCulture);
            await using MemoryStream output = new();

            int status = await Runner()
                .RunAsync(
                    args:
                    [
                        "state",
                        "last-diagnostic",
                        "--session-dir",
                        session.FullName,
                        "--type",
                        "Issue",
                        "--id",
                        "7",
                    ],
                    output: output,
                    error: error,
                    cancellationToken: this.CancellationToken()
                );

            Assert.Equal(expected: StateQueries.Answered, actual: status);
            Assert.Equal(expected: "ab\n\n"u8.ToArray(), actual: output.ToArray());
            Assert.Equal(
                expected: "credfeto-orchestrator: state: warning: ignored a NUL byte in "
                    + session.FullName
                    + "/Issue_7.last-diagnostic, as bash's command substitution does"
                    + Environment.NewLine,
                actual: error.ToString()
            );
        }
        finally
        {
            session.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("abc", StateQueries.NotFound, "")]
    [InlineData("", StateQueries.NotFound, "")]
    [InlineData(" +2 ", StateQueries.Answered, "2\n")]
    [InlineData("4", StateQueries.NotFound, "")]
    public async Task TheMinimumSampleCountIsAnyTextAsync(string minSamples, int expected, string printed)
    {
        DirectoryInfo state = Directory.CreateTempSubdirectory("state-runner-");

        try
        {
            Directory.CreateDirectory(state.FullName + "/owner");
            await File.WriteAllTextAsync(
                path: state.FullName + "/owner/pull-durations",
                contents: "3\n1\n2\n",
                cancellationToken: this.CancellationToken()
            );
            await using StringWriter error = new(CultureInfo.InvariantCulture);
            await using MemoryStream output = new();

            int status = await Runner()
                .RunAsync(
                    args:
                    [
                        "state",
                        "pull-duration-baseline",
                        "--state-dir",
                        state.FullName,
                        "--owner",
                        "owner",
                        "--min-samples",
                        minSamples,
                    ],
                    output: output,
                    error: error,
                    cancellationToken: this.CancellationToken()
                );

            Assert.Equal(expected: expected, actual: status);
            Assert.Equal(expected: printed, actual: Encoding.ASCII.GetString(output.ToArray()));
            Assert.Equal(expected: string.Empty, actual: error.ToString());
        }
        finally
        {
            state.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task AnAnswerThatCannotBeWrittenFailsAsync()
    {
        await using StringWriter error = new(CultureInfo.InvariantCulture);
        await using FailingStream output = new();

        int status = await Runner()
            .RunAsync(
                args: ["state", "session-denials-summary", "--file", "/nowhere/session-denials.2026-11-24"],
                output: output,
                error: error,
                cancellationToken: this.CancellationToken()
            );

        Assert.Equal(expected: StateCommandRunner.Failed, actual: status);
        Assert.Contains(
            expectedSubstring: "broken pipe",
            actualString: error.ToString(),
            comparisonType: StringComparison.Ordinal
        );
    }

    private static StateCommandRunner Runner()
    {
        return new(new StateQueries(new FakeTimeProvider()));
    }
}
