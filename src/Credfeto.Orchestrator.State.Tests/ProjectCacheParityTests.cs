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

namespace Credfeto.Orchestrator.State.Tests;

// test/fixtures/project-cache-parity.json, embedded: every load case asked through state project-cache over the same
// file must answer what load_project_cache set (its ids and options, the options in any order) and returned, or
// refuse the cases marked "refuses"; every save case given to state save-project-cache as bash passes it must write
// the bytes save_project_cache wrote, or refuse the cases marked "refuses" that bash asks it
public sealed class ProjectCacheParityTests : TestBase
{
    private const string RESOURCE_NAME = "project-cache-parity.json";
    private const string REPOSITORY = "owner/repo";
    private const string CACHE_VERSION = "2";
    private const string DEFAULT_TTL = "3600";

    public static Task<TheoryData<int, string>> LoadsAsync()
    {
        return CaseNamesAsync("loads");
    }

    public static Task<TheoryData<int, string>> SavesAsync()
    {
        return CaseNamesAsync("saves");
    }

    [Theory]
    [MemberData(nameof(LoadsAsync))]
    public async Task TheLoadMatchesTheShellFunctionAsync(int index, string name)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using JsonDocument document = await LoadFixtureAsync(cancellationToken);
        JsonElement parity = document.RootElement.GetProperty("loads")[index];
        DirectoryInfo root = Directory.CreateTempSubdirectory("project-cache-parity-");

        try
        {
            await CreateCacheAsync(root: root, parity: parity, cancellationToken: cancellationToken);
            (int status, byte[] printed, string error) = await RunAsync(
                args: LoadArguments(root: root, parity: parity),
                input: [],
                cancellationToken: cancellationToken
            );

            if (StringComparer.Ordinal.Equals(x: Text(item: parity, name: "tool"), y: "refuses"))
            {
                Assert.Equal(expected: $"{name}: {StateCommandRunner.Refused}", actual: $"{name}: {status}");

                return;
            }

            int expectedStatus = parity.GetProperty("status").GetInt32();
            Assert.Equal(expected: $"{name}: {expectedStatus}", actual: $"{name}: {status}");
            Assert.Equal(expected: string.Empty, actual: error);

            if (expectedStatus != StateQueries.Answered)
            {
                Assert.Empty(printed);

                return;
            }

            Assert.Equal(expected: Expected(parity), actual: Answered(printed));
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Theory]
    [MemberData(nameof(SavesAsync))]
    public async Task TheSaveWritesWhatTheShellFunctionWroteAsync(int index, string name)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        using JsonDocument document = await LoadFixtureAsync(cancellationToken);
        JsonElement parity = document.RootElement.GetProperty("saves")[index];
        string lines = Text(item: parity, name: "lines");

        if (parity.GetProperty("options").GetArrayLength() > 0 && lines.Length == 0)
        {
            // _wf_assoc_to_lines refuses an option holding a tab or a newline, so bash never asks the tool
            return;
        }

        DirectoryInfo root = Directory.CreateTempSubdirectory("project-cache-parity-");

