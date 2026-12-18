using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Credfeto.Orchestrator.Discovery;

namespace Credfeto.Orchestrator.Commands;

// discovery priorities --url <url> [--user <login>] [--attempts <n>] [--delay-secs <n>]
// discovery trusted-logins --repo <owner/repo> [--owner <login>] [--whitelist <logins>] [--creator <login>]
//     [--apps <logins>] [--attempts <n>] [--delay-secs <n>]
// discovery github-incident --url <url> [--component <name>]... [--serious-impact <impact>]...
//     [--outage-status <status>]...
// discovery github-gate --url <url> [--component <name>]... [--serious-impact <impact>]...
//     [--outage-status <status>]...
// discovery work-queue --url <url> [--user <login>] [--owner <owner>] [--skip-repos <list>] [--attempts <n>]
//     [--delay-secs <n>]
// discovery work-items (the priorities list on stdin)
// discovery work-list [--owner <owner>] (the priorities list on stdin)
// discovery item-gates [--skip-repos <list>] (the priorities list on stdin)
// discovery standoff-candidates --issue <n> --trusted <json> [--me <login>] [--creator <login>] (the open PRs on stdin)
// discovery pr-fields (the pull request on stdin)
// discovery pr-fields-for --me <login> (the pull request on stdin)
// discovery pr-standoff --me <login> [--email <email>] [--creator <login>] [--trusted-users <json>] (the pull request
//     on stdin)
// discovery pr-ci-gate --state-file <path> [--head-sha <oid>] --now <seconds> --timeout-minutes <n> (the pull request
//     on stdin)
// discovery issue-fields [--me <login>] (the Issue on stdin)
// discovery issue-standoff --me <login> (the Issue on stdin)
// discovery queued-items --repo <owner/repo> (the priorities list on stdin)
// discovery board-approved-items --option-id <id> (a page of the Workflow board's items on stdin)
// discovery board-item-statuses (a page of the Workflow board's items on stdin)
// discovery board-item-card --project-id <id> (an Issue's or pull request's project cards on stdin)
// discovery board-response-field --field node-id|added-item-id|status-option-id (gh's response on stdin)
// discovery github-response-field --field allow-auto-merge|auto-merge-armed|issue-texts (gh's response on stdin)
// discovery github-response-names --field label-names (the pull request on stdin)
// discovery feed-response-field --field newest-prerelease-version|newest-stable-version|catalog-entry-url|package-sha512
//     (the NuGet feed's response on stdin)
// discovery project-status-field --field board-shape|converted|has-all-states|id|legacy-id|removed-workflow-id|status|
//     status-id|status-node (a Workflow board's project node, board shape or single-select field on stdin)
// discovery project-status-conversion --field <field> (a GraphQL response, option list, item rows or request values
//     of the Workflow board conversion on stdin; ProjectStatusConversion.FieldNames)
// discovery issue-number-by-title --title <title> (gh issue list's issues on stdin)
// discovery board-setup-issue --title <title> (gh issue list's open issues on stdin)
// discovery board-collaborator-lookup (the trusted logins on stdin)
// discovery board-collaborator-invite --project-id <id> --count <n> (the user-node lookup's response on stdin)
// A single-valued option given more than once takes its last value; a list option given at all replaces its default
public static class DiscoveryCommandParser
{
    public const string Verb = "discovery";

    private const string URL = "--url";
    private const string USER = "--user";
    private const string ATTEMPTS = "--attempts";
    private const string DELAY_SECS = "--delay-secs";
    private const string REPO = "--repo";
    private const string OWNER = "--owner";
    private const string SKIP_REPOS = "--skip-repos";
    private const string WHITELIST = "--whitelist";
    private const string CREATOR = "--creator";
    private const string APPS = "--apps";
    private const string COMPONENT = "--component";
    private const string SERIOUS_IMPACT = "--serious-impact";
    private const string OUTAGE_STATUS = "--outage-status";
    private const string ISSUE = "--issue";
    private const string ME = "--me";
    private const string TRUSTED = "--trusted";
    private const string OPTION_ID = "--option-id";
    private const string PROJECT_ID = "--project-id";
    private const string FIELD = "--field";
    private const string TITLE = "--title";
    private const string COUNT = "--count";
    private const string EMAIL = "--email";
    private const string TRUSTED_USERS = "--trusted-users";
    private const string STATE_FILE = "--state-file";
    private const string HEAD_SHA = "--head-sha";
    private const string NOW = "--now";
    private const string TIMEOUT_MINUTES = "--timeout-minutes";

    // lib/globals' defaults for PRIORITIES_FETCH_RETRY_* and GH_COLLABORATORS_RETRY_*
    private const int DEFAULT_ATTEMPTS = 3;
    private const int DEFAULT_DELAY_SECS = 2;

