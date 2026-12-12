using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

namespace Credfeto.Orchestrator.State;

// state <query> --<option> <value> ...: every option the query needs and any of its optional ones, each once, in any
// order; a value may be empty, as the lib/state function's argument may be
public static class StateCommandParser
{
    public const string Verb = "state";

    public const string PullRequest = "PullRequest";
    public const string Issue = "Issue";

    public const string SessionDirectory = "session-dir";
    public const string StateDirectory = "state-dir";
    public const string Owner = "owner";
    public const string ItemType = "type";
    public const string ItemId = "id";
    public const string Kind = "kind";
    public const string Key = "key";
    public const string Sha = "sha";
    public const string MinSamples = "min-samples";
    public const string File = "file";
    public const string Count = "count";
    public const string Total = "total";
    public const string Idle = "idle";
    public const string Reset = "reset";
    public const string Status = "status";
    public const string Duration = "duration";
    public const string HistorySize = "history-size";
    public const string Day = "day";
    public const string Time = "time";
    public const string Repository = "repo";
    public const string Denials = "denials";
    public const string Stalled = "stalled";
    public const string Quit = "quit";
    public const string Commands = "commands";
    public const string Image = "image";
    public const string Head = "head";
    public const string Today = "today";
    public const string RetentionDays = "retention-days";
    public const string ItemDirectory = "dir";
    public const string IssueDirectory = "issue-dir";
    public const string PullRequestDirectory = "pr-dir";
    public const string Activity = "activity";
    public const string CacheVersion = "cache-version";
    public const string Ttl = "ttl";
    public const string Now = "now";
    public const string ProjectId = "project-id";
    public const string StatusFieldId = "status-field-id";
    public const string CachedAt = "cached-at";
    public const string Ctype = "ctype";
    public const string Collate = "collate";

    private const string OPTION_PREFIX = "--";

    // The markers lib/state tests with [ -f ]: <type>_<id>.<kind>
    private static readonly string[] MarkerKinds =
    [
        "plan-block",
        "blocked-replan",
        "background-stall",
        "runaway-blocked",
    ];

    // The markers lib/state touches: <type>_<id>.<kind>
    private static readonly string[] MarkKinds =
    [
        "runaway-blocked",
        "env-unblock-cap-notified",
        "plan-block",
        "blocked-replan",
        "background-stall",
    ];

    // The item state files lib/state removes with rm -f: <type>_<id>.<kind>
    private static readonly string[] ClearKinds =
    [
        "infra-failures",
        "preflight-failure",
        "runaway-blocked",
        "env-unblocks",
        "env-unblock-cap-notified",
        "plan-block",
        "blocked-replan",
        "background-stall",
        "last-diagnostic",
        "blocked",
        "closed-takeover-checked",
        "closed-pr-tagged",
    ];

    // The caller's effective LC_CTYPE and LC_COLLATE, which the counter and rate-limit reads' [[ =~ ^[0-9]+$ ]]
    // depends on, and the precheck read's read -r (LC_CTYPE only)
    private static readonly string[] TextLocaleOptions = [Ctype, Collate];

