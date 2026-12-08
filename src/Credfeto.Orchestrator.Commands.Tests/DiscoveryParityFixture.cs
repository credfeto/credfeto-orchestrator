using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

// test/fixtures/discovery-parity.json, embedded: the golden cases test/oneshot-discovery-parity.bats checks the shell
// version against. Each case holds what the shell function reads and what it must print and return. The Workflow board
// reads' cases (BoardApprovedPages, BoardStatusPages and BoardItemCards) are test/fixtures/board-reads-parity.json,
// which test/oneshot-board-reads-parity.bats checks the shell version against; the reads around the board writes
// (BoardResponseFields, BoardSetupIssues, BoardCollaboratorLookups and BoardCollaboratorInvites) are
// test/fixtures/board-writes-parity.json, which test/oneshot-board-writes-parity.bats checks; the reads of the GitHub
// responses outside the board (GitHubResponseFields and GitHubResponseNames) are
// test/fixtures/github-responses-parity.json, which test/oneshot-github-responses-parity.bats checks; the self-install's
// reads of the NuGet feed's responses (FeedResponseFields) are test/fixtures/feed-responses-parity.json, which
// test/oneshot-feed-responses-parity.bats checks; lib/project-status's reads of the Workflow board (ProjectStatusFields)
// are test/fixtures/project-status-parity.json, which test/oneshot-project-status-parity.bats checks; the Workflow
// board conversion's jq (ProjectStatusConversion) is test/fixtures/project-status-conversion-parity.json, which
// test/oneshot-project-status-conversion-parity.bats checks
internal static class DiscoveryParityFixture
{
    public const string GitHubHealth = "githubHealth";
    public const string Priorities = "priorities";
    public const string TrustedLogins = "trustedLogins";
    public const string WorkItems = "workItems";
    public const string WorkList = "workList";
    public const string ItemGates = "itemGates";
    public const string StandOffCandidates = "standOffCandidates";
    public const string PrFields = "prFields";
    public const string IssueFields = "issueFields";
    public const string PrAssignment = "prAssignment";
    public const string BlockedLabel = "blockedLabel";
    public const string PrMergeFields = "prMergeFields";
    public const string PrRoutingFields = "prRoutingFields";
    public const string PrLabelFields = "prLabelFields";
    public const string QueuedItems = "queuedItems";
    public const string BoardApprovedPages = "approvedPages";
    public const string BoardStatusPages = "statusPages";
    public const string BoardItemCards = "itemCards";
    public const string BoardResponseFields = "responseFields";
    public const string BoardSetupIssues = "setupIssues";
    public const string BoardCollaboratorLookups = "collaboratorLookups";
    public const string BoardCollaboratorInvites = "collaboratorInvites";
    public const string GitHubResponseFields = "githubResponseFields";
    public const string GitHubResponseNames = "githubResponseNames";
    public const string FeedResponseFields = "feedResponseFields";
    public const string ProjectStatusFields = "projectStatusFields";
    public const string ProjectStatusConversion = "projectStatusConversion";

    private const string RESOURCE_NAME = "discovery-parity.json";
    private const string BOARD_RESOURCE_NAME = "board-reads-parity.json";
    private const string BOARD_WRITES_RESOURCE_NAME = "board-writes-parity.json";
    private const string GITHUB_RESPONSES_RESOURCE_NAME = "github-responses-parity.json";
    private const string FEED_RESPONSES_RESOURCE_NAME = "feed-responses-parity.json";
    private const string PROJECT_STATUS_RESOURCE_NAME = "project-status-parity.json";
    private const string PROJECT_STATUS_CONVERSION_RESOURCE_NAME = "project-status-conversion-parity.json";

    private static readonly IReadOnlySet<string> BoardCollections = new HashSet<string>(
        collection: [BoardApprovedPages, BoardStatusPages, BoardItemCards],
        comparer: StringComparer.Ordinal
    );

    private static readonly IReadOnlySet<string> BoardWriteCollections = new HashSet<string>(
        collection: [BoardResponseFields, BoardSetupIssues, BoardCollaboratorLookups, BoardCollaboratorInvites],
        comparer: StringComparer.Ordinal
    );