        try
        {
            (int status, byte[] printed, string error) = await RunAsync(
                args: SaveArguments(root: root, parity: parity),
                input: PrintfEscapes.Decode(lines),
                cancellationToken: cancellationToken
            );
            string path = root.FullName + "/project-cache.json";

            if (StringComparer.Ordinal.Equals(x: Text(item: parity, name: "tool"), y: "refuses"))
            {
                Assert.Equal(expected: $"{name}: {StateCommandRunner.Refused}", actual: $"{name}: {status}");
                Assert.False(condition: File.Exists(path), userMessage: "a refused save wrote the file");

                return;
            }

            Assert.Equal(expected: $"{name}: {StateQueries.Answered}", actual: $"{name}: {status}");
            Assert.Empty(printed);
            Assert.Equal(expected: string.Empty, actual: error);
            Assert.Equal(
                expected: Text(item: parity, name: "file"),
                actual: PrintfEscapes.Encode(
                    await File.ReadAllBytesAsync(path: path, cancellationToken: cancellationToken)
                )
            );
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    // The cache file as the case has it: absent, a directory, or its content
    private static async Task CreateCacheAsync(
        DirectoryInfo root,
        JsonElement parity,
        CancellationToken cancellationToken
    )
    {
        string path = root.FullName + "/project-cache.json";

        if (parity.TryGetProperty(propertyName: "dir", value: out JsonElement directory) && directory.GetBoolean())
        {
            Directory.CreateDirectory(path);
        }
        else if (parity.TryGetProperty(propertyName: "content", value: out JsonElement content))
        {
            await File.WriteAllBytesAsync(
                path: path,
                bytes: PrintfEscapes.Decode(Text(content)),
                cancellationToken: cancellationToken
            );
        }
    }

    // load_project_cache's call to the tool, with the case's clock and TTL
    private static string[] LoadArguments(DirectoryInfo root, JsonElement parity)
    {
        return
        [
            "state",
            "project-cache",
            "--session-dir",
            root.FullName,
            "--repo",
            REPOSITORY,
            "--cache-version",
            CACHE_VERSION,
            "--ttl",
            parity.TryGetProperty(propertyName: "ttl", value: out JsonElement ttl) ? Text(ttl) : DEFAULT_TTL,
            "--now",
            Text(item: parity, name: "now"),
        ];
    }

    // save_project_cache's call to the tool, with the case's ids and clock
    private static string[] SaveArguments(DirectoryInfo root, JsonElement parity)
    {
        return
        [
            "state",
            "save-project-cache",
            "--session-dir",
            root.FullName,
            "--repo",
            REPOSITORY,
            "--project-id",
            Argument(item: parity, name: "project_id"),
            "--status-field-id",
            Argument(item: parity, name: "status_field_id"),
            "--cache-version",
            CACHE_VERSION,
            "--cached-at",
            Text(item: parity, name: "now"),
        ];
    }

    // What load_project_cache set, as the tool prints it: the two ids, then the option lines sorted
    private static string Expected(JsonElement parity)
    {
        return Text(item: parity, name: "project_id")
            + "\n"
            + Text(item: parity, name: "status_field_id")
            + "\n"
            + Text(item: parity, name: "options");
    }

    // The tool's answer as printf %b text, its option lines sorted bytewise as the fixture records them
    private static string Answered(byte[] printed)
    {
        // Latin-1 keeps each byte as one character, so an ordinal sort is LC_ALL=C sort's bytewise one
        string[] lines = Encoding.Latin1.GetString(printed).Split('\n');
        IEnumerable<string> options = lines[2..^1]
            .Order(StringComparer.Ordinal)
            .Select(line => PrintfEscapes.Encode(Encoding.Latin1.GetBytes(line + "\n")));

        return PrintfEscapes.Encode(Encoding.Latin1.GetBytes(lines[0]))
            + "\n"
            + PrintfEscapes.Encode(Encoding.Latin1.GetBytes(lines[1]))
            + "\n"
            + string.Concat(options);
    }

    // An argument as bash passes it: bytes that are not UTF-8 reach .NET as U+FFFD
    private static string Argument(JsonElement item, string name)
    {
        return Encoding.UTF8.GetString(PrintfEscapes.Decode(Text(item: item, name: name)));
    }

    private static async Task<(int Status, byte[] Printed, string Error)> RunAsync(
        string[] args,
        byte[] input,
        CancellationToken cancellationToken
    )
    {
        await using StringWriter error = new(CultureInfo.InvariantCulture);
        await using MemoryStream output = new();
        StateCommandRunner runner = new(queries: new StateQueries(TimeProvider.System), input: () =>
            new MemoryStream(input)
        );
        int status = await runner.RunAsync(
            args: args,
            output: output,
            error: error,
            cancellationToken: cancellationToken
        );

        return (status, output.ToArray(), error.ToString());
    }

    private static async Task<TheoryData<int, string>> CaseNamesAsync(string list)
    {
        using JsonDocument document = await LoadFixtureAsync(System.Threading.CancellationToken.None);
        TheoryData<int, string> cases = [];
        int index = 0;

        foreach (JsonElement item in document.RootElement.GetProperty(list).EnumerateArray())
        {
            cases.Add(p1: index, p2: Text(item: item, name: "name"));
            index++;
        }

        return cases;
    }

    private static string Text(JsonElement item, string name)
    {
        return Text(item.GetProperty(name));
    }

    private static string Text(JsonElement value)
    {
        return value.GetString() ?? string.Empty;
    }

    private static async Task<JsonDocument> LoadFixtureAsync(CancellationToken cancellationToken)
    {
        await using Stream stream = typeof(ProjectCacheParityTests).Assembly.GetManifestResourceStream(RESOURCE_NAME)
            ?? throw new InvalidOperationException("Missing embedded resource " + RESOURCE_NAME);

        return await JsonDocument.ParseAsync(utf8Json: stream, cancellationToken: cancellationToken);
    }
}
