using System;
using Credfeto.Orchestrator.Discovery;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Commands.Tests;

public sealed class DiscoveryCommandParserTests : TestBase
{
    private static readonly RetryPolicy DefaultRetry = new(Attempts: 3, Delay: TimeSpan.FromSeconds(2));

    [Fact]
    public static void PrioritiesTakeTheUrlLoginAndRetrySettings()
    {
        DiscoveryCommand? command = Parse(
            "discovery",
            "priorities",
            "--url",
            "https://feed.example/priorities",
            "--user",
            "me",
            "--attempts",
            "5",
            "--delay-secs",
            "0"
        );

        Assert.NotNull(command);
        Assert.Equal(expected: DiscoveryRead.PRIORITIES, actual: command.Read);
        Assert.Equal(expected: "https://feed.example/priorities", actual: command.Endpoint);
        Assert.Equal(expected: "me", actual: command.User);
        Assert.Equal(expected: new(Attempts: 5, Delay: TimeSpan.Zero), actual: command.Retry);
    }

    [Theory]
    [InlineData("discovery|priorities|--url|https://feed.example/p")]
    [InlineData("discovery|priorities|--url|https://feed.example/p|--user|")]
    public static void PrioritiesWithoutALoginOrRetrySettingsUseNoneAndTheDefaults(string args)
    {
        DiscoveryCommand? command = Parse(args.Split('|'));

        Assert.NotNull(command);
        Assert.Null(command.User);
        Assert.Equal(expected: DefaultRetry, actual: command.Retry);
    }

    [Fact]
    public static void TrustedLoginsTakeTheRepositoryOwnerWhitelistAndCreator()
    {
        DiscoveryCommand? command = Parse(
            "discovery",
            "trusted-logins",
            "--repo",
            "org/repo",
            "--owner",
            "org",
            "--whitelist",
            " a, b",
            "--creator",
            "prpixie",
            "--apps",
            "review-app",
            "--attempts",
            "2"
        );

        Assert.NotNull(command);
        Assert.Equal(expected: DiscoveryRead.TRUSTED_LOGINS, actual: command.Read);
        Assert.Equal(
            expected: new(
                Repository: "org/repo",
                Owner: "org",
                Whitelist: " a, b",
                Creator: "prpixie",
                Apps: "review-app"
            ),
            actual: command.TrustedLogins
        );
        Assert.Equal(expected: new(Attempts: 2, Delay: TimeSpan.FromSeconds(2)), actual: command.Retry);
    }

    [Fact]
    public static void TrustedLoginsDefaultToNoOwnerWhitelistOrCreator()
    {
        DiscoveryCommand? command = Parse("discovery", "trusted-logins", "--repo", "org/repo", "--owner", "");

        Assert.NotNull(command);
        Assert.Equal(
            expected: new(Repository: "org/repo", Owner: "", Whitelist: "", Creator: "", Apps: ""),
            actual: command.TrustedLogins
        );
    }

    [Fact]
    public static void TheGitHubIncidentListsDefaultToLibGlobals()
    {
        DiscoveryCommand? command = Parse("discovery", "github-incident", "--url", "file:///tmp/status.json");

        Assert.NotNull(command);
        Assert.Equal(expected: DiscoveryRead.GITHUB_INCIDENT, actual: command.Read);
        Assert.Same(expected: GitHubHealthRules.Default.Components, actual: command.Rules.Components);
        Assert.Same(expected: GitHubHealthRules.Default.SeriousImpacts, actual: command.Rules.SeriousImpacts);
        Assert.Same(expected: GitHubHealthRules.Default.OutageStatuses, actual: command.Rules.OutageStatuses);
    }

