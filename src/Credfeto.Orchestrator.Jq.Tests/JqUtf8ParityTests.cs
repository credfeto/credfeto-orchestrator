using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Jq.Tests;

// test/fixtures/jq-utf8-parity.json: what jq 1.8.2 printed for bytes that are not all UTF-8, given as an --arg value
// (jq -n -j --arg x <bytes> '$x') or as raw input (jq -Rsj . < bytes). Each input is pad "a"s, then the bytes; the
// pads put the bytes across jq's raw reads
public sealed class JqUtf8ParityTests : TestBase
{
    private const string RESOURCE_NAME = "jq-utf8-parity.json";

    public static async Task<TheoryData<int, string>> CasesAsync()
    {
        using JsonDocument document = await LoadAsync(System.Threading.CancellationToken.None);
        TheoryData<int, string> cases = [];
        int index = 0;

        foreach (JsonElement item in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            cases.Add(p1: index, p2: Text(item: item, name: "name"));
            index++;
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(CasesAsync))]
    public async Task TheTextIsWhatJqPrintedAsync(int index, string name)
    {
        using JsonDocument document = await LoadAsync(this.CancellationToken());
        JsonElement item = document.RootElement.GetProperty("cases")[index];
        int pad = item.GetProperty("pad").GetInt32();
        byte[] input = [.. Enumerable.Repeat(element: (byte)'a', count: pad), .. Hex(item: item, name: "input")];
        string expected = new string(c: 'a', count: pad) + Encoding.UTF8.GetString(Hex(item: item, name: "output"));

        string actual = StringComparer.Ordinal.Equals(x: Text(item: item, name: "mode"), y: "raw")
            ? JqUtf8.DecodeRawInput(input)
            : JqUtf8.Decode(input);

        Assert.Equal(expected: $"{name}: {expected}", actual: $"{name}: {actual}");
    }

    private static byte[] Hex(JsonElement item, string name)
    {
        return Convert.FromHexString(Text(item: item, name: name));
    }

    private static string Text(JsonElement item, string name)
    {
        return item.GetProperty(name).GetString() ?? string.Empty;
    }

    private static async Task<JsonDocument> LoadAsync(CancellationToken cancellationToken)
    {
        await using Stream stream = typeof(JqUtf8ParityTests).Assembly.GetManifestResourceStream(RESOURCE_NAME)
            ?? throw new InvalidOperationException("Missing embedded resource " + RESOURCE_NAME);

        return await JsonDocument.ParseAsync(utf8Json: stream, cancellationToken: cancellationToken);
    }
}