    private const string READS =
        "priorities, trusted-logins, github-incident, github-gate, work-queue, work-items, work-list, item-gates, standoff-candidates, pr-fields, pr-fields-for, pr-standoff, pr-ci-gate, issue-fields, issue-standoff, queued-items, board-approved-items, board-item-statuses, board-item-card, board-response-field, "
        + "board-setup-issue, board-collaborator-lookup, board-collaborator-invite, github-response-field, "
        + "github-response-names, feed-response-field, project-status-field, project-status-conversion or "
        + "issue-number-by-title";

    // Every read name Parse accepts; the tool's --capabilities lists them (Names)
    private static readonly IReadOnlyDictionary<string, DiscoveryRead> ByName = new Dictionary<string, DiscoveryRead>(
        StringComparer.Ordinal
    )
    {
        ["priorities"] = DiscoveryRead.PRIORITIES,
        ["trusted-logins"] = DiscoveryRead.TRUSTED_LOGINS,
        ["github-incident"] = DiscoveryRead.GITHUB_INCIDENT,
        ["github-gate"] = DiscoveryRead.GITHUB_GATE,
        ["work-queue"] = DiscoveryRead.WORK_QUEUE,
        ["work-items"] = DiscoveryRead.WORK_ITEMS,
        ["work-list"] = DiscoveryRead.WORK_LIST,
        ["item-gates"] = DiscoveryRead.ITEM_GATES,
        ["standoff-candidates"] = DiscoveryRead.STANDOFF_CANDIDATES,
        ["pr-fields"] = DiscoveryRead.PR_FIELDS,
        ["pr-fields-for"] = DiscoveryRead.PR_FIELDS_FOR,
        ["pr-standoff"] = DiscoveryRead.PR_STANDOFF,
        ["pr-ci-gate"] = DiscoveryRead.PR_CI_GATE,
        ["issue-fields"] = DiscoveryRead.ISSUE_FIELDS,
        ["issue-standoff"] = DiscoveryRead.ISSUE_STANDOFF,
        ["queued-items"] = DiscoveryRead.QUEUED_ITEMS,
        ["board-approved-items"] = DiscoveryRead.BOARD_APPROVED_ITEMS,
        ["board-item-statuses"] = DiscoveryRead.BOARD_ITEM_STATUSES,
        ["board-item-card"] = DiscoveryRead.BOARD_ITEM_CARD,
        ["board-response-field"] = DiscoveryRead.BOARD_RESPONSE_FIELD,
        ["board-setup-issue"] = DiscoveryRead.BOARD_SETUP_ISSUE,
        ["github-response-field"] = DiscoveryRead.GITHUB_RESPONSE_FIELD,
        ["github-response-names"] = DiscoveryRead.GITHUB_RESPONSE_NAMES,
        ["feed-response-field"] = DiscoveryRead.FEED_RESPONSE_FIELD,
        ["project-status-field"] = DiscoveryRead.PROJECT_STATUS_FIELD,
        ["project-status-conversion"] = DiscoveryRead.PROJECT_STATUS_CONVERSION,
        ["issue-number-by-title"] = DiscoveryRead.ISSUE_NUMBER_BY_TITLE,
        ["board-collaborator-lookup"] = DiscoveryRead.BOARD_COLLABORATOR_LOOKUP,
        ["board-collaborator-invite"] = DiscoveryRead.BOARD_COLLABORATOR_INVITE,
    };

    public static IReadOnlyList<string> Names { get; } = [.. ByName.Keys.Order(StringComparer.Ordinal)];

    public static DiscoveryCommand? Parse(IReadOnlyList<string> args, out string error)
    {
        if (args.Count < 2 || !StringComparer.Ordinal.Equals(x: args[0], y: Verb))
        {
            error =
                "expected: discovery priorities|trusted-logins|github-incident|github-gate|work-queue|work-items|work-list|item-gates|standoff-candidates|pr-fields|pr-fields-for|pr-standoff|pr-ci-gate|issue-fields|issue-standoff|queued-items|board-approved-items|board-item-statuses|board-item-card|board-response-field"
                + "|board-setup-issue|board-collaborator-lookup|board-collaborator-invite|github-response-field"
                + "|github-response-names|feed-response-field|project-status-field|project-status-conversion"
                + "|issue-number-by-title [options]";

            return null;
        }

        DiscoveryRead? read = ParseRead(args[1]);

        if (read is null)
        {
            error = $"unknown discovery read '{args[1]}': expected {READS}";

            return null;
        }

        Dictionary<string, List<string>>? options = ParseOptions(
            args: args,
            allowed: AllowedOptions(read.Value),
            error: out error
        );

        if (options is null)
        {
            return null;
        }

        return Command(read: read.Value, options: options, error: out error);
    }