    [Fact]
    public static void TheGitHubGateTakesTheGitHubIncidentsOptions()
    {
        DiscoveryCommand? command = Parse(
            "discovery",
            "github-gate",
            "--url",
            "file:///tmp/status.json",
            "--component",
            "Issues",
            "--serious-impact",
            "critical"
        );

        Assert.NotNull(command);
        Assert.Equal(expected: DiscoveryRead.GITHUB_GATE, actual: command.Read);
        Assert.Equal(expected: "file:///tmp/status.json", actual: command.Endpoint);
        Assert.Equal(expected: ["Issues"], actual: command.Rules.Components);
        Assert.Equal(expected: ["critical"], actual: command.Rules.SeriousImpacts);
        Assert.Same(expected: GitHubHealthRules.Default.OutageStatuses, actual: command.Rules.OutageStatuses);
    }

    // main warned that the status could not be read when github_incident_open could not use the URL, so the gate
    // answers for a missing, empty or relative URL rather than refusing to run
    [Theory]
    [InlineData("discovery|github-gate", "")]
    [InlineData("discovery|github-gate|--url|", "")]
    [InlineData("discovery|github-gate|--url|summary.json", "summary.json")]
    public static void TheGitHubGateTakesAnyUrl(string args, string endpoint)
    {
        DiscoveryCommand? command = Parse(args.Split('|'));

        Assert.NotNull(command);
        Assert.Equal(expected: DiscoveryRead.GITHUB_GATE, actual: command.Read);
        Assert.Equal(expected: endpoint, actual: command.Endpoint);
    }

    [Fact]
    public static void AGitHubIncidentListGivenReplacesItsDefault()
    {
        DiscoveryCommand? command = Parse(
            "discovery",
            "github-incident",
            "--url",
            "https://status.example/summary.json",
            "--component",
            "Issues",
            "--component",
            "Git Operations",
            "--outage-status",
            "major_outage"
        );

        Assert.NotNull(command);
        Assert.Equal(expected: ["Issues", "Git Operations"], actual: command.Rules.Components);
        Assert.Same(expected: GitHubHealthRules.Default.SeriousImpacts, actual: command.Rules.SeriousImpacts);
        Assert.Equal(expected: ["major_outage"], actual: command.Rules.OutageStatuses);
    }

    [Fact]
    public static void AWorkListTakesAnOptionalOwner()
    {
        DiscoveryCommand? all = Parse("discovery", "work-list");
        DiscoveryCommand? owned = Parse("discovery", "work-list", "--owner", "credfeto");

        Assert.NotNull(all);
        Assert.Equal(expected: DiscoveryRead.WORK_LIST, actual: all.Read);
        Assert.Null(all.Owner);
        Assert.NotNull(owned);
        Assert.Equal(expected: DiscoveryRead.WORK_LIST, actual: owned.Read);
        Assert.Equal(expected: "credfeto", actual: owned.Owner);
    }

    [Fact]
    public static void AWorkQueueTakesTheFeedLoginOwnerSkipListAndRetrySettings()
    {
        DiscoveryCommand? command = Parse(
            "discovery",
            "work-queue",
            "--url",
            "https://feed.example/priorities",
            "--user",
            "me",
            "--owner",
            "credfeto",
            "--skip-repos",
            "--a/b, c/d",
            "--attempts",
            "5",
            "--delay-secs",
            "0"
        );

        Assert.NotNull(command);
        Assert.Equal(expected: DiscoveryRead.WORK_QUEUE, actual: command.Read);
        Assert.Equal(expected: "https://feed.example/priorities", actual: command.Endpoint);
        Assert.Equal(expected: "me", actual: command.User);
        Assert.Equal(expected: "credfeto", actual: command.Owner);
        Assert.Equal(expected: "--a/b, c/d", actual: command.SkipRepos);
        Assert.Equal(expected: new(Attempts: 5, Delay: TimeSpan.Zero), actual: command.Retry);
    }

    [Theory]
    [InlineData("discovery|work-queue|--url|https://feed.example/p")]
    [InlineData("discovery|work-queue|--url|https://feed.example/p|--user||--owner||--skip-repos|")]
    public static void AWorkQueueWithoutALoginOwnerSkipListOrRetrySettingsUsesNoneAndTheDefaults(string args)
    {
        DiscoveryCommand? command = Parse(args.Split('|'));

        Assert.NotNull(command);
        Assert.Equal(expected: DiscoveryRead.WORK_QUEUE, actual: command.Read);
        Assert.Null(command.User);
        Assert.Null(command.Owner);
        Assert.Equal(expected: string.Empty, actual: command.SkipRepos);
        Assert.Equal(expected: DefaultRetry, actual: command.Retry);
    }

