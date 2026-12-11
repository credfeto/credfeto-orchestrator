using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// test/fixtures/prompts-parity.json and prompts-pr-parity.json, embedded: the golden cases. Each case holds the prompt
// kind, the name=value records lib/prompts sends the tool and what it prints for them, first recorded from the bash
// builders lib/prompts had until slice 71 of ~95 (#252) and since then written by scripts/prompts/regenerate. A case
// whose bytes are not all UTF-8 holds them as recordsBase64 (the NUL-ended records) and expectedBase64 instead.
// test/fixtures/prompts-recorded-parity.json holds every other call the bats suite made to those builders before they
// were deleted, with the SHA-256 and length of what they printed in place of the text, which would not fit
internal static class PromptParityFixture
{
    public const string IssueClaudeMd = "issueClaudeMd";
    public const string PullRequestClaudeMd = "pullRequestClaudeMd";
    public const string LaunchPrompts = "launchPrompts";
    public const string PrecheckSections = "precheckSections";
    public const string CheckLength = "checkLength";
    public const string Recorded = "recorded";

    public const string MainFixture = "prompts-parity.json";
    public const string PullRequestFixture = "prompts-pr-parity.json";
    public const string RecordedFixture = "prompts-recorded-parity.json";

    public static async Task<TheoryData<int, string>> CaseNamesAsync(string fixture, string collection)
    {
        using JsonDocument document = await LoadAsync(fixture: fixture, cancellationToken: CancellationToken.None);
        TheoryData<int, string> cases = [];
        int index = 0;

        foreach (JsonElement item in document.RootElement.GetProperty(collection).EnumerateArray())
        {
            cases.Add(p1: index, p2: Text(item: item, name: "name"));
            index++;
        }

        return cases;
    }

    public static async Task<PromptParityCase> CaseAsync(
        string fixture,
        string collection,
        int index,
        CancellationToken cancellationToken
    )
    {
        using JsonDocument document = await LoadAsync(fixture: fixture, cancellationToken: cancellationToken);
        JsonElement item = document.RootElement.GetProperty(collection)[index];

        return new(
            Kind: Text(item: item, name: "kind"),
            Records: item.TryGetProperty(propertyName: "recordsBase64", value: out JsonElement records)
                ? Convert.FromBase64String(records.GetString() ?? string.Empty)
                : Records(item.GetProperty("records")),
            Expected: item.TryGetProperty(propertyName: "expectedBase64", value: out JsonElement expected)
                ? Convert.FromBase64String(expected.GetString() ?? string.Empty)
                : Encoding.UTF8.GetBytes(Text(item: item, name: "expected"))
        );
    }

    public static async Task<PromptRecordedParityCase> RecordedCaseAsync(int index, CancellationToken cancellationToken)
    {
        using JsonDocument document = await LoadAsync(fixture: RecordedFixture, cancellationToken: cancellationToken);
        JsonElement item = document.RootElement.GetProperty(Recorded)[index];

        return new(
            Kind: Text(item: item, name: "kind"),
            Records: Convert.FromBase64String(Text(item: item, name: "recordsBase64")),
            Sha256: Text(item: item, name: "sha256"),
            Length: item.GetProperty("length").GetInt32()
        );
    }

    public static async Task<PromptLengthParityCase> LengthCaseAsync(
        string fixture,
        int index,
        CancellationToken cancellationToken
    )
    {
        using JsonDocument document = await LoadAsync(fixture: fixture, cancellationToken: cancellationToken);
        JsonElement item = document.RootElement.GetProperty(CheckLength)[index];

        return new(
            Locale: Text(item: item, name: "locale"),
            Max: Text(item: item, name: "max"),
            Prompt: Convert.FromBase64String(Text(item: item, name: "promptBase64")),
            Length: Text(item: item, name: "length"),
            TooLong: item.GetProperty("tooLong").GetBoolean()
        );
    }

    // Each record as lib/prompts sends it: name=value then a NUL byte, a list once per entry
    private static byte[] Records(in JsonElement records)
    {
        StringBuilder text = new();

        foreach (JsonProperty record in records.EnumerateObject())
        {
            if (record.Value.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement entry in record.Value.EnumerateArray())
                {
                    text.Append(record.Name).Append('=').Append(entry.GetString()).Append('\0');
                }
            }
            else
            {
                text.Append(record.Name).Append('=').Append(record.Value.GetString()).Append('\0');
            }
        }

        return Encoding.UTF8.GetBytes(text.ToString());
    }

    private static string Text(in JsonElement item, string name)
    {
        return item.GetProperty(name).GetString() ?? string.Empty;
    }

    private static async Task<JsonDocument> LoadAsync(string fixture, CancellationToken cancellationToken)
    {
        await using Stream stream = typeof(PromptParityFixture).Assembly.GetManifestResourceStream(fixture)
            ?? throw new InvalidOperationException("Missing embedded resource " + fixture);

        return await JsonDocument.ParseAsync(utf8Json: stream, cancellationToken: cancellationToken);
    }
}