    public static async Task<TheoryData<int, string>> CaseNamesAsync(string collection)
    {
        JsonElement root = await LoadAsync(
            resource: ResourceFor(collection),
            cancellationToken: CancellationToken.None
        );
        TheoryData<int, string> cases = [];
        int index = 0;

        foreach (JsonElement item in Cases(root: root, collection: collection).EnumerateArray())
        {
            cases.Add(p1: index, p2: Text(element: item, name: "name"));
            index++;
        }

        return cases;
    }

    public static async Task<JsonElement> CaseAsync(string collection, int index, CancellationToken cancellationToken)
    {
        JsonElement root = await LoadAsync(resource: ResourceFor(collection), cancellationToken: cancellationToken);

        return Cases(root: root, collection: collection)[index];
    }

    public static async Task<IReadOnlyList<string>> GitHubHealthListAsync(
        string name,
        CancellationToken cancellationToken
    )
    {
        JsonElement root = await LoadAsync(resource: RESOURCE_NAME, cancellationToken: cancellationToken);

        return Texts(root.GetProperty(GitHubHealth).GetProperty(name));
    }

    public static async Task<string> PriorityFeedUrlAsync(CancellationToken cancellationToken)
    {
        JsonElement root = await LoadAsync(resource: RESOURCE_NAME, cancellationToken: cancellationToken);

        return Text(element: root, name: "priorityFeedUrl");
    }

    public static string Text(JsonElement element, string name)
    {
        return element.GetProperty(name).GetString() ?? string.Empty;
    }

    // A string, or null where the fixture has null
    public static string? OptionalText(JsonElement element, string name)
    {
        JsonElement value = element.GetProperty(name);

        return value.ValueKind == JsonValueKind.Null ? null : value.GetString();
    }

    public static IReadOnlyList<string?> OptionalTexts(JsonElement element)
    {
        return
        [
            .. element
                .EnumerateArray()
                .Select(static item => item.ValueKind == JsonValueKind.Null ? null : item.GetString()),
        ];
    }

    public static IReadOnlyList<string> Texts(JsonElement element)
    {
        return [.. element.EnumerateArray().Select(static item => item.GetString() ?? string.Empty)];
    }

    private static JsonElement Cases(JsonElement root, string collection)
    {
        JsonElement cases = root.GetProperty(collection);

        return cases.ValueKind == JsonValueKind.Object ? cases.GetProperty("cases") : cases;
    }

    private static string ResourceFor(string collection)
    {
        if (StringComparer.Ordinal.Equals(x: collection, y: ProjectStatusConversion))
        {
            return PROJECT_STATUS_CONVERSION_RESOURCE_NAME;
        }

        if (StringComparer.Ordinal.Equals(x: collection, y: ProjectStatusFields))
        {
            return PROJECT_STATUS_RESOURCE_NAME;
        }

        if (StringComparer.Ordinal.Equals(x: collection, y: FeedResponseFields))
        {
            return FEED_RESPONSES_RESOURCE_NAME;
        }

        if (
            StringComparer.Ordinal.Equals(x: collection, y: GitHubResponseFields)
            || StringComparer.Ordinal.Equals(x: collection, y: GitHubResponseNames)
        )
        {
            return GITHUB_RESPONSES_RESOURCE_NAME;
        }

        if (BoardWriteCollections.Contains(collection))
        {
            return BOARD_WRITES_RESOURCE_NAME;
        }

        return BoardCollections.Contains(collection) ? BOARD_RESOURCE_NAME : RESOURCE_NAME;
    }

    private static async Task<JsonElement> LoadAsync(string resource, CancellationToken cancellationToken)
    {
        await using Stream stream = typeof(DiscoveryParityFixture).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException("Missing embedded resource " + resource);
        using JsonDocument document = await JsonDocument.ParseAsync(
            utf8Json: stream,
            cancellationToken: cancellationToken
        );

        return document.RootElement.Clone();
    }
}
