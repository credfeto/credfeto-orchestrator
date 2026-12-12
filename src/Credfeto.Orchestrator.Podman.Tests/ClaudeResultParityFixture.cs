using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

// Every test/fixtures/podman-result*-parity.json file, copied to fixtures/ next to the tests: the golden cases of the
// Claude result reads, recorded from the shell functions running jq
internal static class ClaudeResultParityFixture
{
    private const string PATTERN = "podman-result*-parity.json";

    private static readonly string Directory = Path.Combine(path1: AppContext.BaseDirectory, path2: "fixtures");

    public static async Task<TheoryData<string, int, string>> CaseNamesAsync()
    {
        TheoryData<string, int, string> cases = [];
        string[] files = System.IO.Directory.GetFiles(path: Directory, searchPattern: PATTERN);

        Assert.NotEmpty(files);

        foreach (string file in files.Order(StringComparer.Ordinal))
        {
            string name = Path.GetFileName(file);
            using JsonDocument document = await LoadAsync(fixture: name, cancellationToken: CancellationToken.None);
            int index = 0;

            foreach (JsonElement item in document.RootElement.GetProperty("cases").EnumerateArray())
            {
                cases.Add(
                    p1: name,
                    p2: index,
                    p3: Text(item: item, name: "function") + ": " + Text(item: item, name: "name")
                );
                index++;
            }
        }

        return cases;
    }

    public static async Task<ClaudeResultParityCase> CaseAsync(
        string fixture,
        int index,
        CancellationToken cancellationToken
    )
    {
        using JsonDocument document = await LoadAsync(fixture: fixture, cancellationToken: cancellationToken);
        JsonElement item = document.RootElement.GetProperty("cases")[index];

        return new(
            Function: Text(item: item, name: "function"),
            Result: Text(item: item, name: "result"),
            Stdout: Text(item: item, name: "stdout"),
            Status: item.GetProperty("status").GetInt32()
        );
    }

    private static async Task<JsonDocument> LoadAsync(string fixture, CancellationToken cancellationToken)
    {
        await using Stream stream = File.OpenRead(Path.Combine(path1: Directory, path2: fixture));

        return await JsonDocument.ParseAsync(utf8Json: stream, cancellationToken: cancellationToken);
    }

    private static string Text(JsonElement item, string name)
    {
        return item.GetProperty(name).GetString() ?? string.Empty;
    }
}
