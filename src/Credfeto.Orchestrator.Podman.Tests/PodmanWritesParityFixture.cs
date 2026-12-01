using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

// test/fixtures/podman-writes-parity.json, embedded: the golden cases test/oneshot-podman-writes-parity.bats checks
// the shell version of the lib/podman writes against (podman is the stand-in of test/fixtures/podman-parity.json)
internal static class PodmanWritesParityFixture
{
    private const string RESOURCE_NAME = "podman-writes-parity.json";
    private const char CALL_SEPARATOR = '\u001f';

    public static async Task<TheoryData<int, string>> CaseNamesAsync()
    {
        using JsonDocument document = await LoadAsync(CancellationToken.None);
        TheoryData<int, string> cases = [];
        int index = 0;

        foreach (JsonElement item in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            cases.Add(p1: index, p2: Text(item: item, name: "name"));
            index++;
        }

        return cases;
    }

    public static async Task<PodmanWritesParityCase> CaseAsync(int index, CancellationToken cancellationToken)
    {
        using JsonDocument document = await LoadAsync(cancellationToken);
        JsonElement item = document.RootElement.GetProperty("cases")[index];

        return new(
            Function: Text(item: item, name: "function"),
            Argument: Text(item: item, name: "arg"),
            Names: item.TryGetProperty(propertyName: "args", value: out JsonElement names)
                ? [.. names.EnumerateArray().Select(Text)]
                : [],
            Input: Optional(item: item, name: "input"),
            Mode: Text(item: item, name: "mode"),
            Tool: Text(item: item, name: "tool"),
            DryRun: Optional(item: item, name: "dry_run"),
            Responses:
            [
                .. item.GetProperty("podman")
                    .EnumerateArray()
                    .Select(response => new PodmanParityResponse(
                        Arguments: [.. response.GetProperty("args").EnumerateArray().Select(Text)],
                        Stdout: Text(item: response, name: "stdout"),
                        Stderr: Text(item: response, name: "stderr"),
                        Status: response.GetProperty("status").GetInt32()
                    )),
            ],
            Stdout: Text(item: item, name: "stdout"),
            Stderr: Text(item: item, name: "stderr"),
            Status: item.GetProperty("status").GetInt32(),
            Calls:
            [
                .. item.GetProperty("calls")
                    .EnumerateArray()
                    .Select(call =>
                        string.Concat(call.EnumerateArray().Select(argument => Text(argument) + CALL_SEPARATOR))
                    ),
            ],
            StdinRead: Optional(item: item, name: "stdin")
        );
    }

    private static string Optional(JsonElement item, string name)
    {
        return item.TryGetProperty(propertyName: name, value: out JsonElement value) ? Text(value) : string.Empty;
    }

    private static string Text(JsonElement item, string name)
    {
        return Text(item.GetProperty(name));
    }

    private static string Text(JsonElement value)
    {
        return value.GetString() ?? string.Empty;
    }

    private static Task<JsonDocument> LoadAsync(CancellationToken cancellationToken)
    {
        return EmbeddedFixture.LoadAsync(resourceName: RESOURCE_NAME, cancellationToken: cancellationToken);
    }
}
