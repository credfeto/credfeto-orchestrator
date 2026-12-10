using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Discord.Tests;

public sealed class DiscordCommandRunnerTests : TestBase
{
    private const string HOST_HEALTH_PAYLOAD = """
        {
          "embeds": [
            {
              "title": "Host Health: gpg_agent_down",
              "color": 15158332,
              "description": "line one\nline \"two\""
            }
          ]
        }

        """;

    [Fact]
    public async Task APayloadPrintsAsJqPrintsItAsync()
    {
        (int status, string output, string error) = await this.RunAsync(
            "discord",
            "payload",
            "host-health",
            "--title",
            "Host Health: gpg_agent_down",
            "--message",
            "line one\nline \"two\""
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: HOST_HEALTH_PAYLOAD, actual: output);
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Fact]
    public async Task AUsageErrorPrintsTheUsageAsync()
    {
        (int status, string output, string error) = await this.RunAsync("discord", "payload", "host-health");

        Assert.Equal(expected: DiscordCommandRunner.Usage, actual: status);
        Assert.Contains(
            expectedSubstring: "Usage: credfeto-orchestrator discord payload",
            actualString: error,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(expected: string.Empty, actual: output);
    }

    // .NET gives Main "bad \uFFFDA" for the bytes "bad " f0 "A"; jq reads them as "bad " and one U+FFFD (a cut
    // sequence at the end takes the rest of the text), so the tool reads the bytes from the command line, which
    // holds dotnet's own arguments before the tool's when dotnet runs the tool's dll
    [Fact]
    public async Task AnArgumentThatIsNotUtf8IsReadAsJqReadsItAsync()
    {
        (int status, string output, string error) = await this.RunWithBytesAsync(
            commandLine: [Text("dotnet"), Text("Credfeto.Orchestrator.Cmd.dll"), .. HostHealth("f041")],
            args: ["discord", "payload", "host-health", "--title", "t", "--message", "bad \uFFFDA"]
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Contains(
            expectedSubstring: "\"description\": \"bad \uFFFD\"\n",
            actualString: output,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(expected: string.Empty, actual: error);
    }

    // A U+FFFD that is in the text, as its UTF-8 bytes, is kept as it is
    [Fact]
    public async Task AReplacementCharacterInTheTextIsKeptAsync()
    {
        (int status, string output, _) = await this.RunWithBytesAsync(
            commandLine: HostHealth("efbfbd41"),
            args: ["discord", "payload", "host-health", "--title", "t", "--message", "bad \uFFFDA"]
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Contains(
            expectedSubstring: "\"description\": \"bad \uFFFDA\"\n",
            actualString: output,
            comparisonType: StringComparison.Ordinal
        );
    }

    // Bytes that cannot be read, or that are not the arguments Main got, are refused
    [Fact]
    public async Task AnArgumentWhoseBytesCannotBeReadIsRefusedAsync()
    {
        (int missing, string output, string error) = await this.RunWithBytesAsync(
            commandLine: null,
            args: ["discord", "payload", "host-health", "--title", "t", "--message", "bad \uFFFD"]
        );
        (int different, _, _) = await this.RunWithBytesAsync(
            commandLine: HostHealth("ff42"),
            args: ["discord", "payload", "host-health", "--title", "t", "--message", "bad \uFFFDA"]
        );

        Assert.Equal(expected: DiscordCommandRunner.Refused, actual: missing);
        Assert.Equal(expected: DiscordCommandRunner.Refused, actual: different);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.Equal(
            expected: "credfeto-orchestrator: discord: an argument is not UTF-8 and its bytes cannot be read"
                + Environment.NewLine,
            actual: error
        );
    }

    // jq parses an --argjson value as JSON, replacing bad bytes in each JSON string by itself, so such a value that
    // is not UTF-8 is refused
    [Fact]
    public async Task AJsonArgumentThatIsNotUtf8IsRefusedAsync()
    {
        (int status, string output, string error) = await this.RunWithBytesAsync(
            commandLine:
            [
                .. Texts("discord", "payload", "daily-digest", "--owner", "o", "--day", "d", "--summary"),
                Convert.FromHexString("22ff22"),
                .. Texts("--previous", "null"),
            ],
            args:
            [
                "discord",
                "payload",
                "daily-digest",
                "--owner",
                "o",
                "--day",
                "d",
                "--summary",
                "\"\uFFFD\"",
                "--previous",
                "null",
            ]
        );

        Assert.Equal(expected: DiscordCommandRunner.Refused, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.Equal(
            expected: "credfeto-orchestrator: discord: --summary is not UTF-8" + Environment.NewLine,
            actual: error
        );
    }

    [Theory]
    [InlineData("05")]
    [InlineData("-0")]
    [InlineData("1.5")]
    [InlineData(" 5")]
    [InlineData("5 ")]
    [InlineData("")]
    [InlineData("-")]
    [InlineData("+5")]
    [InlineData("1e2")]
    [InlineData("1234567890123456")]
    [InlineData("٥")]
    [InlineData("null")]
    public async Task ANumberJqMightPrintDifferentlyIsRefusedAsync(string number)
    {
        (int status, string output, string error) = await this.RunAsync(
            "discord",
            "payload",
            "self-update-stale",
            "--title",
            "t",
            "--head-sha",
            "abc",
            "--behind",
            number
        );

        Assert.Equal(expected: DiscordCommandRunner.Refused, actual: status);
        Assert.Equal(expected: string.Empty, actual: output);
        Assert.Equal(
            expected: "credfeto-orchestrator: discord: --behind is not a plain JSON integer" + Environment.NewLine,
            actual: error
        );
    }

    [Fact]
    public async Task APayloadThatCannotBeWrittenFailsAsync()
    {
        await using StringWriter error = new(CultureInfo.InvariantCulture);
        await using FailingWriter output = new();

        int status = await DiscordCommandRunner.RunAsync(
            args: ["discord", "payload", "no-work", "--title", "t", "--description", "d"],
            output: output,
            error: error,
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: DiscordCommandRunner.Failed, actual: status);
        Assert.Equal(
            expected: "credfeto-orchestrator: discord: broken pipe" + Environment.NewLine,
            actual: error.ToString()
        );
    }

    // The command line of discord payload host-health --title t --message, then "bad " and the hex bytes
    private static ReadOnlyMemory<byte>[] HostHealth(string message)
    {
        return
        [
            .. Texts("discord", "payload", "host-health", "--title", "t", "--message"),
            Encoding.UTF8.GetBytes("bad ").Concat(Convert.FromHexString(message)).ToArray(),
        ];
    }

    private static ReadOnlyMemory<byte>[] Texts(params IReadOnlyList<string> texts)
    {
        return [.. texts.Select(Text)];
    }

    private static ReadOnlyMemory<byte> Text(string text)
    {
        return Encoding.UTF8.GetBytes(text);
    }

    private async Task<(int Status, string Output, string Error)> RunWithBytesAsync(
        IReadOnlyList<ReadOnlyMemory<byte>>? commandLine,
        IReadOnlyList<string> args
    )
    {
        await using StringWriter error = new(CultureInfo.InvariantCulture);
        await using StringWriter output = new(CultureInfo.InvariantCulture);

        int status = await DiscordCommandRunner.RunAsync(
            args: args,
            input: () => throw new InvalidOperationException("stdin was opened"),
            rawArguments: () => commandLine,
            output: output,
            error: error,
            cancellationToken: this.CancellationToken()
        );

        return (status, output.ToString(), error.ToString());
    }

    private async Task<(int Status, string Output, string Error)> RunAsync(params IReadOnlyList<string> args)
    {
        await using StringWriter error = new(CultureInfo.InvariantCulture);
        await using StringWriter output = new(CultureInfo.InvariantCulture);

        int status = await DiscordCommandRunner.RunAsync(
            args: args,
            output: output,
            error: error,
            cancellationToken: this.CancellationToken()
        );

        return (status, output.ToString(), error.ToString());
    }
}
