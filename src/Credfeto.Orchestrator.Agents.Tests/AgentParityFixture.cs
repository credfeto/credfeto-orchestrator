using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Credfeto.Orchestrator.Agents.Tests;

// test/fixtures/agents-parity.json, agents-certificate-parity.json and agents-certificate-authority-parity.json,
// embedded: the golden cases test/oneshot-agents-parity.bats checks the shell version against, each file's cases
// recorded from the ssh-add its top-level ssh_add_version names (which the tests do not read)
internal static class AgentParityFixture
{
    private static readonly string[] ResourceNames =
    [
        "agents-parity.json",
        "agents-certificate-parity.json",
        "agents-certificate-authority-parity.json",
    ];

    public static async Task<TheoryData<string, int, string>> CaseNamesAsync()
    {
        TheoryData<string, int, string> cases = [];

        foreach (string file in ResourceNames)
        {
            using JsonDocument document = await LoadAsync(file: file, cancellationToken: CancellationToken.None);
            int index = 0;

            foreach (JsonElement item in document.RootElement.GetProperty("cases").EnumerateArray())
            {
                cases.Add(p1: file, p2: index, p3: Text(item: item, name: "name"));
                index++;
            }
        }

        return cases;
    }

    public static async Task<AgentParityCase> CaseAsync(string file, int index, CancellationToken cancellationToken)
    {
        using JsonDocument document = await LoadAsync(file: file, cancellationToken: cancellationToken);
        JsonElement item = document.RootElement.GetProperty("cases")[index];

        return new(
            Agent: Text(item: item, name: "agent"),
            Reply: item.TryGetProperty(propertyName: "reply", value: out JsonElement reply)
                ? reply.GetString() ?? string.Empty
                : string.Empty,
            Tool: Text(item: item, name: "tool"),
            Status: item.GetProperty("status").GetInt32()
        );
    }

    private static string Text(JsonElement item, string name)
    {
        return item.GetProperty(name).GetString() ?? string.Empty;
    }

    private static async Task<JsonDocument> LoadAsync(string file, CancellationToken cancellationToken)
    {
        await using Stream stream = typeof(AgentParityFixture).Assembly.GetManifestResourceStream(file)
            ?? throw new InvalidOperationException("Missing embedded resource " + file);

        return await JsonDocument.ParseAsync(utf8Json: stream, cancellationToken: cancellationToken);
    }
}