    [Fact]
    public static void ItemGatesTakeAnOptionalSkipList()
    {
        DiscoveryCommand? none = Parse("discovery", "item-gates");
        DiscoveryCommand? listed = Parse("discovery", "item-gates", "--skip-repos", "--a/b, c/d");

        Assert.NotNull(none);
        Assert.Equal(expected: DiscoveryRead.ITEM_GATES, actual: none.Read);
        Assert.Equal(expected: string.Empty, actual: none.SkipRepos);
        Assert.NotNull(listed);
        Assert.Equal(expected: DiscoveryRead.ITEM_GATES, actual: listed.Read);
        Assert.Equal(expected: "--a/b, c/d", actual: listed.SkipRepos);
    }

    [Fact]
    public static void StandOffCandidatesTakeTheIssueLoginsAndTrustedLogins()
    {
        DiscoveryCommand? bare = Parse("discovery", "standoff-candidates", "--issue", "12", "--trusted", "[]");
        DiscoveryCommand? full = Parse(
            "discovery",
            "standoff-candidates",
            "--issue",
            "12",
            "--trusted",
            "[\"a\"]",
            "--me",
            "bot",
            "--creator",
            "maker"
        );

        Assert.NotNull(bare);
        Assert.Equal(expected: DiscoveryRead.STANDOFF_CANDIDATES, actual: bare.Read);
        Assert.Equal(
            expected: new StandOffRequest(Issue: "12", Me: "", Creator: "", Trusted: "[]"),
            actual: bare.StandOff
        );
        Assert.NotNull(full);
        Assert.Equal(
            expected: new StandOffRequest(Issue: "12", Me: "bot", Creator: "maker", Trusted: "[\"a\"]"),
            actual: full.StandOff
        );
    }

    [Fact]
    public static void PrStandOffTakesTheLoginsEmailAndTrustedUsers()
    {
        DiscoveryCommand? bare = Parse("discovery", "pr-standoff", "--me", "bot");
        DiscoveryCommand? empty = Parse("discovery", "pr-standoff", "--me", "bot", "--trusted-users", "");
        DiscoveryCommand? full = Parse(
            "discovery",
            "pr-standoff",
            "--me",
            "bot",
            "--email",
            "bot@example.com",
            "--creator",
            "maker",
            "--trusted-users",
            "[\"a\"]"
        );

        Assert.NotNull(bare);
        Assert.Equal(expected: DiscoveryRead.PR_STANDOFF, actual: bare.Read);
        Assert.Equal(
            expected: new PrStandOffRequest(Me: "bot", Email: "", Creator: "", TrustedUsers: null),
            actual: bare.PrStandOff
        );
        Assert.NotNull(empty);
        Assert.Equal(
            expected: new PrStandOffRequest(Me: "bot", Email: "", Creator: "", TrustedUsers: ""),
            actual: empty.PrStandOff
        );
        Assert.NotNull(full);
        Assert.Equal(
            expected: new PrStandOffRequest(
                Me: "bot",
                Email: "bot@example.com",
                Creator: "maker",
                TrustedUsers: "[\"a\"]"
            ),
            actual: full.PrStandOff
        );
    }

    [Fact]
    public static void PrCiGateTakesTheStateFileHeadCommitAndClock()
    {
        DiscoveryCommand? bare = Parse(
            "discovery",
            "pr-ci-gate",
            "--state-file",
            "/s/PullRequest_5.pending_ci",
            "--now",
            "0",
            "--timeout-minutes",
            "30"
        );
        DiscoveryCommand? full = Parse(
            "discovery",
            "pr-ci-gate",
            "--state-file",
            "f",
            "--head-sha",
            "abc",
            "--now",
            "1700000000",
            "--timeout-minutes",
            "99999999999999999999"
        );

        Assert.NotNull(bare);
        Assert.Equal(expected: DiscoveryRead.PR_CI_GATE, actual: bare.Read);
        Assert.Equal(
            expected: new PrCiGateRequest(
                StateFile: "/s/PullRequest_5.pending_ci",
                HeadSha: "",
                Now: 0,
                TimeoutMinutes: 30
            ),
            actual: bare.PrCiGate
        );
        Assert.NotNull(full);
        Assert.Equal(
            expected: new PrCiGateRequest(
                StateFile: "f",
                HeadSha: "abc",
                Now: 1700000000,
                TimeoutMinutes: long.MaxValue
            ),
            actual: full.PrCiGate
        );
    }