    // The read's command from its options, or null with the reason
    private static DiscoveryCommand? Command(
        DiscoveryRead read,
        Dictionary<string, List<string>> options,
        out string error
    )
    {
        error = string.Empty;

        return read switch
        {
            DiscoveryRead.PRIORITIES or DiscoveryRead.WORK_QUEUE => Feed(
                read: read,
                options: options,
                error: out error
            ),
            DiscoveryRead.TRUSTED_LOGINS => TrustedLogins(options: options, error: out error),
            DiscoveryRead.WORK_ITEMS => WorkItems,
            DiscoveryRead.WORK_LIST => WorkList(options),
            DiscoveryRead.ITEM_GATES => ItemGates(options),
            DiscoveryRead.STANDOFF_CANDIDATES => StandOffCandidates(options: options, error: out error),
            DiscoveryRead.PR_FIELDS => PrFields,
            DiscoveryRead.PR_FIELDS_FOR => PrFieldsFor(options: options, error: out error),
            DiscoveryRead.PR_STANDOFF => PrStandOff(options: options, error: out error),
            DiscoveryRead.PR_CI_GATE => PrCiGate(options: options, error: out error),
            DiscoveryRead.ISSUE_FIELDS => IssueFields(options),
            DiscoveryRead.ISSUE_STANDOFF => IssueStandOff(options: options, error: out error),
            DiscoveryRead.QUEUED_ITEMS => QueuedItems(options: options, error: out error),
            DiscoveryRead.BOARD_APPROVED_ITEMS
            or DiscoveryRead.BOARD_ITEM_STATUSES
            or DiscoveryRead.BOARD_ITEM_CARD
            or DiscoveryRead.BOARD_RESPONSE_FIELD
            or DiscoveryRead.BOARD_SETUP_ISSUE
            or DiscoveryRead.BOARD_COLLABORATOR_LOOKUP
            or DiscoveryRead.BOARD_COLLABORATOR_INVITE
            or DiscoveryRead.GITHUB_RESPONSE_FIELD
            or DiscoveryRead.GITHUB_RESPONSE_NAMES
            or DiscoveryRead.FEED_RESPONSE_FIELD
            or DiscoveryRead.PROJECT_STATUS_FIELD
            or DiscoveryRead.PROJECT_STATUS_CONVERSION
            or DiscoveryRead.ISSUE_NUMBER_BY_TITLE => Board(read: read, options: options, error: out error),
            DiscoveryRead.GITHUB_GATE => GitHubGate(options),
            _ => GitHubIncident(options: options, error: out error),
        };
    }

    // The Workflow board reads: each reads a GitHub response on stdin
    private static DiscoveryCommand? Board(
        DiscoveryRead read,
        Dictionary<string, List<string>> options,
        out string error
    )
    {
        error = string.Empty;

        return read switch
        {
            DiscoveryRead.BOARD_APPROVED_ITEMS => BoardRead(
                options: options,
                read: read,
                option: OPTION_ID,
                error: out error
            ),
            DiscoveryRead.BOARD_ITEM_CARD => BoardRead(
                options: options,
                read: read,
                option: PROJECT_ID,
                error: out error
            ),
            DiscoveryRead.BOARD_RESPONSE_FIELD => BoardResponseField(options: options, error: out error),
            DiscoveryRead.BOARD_SETUP_ISSUE => BoardRead(options: options, read: read, option: TITLE, error: out error),
            DiscoveryRead.BOARD_COLLABORATOR_LOOKUP => BoardCollaboratorLookup,
            DiscoveryRead.BOARD_COLLABORATOR_INVITE => BoardCollaboratorInvite(options: options, error: out error),
            DiscoveryRead.GITHUB_RESPONSE_FIELD => GitHubResponseField(options: options, error: out error),
            DiscoveryRead.GITHUB_RESPONSE_NAMES => GitHubResponseNames(options: options, error: out error),
            DiscoveryRead.FEED_RESPONSE_FIELD => FeedResponseField(options: options, error: out error),
            DiscoveryRead.PROJECT_STATUS_FIELD => ProjectStatusField(options: options, error: out error),
            DiscoveryRead.PROJECT_STATUS_CONVERSION => ProjectStatusConversionRead(options: options, error: out error),
            DiscoveryRead.ISSUE_NUMBER_BY_TITLE => BoardRead(
                options: options,
                read: read,
                option: TITLE,
                error: out error
            ),
            _ => BoardItemStatuses,
        };
    }

    private static DiscoveryRead? ParseRead(string read)
    {
        return ByName.TryGetValue(key: read, value: out DiscoveryRead value) ? value : null;
    }

