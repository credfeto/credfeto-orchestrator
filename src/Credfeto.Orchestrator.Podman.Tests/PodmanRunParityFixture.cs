using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

// test/fixtures/podman-run-parity.json, embedded: the golden cases test/oneshot-podman-run-parity.bats checks the
// shell version of the container run against, with its own podman stand-in
internal static class PodmanRunParityFixture
{
    private const string RESOURCE_NAME = "podman-run-parity.json";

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

    public static async Task<string> StubAsync(CancellationToken cancellationToken)
    {
        using JsonDocument document = await LoadAsync(cancellationToken);

        return Text(item: document.RootElement, name: "stub");
    }

    public static async Task<string> TimeoutVersionAsync(CancellationToken cancellationToken)
    {
        using JsonDocument document = await LoadAsync(cancellationToken);

        return Text(item: document.RootElement, name: "timeout_version");
    }

    public static async Task<PodmanRunParityCase> CaseAsync(int index, CancellationToken cancellationToken)
    {
        using JsonDocument document = await LoadAsync(cancellationToken);
        JsonElement item = document.RootElement.GetProperty("cases")[index];
        JsonElement podman = item.GetProperty("podman");
        List<byte[]> runArguments = Decoded(item.GetProperty("run_args"));
        List<byte[]> arguments = [.. runArguments, PrintfEscapes.Decode(Text(item: item, name: "image"))];
        arguments.AddRange(Decoded(item.GetProperty("args")));

        if (item.TryGetProperty(propertyName: "repeat", value: out JsonElement repeat))
        {
            string unit = Text(item: repeat, name: "text");
            int times = repeat.GetProperty("times").GetInt32();
            arguments.Add(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(element: unit, count: times))));
        }

        return new(
            Name: Text(item: item, name: "name"),
            Tool: Text(item: item, name: "tool"),
            Timeout: Text(item: item, name: "duration"),
            KillAfter: Text(item: item, name: "kill_after"),
            SameFile: item.GetProperty("same_file").GetBoolean(),
            Arguments: arguments,
            LoggedArguments: runArguments.Count + 1,
            PodmanStdout: Text(item: podman, name: "stdout"),
            PodmanStderr: Text(item: podman, name: "stderr"),
            PodmanStatus: podman.GetProperty("status").GetInt32(),
            PodmanBehaviour: Text(item: podman, name: "behaviour"),
            TimeoutDependent: item.TryGetProperty(propertyName: "timeout_dependent", value: out JsonElement dependent)
                && dependent.GetBoolean(),
            DryRun: item.TryGetProperty(propertyName: "dry_run", value: out JsonElement dryRun)
                ? dryRun.GetString() ?? string.Empty
                : string.Empty,
            Status: item.GetProperty("status").GetInt32(),
            Stdout: Text(item: item, name: "stdout"),
            Stderr: Text(item: item, name: "stderr"),
            ArgvSha256: Text(item: item, name: "argv_sha256"),
            Stdin: Text(item: item, name: "stdin")
        );
    }

    private static List<byte[]> Decoded(JsonElement texts)
    {
        return [.. texts.EnumerateArray().Select(text => PrintfEscapes.Decode(text.GetString() ?? string.Empty))];
    }

    private static string Text(JsonElement item, string name)
    {
        return item.GetProperty(name).GetString() ?? string.Empty;
    }

    private static Task<JsonDocument> LoadAsync(CancellationToken cancellationToken)
    {
        return EmbeddedFixture.LoadAsync(resourceName: RESOURCE_NAME, cancellationToken: cancellationToken);
    }
}