    private static readonly IReadOnlyDictionary<string, Definition> Queries = new Dictionary<string, Definition>(
        StringComparer.Ordinal
    )
    {
        ["infra-failures"] = new(StateQuery.INFRA_FAILURES, [SessionDirectory, ItemType, ItemId], TextLocaleOptions),
        ["invocations"] = new(StateQuery.INVOCATIONS, [SessionDirectory, ItemType, ItemId], TextLocaleOptions),
        ["env-unblock-attempts"] = new(StateQuery.ENV_UNBLOCK_ATTEMPTS, [SessionDirectory, ItemId], TextLocaleOptions),
        ["marker"] = new(StateQuery.MARKER, [SessionDirectory, ItemType, ItemId, Kind]),
        ["last-diagnostic"] = new(StateQuery.LAST_DIAGNOSTIC, [SessionDirectory, ItemType, ItemId]),
        ["precheck-result"] = new(StateQuery.PRECHECK_RESULT, [SessionDirectory, Key, Sha], TextLocaleOptions),
        ["pull-duration-baseline"] = new(StateQuery.PULL_DURATION_BASELINE, [StateDirectory, Owner, MinSamples]),
        ["rate-limit"] = new(StateQuery.RATE_LIMIT, [StateDirectory, Owner], TextLocaleOptions),
        ["session-denials-summary"] = new(StateQuery.SESSION_DENIALS_SUMMARY, [File]),
        ["save-infra-failures"] = new(StateQuery.SAVE_INFRA_FAILURES, [SessionDirectory, ItemType, ItemId, Count]),
        ["save-invocations"] = new(StateQuery.SAVE_INVOCATIONS, [SessionDirectory, ItemType, ItemId, Total, Idle]),
        ["save-env-unblock-attempts"] = new(StateQuery.SAVE_ENV_UNBLOCK_ATTEMPTS, [SessionDirectory, ItemId, Total]),
        ["save-rate-limit"] = new(StateQuery.SAVE_RATE_LIMIT, [StateDirectory, Owner, Reset]),
        ["save-precheck-result"] = new(StateQuery.SAVE_PRECHECK_RESULT, [SessionDirectory, Key, Sha, Status]),
        ["save-last-diagnostic"] = new(StateQuery.SAVE_LAST_DIAGNOSTIC, [SessionDirectory, ItemType, ItemId]),
        ["mark"] = new(StateQuery.MARK, [SessionDirectory, ItemType, ItemId, Kind]),
        ["clear"] = new(StateQuery.CLEAR, [SessionDirectory, ItemType, ItemId, Kind]),
        ["clear-rate-limit"] = new(StateQuery.CLEAR_RATE_LIMIT, [StateDirectory, Owner]),
        ["record-pull-duration"] = new(StateQuery.RECORD_PULL_DURATION, [StateDirectory, Owner, Duration, HistorySize]),
        ["append-session-denials"] = new(
            StateQuery.APPEND_SESSION_DENIALS,
            [StateDirectory, Owner, Day, Time, Repository, ItemType, ItemId, Denials, Stalled, Quit, Commands]
        ),
        ["record-preflight-failure"] = new(
            StateQuery.RECORD_PREFLIGHT_FAILURE,
            [SessionDirectory, ItemType, ItemId, Image, Head]
        ),
        ["digest-due"] = new(StateQuery.DIGEST_DUE, [StateDirectory, Owner, Today, RetentionDays], TextLocaleOptions),
        ["save-digest-marker"] = new(StateQuery.SAVE_DIGEST_MARKER, [StateDirectory, Owner, Day]),
        ["prune-session-denials"] = new(
            StateQuery.PRUNE_SESSION_DENIALS,
            [StateDirectory, Owner, Today, RetentionDays]
        ),
        ["ensure-item-dir"] = new(StateQuery.ENSURE_ITEM_DIR, [ItemDirectory]),
        ["link-pivot-dir"] = new(StateQuery.LINK_PIVOT_DIR, [IssueDirectory, PullRequestDirectory, Activity]),
        ["project-cache"] = new(StateQuery.PROJECT_CACHE, [SessionDirectory, Repository, CacheVersion, Ttl, Now]),
        ["save-project-cache"] = new(
            StateQuery.SAVE_PROJECT_CACHE,
            [SessionDirectory, Repository, ProjectId, StatusFieldId, CacheVersion, CachedAt]
        ),
    };

    public static string QueryNames => string.Join(separator: ", ", values: Queries.Keys);

    // Every query; the tool's --capabilities lists them
    public static IReadOnlyList<string> Names { get; } = [.. Queries.Keys.Order(StringComparer.Ordinal)];

    // "<query> --<option>" for each optional option of each query (#252): the options a query took after it shipped
    // (--ctype and --collate). The tool's --capabilities lists them after the queries, so oneshot leaves an option out
    // of its calls to an installed binary built before the query took it, which would refuse the whole call as a usage
    // error; asked without it, that binary answers as it did before
    public static IReadOnlyList<string> OptionNames { get; } =
    [
        .. Queries
            .SelectMany(query => query.Value.OptionalOptions.Select(option => query.Key + " " + OPTION_PREFIX + option))
            .Order(StringComparer.Ordinal),
    ];

    public static bool IsVerb(IReadOnlyList<string> args)
    {
        return args.Count > 0 && StringComparer.Ordinal.Equals(x: args[0], y: Verb);
    }

    public static StateCommand? Parse(IReadOnlyList<string> args, out string error)
    {
        if (args.Count < 2 || !IsVerb(args))
        {
            error = "expected: state <query> --<option> <value> ..., the query one of " + QueryNames;

            return null;
        }

        if (!Queries.TryGetValue(key: args[1], value: out Definition? definition))
        {
            error = $"unknown state query '{args[1]}': expected one of {QueryNames}";

            return null;
        }

        Dictionary<string, string>? options = ParseOptions(args: args, definition: definition);

        if (options is null)
        {
            error = $"state {args[1]} needs {Describe(definition)}, each once, and nothing else";

            return null;
        }

        error = Check(query: definition.Query, options: options);

        return error.Length == 0 ? new(Query: definition.Query, Options: options) : null;
    }