    private static IReadOnlyList<string> AllowedOptions(DiscoveryRead read)
    {
        return read switch
        {
            DiscoveryRead.PRIORITIES => [URL, USER, ATTEMPTS, DELAY_SECS],
            DiscoveryRead.WORK_QUEUE => [URL, USER, OWNER, SKIP_REPOS, ATTEMPTS, DELAY_SECS],
            DiscoveryRead.TRUSTED_LOGINS => [REPO, OWNER, WHITELIST, CREATOR, APPS, ATTEMPTS, DELAY_SECS],
            DiscoveryRead.WORK_ITEMS => [],
            DiscoveryRead.WORK_LIST => [OWNER],
            DiscoveryRead.ITEM_GATES => [SKIP_REPOS],
            DiscoveryRead.STANDOFF_CANDIDATES => [ISSUE, ME, CREATOR, TRUSTED],
            DiscoveryRead.PR_FIELDS => [],
            DiscoveryRead.PR_FIELDS_FOR => [ME],
            DiscoveryRead.PR_STANDOFF => [ME, EMAIL, CREATOR, TRUSTED_USERS],
            DiscoveryRead.PR_CI_GATE => [STATE_FILE, HEAD_SHA, NOW, TIMEOUT_MINUTES],
            DiscoveryRead.ISSUE_FIELDS => [ME],
            DiscoveryRead.ISSUE_STANDOFF => [ME],
            DiscoveryRead.QUEUED_ITEMS => [REPO],
            DiscoveryRead.BOARD_APPROVED_ITEMS => [OPTION_ID],
            DiscoveryRead.BOARD_ITEM_STATUSES => [],
            DiscoveryRead.BOARD_ITEM_CARD => [PROJECT_ID],
            DiscoveryRead.BOARD_RESPONSE_FIELD => [FIELD],
            DiscoveryRead.BOARD_SETUP_ISSUE => [TITLE],
            DiscoveryRead.BOARD_COLLABORATOR_LOOKUP => [],
            DiscoveryRead.BOARD_COLLABORATOR_INVITE => [PROJECT_ID, COUNT],
            DiscoveryRead.GITHUB_RESPONSE_FIELD => [FIELD],
            DiscoveryRead.GITHUB_RESPONSE_NAMES => [FIELD],
            DiscoveryRead.FEED_RESPONSE_FIELD => [FIELD],
            DiscoveryRead.PROJECT_STATUS_FIELD => [FIELD],
            DiscoveryRead.PROJECT_STATUS_CONVERSION => [FIELD],
            DiscoveryRead.ISSUE_NUMBER_BY_TITLE => [TITLE],
            _ => [URL, COMPONENT, SERIOUS_IMPACT, OUTAGE_STATUS],
        };
    }

    private static Dictionary<string, List<string>>? ParseOptions(
        IReadOnlyList<string> args,
        IReadOnlyList<string> allowed,
        out string error
    )
    {
        Dictionary<string, List<string>> options = [with(StringComparer.Ordinal)];

        for (int index = 2; index < args.Count; index += 2)
        {
            string option = args[index];

            if (index + 1 >= args.Count)
            {
                error = $"{option} needs a value";

                return null;
            }

            if (!allowed.Contains(value: option, comparer: StringComparer.Ordinal))
            {
                error = $"unknown option '{option}'";

                return null;
            }

            if (!options.TryGetValue(key: option, value: out List<string>? values))
            {
                values = [];
                options.Add(key: option, value: values);
            }

            values.Add(args[index + 1]);
        }

        error = string.Empty;

        return options;
    }

    // The priorities feed, or main's whole work list read from it (work-queue): the feed's options, and work-queue's
    // owner (an empty or missing one keeps every item) and ORCHESTRATOR_SKIP_REPOS (empty when missing)
    private static DiscoveryCommand? Feed(
        DiscoveryRead read,
        Dictionary<string, List<string>> options,
        out string error
    )
    {
        DiscoveryCommand? feed = Priorities(options: options, error: out error);

        if (feed is null || read != DiscoveryRead.WORK_QUEUE)
        {
            return feed;
        }

        string owner = Optional(options: options, option: OWNER);

        return feed with
        {
            Read = DiscoveryRead.WORK_QUEUE,
            Owner = owner.Length == 0 ? null : owner,
            SkipRepos = Optional(options: options, option: SKIP_REPOS),
        };
    }

