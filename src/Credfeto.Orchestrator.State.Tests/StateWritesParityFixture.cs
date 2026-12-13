using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// test/fixtures/state-writes-parity.json, state-writes-steps-parity.json, state-writes-records-parity.json (once
// test/fixtures holds it), state-dirs-parity.json and state-dirs-steps-parity.json (once test/fixtures holds it),
// embedded: the golden cases test/oneshot-state-writes-parity.bats checks the shell version against
internal static class StateWritesParityFixture
{
    private static readonly string[] Fixtures =
    [
        "state-writes-parity.json",
        "state-writes-steps-parity.json",
        "state-writes-records-parity.json",
        "state-dirs-parity.json",
        "state-dirs-steps-parity.json",
    ];
    private const string DEFAULT_UMASK = "022";
    private const int OCTAL = 8;

    // How a listed file still at the time it started with ends (StateWritesTree)
    public const string OldSuffix = " old";

    // Each case as its fixture, its index there and its name
    public static async Task<TheoryData<string, int, string>> CaseNamesAsync()
    {
        TheoryData<string, int, string> cases = [];

        foreach (string fixture in Fixtures.Where(IsEmbedded))
        {
            using JsonDocument document = await LoadAsync(fixture: fixture, cancellationToken: CancellationToken.None);
            int index = 0;

            foreach (JsonElement item in document.RootElement.GetProperty("cases").EnumerateArray())
            {
                cases.Add(p1: fixture, p2: index, p3: Text(item: item, name: "name"));
                index++;
            }
        }

        return cases;
    }

    public static async Task<StateWritesParityCase> CaseAsync(
        string fixture,
        int index,
        CancellationToken cancellationToken
    )
    {
        using JsonDocument document = await LoadAsync(fixture: fixture, cancellationToken: cancellationToken);

        return Parse(document.RootElement.GetProperty("cases")[index]);
    }

    // A case as the fixtures hold it
    public static StateWritesParityCase Parse(JsonElement item)
    {
        return new(
            Function: Text(item: item, name: "function"),
            Arguments: [.. item.GetProperty("args").EnumerateArray().Select(Text)],
            Umask: Convert.ToInt32(value: Optional(item: item, name: "umask") ?? DEFAULT_UMASK, fromBase: OCTAL),
            SessionDirectory: !(
                item.TryGetProperty(propertyName: "no_session_dir", value: out JsonElement bare) && bare.GetBoolean()
            ),
            Files: [.. item.GetProperty("files").EnumerateArray().Select(ParseFile)],
            Globals: Globals(item),
            Tool: Text(item: item, name: "tool"),
            ToolStatus: ToolStatus(item),
            ToolStdout: Optional(item: item, name: "tool_stdout"),
            Locale: Optional(item: item, name: "locale"),
            Cwd: Optional(item: item, name: "cwd"),
            Stdout: Text(item: item, name: "stdout"),
            Status: item.GetProperty("status").GetInt32(),
            Left: [.. item.GetProperty("left").EnumerateArray().Select(Entry)]
        );
    }

    // A left entry as StateWritesTree.ListAsync writes it: type, path, mode, and the content or link target, then old
    // for a file whose modification time is still the one it started with
    private static string Entry(JsonElement entry)
    {
        string type = Text(item: entry, name: "type");
        string detail = Optional(item: entry, name: "content") ?? Optional(item: entry, name: "target") ?? string.Empty;
        string listed = string.Join(
            separator: ' ',
            Text(item: entry, name: "type"),
            Text(item: entry, name: "path"),
            Optional(item: entry, name: "mode") ?? string.Empty,
            StringComparer.Ordinal.Equals(x: type, y: "d") ? string.Empty : detail
        );

        return Flag(item: entry, name: "old") ? listed + OldSuffix : listed;
    }

    private static StateWritesParityFile ParseFile(JsonElement file)
    {
        return new(
            Path: Text(item: file, name: "path"),
            Directory: Flag(item: file, name: "dir"),
            Link: Optional(item: file, name: "link"),
            HardLink: Optional(item: file, name: "hardlink"),
            Fifo: Flag(item: file, name: "fifo"),
            Content: Optional(item: file, name: "content") ?? string.Empty,
            Mode: Optional(item: file, name: "mode") ?? string.Empty,
            Old: Flag(item: file, name: "old")
        );
    }

    // A case's tool_status, null when it has none or it is null
    private static int? ToolStatus(JsonElement item)
    {
        return
            item.TryGetProperty(propertyName: "tool_status", value: out JsonElement value)
            && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : null;
    }

    private static bool Flag(JsonElement item, string name)
    {
        return item.TryGetProperty(propertyName: name, value: out JsonElement value) && value.GetBoolean();
    }

    private static IReadOnlyDictionary<string, string> Globals(JsonElement item)
    {
        Dictionary<string, string> globals = [with(StringComparer.Ordinal)];

        if (item.TryGetProperty(propertyName: "globals", value: out JsonElement values))
        {
            foreach (JsonProperty value in values.EnumerateObject())
            {
                globals[value.Name] = Text(value.Value);
            }
        }

        return globals;
    }

    private static string? Optional(JsonElement item, string name)
    {
        return item.TryGetProperty(propertyName: name, value: out JsonElement value) ? Text(value) : null;
    }

    private static string Text(JsonElement item, string name)
    {
        return Text(item.GetProperty(name));
    }

    private static string Text(JsonElement value)
    {
        return value.GetString() ?? string.Empty;
    }

    private static bool IsEmbedded(string fixture)
    {
        return typeof(StateWritesParityFixture).Assembly.GetManifestResourceInfo(fixture) is not null;
    }

    private static async Task<JsonDocument> LoadAsync(string fixture, CancellationToken cancellationToken)
    {
        await using Stream stream = typeof(StateWritesParityFixture).Assembly.GetManifestResourceStream(fixture)
            ?? throw new InvalidOperationException("Missing embedded resource " + fixture);

        return await JsonDocument.ParseAsync(utf8Json: stream, cancellationToken: cancellationToken);
    }

    public static string Mode(uint permissions)
    {
        return Convert.ToString(value: permissions, toBase: OCTAL).PadLeft(totalWidth: 4, paddingChar: '0');
    }

    public static UnixFileMode ParseMode(string mode)
    {
        return (UnixFileMode)Convert.ToInt32(value: mode, fromBase: OCTAL);
    }

    public static string Invariant(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }
}
