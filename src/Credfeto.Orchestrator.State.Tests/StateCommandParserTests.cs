using System;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.State.Tests;

public sealed class StateCommandParserTests : TestBase
{
    [Theory]
    [InlineData(
        "state|infra-failures|--session-dir|/s|--type|PullRequest|--id|7",
        StateQuery.INFRA_FAILURES,
        "id",
        "7"
    )]
    [InlineData("state|invocations|--id|9|--type|Issue|--session-dir|/s", StateQuery.INVOCATIONS, "type", "Issue")]
    [InlineData(
        "state|invocations|--ctype|en_US.UTF-8|--id|9|--type|Issue|--session-dir|/s|--collate|C",
        StateQuery.INVOCATIONS,
        "collate",
        "C"
    )]
    [InlineData(
        "state|infra-failures|--session-dir|/s|--type|PullRequest|--id|7|--ctype||--collate|",
        StateQuery.INFRA_FAILURES,
        "ctype",
        ""
    )]
    [InlineData(
        "state|env-unblock-attempts|--session-dir|/s|--id|7|--collate|en_GB.UTF-8",
        StateQuery.ENV_UNBLOCK_ATTEMPTS,
        "collate",
        "en_GB.UTF-8"
    )]
    [InlineData("state|env-unblock-attempts|--session-dir||--id|7", StateQuery.ENV_UNBLOCK_ATTEMPTS, "session-dir", "")]
    [InlineData(
        "state|runaway-backstop|--session-dir|/s|--type|Issue|--id|7|--total|20|--max|15",
        StateQuery.RUNAWAY_BACKSTOP,
        "max",
        "15"
    )]
    [InlineData(
        "state|runaway-backstop|--max||--total| 1|--id|7|--type|PullRequest|--session-dir|/s",
        StateQuery.RUNAWAY_BACKSTOP,
        "total",
        " 1"
    )]
    [InlineData("state|session-outcome|--quit|1|--denials|0|--no-progress|0", StateQuery.SESSION_OUTCOME, "quit", "1")]
    [InlineData(
        "state|session-outcome|--no-progress||--denials| 3|--quit|0",
        StateQuery.SESSION_OUTCOME,
        "denials",
        " 3"
    )]
    [InlineData(
        "state|marker|--session-dir|/s|--type|Issue|--id|5|--kind|plan-block",
        StateQuery.MARKER,
        "kind",
        "plan-block"
    )]
    [InlineData("state|last-diagnostic|--session-dir|/s|--type|a b|--id|7", StateQuery.LAST_DIAGNOSTIC, "type", "a b")]
    [InlineData("state|precheck-result|--session-dir|/s|--key|main|--sha|", StateQuery.PRECHECK_RESULT, "sha", "")]
    [InlineData(
        "state|precheck-result|--session-dir|/s|--key|main|--sha|x|--ctype|en_US.UTF-8|--collate|en_US.UTF-8",
        StateQuery.PRECHECK_RESULT,
        "ctype",
        "en_US.UTF-8"
    )]
    [InlineData(
        "state|pull-duration-baseline|--state-dir|/t|--owner|o|--min-samples|abc",
        StateQuery.PULL_DURATION_BASELINE,
        "min-samples",
        "abc"
    )]
    [InlineData("state|rate-limit|--state-dir|/t|--owner|--owner", StateQuery.RATE_LIMIT, "owner", "--owner")]
    [InlineData(
        "state|rate-limit|--collate|en_US.UTF-8|--state-dir|/t|--owner|o|--ctype|C.UTF-8",
        StateQuery.RATE_LIMIT,
        "ctype",
        "C.UTF-8"
    )]
    [InlineData("state|rate-limit|--state-dir|/t|--owner|o|--ctype|C", StateQuery.RATE_LIMIT, "ctype", "C")]
    [InlineData("state|session-denials-summary|--file|/t/f", StateQuery.SESSION_DENIALS_SUMMARY, "file", "/t/f")]
    [InlineData(
        "state|save-infra-failures|--session-dir|/s|--type|Issue|--id|7|--count|",
        StateQuery.SAVE_INFRA_FAILURES,
        "count",
        ""
    )]
    [InlineData(
        "state|save-invocations|--idle|2|--total|1|--id|7|--type|PullRequest|--session-dir|/s",
        StateQuery.SAVE_INVOCATIONS,
        "idle",
        "2"
    )]
    [InlineData(
        "state|save-env-unblock-attempts|--session-dir|/s|--id|7|--total|a b",
        StateQuery.SAVE_ENV_UNBLOCK_ATTEMPTS,
        "total",
        "a b"
    )]
    [InlineData("state|save-rate-limit|--state-dir|/t|--owner|o|--reset|-1", StateQuery.SAVE_RATE_LIMIT, "reset", "-1")]
    [InlineData(
        "state|save-precheck-result|--session-dir|/s|--key|main|--sha|abc|--status|pass",
        StateQuery.SAVE_PRECHECK_RESULT,
        "status",
        "pass"
    )]
    [InlineData(
        "state|save-last-diagnostic|--session-dir|/s|--type|Issue|--id|9",
        StateQuery.SAVE_LAST_DIAGNOSTIC,
        "id",
        "9"
    )]
    [InlineData(
        "state|mark|--session-dir|/s|--type|Issue|--id|9|--kind|runaway-blocked",
        StateQuery.MARK,
        "kind",
        "runaway-blocked"
    )]
    [InlineData(
        "state|clear|--kind|closed-pr-tagged|--session-dir|/s|--type|Issue|--id|9",
        StateQuery.CLEAR,
        "kind",
        "closed-pr-tagged"
    )]
    [InlineData("state|clear-rate-limit|--state-dir|/t|--owner|o", StateQuery.CLEAR_RATE_LIMIT, "owner", "o")]
    [InlineData(
        "state|record-pull-duration|--state-dir|/t|--owner|o|--duration|abc|--history-size|20",
        StateQuery.RECORD_PULL_DURATION,
        "duration",
        "abc"
    )]
    [InlineData(
        "state|append-session-denials|--state-dir|/t|--owner|o|--day|d|--time|t|--repo|o/r|--type|Issue|--id|9"
            + "|--denials|1|--stalled|0|--quit|0|--commands|-",
        StateQuery.APPEND_SESSION_DENIALS,
        "repo",
        "o/r"
    )]
    [InlineData(
        "state|record-preflight-failure|--session-dir|/s|--type|Issue|--id|9|--image|i|--head|-",
        StateQuery.RECORD_PREFLIGHT_FAILURE,
        "head",
        "-"
    )]
    [InlineData(
        "state|digest-due|--state-dir|/t|--owner|o|--today|2026-11-28|--retention-days|30",
        StateQuery.DIGEST_DUE,
        "retention-days",
        "30"
    )]
    [InlineData(
        "state|prune-session-denials|--retention-days||--today|d|--owner|o|--state-dir|/t",
        StateQuery.PRUNE_SESSION_DENIALS,
        "today",
        "d"
    )]
    [InlineData(
        "state|save-digest-marker|--state-dir|/t|--owner|o|--day|2026-11-29",
        StateQuery.SAVE_DIGEST_MARKER,
        "day",
        "2026-11-29"
    )]
    [InlineData("state|ensure-item-dir|--dir|/s/t/Issue_5", StateQuery.ENSURE_ITEM_DIR, "dir", "/s/t/Issue_5")]
    [InlineData(
        "state|link-pivot-dir|--activity|/s/t/Issue_5|--pr-dir|/s/t/PullRequest_7|--issue-dir|/s/t/Issue_5",
        StateQuery.LINK_PIVOT_DIR,
        "pr-dir",
        "/s/t/PullRequest_7"
    )]
    [InlineData(
        "state|marker|--session-dir|/s|--type|PullRequest|--id|5|--kind|runaway-blocked",
        StateQuery.MARKER,
        "kind",
        "runaway-blocked"
    )]
    [InlineData(
        "state|project-cache|--now|1100|--ttl|3600|--cache-version|2|--repo|o/r|--session-dir|/s",
        StateQuery.PROJECT_CACHE,
        "cache-version",
        "2"
    )]
    [InlineData(
        "state|save-project-cache|--session-dir|/s|--repo|o/r|--project-id|P|--status-field-id|F|--cache-version|2"
            + "|--cached-at|1000",
        StateQuery.SAVE_PROJECT_CACHE,
        "status-field-id",
        "F"
    )]
    public static void EachQueryTakesItsOptions(string args, StateQuery query, string option, string value)
    {
        StateCommand? command = StateCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.NotNull(command);
        Assert.Equal(expected: query, actual: command.Query);
        Assert.Equal(expected: value, actual: command.Option(option));
        Assert.Equal(expected: string.Empty, actual: error);
    }

