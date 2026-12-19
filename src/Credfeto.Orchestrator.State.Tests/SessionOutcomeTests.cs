using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// The stalled-session policy record_session_outcome asks after each session: stalled when the session quit believing a
// tool was denied, or when a pull request made no progress and the session hit at least one denial, as bash's
// session_outcome_is_stalled decided it ([ = 1 ], [[ =~ ^[0-9]+$ ]] and [ -gt 0 ])
public sealed class SessionOutcomeTests : TestBase
{
    [Theory]
    [InlineData("1", "0", "0", true)]
    [InlineData("1", "", "", true)]
    [InlineData("1", "abc", "x", true)]
    [InlineData("0", "3", "1", true)]
    [InlineData("0", "1", "1", true)]
    [InlineData("", "007", "1", true)]
    [InlineData("0", "9223372036854775807", "1", true)]
    [InlineData("0", "0009223372036854775807", "1", true)]
    [InlineData("0", "0", "1", false)]
    [InlineData("0", "000", "1", false)]
    [InlineData("0", "3", "0", false)]
    [InlineData("0", "3", "", false)]
    [InlineData("0", "", "1", false)]
    [InlineData("0", "9223372036854775808", "1", false)]
    [InlineData("0", "99999999999999999999", "1", false)]
    [InlineData("0", " 3", "1", false)]
    [InlineData("0", "3 ", "1", false)]
    [InlineData("0", "3\n", "1", false)]
    [InlineData("0", "+3", "1", false)]
    [InlineData("0", "-3", "1", false)]
    [InlineData("0", "0x10", "1", false)]
    [InlineData("0", "١٥", "1", false)]
    [InlineData("0", "１５", "1", false)]
    [InlineData("01", "3", "01", false)]
    [InlineData(" 1", "3", "1 ", false)]
    [InlineData("1\n", "0", "0", false)]
    [InlineData("true", "3", "true", false)]
    [InlineData("１", "3", "１", false)]
    public static void TheAnswerIsBashsStalledPolicy(string quit, string denials, string noProgress, bool stalled)
    {
        StateResult result = StateQueries.SessionOutcome(quit: quit, denials: denials, noProgress: noProgress);

        Assert.Equal(expected: StateQueries.Answered, actual: result.ExitCode);
        Assert.Equal(expected: stalled ? "stalled\n" : "ok\n", actual: Encoding.ASCII.GetString(result.Output.Span));
    }

    [Theory]
    [InlineData("1", "0", "0", 0, "stalled\n")]
    [InlineData("0", "2", "1", 0, "stalled\n")]
    [InlineData("0", "2", "0", 0, "ok\n")]
    [InlineData("0", "", "", 0, "ok\n")]
    [InlineData("\uFFFD", "2", "1", 0, "stalled\n")]
    [InlineData("0", "2\uFFFD", "1", 0, "ok\n")]
    [InlineData("1", "\uFFFD", "\uFFFD", 0, "stalled\n")]
    public static async Task TheCommandLineAnswersEvenAnArgumentThatWasNotUtf8Async(
        string quit,
        string denials,
        string noProgress,
        int status,
        string stdout
    )
    {
        (int exitCode, string output, string error) = await RunAsync(
            "state",
            "session-outcome",
            "--quit",
            quit,
            "--denials",
            denials,
            "--no-progress",
            noProgress
        );

        Assert.Equal(expected: status, actual: exitCode);
        Assert.Equal(expected: stdout, actual: output);
        Assert.Equal(expected: status == 0, actual: error.Length == 0);
    }

    [Theory]
    [InlineData("state|session-outcome|--quit|1|--denials|0")]
    [InlineData("state|session-outcome|--quit|1|--denials|0|--no-progress|0|--quit|1")]
    [InlineData("state|session-outcome|--quit|1|--denials|0|--no-progress|0|--id|7")]
    public static async Task AnythingButTheThreeOptionsOnceIsAUsageErrorAsync(string args)
    {
        (int exitCode, string output, string error) = await RunAsync(args.Split('|'));

        Assert.Equal(expected: StateCommandRunner.Usage, actual: exitCode);
        Assert.Empty(output);
        Assert.Contains(
            expectedSubstring: "state session-outcome needs --quit <value> --denials <value> --no-progress <value>",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunAsync(params string[] args)
    {
        await using StringWriter error = new(CultureInfo.InvariantCulture);
        await using MemoryStream output = new();
        int exitCode = await new StateCommandRunner(
            queries: new StateQueries(TimeProvider.System),
            input: () => Stream.Null,
            environment: _ => null
        ).RunAsync(
            args: args,
            output: output,
            error: error,
            cancellationToken: global::System.Threading.CancellationToken.None
        );

        return (exitCode, Encoding.UTF8.GetString(output.ToArray()), error.ToString());
    }
}