    private static DiscoveryCommand? Priorities(Dictionary<string, List<string>> options, out string error)
    {
        string? url = Required(options: options, option: URL, error: out error);

        if (url is null)
        {
            return null;
        }

        RetryPolicy? retry = Retry(options: options, error: out error);
        string user = Optional(options: options, option: USER);
        string? login = user.Length == 0 ? null : user;

        return retry is null
            ? null
            : new(
                Read: DiscoveryRead.PRIORITIES,
                Endpoint: url,
                User: login,
                Retry: retry,
                TrustedLogins: null,
                Rules: GitHubHealthRules.Default
            );
    }

    // The list comes on stdin; there are no options
    private static DiscoveryCommand WorkItems { get; } =
        new(
            Read: DiscoveryRead.WORK_ITEMS,
            Endpoint: string.Empty,
            User: null,
            Retry: new(Attempts: DEFAULT_ATTEMPTS, Delay: TimeSpan.FromSeconds(DEFAULT_DELAY_SECS)),
            TrustedLogins: null,
            Rules: GitHubHealthRules.Default
        );

    // The pull request comes on stdin; there are no options
    private static DiscoveryCommand PrFields { get; } = WorkItems with { Read = DiscoveryRead.PR_FIELDS };

    // The pull request comes on stdin; --me is the login the assignee answer is for (User). The shell asks this read
    // only with a login it has resolved, and never asks a tool whose --capabilities leaves it out, where --me on
    // pr-fields would be a usage error
    private static DiscoveryCommand? PrFieldsFor(Dictionary<string, List<string>> options, out string error)
    {
        string? me = Required(options: options, option: ME, error: out error);

        return me is null ? null : WorkItems with { Read = DiscoveryRead.PR_FIELDS_FOR, User = me };
    }

    // The pull request comes on stdin; --me is required, --email and --creator are empty when missing, and a missing
    // --trusted-users is null (trusted_users_from failed, so no trusted user counts), which an empty one is not
    private static DiscoveryCommand? PrStandOff(Dictionary<string, List<string>> options, out string error)
    {
        string? me = Required(options: options, option: ME, error: out error);

        if (me is null)
        {
            return null;
        }

        string? trustedUsers = options.TryGetValue(key: TRUSTED_USERS, value: out List<string>? trusted)
            ? trusted[^1]
            : null;

        return WorkItems with
        {
            Read = DiscoveryRead.PR_STANDOFF,
            PrStandOff = new(
                Me: me,
                Email: Optional(options: options, option: EMAIL),
                Creator: Optional(options: options, option: CREATOR),
                TrustedUsers: trustedUsers
            ),
        };
    }

    // The pull request comes on stdin; --state-file, --now and --timeout-minutes are required, --head-sha is empty when
    // missing (the shell leaves it out when pr_field head-sha gave nothing)
    private static DiscoveryCommand? PrCiGate(Dictionary<string, List<string>> options, out string error)
    {
        string? stateFile = Required(options: options, option: STATE_FILE, error: out error);

        if (stateFile is null)
        {
            return null;
        }

        long? now = Seconds(options: options, option: NOW, error: out error);

        if (now is null)
        {
            return null;
        }

        long? timeout = Minutes(options: options, option: TIMEOUT_MINUTES, error: out error);

        if (timeout is null)
        {
            return null;
        }

        return WorkItems with
        {
            Read = DiscoveryRead.PR_CI_GATE,
            PrCiGate = new(
                StateFile: stateFile,
                HeadSha: Optional(options: options, option: HEAD_SHA),
                Now: now.Value,
                TimeoutMinutes: timeout.Value
            ),
        };
    }

    // A required time in seconds since the epoch, as date +%s prints it: 0, or ASCII digits with no leading 0 that fit
    // a signed 64-bit integer
    private static long? Seconds(Dictionary<string, List<string>> options, string option, out string error)
    {
        string value = Optional(options: options, option: option);

        if (
            value.Length != 0
            && (value.Length == 1 || value[0] != '0')
            && value.All(char.IsAsciiDigit)
            && long.TryParse(
                s: value,
                style: NumberStyles.None,
                provider: CultureInfo.InvariantCulture,
                result: out long seconds
            )
        )
        {
            error = string.Empty;

            return seconds;
        }

        error = $"{option} must be a whole number of seconds";

        return null;
    }

    // A required number of minutes as lib/globals lets CI_CHECK_TIMEOUT_MINUTES be (ASCII digits, the first not 0); one
    // too large for a signed 64-bit integer is the largest, which no elapsed time reaches
    private static long? Minutes(Dictionary<string, List<string>> options, string option, out string error)
    {
        string value = Optional(options: options, option: option);

        if (value.Length == 0 || value[0] == '0' || !value.All(char.IsAsciiDigit))
        {
            error = $"{option} must be a whole number of minutes from 1";

            return null;
        }

        error = string.Empty;

        return long.TryParse(
            s: value,
            style: NumberStyles.None,
            provider: CultureInfo.InvariantCulture,
            result: out long minutes
        )
            ? minutes
            : long.MaxValue;
    }

