using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// Every save of test/fixtures/project-cache-save-parity.json, embedded when test/fixtures holds it, run through the
// state command line over the files the case starts with: state save-project-cache must exit with the case's
// tool_status and leave exactly what the pre-slice save_project_cache left, or, for a case marked "refuses", exit 3
// with every file as it was. The content itself is ProjectCacheSaveParityTests' business.
[SupportedOSPlatform("linux")]
[Collection(UmaskSerial.Name)]
public sealed class StateWritesProjectCacheParityTests : TestBase
{
    private const string RESOURCE_NAME = "project-cache-save-parity.json";
    private const string DEFAULT_REPOSITORY = "owner/repo";
    private const string DEFAULT_CACHE_VERSION = "2";
    private const int BUILD_UMASK = 0x12;
    private const int NO_FIXTURE = -1;

    // What a save case shares with a state-writes case
    private static readonly HashSet<string> KeptProperties = new(
        ["files", "umask", "no_session_dir", "tool", "tool_status", "status", "left"],
        StringComparer.Ordinal
    );

    public static async Task<TheoryData<int, string>> SavesAsync()
    {
        TheoryData<int, string> cases = [];
        using JsonDocument? document = await LoadAsync(System.Threading.CancellationToken.None);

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
    public async Task TheSaveLeavesWhatTheShellFunctionLeftAsync(int index, string name)
    {
        if (index == NO_FIXTURE)
        {
            return;
        }

        CancellationToken cancellationToken = this.CancellationToken();
        using JsonDocument document = await LoadAsync(cancellationToken)
            ?? throw new InvalidOperationException("Missing embedded resource " + RESOURCE_NAME);
        JsonElement save = document.RootElement.GetProperty("saves")[index];
        StateWritesParityCase parity = Case(save);
        int umask = NativeMethods.SetUmask(BUILD_UMASK);
        DirectoryInfo root = Directory.CreateTempSubdirectory("state-writes-project-cache-");

        try
        {
            string state = root.FullName + "/state";
            await StateWritesTree.CreateAsync(state: state, parity: parity, cancellationToken: cancellationToken);
            IReadOnlyList<string> before = await StateWritesTree.ListAsync(
                state: state,
                cancellationToken: cancellationToken
            );

            (int status, string printed) = await RunAsync(
                state: state,
                save: save,
                parity: parity,
                cancellationToken: cancellationToken
            );
            IReadOnlyList<string> left = await StateWritesTree.ListAsync(
                state: state,
                cancellationToken: cancellationToken
            );

            Assert.Equal(expected: $"{name}: printed ", actual: $"{name}: printed {printed}");

            if (StringComparer.Ordinal.Equals(x: parity.Tool, y: "refuses"))
            {
                Assert.Equal(expected: $"{name}: status 3", actual: $"{name}: status {Invariant(status)}");
                Assert.Equal(expected: before, actual: left);

                return;
            }

            Assert.Equal(
                expected: $"{name}: status {Invariant(parity.ToolStatus ?? 0)}",
                actual: $"{name}: status {Invariant(status)}"
            );
            Assert.Equal(expected: parity.Left, actual: left);
        }
        finally
        {
            NativeMethods.SetUmask(umask);
            StateWritesTree.Remove(root);
        }
    }

    // The save as the post-slice save_project_cache asks for it, under the case's umask, with the case's stdin
    private static async Task<(int Status, string Printed)> RunAsync(
        string state,
        JsonElement save,
        StateWritesParityCase parity,
        CancellationToken cancellationToken
    )
    {
        await using StringWriter error = new(CultureInfo.InvariantCulture);
        await using MemoryStream output = new();
        byte[] input = PrintfEscapes.Decode(Text(item: save, name: "stdin"));
        StateCommandRunner runner = new(
            queries: new StateQueries(TimeProvider.System),
            input: () => new MemoryStream(input),
            environment: Environment.GetEnvironmentVariable
        );
        IReadOnlyList<string> args =
        [
            "state",
            "save-project-cache",
            "--session-dir",
            state + "/owner/repo",
            "--repo",
            Optional(item: save, name: "repo") ?? DEFAULT_REPOSITORY,
            "--project-id",
            Decoded(Text(item: save, name: "project_id")),
            "--status-field-id",
            Decoded(Text(item: save, name: "status_field_id")),
            "--cache-version",
            Optional(item: save, name: "cache_version") ?? DEFAULT_CACHE_VERSION,
            "--cached-at",
            Text(item: save, name: "now"),
        ];

        NativeMethods.SetUmask(parity.Umask);

        try
        {
            int status = await runner.RunAsync(
                args: args,
                output: output,
                error: error,
                cancellationToken: cancellationToken
            );

            return (status, PrintfEscapes.Encode(output.ToArray()));
        }
        finally
        {
            NativeMethods.SetUmask(BUILD_UMASK);
        }
    }

    // The tree part of the save as a state-writes case, so StateWritesTree builds and lists it
    private static StateWritesParityCase Case(JsonElement save)
    {
        JsonObject shaped = new()
        {
            ["function"] = "save_project_cache",
            ["args"] = new JsonArray(),
            ["stdout"] = "",
        };

        foreach (JsonProperty property in save.EnumerateObject().Where(Kept))
        {
            shaped[property.Name] = JsonNode.Parse(property.Value.GetRawText());
        }

        using JsonDocument document = JsonDocument.Parse(shaped.ToJsonString());

        return StateWritesParityFixture.Parse(document.RootElement);
    }

    private static bool Kept(JsonProperty property)
    {
        return KeptProperties.Contains(property.Name);
    }

    private static string Decoded(string text)
    {
        return Encoding.UTF8.GetString(PrintfEscapes.Decode(text));
    }

    // A raw input (the repository and the cache version are not printf %b text)
    private static string? Optional(JsonElement item, string name)
    {
        return
            item.TryGetProperty(propertyName: name, value: out JsonElement value)
            && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static string Text(JsonElement item, string name)
    {
        return item.GetProperty(name).GetString() ?? string.Empty;
    }

    private static string Invariant(int value)
    {
        return value.ToString(CultureInfo.InvariantCulture);
    }

    private static async Task<JsonDocument?> LoadAsync(CancellationToken cancellationToken)
    {
        await using Stream? stream = typeof(StateWritesProjectCacheParityTests).Assembly.GetManifestResourceStream(
            RESOURCE_NAME
        );

        return stream is null
            ? null
            : await JsonDocument.ParseAsync(utf8Json: stream, cancellationToken: cancellationToken);
    }
}