    [Fact]
    public static void WorkItemsTakeNoOptions()
    {
        DiscoveryCommand? command = Parse("discovery", "work-items");

        Assert.NotNull(command);
        Assert.Equal(expected: DiscoveryRead.WORK_ITEMS, actual: command.Read);
        Assert.Equal(expected: string.Empty, actual: command.Endpoint);
        Assert.Null(command.User);
    }

    [Fact]
    public static void PrFieldsTakeNoOptions()
    {
        DiscoveryCommand? command = Parse("discovery", "pr-fields");

        Assert.NotNull(command);
        Assert.Equal(expected: DiscoveryRead.PR_FIELDS, actual: command.Read);
        Assert.Equal(expected: string.Empty, actual: command.Endpoint);
    }

    [Theory]
    [InlineData("bot", "discovery|pr-fields-for|--me|bot")]
    [InlineData("second", "discovery|pr-fields-for|--me|first|--me|second")]
    public static void PrFieldsForTakeTheLoginAskedAbout(string expected, string args)
    {
        DiscoveryCommand? command = DiscoveryCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.NotNull(command);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: DiscoveryRead.PR_FIELDS_FOR, actual: command.Read);
        Assert.Equal(expected: expected, actual: command.User);
    }

    [Fact]
    public static void IssueFieldsTakeNoLoginByDefault()
    {
        DiscoveryCommand? command = Parse("discovery", "issue-fields");

        Assert.NotNull(command);
        Assert.Equal(expected: DiscoveryRead.ISSUE_FIELDS, actual: command.Read);
        Assert.Null(command.User);
    }

    [Theory]
    [InlineData("bot", "discovery|issue-fields|--me|bot")]
    [InlineData("", "discovery|issue-fields|--me|")]
    [InlineData("second", "discovery|issue-fields|--me|first|--me|second")]
    public static void IssueFieldsTakeTheLoginAskedAbout(string expected, string args)
    {
        DiscoveryCommand? command = DiscoveryCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.NotNull(command);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: expected, actual: command.User);
    }

    [Theory]
    [InlineData("bot", "discovery|issue-standoff|--me|bot")]
    [InlineData("second", "discovery|issue-standoff|--me|first|--me|second")]
    public static void IssueStandOffTakesTheLogin(string expected, string args)
    {
        DiscoveryCommand? command = DiscoveryCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.NotNull(command);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: DiscoveryRead.ISSUE_STANDOFF, actual: command.Read);
        Assert.Equal(expected: expected, actual: command.User);
    }

    [Theory]
    [InlineData("o/r", "discovery|queued-items|--repo|o/r")]
    [InlineData("o/second", "discovery|queued-items|--repo|o/first|--repo|o/second")]
    public static void QueuedItemsTakeTheRepository(string expected, string args)
    {
        DiscoveryCommand? command = DiscoveryCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.NotNull(command);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: DiscoveryRead.QUEUED_ITEMS, actual: command.Read);
        Assert.Equal(expected: expected, actual: command.Repository);
    }

    [Theory]
    [InlineData(DiscoveryRead.BOARD_APPROVED_ITEMS, "opt", "discovery|board-approved-items|--option-id|opt")]
    [InlineData(DiscoveryRead.BOARD_APPROVED_ITEMS, "b", "discovery|board-approved-items|--option-id|a|--option-id|b")]
    [InlineData(DiscoveryRead.BOARD_ITEM_STATUSES, "", "discovery|board-item-statuses")]
    [InlineData(DiscoveryRead.BOARD_ITEM_CARD, "PVT_x", "discovery|board-item-card|--project-id|PVT_x")]
    public static void BoardReadsTakeTheirBoardId(DiscoveryRead expectedRead, string expectedId, string args)
    {
        DiscoveryCommand? command = DiscoveryCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.NotNull(command);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: expectedRead, actual: command.Read);
        Assert.Equal(expected: expectedId, actual: command.BoardId);
    }

    [Theory]
    [InlineData("--option-id is required", "discovery|board-approved-items")]
    [InlineData("--option-id needs a value", "discovery|board-approved-items|--option-id")]
    [InlineData("unknown option '--project-id'", "discovery|board-approved-items|--option-id|o|--project-id|p")]
    [InlineData("unknown option '--option-id'", "discovery|board-item-statuses|--option-id|o")]
    [InlineData("--project-id is required", "discovery|board-item-card")]
    [InlineData("unknown option '--repo'", "discovery|board-item-card|--project-id|p|--repo|o/r")]
    [InlineData("--field is required", "discovery|board-response-field")]
    [InlineData(
        "unknown --field 'id': expected added-item-id, node-id, status-option-id",
        "discovery|board-response-field|--field|id"
    )]
    [InlineData("--title is required", "discovery|board-setup-issue")]
    [InlineData("--field is required", "discovery|github-response-field")]
    [InlineData(
        "unknown --field 'node-id': expected allow-auto-merge, auto-merge-armed, issue-texts",
        "discovery|github-response-field|--field|node-id"
    )]
    [InlineData("--field is required", "discovery|github-response-names")]
    [InlineData(
        "unknown --field 'issue-texts': expected label-names",
        "discovery|github-response-names|--field|issue-texts"
    )]
    [InlineData("unknown option '--title'", "discovery|github-response-names|--field|label-names|--title|t")]
    [InlineData("--field is required", "discovery|feed-response-field")]
    [InlineData(
        "unknown --field 'label-names': expected catalog-entry-url, newest-prerelease-version, newest-stable-version, package-sha512",
        "discovery|feed-response-field|--field|label-names"
    )]
    [InlineData("unknown option '--title'", "discovery|feed-response-field|--field|package-sha512|--title|t")]
    [InlineData("--field is required", "discovery|project-status-field")]
    [InlineData(
        "unknown --field 'label-names': expected board-shape, converted, has-all-states, id, legacy-id, removed-workflow-id, status, status-id, status-node",
        "discovery|project-status-field|--field|label-names"
    )]
    [InlineData("unknown option '--title'", "discovery|project-status-field|--field|id|--title|t")]
    [InlineData("--field is required", "discovery|project-status-conversion")]
    [InlineData(
        "unknown --field 'board-shape': expected delete-field-request, delete-workflow-request, end-cursor, error-messages, extra-option-names, has-errors, has-next-page, item-rows, item-writes, items-page, mismatches, options-input, project-node, raw-id, read-items-request, read-project-request, set-item-request, update-field-request, updated-field",
        "discovery|project-status-conversion|--field|board-shape"
    )]
    [InlineData("unknown option '--title'", "discovery|project-status-conversion|--field|raw-id|--title|t")]
    [InlineData("--title is required", "discovery|issue-number-by-title")]
    [InlineData("unknown option '--field'", "discovery|issue-number-by-title|--title|t|--field|x")]
    [InlineData("unknown option '--title'", "discovery|board-collaborator-lookup|--title|t")]
    [InlineData("--project-id is required", "discovery|board-collaborator-invite|--count|1")]
    [InlineData("--count is required", "discovery|board-collaborator-invite|--project-id|p")]
    [InlineData(
        "--count must be a whole number from 1",
        "discovery|board-collaborator-invite|--project-id|p|--count|0"
    )]
    [InlineData(
        "--count must be a whole number from 1",
        "discovery|board-collaborator-invite|--project-id|p|--count|x"
    )]
    public static void BoardReadsRefuseMissingAndUnknownOptions(string expected, string args)
    {
        DiscoveryCommand? command = DiscoveryCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.Null(command);
        Assert.Equal(expected: expected, actual: error);
    }

    [Theory]
    [InlineData(DiscoveryRead.BOARD_RESPONSE_FIELD, "node-id", 0, "discovery|board-response-field|--field|node-id")]
    [InlineData(
        DiscoveryRead.BOARD_RESPONSE_FIELD,
        "status-option-id",
        0,
        "discovery|board-response-field|--field|node-id|--field|status-option-id"
    )]
    [InlineData(DiscoveryRead.BOARD_SETUP_ISSUE, "Set up", 0, "discovery|board-setup-issue|--title|Set up")]
    [InlineData(
        DiscoveryRead.GITHUB_RESPONSE_FIELD,
        "allow-auto-merge",
        0,
        "discovery|github-response-field|--field|allow-auto-merge"
    )]
    [InlineData(
        DiscoveryRead.GITHUB_RESPONSE_NAMES,
        "label-names",
        0,
        "discovery|github-response-names|--field|label-names"
    )]
    [InlineData(
        DiscoveryRead.FEED_RESPONSE_FIELD,
        "newest-prerelease-version",
        0,
        "discovery|feed-response-field|--field|newest-prerelease-version"
    )]
    [InlineData(
        DiscoveryRead.PROJECT_STATUS_FIELD,
        "board-shape",
        0,
        "discovery|project-status-field|--field|board-shape"
    )]
    [InlineData(
        DiscoveryRead.PROJECT_STATUS_CONVERSION,
        "item-writes",
        0,
        "discovery|project-status-conversion|--field|item-writes"
    )]
    [InlineData(DiscoveryRead.ISSUE_NUMBER_BY_TITLE, "Tracker", 0, "discovery|issue-number-by-title|--title|Tracker")]
    [InlineData(DiscoveryRead.BOARD_COLLABORATOR_LOOKUP, "", 0, "discovery|board-collaborator-lookup")]
    [InlineData(
        DiscoveryRead.BOARD_COLLABORATOR_INVITE,
        "PVT_x",
        3,
        "discovery|board-collaborator-invite|--project-id|PVT_x|--count|3"
    )]
    [InlineData(
        DiscoveryRead.BOARD_COLLABORATOR_INVITE,
        "",
        1,
        "discovery|board-collaborator-invite|--project-id||--count|1"
    )]
    public static void BoardWriteReadsTakeTheirOptions(
        DiscoveryRead expectedRead,
        string expectedId,
        int expectedCount,
        string args
    )
    {
        DiscoveryCommand? command = DiscoveryCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.NotNull(command);
        Assert.Equal(expected: string.Empty, actual: error);
        Assert.Equal(expected: expectedRead, actual: command.Read);
        Assert.Equal(expected: expectedId, actual: command.BoardId);
        Assert.Equal(expected: expectedCount, actual: command.BoardCount);
    }

    [Fact]
    public static void TheLastValueOfASingleOptionIsTaken()
    {
        DiscoveryCommand? command = Parse(
            "discovery",
            "priorities",
            "--url",
            "https://a.example",
            "--url",
            "https://b.example"
        );

        Assert.NotNull(command);
        Assert.Equal(expected: "https://b.example", actual: command.Endpoint);
    }

    [Theory]
    [InlineData(
        "expected: discovery priorities|trusted-logins|github-incident|github-gate|work-queue|work-items|work-list|item-gates|standoff-candidates|pr-fields|pr-fields-for|pr-standoff|pr-ci-gate|issue-fields|issue-standoff|queued-items|board-approved-items|board-item-statuses|board-item-card|board-response-field|board-setup-issue|board-collaborator-lookup|board-collaborator-invite|github-response-field|github-response-names|feed-response-field|project-status-field|project-status-conversion|issue-number-by-title [options]",
        "discovery"
    )]
    [InlineData(
        "expected: discovery priorities|trusted-logins|github-incident|github-gate|work-queue|work-items|work-list|item-gates|standoff-candidates|pr-fields|pr-fields-for|pr-standoff|pr-ci-gate|issue-fields|issue-standoff|queued-items|board-approved-items|board-item-statuses|board-item-card|board-response-field|board-setup-issue|board-collaborator-lookup|board-collaborator-invite|github-response-field|github-response-names|feed-response-field|project-status-field|project-status-conversion|issue-number-by-title [options]",
        "github|priorities"
    )]
    [InlineData(
        "unknown discovery read 'feed': expected priorities, trusted-logins, github-incident, github-gate, work-queue, work-items, work-list, item-gates, standoff-candidates, pr-fields, pr-fields-for, pr-standoff, pr-ci-gate, issue-fields, issue-standoff, queued-items, board-approved-items, board-item-statuses, board-item-card, board-response-field, board-setup-issue, board-collaborator-lookup, board-collaborator-invite, github-response-field, github-response-names, feed-response-field, project-status-field, project-status-conversion or issue-number-by-title",
        "discovery|feed"
    )]
    [InlineData("--url is required", "discovery|priorities")]
    [InlineData("--url is required", "discovery|priorities|--url|")]
    [InlineData("--url needs a value", "discovery|priorities|--url")]
    [InlineData("unknown option '--repo'", "discovery|priorities|--repo|org/repo")]
    [InlineData("unknown option '--user'", "discovery|github-incident|--user|me")]
    [InlineData("--repo is required", "discovery|trusted-logins|--owner|org")]
    [InlineData("--url is required", "discovery|github-incident")]
    [InlineData("--url must be an absolute URL", "discovery|github-incident|--url|summary.json")]
    [InlineData("unknown option '--user'", "discovery|github-gate|--user|me")]
    [InlineData("--url needs a value", "discovery|github-gate|--url")]
    [InlineData("unknown option '--url'", "discovery|work-items|--url|https://feed.example/p")]
    [InlineData("unknown option '--user'", "discovery|work-list|--user|me")]
    [InlineData("--owner needs a value", "discovery|work-list|--owner")]
    [InlineData("unknown option '--owner'", "discovery|item-gates|--owner|o")]
    [InlineData("--skip-repos needs a value", "discovery|item-gates|--skip-repos")]
    [InlineData("--url is required", "discovery|work-queue")]
    [InlineData("--url is required", "discovery|work-queue|--owner|o")]
    [InlineData("--owner needs a value", "discovery|work-queue|--url|https://feed.example/p|--owner")]
    [InlineData("unknown option '--repo'", "discovery|work-queue|--url|https://feed.example/p|--repo|o/r")]
    [InlineData("unknown option '--me'", "discovery|work-queue|--url|https://feed.example/p|--me|bot")]
    [InlineData("--me is required", "discovery|pr-standoff")]
    [InlineData("--me is required", "discovery|pr-standoff|--me|")]
    [InlineData("unknown option '--trusted'", "discovery|pr-standoff|--me|bot|--trusted|[]")]
    [InlineData("--state-file is required", "discovery|pr-ci-gate|--now|5|--timeout-minutes|30")]
    [InlineData("--state-file is required", "discovery|pr-ci-gate|--state-file||--now|5|--timeout-minutes|30")]
    [InlineData("--now must be a whole number of seconds", "discovery|pr-ci-gate|--state-file|f|--timeout-minutes|30")]
    [InlineData("--now must be a whole number of seconds", "discovery|pr-ci-gate|--state-file|f|--now|05")]
    [InlineData("--now must be a whole number of seconds", "discovery|pr-ci-gate|--state-file|f|--now|-5")]
    [InlineData("--now must be a whole number of seconds", "discovery|pr-ci-gate|--state-file|f|--now|1e3")]
    [InlineData(
        "--now must be a whole number of seconds",
        "discovery|pr-ci-gate|--state-file|f|--now|9223372036854775808|--timeout-minutes|30"
    )]
    [InlineData(
        "--timeout-minutes must be a whole number of minutes from 1",
        "discovery|pr-ci-gate|--state-file|f|--now|5"
    )]
    [InlineData(
        "--timeout-minutes must be a whole number of minutes from 1",
        "discovery|pr-ci-gate|--state-file|f|--now|5|--timeout-minutes|0"
    )]
    [InlineData(
        "--timeout-minutes must be a whole number of minutes from 1",
        "discovery|pr-ci-gate|--state-file|f|--now|5|--timeout-minutes|030"
    )]
    [InlineData(
        "--timeout-minutes must be a whole number of minutes from 1",
        "discovery|pr-ci-gate|--state-file|f|--now|5|--timeout-minutes|+3"
    )]
    [InlineData("unknown option '--me'", "discovery|pr-ci-gate|--state-file|f|--now|5|--timeout-minutes|3|--me|bot")]
    [InlineData("--me is required", "discovery|issue-standoff")]
    [InlineData("--me is required", "discovery|issue-standoff|--me|")]
    [InlineData("unknown option '--email'", "discovery|issue-standoff|--me|bot|--email|x")]
    [InlineData("--issue is required", "discovery|standoff-candidates|--trusted|[]")]
    [InlineData("--trusted is required", "discovery|standoff-candidates|--issue|12")]
    [InlineData("--trusted is required", "discovery|standoff-candidates|--issue|12|--trusted|")]
    [InlineData("unknown option '--owner'", "discovery|standoff-candidates|--issue|12|--trusted|[]|--owner|o")]
    [InlineData("unknown option '--repo'", "discovery|pr-fields|--repo|o/r")]
    [InlineData("unknown option '--me'", "discovery|pr-fields|--me|bot")]
    [InlineData("--me is required", "discovery|pr-fields-for")]
    [InlineData("--me is required", "discovery|pr-fields-for|--me|")]
    [InlineData("--me needs a value", "discovery|pr-fields-for|--me")]
    [InlineData("unknown option '--owner'", "discovery|pr-fields-for|--me|bot|--owner|o")]
    [InlineData("unknown option '--owner'", "discovery|issue-fields|--owner|o")]
    [InlineData("--me needs a value", "discovery|issue-fields|--me")]
    [InlineData("--repo is required", "discovery|queued-items")]
    [InlineData("--repo is required", "discovery|queued-items|--repo|")]
    [InlineData("--repo needs a value", "discovery|queued-items|--repo")]
    [InlineData("unknown option '--owner'", "discovery|queued-items|--repo|o/r|--owner|o")]
    public static void AnInvalidCommandIsAUsageError(string expected, string args)
    {
        Assert.Null(DiscoveryCommandParser.Parse(args: args.Split('|'), error: out string error));
        Assert.Equal(expected: expected, actual: error);
    }

    [Theory]
    [InlineData("--attempts", "0", "--attempts must be a whole number from 1")]
    [InlineData("--attempts", "-1", "--attempts must be a whole number from 1")]
    [InlineData("--attempts", "x", "--attempts must be a whole number from 1")]
    [InlineData("--attempts", "", "--attempts must be a whole number from 1")]
    [InlineData("--attempts", "99999999999", "--attempts must be a whole number from 1")]
    [InlineData("--delay-secs", "-2", "--delay-secs must be a whole number")]
    [InlineData("--delay-secs", "1.5", "--delay-secs must be a whole number")]
    public static void AnInvalidRetrySettingIsAUsageError(string option, string value, string expected)
    {
        Assert.Null(
            DiscoveryCommandParser.Parse(
                args: ["discovery", "trusted-logins", "--repo", "org/repo", option, value],
                error: out string error
            )
        );
        Assert.Equal(expected: expected, actual: error);
        Assert.Null(
            DiscoveryCommandParser.Parse(
                args: ["discovery", "priorities", "--url", "https://feed.example", option, value],
                error: out error
            )
        );
        Assert.Equal(expected: expected, actual: error);
    }

    private static DiscoveryCommand? Parse(params string[] args)
    {
        DiscoveryCommand? command = DiscoveryCommandParser.Parse(args: args, error: out string error);
        Assert.Equal(expected: string.Empty, actual: error);

        return command;
    }
}