    // The Issue comes on stdin; --me is the login the assignee answer is for (User), with no answer when it is missing.
    // An empty --me is still a login: the shell only passes one it has resolved
    private static DiscoveryCommand IssueFields(Dictionary<string, List<string>> options)
    {
        return WorkItems with
        {
            Read = DiscoveryRead.ISSUE_FIELDS,
            User = options.TryGetValue(key: ME, value: out List<string>? values) ? values[^1] : null,
        };
    }

    // The Issue comes on stdin; --me, required, is the bot's login the stand-off is decided for (User): the shell only
    // asks once it has resolved one
    private static DiscoveryCommand? IssueStandOff(Dictionary<string, List<string>> options, out string error)
    {
        string? me = Required(options: options, option: ME, error: out error);

        return me is null ? null : WorkItems with { Read = DiscoveryRead.ISSUE_STANDOFF, User = me };
    }

    // The page of the board's items comes on stdin; there are no options
    private static DiscoveryCommand BoardItemStatuses { get; } =
        WorkItems with
        {
            Read = DiscoveryRead.BOARD_ITEM_STATUSES,
        };

    // The board response comes on stdin; option, required, is the Approved option id (board-approved-items) or the
    // board's project id (board-item-card), kept as BoardId
    private static DiscoveryCommand? BoardRead(
        Dictionary<string, List<string>> options,
        DiscoveryRead read,
        string option,
        out string error
    )
    {
        string? id = Required(options: options, option: option, error: out error);

        return id is null ? null : WorkItems with { Read = read, BoardId = id };
    }

    // gh's response comes on stdin; --field, required, names the gh --jq read it replaces (GitHubResponses.FieldNames)
    private static DiscoveryCommand? GitHubResponseField(Dictionary<string, List<string>> options, out string error)
    {
        string? field = Required(options: options, option: FIELD, error: out error);

        if (field is null)
        {
            return null;
        }

        if (!GitHubResponses.IsField(field))
        {
            string fields = string.Join(separator: ", ", values: GitHubResponses.FieldNames);
            error = $"unknown {FIELD} '{field}': expected {fields}";

            return null;
        }

        return WorkItems with
        {
            Read = DiscoveryRead.GITHUB_RESPONSE_FIELD,
            BoardId = field,
        };
    }

    // The pull request comes on stdin; --field, required, names the list it reads
    // (GitHubResponses.NameListNames)
    private static DiscoveryCommand? GitHubResponseNames(Dictionary<string, List<string>> options, out string error)
    {
        string? field = Required(options: options, option: FIELD, error: out error);

        if (field is null)
        {
            return null;
        }

        if (!GitHubResponses.IsNameList(field))
        {
            string fields = string.Join(separator: ", ", values: GitHubResponses.NameListNames);
            error = $"unknown {FIELD} '{field}': expected {fields}";

            return null;
        }

        return WorkItems with
        {
            Read = DiscoveryRead.GITHUB_RESPONSE_NAMES,
            BoardId = field,
        };
    }

    // The NuGet feed's response comes on stdin; --field, required, names the self-install's jq read it replaces
    // (FeedResponses.FieldNames)
    private static DiscoveryCommand? FeedResponseField(Dictionary<string, List<string>> options, out string error)
    {
        string? field = Required(options: options, option: FIELD, error: out error);

        if (field is null)
        {
            return null;
        }

        if (!FeedResponses.IsField(field))
        {
            string fields = string.Join(separator: ", ", values: FeedResponses.FieldNames);
            error = $"unknown {FIELD} '{field}': expected {fields}";

            return null;
        }

        return WorkItems with
        {
            Read = DiscoveryRead.FEED_RESPONSE_FIELD,
            BoardId = field,
        };
    }

    // The board JSON comes on stdin; --field, required, names lib/project-status's jq read it replaces
    // (ProjectStatusFields.FieldNames)
    private static DiscoveryCommand? ProjectStatusField(Dictionary<string, List<string>> options, out string error)
    {
        string? field = Required(options: options, option: FIELD, error: out error);

        if (field is null)
        {
            return null;
        }

        if (!ProjectStatusFields.IsField(field))
        {
            string fields = string.Join(separator: ", ", values: ProjectStatusFields.FieldNames);
            error = $"unknown {FIELD} '{field}': expected {fields}";

            return null;
        }

        return WorkItems with
        {
            Read = DiscoveryRead.PROJECT_STATUS_FIELD,
            BoardId = field,
        };
    }