    [Theory]
    [InlineData("state", "expected: state <query> --<option> <value> ...")]
    [InlineData("git|head-sha", "expected: state <query> --<option> <value> ...")]
    [InlineData("state|save-marker|--owner|o", "unknown state query 'save-marker'")]
    [InlineData("state|save-rate-limit|--state-dir|/t|--owner|o", "state save-rate-limit needs --state-dir <value>")]
    [InlineData(
        "state|rate-limit",
        "state rate-limit needs --state-dir <value> --owner <value>, optionally --ctype <value> --collate <value>, each"
    )]
    [InlineData(
        "state|infra-failures|--session-dir|/s|--type|Issue|--ctype|C|--collate|C",
        "state infra-failures needs --session-dir <value> --type <value> --id <value>, optionally --ctype <value>"
            + " --collate <value>, each once"
    )]
    [InlineData(
        "state|env-unblock-attempts|--session-dir|/s|--id|7|--ctype|C|--ctype|C",
        "state env-unblock-attempts needs --session-dir <value> --id <value>, optionally"
    )]
    [InlineData(
        "state|env-unblock-attempts|--session-dir|/s|--id|7|--ctype",
        "state env-unblock-attempts needs --session-dir <value> --id <value>, optionally"
    )]
    [InlineData(
        "state|rate-limit|--state-dir|/t|--owner|o|--ctype|C|--ctype|C",
        "state rate-limit needs --state-dir <value> --owner <value>, optionally --ctype <value> --collate <value>"
    )]
    [InlineData(
        "state|last-diagnostic|--session-dir|/s|--type|Issue|--id|7|--collate|C",
        "state last-diagnostic needs --session-dir <value> --type <value> --id <value>, each once"
    )]
    [InlineData("state|rate-limit|--state-dir|/t", "state rate-limit needs --state-dir <value> --owner <value>")]
    [InlineData("state|rate-limit|--state-dir|/t|--owner", "state rate-limit needs --state-dir <value>")]
    [InlineData("state|rate-limit|--state-dir|/t|--state-dir|/u", "state rate-limit needs --state-dir <value>")]
    [InlineData("state|rate-limit|--state-dir|/t|--id|7", "state rate-limit needs --state-dir <value>")]
    [InlineData("state|rate-limit|--state-dir|/t|owner|o", "state rate-limit needs --state-dir <value>")]
    [InlineData("state|rate-limit|--state-dir|/t|--owner|o|--id|7", "state rate-limit needs --state-dir <value>")]
    [InlineData(
        "state|invocations|--session-dir|/s|--type|Workflow|--id|7",
        "state invocations --type must be PullRequest or Issue"
    )]
    [InlineData(
        "state|runaway-backstop|--session-dir|/s|--type|Workflow|--id|7|--total|1|--max|2",
        "state runaway-backstop --type must be PullRequest or Issue"
    )]
    [InlineData(
        "state|runaway-backstop|--session-dir|/s|--type|Issue|--id|7|--total|1",
        "state runaway-backstop needs --session-dir <value> --type <value> --id <value> --total <value> --max <value>"
    )]
    [InlineData(
        "state|session-outcome|--quit|1|--denials|0",
        "state session-outcome needs --quit <value> --denials <value> --no-progress <value>"
    )]
    [InlineData(
        "state|marker|--session-dir|/s|--type|Issue|--id|7|--kind|blocked",
        "state marker --kind must be one of plan-block, blocked-replan, background-stall, runaway-blocked"
    )]
    [InlineData(
        "state|record-pull-duration|--state-dir|/t|--owner|o|--duration|3",
        "state record-pull-duration needs --state-dir <value> --owner <value> --duration <value> --history-size"
    )]
    [InlineData(
        "state|digest-due|--state-dir|/t|--owner|o|--today|2026-11-28",
        "state digest-due needs --state-dir <value> --owner <value> --today <value> --retention-days <value>"
    )]
    [InlineData(
        "state|save-digest-marker|--state-dir|/t|--owner|o|--today|2026-11-28",
        "state save-digest-marker needs --state-dir <value> --owner <value> --day <value>"
    )]
    [InlineData("state|ensure-item-dir|--dir", "state ensure-item-dir needs --dir <value>, each once")]
    [InlineData(
        "state|link-pivot-dir|--issue-dir|/s/Issue_5|--pr-dir|/s/PullRequest_7",
        "state link-pivot-dir needs --issue-dir <value> --pr-dir <value> --activity <value>"
    )]
    [InlineData(
        "state|project-cache|--session-dir|/s|--repo|o/r|--cache-version|2|--ttl|3600",
        "state project-cache needs --session-dir <value> --repo <value> --cache-version <value> --ttl <value> --now"
    )]
    [InlineData(
        "state|save-project-cache|--session-dir|/s|--repo|o/r|--project-id|P|--status-field-id|F|--cache-version|2",
        "state save-project-cache needs --session-dir <value> --repo <value> --project-id <value>"
    )]
    [InlineData(
        "state|project-cache|--session-dir|/s|--repo|o/r|--cache-version|2|--ttl|010|--now|1",
        "state project-cache --ttl and --now must be integers as bash prints them"
    )]
    [InlineData(
        "state|project-cache|--session-dir|/s|--repo|o/r|--cache-version|2|--ttl|1|--now|-0",
        "state project-cache --ttl and --now must be integers as bash prints them"
    )]
    [InlineData(
        "state|project-cache|--session-dir|/s|--repo|o/r|--cache-version|2|--ttl|1|--now|9223372036854775808",
        "state project-cache --ttl and --now must be integers as bash prints them"
    )]
    public static void AnythingElseIsAUsageError(string args, string expected)
    {
        StateCommand? command = StateCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.Null(command);
        Assert.StartsWith(expectedStartString: expected, actualString: error, comparisonType: StringComparison.Ordinal);
    }

