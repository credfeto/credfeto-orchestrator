using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Jq;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// test/fixtures/project-cache-save-parity.json, embedded when test/fixtures holds it: for every save case the tool does
// not refuse, the options on stdin (the case's stdin or lines, in bash's order, or the options as the post-slice bash
// sends them where it has neither) must decode to the case's names and ids as jq's --arg reads them (the options field
// need not be in bash's order, so both are compared sorted), and where bash wrote the file (tool_status 0),
// ProjectCache.Content must give its bytes. What the write leaves in the tree is for the state-writes parity tests.
public sealed class ProjectCacheSaveParityTests : TestBase
{
    private const string RESOURCE_NAME = "project-cache-save-parity.json";
    private const string DEFAULT_REPOSITORY = "owner/repo";
    private const string DEFAULT_CACHE_VERSION = "2";
    private const int NO_FIXTURE = -1;

    public static async Task<TheoryData<int, string>> SavesAsync()
    {
        TheoryData<int, string> cases = [];
        using JsonDocument? document = await LoadFixtureAsync(System.Threading.CancellationToken.None);

        if (document is null)
        {
            cases.Add(p1: NO_FIXTURE, p2: RESOURCE_NAME + " is not in test/fixtures yet");

            return cases;
        }

        int index = 0;

        foreach (JsonElement item in document.RootElement.GetProperty("saves").EnumerateArray())
        {
            cases.Add(p1: index, p2: Text(item: item, name: "name"));
            index++;
        }

        return cases;
    }

    [Theory]
    [MemberData(nameof(SavesAsync))]
    public async Task TheContentIsWhatTheShellFunctionWroteAsync(int index, string name)
    {
        if (index == NO_FIXTURE)
        {
            return;
        }

        using JsonDocument document = await LoadFixtureAsync(this.CancellationToken())
            ?? throw new InvalidOperationException("Missing embedded resource " + RESOURCE_NAME);
        JsonElement parity = document.RootElement.GetProperty("saves")[index];

        if (StringComparer.Ordinal.Equals(x: Text(item: parity, name: "tool"), y: "refuses"))
        {
            return;
        }

        IReadOnlyList<(byte[] Name, byte[] Id)> options = ProjectCacheStdin.Options(parity);
        byte[] stdin = Stdin(parity: parity, options: options);
        IReadOnlyList<KeyValuePair<string, string>> decoded = ProjectCache.DecodeOptions(stdin);

        Assert.Equal(
            expected: $"{name}: "
                + string.Join(
                    separator: " | ",
                    values: options
                        .Select(option => Shown(JqUtf8.Decode(option.Name), JqUtf8.Decode(option.Id)))
                        .Order(StringComparer.Ordinal)
                ),
            actual: $"{name}: "
                + string.Join(
                    separator: " | ",
                    values: decoded.Select(option => Shown(option.Key, option.Value)).Order(StringComparer.Ordinal)
                )
        );

        if (!BashWroteTheFile(parity: parity, file: out string file))
        {
            return;
        }

        byte[] content = ProjectCache.Content(
            repository: Optional(item: parity, name: "repo", fallback: DEFAULT_REPOSITORY),
            projectId: Argument(item: parity, name: "project_id"),
            statusFieldId: Argument(item: parity, name: "status_field_id"),
            options: decoded,
            cacheVersion: Optional(item: parity, name: "cache_version", fallback: DEFAULT_CACHE_VERSION),
            cachedAt: Text(item: parity, name: "now")
        );

        Assert.Equal(expected: $"{name}: {file}", actual: $"{name}: {PrintfEscapes.Encode(content)}");
    }

    // Whether bash wrote the cache file (tool_status 0, or none, and a file field that is not empty): otherwise the
    // file field holds what the tree had at the cache path, if anything
    private static bool BashWroteTheFile(JsonElement parity, out string file)
    {
        file =
            parity.TryGetProperty(propertyName: "file", value: out JsonElement content)
            && content.ValueKind == JsonValueKind.String
                ? Text(content)
                : string.Empty;

        return file.Length != 0
            && !(
                parity.TryGetProperty(propertyName: "tool_status", value: out JsonElement status)
                && status.GetInt32() != StateQueries.Answered
            );
    }

    // The case's stdin as the post-slice bash sends it (stdin), else as the pre-slice bash sent it (lines), or, for a
    // case that has neither but has options, those options encoded as the post-slice bash encodes them
    private static byte[] Stdin(JsonElement parity, IReadOnlyList<(byte[] Name, byte[] Id)> options)
    {
        if (parity.TryGetProperty(propertyName: "stdin", value: out JsonElement sent))
        {
            return PrintfEscapes.Decode(Text(sent));
        }

        byte[] lines = parity.TryGetProperty(propertyName: "lines", value: out JsonElement recorded)
            ? PrintfEscapes.Decode(Text(recorded))
            : [];

        return lines.Length == 0 && options.Count != 0 ? ProjectCacheStdin.Encode(options) : lines;
    }

    private static string Shown(string name, string id)
    {
        return PrintfEscapes.Encode(Encoding.UTF8.GetBytes(name))
            + " -> "
            + PrintfEscapes.Encode(Encoding.UTF8.GetBytes(id));
    }

    // An argument as bash passes it (printf %b text; the tool refuses one that is not UTF-8, so those cases are
    // marked refuses)
    private static string Argument(JsonElement item, string name)
    {
        return Encoding.UTF8.GetString(PrintfEscapes.Decode(Text(item: item, name: name)));
    }

    // A raw text field (repo, cache_version), or the fallback where the case does not give it
    private static string Optional(JsonElement item, string name, string fallback)
    {
        return
            item.TryGetProperty(propertyName: name, value: out JsonElement value)
            && value.ValueKind == JsonValueKind.String
            ? Text(value)
            : fallback;
    }

    private static string Text(JsonElement item, string name)
    {
        return Text(item.GetProperty(name));
    }

    private static string Text(JsonElement value)
    {
        return value.GetString() ?? string.Empty;
    }

    private static async Task<JsonDocument?> LoadFixtureAsync(CancellationToken cancellationToken)
    {
        await using Stream? stream = typeof(ProjectCacheSaveParityTests).Assembly.GetManifestResourceStream(
            RESOURCE_NAME
        );

        return stream is null
            ? null
            : await JsonDocument.ParseAsync(utf8Json: stream, cancellationToken: cancellationToken);
    }
}