    // The conversion's input comes on stdin; --field, required, names lib/project-status's jq read it replaces
    // (ProjectStatusConversion.FieldNames)
    private static DiscoveryCommand? ProjectStatusConversionRead(
        Dictionary<string, List<string>> options,
        out string error
    )
    {
        string? field = Required(options: options, option: FIELD, error: out error);

        if (field is null)
        {
            return null;
        }

        if (!ProjectStatusConversion.IsField(field))
        {
            string fields = string.Join(separator: ", ", values: ProjectStatusConversion.FieldNames);
            error = $"unknown {FIELD} '{field}': expected {fields}";

            return null;
        }

        return WorkItems with
        {
            Read = DiscoveryRead.PROJECT_STATUS_CONVERSION,
            BoardId = field,
        };
    }

    // gh's response comes on stdin; --field, required, names the gh --jq read it replaces (BoardWrites.FieldNames)
    private static DiscoveryCommand? BoardResponseField(Dictionary<string, List<string>> options, out string error)
    {
        string? field = Required(options: options, option: FIELD, error: out error);

        if (field is null)
        {
            return null;
        }

        if (!BoardWrites.IsField(field))
        {
            string fields = string.Join(separator: ", ", values: BoardWrites.FieldNames);
            error = $"unknown {FIELD} '{field}': expected {fields}";

            return null;
        }

        return WorkItems with
        {
            Read = DiscoveryRead.BOARD_RESPONSE_FIELD,
            BoardId = field,
        };
    }

    // The trusted logins come on stdin; there are no options
    private static DiscoveryCommand BoardCollaboratorLookup { get; } =
        WorkItems with
        {
            Read = DiscoveryRead.BOARD_COLLABORATOR_LOOKUP,
        };

    // The user-node lookup's response comes on stdin; --project-id (BoardId) and --count (BoardCount, the number of
    // logins the lookup asked for, from 1) are required. An empty project id is taken, and refused with the response
    // (exit 3), as the shell may hold one
    private static DiscoveryCommand? BoardCollaboratorInvite(Dictionary<string, List<string>> options, out string error)
    {
        string? missing = Array.Find(array: [PROJECT_ID, COUNT], match: option => !options.ContainsKey(option));

        if (missing is not null)
        {
            error = $"{missing} is required";

            return null;
        }

        string projectId = Optional(options: options, option: PROJECT_ID);

        int? count = Number(options: options, option: COUNT, fallback: 0, minimum: 1, error: out error);

        return count is null
            ? null
            : WorkItems with
            {
                Read = DiscoveryRead.BOARD_COLLABORATOR_INVITE,
                BoardId = projectId,
                BoardCount = count.Value,
            };
    }

    // The list comes on stdin; --repo, required, is the repository whose items it prints (Repository)
    private static DiscoveryCommand? QueuedItems(Dictionary<string, List<string>> options, out string error)
    {
        string? repository = Required(options: options, option: REPO, error: out error);

        return repository is null
            ? null
            : WorkItems with
            {
                Read = DiscoveryRead.QUEUED_ITEMS,
                Repository = repository,
            };
    }

    // The list comes on stdin; --owner keeps only that owner's repositories, and an empty or missing one keeps them all
    private static DiscoveryCommand WorkList(Dictionary<string, List<string>> options)
    {
        string owner = Optional(options: options, option: OWNER);

        return WorkItems with
        {
            Read = DiscoveryRead.WORK_LIST,
            Owner = owner.Length == 0 ? null : owner,
        };
    }

    // The list comes on stdin; --skip-repos is ORCHESTRATOR_SKIP_REPOS as the shell holds it, empty when missing
    private static DiscoveryCommand ItemGates(Dictionary<string, List<string>> options)
    {
        return WorkItems with
        {
            Read = DiscoveryRead.ITEM_GATES,
            SkipRepos = Optional(options: options, option: SKIP_REPOS),
        };
    }

    // The open PRs come on stdin; --issue and --trusted are required, --me and --creator are empty when missing
    private static DiscoveryCommand? StandOffCandidates(Dictionary<string, List<string>> options, out string error)
    {
        string? issue = Required(options: options, option: ISSUE, error: out error);

        if (issue is null)
        {
            return null;
        }

        string? trusted = Required(options: options, option: TRUSTED, error: out error);

        return trusted is null
            ? null
            : WorkItems with
            {
                Read = DiscoveryRead.STANDOFF_CANDIDATES,
                StandOff = new(
                    Issue: issue,
                    Me: Optional(options: options, option: ME),
                    Creator: Optional(options: options, option: CREATOR),
                    Trusted: trusted
                ),
            };
    }