    // The writes that replaced bash's own steps take any text, as that bash did: a type, a kind or an id is only part
    // of a path
    [Theory]
    [InlineData(
        "state|save-invocations|--session-dir|/s|--type|Workflow|--id|7|--total|1|--idle|2",
        "type",
        "Workflow"
    )]
    [InlineData("state|mark|--session-dir|/s|--type|Issue|--id|7|--kind|blocked", "kind", "blocked")]
    [InlineData("state|clear|--session-dir|/s|--type|Issue|--id|../x|--kind|invocations", "id", "../x")]
    [InlineData("state|save-infra-failures|--session-dir|/s|--type||--id|-n|--count|x y", "count", "x y")]
    public static void AWriteTakesAnyText(string args, string option, string expected)
    {
        StateCommand? command = StateCommandParser.Parse(args: args.Split('|'), error: out string error);

        Assert.Equal(expected: string.Empty, actual: error);
        Assert.NotNull(command);
        Assert.Equal(expected: expected, actual: command.Options[option]);
    }

    [Theory]
    [InlineData("state|rate-limit", true)]
    [InlineData("state", true)]
    [InlineData("podman|image-sha", false)]
    [InlineData("", false)]
    public static void TheVerbIsState(string args, bool expected)
    {
        Assert.Equal(expected: expected, actual: StateCommandParser.IsVerb(args.Length == 0 ? [] : args.Split('|')));
    }
}
