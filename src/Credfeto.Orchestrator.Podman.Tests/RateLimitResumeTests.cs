using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

// The rate-limit-resume query's options, environment and refusals; its answers are the parity fixture's
public sealed class RateLimitResumeTests : TestBase
{
    private const string MESSAGE = "You've hit your limit · resets 3pm (UTC)\n";

    // 2026-03-29 00:50 UTC
    private const string NOW = "1774745400";

    [Fact]
    public static void ARateLimitResumeQueryTakesItsFourOptionsInAnyOrder()
    {
        string[] args =
        [
            "podman",
            "rate-limit-resume",
            "--buffer",
            "3600",
            "--now",
            NOW,
            "--collate",
            "C",
            "--ctype",
            "C",
        ];

        PodmanTextCommand? command = PodmanTextCommandParser.Parse(args: args, error: out string error);

        Assert.True(condition: PodmanTextCommandParser.IsQuery(args), userMessage: "rate-limit-resume");
        Assert.NotNull(command);
        Assert.Equal(expected: PodmanTextQuery.RATE_LIMIT_RESUME, actual: command.Query);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Contains(collection: PodmanTextCommandParser.Names, filter: name =>
            StringComparer.Ordinal.Equals(x: name, y: "rate-limit-resume")
        );
    }

    [Theory]
    [InlineData("podman|rate-limit-resume|--ctype|C|--collate|C|--now|1")]
    [InlineData("podman|rate-limit-resume|--ctype|C|--collate|C|--now|1|--buffer|1|--pattern|x")]
    [InlineData("podman|rate-limit-resume|--ctype|C|--collate|C|--now|1|--now|1")]
    public static void AnythingElseIsAUsageError(string args)
    {
        PodmanTextCommand? command = PodmanTextCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.Null(command);
        Assert.StartsWith(
            expectedStartString: "podman rate-limit-resume needs --",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("1774745400", "3600", "1774800000\n", 0)]
    [InlineData("1774745400", "0", "1774796400\n", 0)]
    [InlineData("1774745400", "-3600", "1774792800\n", 0)]
    [InlineData("1774800000", "9223372036854775807", "-9223372035079893009\n", 0)]
    public static void TheResumeTimeIsTheResetTimePlusTheBufferAsBashAddsIt(
        string now,
        string buffer,
        string printed,
        int exit
    )
    {
        PodmanResult result = Answer(message: MESSAGE, now: now, buffer: buffer, directory: null);

        Assert.Equal(expected: exit, actual: result.ExitCode);
        Assert.Equal(expected: printed, actual: Encoding.ASCII.GetString(result.Output.Span));
    }

    [Theory]
    [InlineData("Claude AI usage limit reached\n")]
    [InlineData("resets 3pm (UTC;rm -rf /)\n")]
    [InlineData("resets 08pm (UTC)\n")]
    [InlineData("resets 24am (UTC)\n")]
    [InlineData("resets Feb 30, 3pm (UTC)\n")]
    public static void AMessageWithNoResetTimeBashCouldReadPrintsNothingAndExitsOne(string message)
    {
        PodmanResult result = Answer(message: message, now: NOW, buffer: "3600", directory: null);

        Assert.Equal(expected: 1, actual: result.ExitCode);
        Assert.True(condition: result.Output.IsEmpty, userMessage: message);
    }

    [Theory]
    [InlineData("", "3600")]
    [InlineData("now", "3600")]
    [InlineData("+1", "3600")]
    [InlineData(" 1", "3600")]
    [InlineData("1", "-")]
    [InlineData("1", "9223372036854775808")]
    [InlineData("١", "3600")]
    public static void ANowOrBufferThatIsNotAWholeNumberIsRefused(string now, string buffer)
    {
        Assert.Throws<PodmanRefusedException>(() =>
            Answer(message: MESSAGE, now: now, buffer: buffer, directory: null)
        );
    }

    [Fact]
    public static void TheZoneIsReadUnderTzdir()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "rate-limit-zones-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            File.Copy(sourceFileName: "/usr/share/zoneinfo/Asia/Tokyo", destFileName: Path.Combine(directory, "UTC"));

            PodmanResult result = Answer(message: MESSAGE, now: NOW, buffer: "0", directory: directory);

            // 15:00 in Tokyo is 06:00 UTC, still to come at 00:50 UTC (09:50 there) on the 29th
            Assert.Equal(expected: "1774764000\n", actual: Encoding.ASCII.GetString(result.Output.Span));
        }
        finally
        {
            Directory.Delete(path: directory, recursive: true);
        }
    }

    [Fact]
    public static void AZoneThatNamesNoRegularFileIsRefused()
    {
        Assert.Throws<PodmanRefusedException>(() =>
            Answer(message: "resets 3pm (/dev/null)\n", now: NOW, buffer: "3600", directory: null)
        );
    }

    [Fact]
    public static void AWordThatIsNoMonthWithALongNumberIsRefused()
    {
        Assert.Throws<PodmanRefusedException>(() =>
            Answer(message: "resets Mon 20261219, 3pm (UTC)\n", now: NOW, buffer: "3600", directory: null)
        );
    }

    [Fact]
    public async System.Threading.Tasks.Task TheRunnerReadsTzdirFromItsEnvironmentAsync()
    {
        List<string> asked = [];
        PodmanCommandRunner runner = new(
            queries: new PodmanQueries(new FakePodmanRunner()),
            results: new ClaudeResultQueries(),
            input: () => new MemoryStream(Encoding.UTF8.GetBytes(MESSAGE)),
            environment: name =>
            {
                asked.Add(name);

                return null;
            }
        );
        using MemoryStream output = new();
        using StringWriter error = new();

        int status = await runner.RunAsync(
            args: ["podman", "rate-limit-resume", "--ctype", "C", "--collate", "C", "--now", NOW, "--buffer", "3600"],
            output: output,
            error: error,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: "1774800000\n", actual: Encoding.ASCII.GetString(output.ToArray()));
        Assert.Equal(expected: ["TZDIR"], actual: asked);
    }

    private static PodmanResult Answer(string message, string now, string buffer, string? directory)
    {
        string[] args =
        [
            "podman",
            "rate-limit-resume",
            "--ctype",
            "C",
            "--collate",
            "C",
            "--now",
            now,
            "--buffer",
            buffer,
        ];
        PodmanTextCommand command = PodmanTextCommandParser.Parse(args: args, error: out string error)
            ?? throw new InvalidOperationException(error);

        return ClaudeTextQueries.Answer(command: command, input: Encoding.UTF8.GetBytes(message), environment: name =>
            StringComparer.Ordinal.Equals(x: name, y: "TZDIR") ? directory : null
        );
    }
}
