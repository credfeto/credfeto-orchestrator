using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Discovery;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// discovery pr-ci-gate: each answer, the clock as ci_checks_timed_out kept it, and the state files the parity cases do
// not reach
public sealed class DiscoveryPrCiGateTests : TestBase
{
    private const string PENDING_PR = "{\"headCheckRunsRunning\":true}";
    private const string HEAD = "abc123";
    private const long NOW = 1_700_000_000;
    private const long TIMEOUT = 30;

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("not json")]
    [InlineData("{\"statusCheckRollup\":[{\"__typename\":\"CheckRun\",\"status\":\"COMPLETED\"}]}")]
    public static async Task APullRequestWithNoPendingCheckIsClearAsync(string pr)
    {
        using StateDirectory directory = new();
        await directory.WriteAsync($"{HEAD} {NOW - 100_000}");

        Assert.Equal(expected: "clear\n", actual: Gate(pr: pr, stateFile: directory.File, headSha: HEAD));
    }

    [Fact]
    public static void APendingPullRequestWithNoHeadCommitIsPendingWithNoClock()
    {
        using StateDirectory directory = new();

        Assert.Equal(expected: "pending\n", actual: Gate(pr: PENDING_PR, stateFile: directory.File, headSha: ""));
    }

    [Theory]
    [InlineData("abc123 1700000000", "pending")]
    [InlineData("abc123 1699998201", "pending")]
    [InlineData("abc123 1699998200", "timed-out")]
    [InlineData("abc123 0", "timed-out")]
    [InlineData("abc123 1800000000", "pending")]
    [InlineData("abc123 x 1699998200", "timed-out")]
    [InlineData("abc123  1699998200", "timed-out")]
    [InlineData("abc123 015522000000", "pending")]
    [InlineData("abc123 012657244000", "timed-out")]
    [InlineData("abc123 99999999999999999999", "pending")]
    [InlineData("abc123 18446744073709551615", "timed-out")]
    [InlineData("other 1699998200", "pending-restart")]
    [InlineData("abc1234 1699998200", "pending-restart")]
    [InlineData("abc123", "pending-restart")]
    [InlineData("abc123 ", "pending-restart")]
    [InlineData("abc123 1699998200x", "pending-restart")]
    [InlineData("abc123 -5", "pending-restart")]
    [InlineData("abc123 +5", "pending-restart")]
    [InlineData("abc123 08", "pending-restart")]
    [InlineData("abc123 0019", "pending-restart")]
    [InlineData(" abc123 1699998200", "pending-restart")]
    [InlineData("abc123 \u0661\u0662", "pending-restart")]
    [InlineData("", "pending-restart")]
    public static void TheClockIsReadAsTheShellReadIt(string saved, string expected)
    {
        Assert.Equal(
            expected: expected,
            actual: PrCiGate.Clock(
                saved: Encoding.UTF8.GetBytes(saved),
                head: Encoding.UTF8.GetBytes(HEAD),
                now: NOW,
                timeoutMinutes: TIMEOUT
            )
        );
    }

    [Fact]
    public static void ATimeoutTooLargeForTheClockNeverRunsOut()
    {
        Assert.Equal(
            expected: "pending",
            actual: PrCiGate.Clock(
                saved: "abc123 0"u8,
                head: Encoding.UTF8.GetBytes(HEAD),
                now: long.MaxValue,
                timeoutMinutes: long.MaxValue
            )
        );
    }

    [Theory]
    [InlineData("abc123 1699998200\n", "timed-out")]
    [InlineData("abc123 1699998200\n\n\n", "timed-out")]
    [InlineData("abc\u0000123 1699998200\u0000\n", "timed-out")]
    [InlineData("abc123 1699998200\nx", "pending-restart")]
    [InlineData("\n", "pending-restart")]
    public static async Task TheFileIsReadAsCommandSubstitutionReadsItAsync(string content, string expected)
    {
        using StateDirectory directory = new();
        await directory.WriteAsync(content);

        Assert.Equal(expected: expected + "\n", actual: Gate(pr: PENDING_PR, stateFile: directory.File, headSha: HEAD));
    }

    [Fact]
    public static void AMissingFileStartsTheClock()
    {
        using StateDirectory directory = new();

        Assert.Equal(
            expected: "pending-restart\n",
            actual: Gate(pr: PENDING_PR, stateFile: directory.File, headSha: HEAD)
        );
    }

    [Fact]
    public static void ADirectoryStartsTheClock()
    {
        using StateDirectory directory = new();
        Directory.CreateDirectory(directory.File);

        Assert.Equal(
            expected: "pending-restart\n",
            actual: Gate(pr: PENDING_PR, stateFile: directory.File, headSha: HEAD)
        );
    }

    [Fact]
    public static async Task ALinkToAFileIsFollowedAndADanglingOneStartsTheClockAsync()
    {
        using StateDirectory directory = new();
        string target = Path.Combine(path1: directory.Path, path2: "target");
        await File.WriteAllTextAsync(
            path: target,
            contents: $"{HEAD} {NOW - 100_000}",
            cancellationToken: TestContext.Current.CancellationToken
        );
        File.CreateSymbolicLink(path: directory.File, pathToTarget: target);

        Assert.Equal(expected: "timed-out\n", actual: Gate(pr: PENDING_PR, stateFile: directory.File, headSha: HEAD));

        File.Delete(target);

        Assert.Equal(
            expected: "pending-restart\n",
            actual: Gate(pr: PENDING_PR, stateFile: directory.File, headSha: HEAD)
        );
    }

    [Fact]
    public static async Task AHeadCommitIsComparedByItsUtf8BytesAsync()
    {
        using StateDirectory directory = new();
        await directory.WriteAsync($"h\u00e9ad {NOW}");

        Assert.Equal(
            expected: "pending\n",
            actual: Gate(pr: PENDING_PR, stateFile: directory.File, headSha: "h\u00e9ad")
        );
    }

    private static string Gate(string pr, string stateFile, string headSha)
    {
        DiscoveryOutcome outcome = DiscoveryCommandRunner.PrCiGate(
            pr: pr,
            request: new(StateFile: stateFile, HeadSha: headSha, Now: NOW, TimeoutMinutes: TIMEOUT)
        );

        Assert.Equal(expected: ExitCodes.Success, actual: outcome.ExitCode);
        Assert.Null(outcome.Problem);

        return outcome.Printed;
    }

    // A directory of its own for a test's state file, PullRequest_5.pending_ci, removed afterwards
    private sealed class StateDirectory : IDisposable
    {
        public StateDirectory()
        {
            this.Path = Directory.CreateTempSubdirectory("pr-ci-gate.").FullName;
            this.File = System.IO.Path.Combine(path1: this.Path, path2: "PullRequest_5.pending_ci");
        }

        public string Path { get; }

        public string File { get; }

        public Task WriteAsync(string content)
        {
            return System.IO.File.WriteAllTextAsync(
                path: this.File,
                contents: content,
                cancellationToken: TestContext.Current.CancellationToken
            );
        }

        public void Dispose()
        {
            Directory.Delete(path: this.Path, recursive: true);
        }
    }
}
