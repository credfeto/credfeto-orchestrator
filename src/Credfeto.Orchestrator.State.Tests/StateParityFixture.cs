using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

// test/fixtures/state-parity.json, state-reads-parity.json, state-digest-parity.json and state-summary-parity.json,
// embedded: the golden cases the shell parity tests (deleted) checked the shell version against. All but the first are
// embedded only when they are there.
internal static class StateParityFixture
{
    private static readonly string[] ResourceNames =
    [
        "state-parity.json",
        "state-reads-parity.json",
        "state-digest-parity.json",
        "state-summary-parity.json",
        "state-backstop-parity.json",
        "state-session-outcome-parity.json",
    ];

    public const string DigestFunction = "daily_digest_first_due_day";

    // The lib/state functions whose read the tool now answers for every file, in the caller's locale (precheck's read
    // -r takes only LC_CTYPE; the digest's first due day also answers for every time zone)
    public static IReadOnlyList<string> LocaleFunctions { get; } =
    [
        "load_infra_failure_count",
        "load_env_unblock_attempts",
        "load_pr_invocation_counts",
        "load_issue_invocation_counts",
        "is_owner_rate_limited",
        "load_precheck_result",
        DigestFunction,
    ];

    // The lib/state functions the tool answers for every input: the fixture's "tool" field is not used for them (the
    // digest's first due day still refuses a day count or a today lib/state never passes, which its cases mark)
    public static IReadOnlyList<string> AlwaysAnsweredFunctions { get; } =
    [
        .. LocaleFunctions.Where(function => !StringComparer.Ordinal.Equals(x: function, y: DigestFunction)),
        "issue_plan_block_marked",
        "issue_blocked_replan_marked",
        "background_stall_marked",
        "runaway_blocked_marked",
        "pull_duration_baseline",
        "load_last_diagnostic",
        "load_precheck_result",
        "runaway_backstop",
        "session_outcome",
    ];

    // The locales a case of LocaleFunctions without a locale of its own runs in (each must hold the case's answer)
    public static IReadOnlyList<string> UnlocalisedLocales { get; } =
    ["C", "POSIX", "C.UTF-8", "en_US.UTF-8", "en_GB.UTF-8"];

    // Each case of each fixture with the locale it runs in: its own, or each of UnlocalisedLocales for a function in
    // LocaleFunctions, or none (empty) for a function that takes no locale
    public static async Task<TheoryData<string, int, string, string>> CaseNamesAsync()
    {
        TheoryData<string, int, string, string> cases = [];

        foreach (string resource in EmbeddedResources())
        {
            using JsonDocument document = await LoadAsync(
                resource: resource,
                cancellationToken: CancellationToken.None
            );
            int index = 0;

            foreach (JsonElement item in document.RootElement.GetProperty("cases").EnumerateArray())
            {
                string name = Text(item: item, name: "name");

                foreach (string locale in Locales(item))
                {
                    cases.Add(p1: resource, p2: index, p3: name, p4: locale);
                }

                index++;
            }
        }

        return cases;
    }

    public static async Task<StateParityCase> CaseAsync(string resource, int index, CancellationToken cancellationToken)
    {
        using JsonDocument document = await LoadAsync(resource: resource, cancellationToken: cancellationToken);
        JsonElement item = document.RootElement.GetProperty("cases")[index];

        return new(
            Function: Text(item: item, name: "function"),
            Arguments: [.. item.GetProperty("args").EnumerateArray().Select(Text)],
            Files: [.. item.GetProperty("files").EnumerateArray().Select(ParseFile)],
            Globals: Globals(item),
            Tool: Text(item: item, name: "tool"),
            Stdout: Text(item: item, name: "stdout"),
            Status: item.GetProperty("status").GetInt32(),
            Remaining: [.. item.GetProperty("remaining").EnumerateArray().Select(Text)]
        );
    }

    private static IReadOnlyList<string> Locales(JsonElement item)
    {
        if (item.TryGetProperty(propertyName: "locale", value: out JsonElement locale))
        {
            return [Text(locale)];
        }

        return LocaleFunctions.Contains(value: Text(item: item, name: "function"), comparer: StringComparer.Ordinal)
            ? UnlocalisedLocales
            : [string.Empty];
    }

    private static StateParityFile ParseFile(JsonElement file)
    {
        return new(
            Path: Text(item: file, name: "path"),
            Directory: file.TryGetProperty(propertyName: "dir", value: out JsonElement directory)
                && directory.GetBoolean(),
            Link: file.TryGetProperty(propertyName: "link", value: out JsonElement link) ? Text(link) : null,
            Content: file.TryGetProperty(propertyName: "content", value: out JsonElement content)
                ? Text(content)
                : string.Empty,
            Fifo: file.TryGetProperty(propertyName: "fifo", value: out JsonElement fifo) && fifo.GetBoolean(),
            Mode: file.TryGetProperty(propertyName: "mode", value: out JsonElement mode) ? Text(mode) : null
        );
    }

    private static IReadOnlyDictionary<string, string> Globals(JsonElement item)
    {
        Dictionary<string, string> globals = [with(StringComparer.Ordinal)];

        if (item.TryGetProperty(propertyName: "globals", value: out JsonElement values))
        {
            foreach (JsonProperty value in values.EnumerateObject())
            {
                globals[value.Name] = Text(value.Value);
            }
        }

        return globals;
    }

    private static string Text(JsonElement item, string name)
    {
        return Text(item.GetProperty(name));
    }

    private static string Text(JsonElement value)
    {
        return value.GetString() ?? string.Empty;
    }

    private static IEnumerable<string> EmbeddedResources()
    {
        string[] embedded = typeof(StateParityFixture).Assembly.GetManifestResourceNames();

        return ResourceNames.Where(name => embedded.Contains(value: name, comparer: StringComparer.Ordinal));
    }

    private static async Task<JsonDocument> LoadAsync(string resource, CancellationToken cancellationToken)
    {
        await using Stream stream = typeof(StateParityFixture).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException("Missing embedded resource " + resource);

        return await JsonDocument.ParseAsync(utf8Json: stream, cancellationToken: cancellationToken);
    }
}
