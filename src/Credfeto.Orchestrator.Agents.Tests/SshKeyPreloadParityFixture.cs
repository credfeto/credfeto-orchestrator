using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Credfeto.Orchestrator.Agents.Tests;

// test/fixtures/agents-preload-parity.json, embedded: what the real ssh-add -q of its ssh_add_version sent an agent
// for each set of key files (its "recorded" field says how)
internal static class SshKeyPreloadParityFixture
{
    private const string RESOURCE = "agents-preload-parity.json";

    public static async Task<TheoryData<int, string>> CaseNamesAsync()
    {
        TheoryData<int, string> cases = [];
        using JsonDocument document = await LoadAsync(CancellationToken.None);
        int index = 0;

        foreach (JsonElement item in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            cases.Add(p1: index, p2: item.GetProperty("name").GetString() ?? string.Empty);
            index++;
        }

        return cases;
    }

    public static async Task<SshKeyPreloadParityCase> CaseAsync(int index, CancellationToken cancellationToken)
    {
        using JsonDocument document = await LoadAsync(cancellationToken);
        JsonElement item = document.RootElement.GetProperty("cases")[index];
        JsonElement modes = item.GetProperty("modes");
        JsonElement provider = item.GetProperty("provider");

        return new(
            Home: document.RootElement.GetProperty("home").GetString() ?? string.Empty,
            Files:
            [
                .. item.GetProperty("files")
                    .EnumerateObject()
                    .Select(file => new SshKeyPreloadParityFile(
                        Name: file.Name,
                        Content: Convert.FromBase64String(file.Value.GetString() ?? string.Empty),
                        Mode: modes.GetProperty(file.Name).GetInt32()
                    )),
            ],
            Provider: provider.ValueKind == JsonValueKind.Null ? null : provider.GetString(),
            Reply: Convert.FromHexString(item.GetProperty("reply").GetString() ?? string.Empty),
            Status: item.GetProperty("status").GetInt32(),
            Requests:
            [
                .. item.GetProperty("requests").EnumerateArray().Select(request => request.GetString() ?? string.Empty),
            ],
            Before: item.GetProperty("before").GetInt64(),
            After: item.GetProperty("after").GetInt64()
        );
    }

    private static async Task<JsonDocument> LoadAsync(CancellationToken cancellationToken)
    {
        await using Stream stream = typeof(SshKeyPreloadParityFixture).Assembly.GetManifestResourceStream(RESOURCE)
            ?? throw new InvalidOperationException("Missing embedded resource " + RESOURCE);

        return await JsonDocument.ParseAsync(utf8Json: stream, cancellationToken: cancellationToken);
    }
}
