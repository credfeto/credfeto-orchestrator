using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Versioning;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// run pr-path's request and answer (slice 127 of 128): the values oneshot sends, refused when they are not one, and
// the answer oneshot reads
public sealed class PullRequestPathRequestTests : TestBase
{
    [Fact]
    public static void TheValuesAreReadInOrder()
    {
        PullRequestPathRequest request = PullRequestPaths.Request();

        Assert.False(condition: request.Pivot, userMessage: "direct");
        Assert.Equal(expected: "5", actual: request.NumberText);
        Assert.Equal(expected: "acme", actual: Text(request.Owner));
        Assert.Equal(expected: "bot", actual: Text(request.Login));
        Assert.Equal(expected: "bot@example.com", actual: Text(request.Email));
        Assert.Equal(expected: "prpixie", actual: Text(request.Creator));
        Assert.False(condition: request.PlanApproved, userMessage: "false");
        Assert.True(condition: PullRequestPaths.Request(mode: "pivot").Pivot, userMessage: "pivot");
    }

    [Theory]
    [InlineData(0, "sideways")]
    [InlineData(1, "")]
    [InlineData(1, "5x")]
    [InlineData(1, "1234567890")]
    [InlineData(48, "maybe")]
    public static void AValueThatIsNotOneRefusesTheRequest(int at, string value)
    {
        List<byte[]> values = PullRequestPaths.Values();
        values[at] = Encoding.UTF8.GetBytes(value);

        Assert.Null(PullRequestPathRequest.Read(values));
    }

    [Theory]
    [InlineData(48)]
    [InlineData(50)]
    public static void TheWrongCountRefusesTheRequest(int count)
    {
        List<byte[]> values = PullRequestPaths.Values();

        while (values.Count < count)
        {
            values.Add([]);
        }

        Assert.Null(PullRequestPathRequest.Read(values.GetRange(index: 0, count: count)));
    }

    [Theory]
    [InlineData("acme/r1/5", "opt-5")]
    [InlineData("acme/r1/6", "opt-6")]
    [InlineData("acme/r1/7", "")]
    [InlineData("acme/r1", "")]
    public static void TheCachedMapsAreReadByKey(string key, string expected)
    {
        PullRequestPathRequest request = PullRequestPaths.Request();

        byte[] value = PullRequestPathRequest.Cached(
            map: request.CachedOptionIds.Span,
            key: Encoding.UTF8.GetBytes(key)
        );

        Assert.Equal(expected: expected, actual: Encoding.UTF8.GetString(value));
    }

    [Fact]
    public static void ForAnotherNumberKeepsTheRest()
    {
        PullRequestPathRequest request = PullRequestPaths.Request(mode: "pivot").For("7"u8);

        Assert.Equal(expected: "7", actual: request.NumberText);
        Assert.True(condition: request.Pivot, userMessage: "still the pivot");
        Assert.Equal(expected: "acme/r1", actual: Text(request.Repository));
    }

    [Fact]
    public static void TheAnswerHoldsTheFieldsThenTheRecords()
    {
        PullRequestPathDecision decision = new()
        {
            Verdict = PullRequestPathDecision.Work,
            LogNumber = "5",
            Serialise = true,
            Login = "bot"u8.ToArray(),
            Fields = ["OPEN"u8.ToArray(), "false"u8.ToArray()],
            Records = "a\0b\0"u8.ToArray(),
        };

        string answer = Encoding.UTF8.GetString(decision.Answer()).Replace(oldChar: '\0', newChar: '|');

        Assert.Equal(expected: "pr-path|work||PullRequest|5||1|||bot|||||2|OPEN|false|a|b|", actual: answer);
    }

    [Fact]
    [SupportedOSPlatform("linux")]
    public async Task ARequestThatIsNotOneWritesNothingAsync()
    {
        string answer = Path.Combine(path1: Path.GetTempPath(), path2: "pr-path-" + Guid.NewGuid().ToString("N"));
        using MemoryStream input = new("direct\05\0"u8.ToArray());
        await using StringWriter error = new();

        int status = await PullRequestPathCommand.RunAsync(
            args: ["run", "pr-path", "--answer", answer],
            input: input,
            error: error,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: RunCommandRunner.Usage, actual: status);
        Assert.False(condition: File.Exists(answer), userMessage: "no answer is written");
        Assert.Equal(
            expected: "run: pr-path: expected 49 NUL-ended values on stdin" + Environment.NewLine,
            actual: error.ToString()
        );
    }

    [Theory]
    [InlineData("run pr-path")]
    [InlineData("run pr-path --answer")]
    [InlineData("run pr-path --file x")]
    [SupportedOSPlatform("linux")]
    public async Task AUsageErrorWritesNothingAsync(string words)
    {
        string[] args = words.Split(' ');
        using MemoryStream input = new();
        await using StringWriter error = new();

        int status = await PullRequestPathCommand.RunAsync(
            args: args,
            input: input,
            error: error,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: RunCommandRunner.Usage, actual: status);
        Assert.StartsWith(
            expectedStartString: "run: expected: run pr-path --answer <file>",
            actualString: error.ToString(),
            comparisonType: StringComparison.Ordinal
        );
    }

    private static string Text(ReadOnlyMemory<byte> value)
    {
        return Encoding.UTF8.GetString(value.Span);
    }
}
