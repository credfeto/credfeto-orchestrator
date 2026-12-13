using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// test/fixtures/project-cache-parity.json, embedded: every load case marked "answers" is asked through state
// project-cache over the same file, with the clock and TTL the post-slice bash passes (tool_now and tool_ttl; a fixture
// recorded before they existed falls back to now and ttl), and its answer, decoded as load_project_cache decodes it
// (the two ids printf %b text, then the option names and ids assigned in order, a later repeat replacing an earlier
// one), must be what the pre-slice bash set and returned; "not-called" cases bash decides before asking the tool. Every
// save case given to state save-project-cache as bash passes it must write the bytes save_project_cache wrote, or
// refuse the cases marked "refuses" that bash asks it.
[SupportedOSPlatform("linux")]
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

        if (StringComparer.Ordinal.Equals(x: Text(item: parity, name: "tool"), y: "not-called"))
        {
            // bash's own arithmetic over the clock and the TTL failed, so it never asks the tool
            return;
        }

        DirectoryInfo root = Directory.CreateTempSubdirectory("project-cache-parity-");

        try
        {
            await CreateCacheAsync(root: root, parity: parity, cancellationToken: cancellationToken);
            (int status, byte[] printed, string error) = await RunAsync(
                args: LoadArguments(root: root, parity: parity),
                input: [],
                cancellationToken: cancellationToken
            );

            int expectedStatus = parity.GetProperty("status").GetInt32();
            Assert.Equal(expected: $"{name}: {expectedStatus}", actual: $"{name}: {status}");
            AssertOnlyBashWarnings(name: name, error: error);

            if (expectedStatus != StateQueries.Answered)
            {
                Assert.Empty(printed);

                return;
            }

            Assert.Equal(expected: Expected(parity), actual: Answered(name: name, printed: printed));
        }
        finally
        {
            MakeRemovable(root);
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
        byte[] input = PrintfEscapes.Decode(Text(item: parity, name: "lines"));
        bool marked = parity.GetProperty("options").GetArrayLength() > 0 && input.Length == 0;

        if (marked)
        {
            // The pre-slice _wf_assoc_to_lines refused an option holding a tab or a newline, so the case has no lines:
            // the post-slice bash sends such options in the marked format, and the tool must write bash's file
            input = ProjectCacheStdin.Encode(ProjectCacheStdin.Options(parity));
        }

        DirectoryInfo root = Directory.CreateTempSubdirectory("project-cache-parity-");

        try
        {
            (int status, byte[] printed, string error) = await RunAsync(
                args: SaveArguments(root: root, parity: parity),
                input: input,
                cancellationToken: cancellationToken
            );
            string path = root.FullName + "/project-cache.json";

            if (!marked && StringComparer.Ordinal.Equals(x: Text(item: parity, name: "tool"), y: "refuses"))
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

    // The cache file as the case has it: absent, a directory, a FIFO or its content, at the cache path or, for a case
    // with a link, at the link's target (relative to the session directory, its directories made), then given the
    // case's mode
    private static async Task CreateCacheAsync(
        DirectoryInfo root,
        JsonElement parity,
        CancellationToken cancellationToken
    )
    {
        string path = root.FullName + "/project-cache.json";

        if (parity.TryGetProperty(propertyName: "link", value: out JsonElement link))
        {
            string target = Encoding.UTF8.GetString(PrintfEscapes.Decode(Text(link)));
            File.CreateSymbolicLink(path: path, pathToTarget: target);
            path = Path.Combine(path1: root.FullName, path2: target);
            Directory.CreateDirectory(Path.GetDirectoryName(path) ?? root.FullName);
        }

        if (Flag(item: parity, name: "dir"))
        {
            Directory.CreateDirectory(path);
        }
        else if (Flag(item: parity, name: "fifo"))
        {
            NativeMethods.Fifo(path);
        }
        else if (parity.TryGetProperty(propertyName: "content", value: out JsonElement content))
        {
            await File.WriteAllBytesAsync(
                path: path,
                bytes: PrintfEscapes.Decode(Text(content)),
                cancellationToken: cancellationToken
            );
        }

        if (parity.TryGetProperty(propertyName: "mode", value: out JsonElement mode) && Path.Exists(path))
        {
            File.SetUnixFileMode(path: path, mode: (UnixFileMode)Convert.ToInt32(value: Text(mode), fromBase: 8));
        }
    }

    // A case's mode can leave a directory the clean-up cannot read
    private static void MakeRemovable(DirectoryInfo root)
    {
        foreach (FileSystemInfo entry in root.EnumerateFileSystemInfos())
        {
            if (entry.LinkTarget is null && entry is DirectoryInfo)
            {
                File.SetUnixFileMode(
                    path: entry.FullName,
                    mode: UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                );
            }
        }
    }

    // The only lines the tool writes to stderr for a load: bash's warnings of a NUL byte its command substitution
    // dropped, and (( )) failing on a cached_at that is not octal after its leading 0
    private static void AssertOnlyBashWarnings(string name, string error)
    {
        foreach (string line in error.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            Assert.True(
                line.StartsWith(value: "credfeto-orchestrator: state: ", comparisonType: StringComparison.Ordinal)
                    && (
                        line.Contains(value: "ignored a NUL byte", comparisonType: StringComparison.Ordinal)
                        || line.Contains(value: "value too great for base", comparisonType: StringComparison.Ordinal)
                    ),
                userMessage: $"{name}: unexpected stderr line {line}"
            );
        }
    }

    // load_project_cache's call to the tool: the clock and TTL as the post-slice bash works them out (tool_now,
    // tool_ttl), or, in a fixture recorded before those were kept, the case's clock and TTL text
    private static string[] LoadArguments(DirectoryInfo root, JsonElement parity)
    {
        return
        [
            "state",
            "project-cache",
            "--session-dir",
            root.FullName,
            "--repo",
            Optional(item: parity, name: "repo", fallback: REPOSITORY),
            "--cache-version",
            Optional(item: parity, name: "cache_version", fallback: CACHE_VERSION),
            "--ttl",
            Optional(
                item: parity,
                name: "tool_ttl",
                fallback: Optional(item: parity, name: "ttl", fallback: DEFAULT_TTL)
            ),
            "--now",
            Optional(item: parity, name: "tool_now", fallback: Text(item: parity, name: "now")),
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

    // What load_project_cache set: the two ids and the option lines, sorted bytewise, each printf %b text
    private static string Expected(JsonElement parity)
    {
        return Text(item: parity, name: "project_id")
            + "\n"
            + Text(item: parity, name: "status_field_id")
            + "\n"
            + Text(item: parity, name: "options");
    }

    // The tool's answer decoded as load_project_cache decodes it (mapfile -t of the lines, an empty first line, an odd
    // count of at least 3, the ids printf %b text, then the options assigned to the array in order), written as
    // Expected writes what bash set
    private static string Answered(string name, byte[] printed)
    {
        // Latin-1 keeps each byte as one character, so an ordinal sort is LC_ALL=C sort's bytewise one
        string text = Encoding.Latin1.GetString(printed);
        Assert.True(
            condition: text.Length > 0 && text[^1] == '\n',
            userMessage: $"{name}: the answer does not end with a newline"
        );
        string[] lines = text[..^1].Split('\n');
        Assert.True(
            lines.Length >= 3 && lines.Length % 2 == 1 && lines[0].Length == 0,
            userMessage: $"{name}: the answer is not an empty line, two ids and name/id pairs"
        );
        Dictionary<string, string> options = [with(StringComparer.Ordinal)];

        for (int index = 3; index < lines.Length; index += 2)
        {
            options[lines[index]] = lines[index + 1];
        }

        IEnumerable<string> sorted = options
            .Select(option => option.Key + "\t" + option.Value + "\n")
            .Order(StringComparer.Ordinal)
            .Select(line => PrintfEscapes.Encode(Encoding.Latin1.GetBytes(line)));

        return PrintfEscapes.Encode(DecodeId(name: name, line: lines[1]))
            + "\n"
            + PrintfEscapes.Encode(DecodeId(name: name, line: lines[2]))
            + "\n"
            + string.Concat(sorted);
    }

    // printf %b of an id's line (Latin-1, a character a byte): the tool writes only \\ and \n, which it gives back
    private static byte[] DecodeId(string name, string line)
    {
        List<byte> bytes = [];

        int index = 0;

        while (index < line.Length)
        {
            if (line[index] != '\\')
            {
                bytes.Add((byte)line[index]);
                index++;

                continue;
            }

            Assert.True(
                index + 1 < line.Length && line[index + 1] is '\\' or 'n',
                userMessage: $"{name}: an id holds an escape other than \\\\ and \\n"
            );
            bytes.Add(line[index + 1] == 'n' ? (byte)'\n' : (byte)'\\');
            index += 2;
        }

        return [.. bytes];
    }

    private static bool Flag(JsonElement item, string name)
    {
        return item.TryGetProperty(propertyName: name, value: out JsonElement value) && value.GetBoolean();
    }

    // A string field, or the fallback where it is missing or null
    private static string Optional(JsonElement item, string name, string fallback)
    {
        return
            item.TryGetProperty(propertyName: name, value: out JsonElement value)
            && value.ValueKind == JsonValueKind.String
            ? Text(value)
            : fallback;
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
