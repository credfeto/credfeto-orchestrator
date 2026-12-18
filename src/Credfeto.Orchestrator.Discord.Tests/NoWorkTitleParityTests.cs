using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Discord.Tests;

// test/fixtures/discord-no-work-title-parity.json, embedded: the title notify_discord_no_work built in bash for each
// owner and set of counts (printf %b text), recorded from the shell before the tool built it. The tool must print
// that title and a newline, or refuse the cases marked "refuses" (an owner that is not UTF-8)
public sealed class NoWorkTitleParityTests : TestBase
{
    private const string RESOURCE_NAME = "discord-no-work-title-parity.json";

    private static readonly string[] Options =
    [
        "--owner",
        "--blocked",
        "--unchanged",
        "--active-repo",
        "--not-open",
        "--errors",
        "--human-driven",
    ];

    // How the runtime reads an argument on Linux: UTF-8, every invalid sequence replaced with U+FFFD
    private static readonly Encoding Arguments = new UTF8Encoding(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: false
    );

    public static async Task<TheoryData<int, string>> CasesAsync()
    {
        TheoryData<int, string> cases = [];
        using JsonDocument document = await LoadAsync(global::System.Threading.CancellationToken.None);
        int index = 0;

        foreach (JsonElement item in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            cases.Add(p1: index, p2: item.GetProperty("name").GetString() ?? string.Empty);
            index++;
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(CasesAsync))]
    public async Task TheTitleMatchesTheShellAsync(int index, string name)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using JsonDocument document = await LoadAsync(cancellationToken);
        JsonElement item = document.RootElement.GetProperty("cases")[index];
        IReadOnlyList<byte[]> values =
        [
            .. item.GetProperty("args")
                .EnumerateArray()
                .Select(value => PrintfEscapes.Decode(value.GetString() ?? string.Empty)),
        ];
        IReadOnlyList<byte[]> raw = [Utf8("discord"), Utf8("no-work-title"), .. Interleave(values)];

        await using StringWriter error = new(CultureInfo.InvariantCulture);
        await using StringWriter output = new(CultureInfo.InvariantCulture);
        int status = await DiscordCommandRunner.RunAsync(
            args: [.. raw.Select(Arguments.GetString)],
            input: () => new MemoryStream([]),
            rawArguments: () => [.. raw.Select(bytes => new ReadOnlyMemory<byte>(bytes))],
            output: output,
            error: error,
            cancellationToken: cancellationToken
        );

        if (StringComparer.Ordinal.Equals(x: item.GetProperty("tool").GetString(), y: "refuses"))
        {
            Assert.Equal(expected: $"{name}: {DiscordCommandRunner.Refused}", actual: $"{name}: {status}");
            Assert.Equal(expected: string.Empty, actual: output.ToString());

            return;
        }

        byte[] expected = [.. PrintfEscapes.Decode(item.GetProperty("title").GetString() ?? string.Empty), (byte)'\n'];

        Assert.Equal(expected: $"{name}: 0", actual: $"{name}: {status}");
        Assert.Equal(expected: expected, actual: Encoding.UTF8.GetBytes(output.ToString()));
        Assert.Equal(expected: string.Empty, actual: error.ToString());
    }

    private static IEnumerable<byte[]> Interleave(IReadOnlyList<byte[]> values)
    {
        Assert.Equal(expected: Options.Length, actual: values.Count);

        for (int index = 0; index < Options.Length; index++)
        {
            yield return Utf8(Options[index]);
            yield return values[index];
        }
    }

    private static byte[] Utf8(string text)
    {
        return Encoding.UTF8.GetBytes(text);
    }

    private static async Task<JsonDocument> LoadAsync(CancellationToken cancellationToken)
    {
        await using Stream stream = typeof(NoWorkTitleParityTests).Assembly.GetManifestResourceStream(RESOURCE_NAME)
            ?? throw new InvalidOperationException("Missing embedded resource " + RESOURCE_NAME);

        return await JsonDocument.ParseAsync(utf8Json: stream, cancellationToken: cancellationToken);
    }
}