    private static Dictionary<string, string>? ParseOptions(IReadOnlyList<string> args, Definition definition)
    {
        if (args.Count % 2 != 0 || args.Count < 2 + definition.Options.Count * 2)
        {
            return null;
        }

        Dictionary<string, string> options = [with(StringComparer.Ordinal)];

        for (int index = 2; index < args.Count; index += 2)
        {
            string name = args[index];

            if (
                !name.StartsWith(value: OPTION_PREFIX, comparisonType: StringComparison.Ordinal)
                || !definition.Takes(name[OPTION_PREFIX.Length..])
                || !options.TryAdd(key: name[OPTION_PREFIX.Length..], value: args[index + 1])
            )
            {
                return null;
            }
        }

        return definition.Options.All(options.ContainsKey) ? options : null;
    }

    private static string Check(StateQuery query, IReadOnlyDictionary<string, string> options)
    {
        if (query is StateQuery.INVOCATIONS or StateQuery.SAVE_INVOCATIONS && !IsInvocationType(options[ItemType]))
        {
            string name = query == StateQuery.INVOCATIONS ? "invocations" : "save-invocations";

            return $"state {name} --type must be {PullRequest} or {Issue}";
        }

        return query switch
        {
            StateQuery.MARKER => CheckKind(name: "marker", kinds: MarkerKinds, kind: options[Kind]),
            StateQuery.MARK => CheckKind(name: "mark", kinds: MarkKinds, kind: options[Kind]),
            StateQuery.CLEAR => CheckKind(name: "clear", kinds: ClearKinds, kind: options[Kind]),
            StateQuery.PROJECT_CACHE => CheckBashIntegers(options),
            _ => string.Empty,
        };
    }

    // An integer as bash prints one (0, or an optional minus and digits without a leading zero) in 64 bits
    public static long BashInteger(string text)
    {
        return TryBashInteger(text: text, value: out long value)
            ? value
            : throw new FormatException("not an integer as bash prints one: " + text);
    }

    private static string CheckBashIntegers(IReadOnlyDictionary<string, string> options)
    {
        return TryBashInteger(text: options[Ttl], value: out _) && TryBashInteger(text: options[Now], value: out _)
            ? string.Empty
            : "state project-cache --ttl and --now must be integers as bash prints them (0|-?[1-9][0-9]*, 64 bits)";
    }

    private static bool TryBashInteger(string text, out long value)
    {
        value = 0;
        ReadOnlySpan<char> digits = text.Length > 0 && text[0] == '-' ? text.AsSpan(1) : text.AsSpan();

        if (digits.IsEmpty || digits.ContainsAnyExceptInRange(lowInclusive: '0', highInclusive: '9'))
        {
            return false;
        }

        if (digits[0] == '0' && (digits.Length != 1 || digits.Length != text.Length))
        {
            return false;
        }

        return long.TryParse(
            s: text,
            style: NumberStyles.AllowLeadingSign,
            provider: CultureInfo.InvariantCulture,
            result: out value
        );
    }

    private static string CheckKind(string name, IReadOnlyList<string> kinds, string kind)
    {
        return kinds.Contains(value: kind, comparer: StringComparer.Ordinal)
            ? string.Empty
            : $"state {name} --kind must be one of " + string.Join(separator: ", ", values: kinds);
    }

    private static bool IsInvocationType(string itemType)
    {
        return StringComparer.Ordinal.Equals(x: itemType, y: PullRequest)
            || StringComparer.Ordinal.Equals(x: itemType, y: Issue);
    }

    private static string Describe(Definition definition)
    {
        string needed = Describe(definition.Options);

        return definition.OptionalOptions.Count == 0
            ? needed
            : needed + ", optionally " + Describe(definition.OptionalOptions);
    }

    private static string Describe(IReadOnlyList<string> options)
    {
        return string.Join(separator: ' ', values: options.Select(option => $"--{option} <value>"));
    }

    // Options are the ones the query needs, OptionalOptions the ones it may also be given
    [DebuggerDisplay("Query={Query}")]
    private sealed record Definition(
        StateQuery Query,
        IReadOnlyList<string> Options,
        IReadOnlyList<string> OptionalOptions
    )
    {
        public Definition(StateQuery query, IReadOnlyList<string> options)
            : this(Query: query, Options: options, OptionalOptions: []) { }

        public bool Takes(string option)
        {
            return this.Options.Contains(value: option, comparer: StringComparer.Ordinal)
                || this.OptionalOptions.Contains(value: option, comparer: StringComparer.Ordinal);
        }
    }
}