    private static DiscoveryCommand? TrustedLogins(Dictionary<string, List<string>> options, out string error)
    {
        string? repository = Required(options: options, option: REPO, error: out error);

        if (repository is null)
        {
            return null;
        }

        RetryPolicy? retry = Retry(options: options, error: out error);

        return retry is null
            ? null
            : new(
                Read: DiscoveryRead.TRUSTED_LOGINS,
                Endpoint: string.Empty,
                User: null,
                Retry: retry,
                TrustedLogins: new(
                    Repository: repository,
                    Owner: Optional(options: options, option: OWNER),
                    Whitelist: Optional(options: options, option: WHITELIST),
                    Creator: Optional(options: options, option: CREATOR),
                    Apps: Optional(options: options, option: APPS)
                ),
                Rules: GitHubHealthRules.Default
            );
    }

    private static DiscoveryCommand? GitHubIncident(Dictionary<string, List<string>> options, out string error)
    {
        string? url = Required(options: options, option: URL, error: out error);

        if (url is null)
        {
            return null;
        }

        if (!Uri.TryCreate(uriString: url, uriKind: UriKind.Absolute, result: out _))
        {
            error = $"{URL} must be an absolute URL";

            return null;
        }

        return HealthRead(read: DiscoveryRead.GITHUB_INCIDENT, url: url, options: options);
    }

    // The gate decides what main does with the status, so a URL it cannot read (empty, or not absolute) is not a usage
    // error but a status that could not be read, as github_incident_open's return 2 made it in main; the runner answers
    // for it
    private static DiscoveryCommand GitHubGate(Dictionary<string, List<string>> options)
    {
        return HealthRead(
            read: DiscoveryRead.GITHUB_GATE,
            url: Optional(options: options, option: URL),
            options: options
        );
    }

    private static DiscoveryCommand HealthRead(DiscoveryRead read, string url, Dictionary<string, List<string>> options)
    {
        GitHubHealthRules rules = new(
            Components: List(options: options, option: COMPONENT, fallback: GitHubHealthRules.Default.Components),
            SeriousImpacts: List(
                options: options,
                option: SERIOUS_IMPACT,
                fallback: GitHubHealthRules.Default.SeriousImpacts
            ),
            OutageStatuses: List(
                options: options,
                option: OUTAGE_STATUS,
                fallback: GitHubHealthRules.Default.OutageStatuses
            )
        );

        return new(
            Read: read,
            Endpoint: url,
            User: null,
            Retry: new(Attempts: DEFAULT_ATTEMPTS, Delay: TimeSpan.FromSeconds(DEFAULT_DELAY_SECS)),
            TrustedLogins: null,
            Rules: rules
        );
    }

    // lib/globals accepts a positive whole number of attempts and a whole number of seconds; anything else is refused
    // here rather than replaced with the default, since the shell passes only values it has already checked
    private static RetryPolicy? Retry(Dictionary<string, List<string>> options, out string error)
    {
        int? attempts = Number(
            options: options,
            option: ATTEMPTS,
            fallback: DEFAULT_ATTEMPTS,
            minimum: 1,
            error: out error
        );

        if (attempts is null)
        {
            return null;
        }

        int? delay = Number(
            options: options,
            option: DELAY_SECS,
            fallback: DEFAULT_DELAY_SECS,
            minimum: 0,
            error: out error
        );

        return delay is null ? null : new(Attempts: attempts.Value, Delay: TimeSpan.FromSeconds(delay.Value));
    }

    private static int? Number(
        Dictionary<string, List<string>> options,
        string option,
        int fallback,
        int minimum,
        out string error
    )
    {
        error = string.Empty;

        if (!options.TryGetValue(key: option, value: out List<string>? values))
        {
            return fallback;
        }

        string value = values[^1];

        if (
            value.Length != 0
            && value.All(char.IsAsciiDigit)
            && int.TryParse(
                s: value,
                style: NumberStyles.None,
                provider: CultureInfo.InvariantCulture,
                result: out int number
            )
            && number >= minimum
        )
        {
            return number;
        }

        error = minimum == 0 ? $"{option} must be a whole number" : $"{option} must be a whole number from {minimum}";

        return null;
    }

    private static IReadOnlyList<string> List(
        Dictionary<string, List<string>> options,
        string option,
        IReadOnlyList<string> fallback
    )
    {
        return options.TryGetValue(key: option, value: out List<string>? values) ? values : fallback;
    }

    private static string Optional(Dictionary<string, List<string>> options, string option)
    {
        return options.TryGetValue(key: option, value: out List<string>? values) ? values[^1] : string.Empty;
    }

    private static string? Required(Dictionary<string, List<string>> options, string option, out string error)
    {
        string value = Optional(options: options, option: option);

        if (value.Length == 0)
        {
            error = $"{option} is required";

            return null;
        }

        error = string.Empty;

        return value;
    }
}
