using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Versioning;

namespace Credfeto.Orchestrator.State.Tests;

// The commands lib/state runs the tool with (_state_tool_wrote, _state_tool_removed, _state_tool_read) for each
// function of the third and fourth slices in test/fixtures/state-writes-parity.json; null for any other function
[SupportedOSPlatform("linux")]
internal static class StateEditsArguments
{
    private const string PR = "PullRequest";
    private const string ISSUE = "Issue";

    public static IReadOnlyList<IReadOnlyList<string>>? Commands(string state, StateWritesParityCase parity)
    {
        string session = state + "/owner/repo";
        IReadOnlyList<string> args = [.. parity.Arguments.Select(StateWritesTree.Decoded)];

        return Marks(session: session, function: parity.Function, args: args)
            ?? Clears(session: session, function: parity.Function, args: args)
            ?? OwnerWrites(state: state, parity: parity, args: args)
            ?? Preflight(session: session, parity: parity, args: args);
    }

    private static IReadOnlyList<IReadOnlyList<string>>? Marks(
        string session,
        string function,
        IReadOnlyList<string> args
    )
    {
        return function switch
        {
            "mark_issue_plan_block" => [Item("mark", session, ISSUE, args[0], "plan-block")],
            "mark_issue_blocked_replan" => [Item("mark", session, ISSUE, args[0], "blocked-replan")],
            "mark_background_stall" => [Item("mark", session, args[0], args[1], "background-stall")],
            "mark_env_unblock_cap_notified" => [Item("mark", session, PR, args[0], "env-unblock-cap-notified")],
            "mark_capped_block_for_forgiveness" => [Item("mark", session, args[0], args[1], "runaway-blocked")],
            _ => null,
        };
    }

    private static IReadOnlyList<IReadOnlyList<string>>? Clears(
        string session,
        string function,
        IReadOnlyList<string> args
    )
    {
        return function switch
        {
            "clear_infra_failure_count" => [Item("clear", session, args[0], args[1], "infra-failures")],
            "clear_preflight_failure" => [Item("clear", session, args[0], args[1], "preflight-failure")],
            "clear_runaway_blocked_marker" => [Item("clear", session, args[0], args[1], "runaway-blocked")],
            "clear_issue_plan_block_marker" => [Item("clear", session, ISSUE, args[0], "plan-block")],
            "clear_issue_blocked_replan_marker" => [Item("clear", session, ISSUE, args[0], "blocked-replan")],
            "clear_background_stall_marker" => [Item("clear", session, args[0], args[1], "background-stall")],
            "clear_last_diagnostic" => [Item("clear", session, args[0], args[1], "last-diagnostic")],
            "clear_blocked_marker" => [Item("clear", session, args[0], args[1], "blocked")],
            "reset_env_unblock_attempts" =>
            [
                Item("clear", session, PR, args[0], "env-unblocks"),
                Item("clear", session, PR, args[0], "env-unblock-cap-notified"),
            ],
            "rearm_closed_issue_markers" =>
            [
                Item("clear", session, ISSUE, args[0], "closed-takeover-checked"),
                Item("clear", session, ISSUE, args[0], "closed-pr-tagged"),
            ],
            _ => null,
        };
    }

    private static IReadOnlyList<IReadOnlyList<string>>? OwnerWrites(
        string state,
        StateWritesParityCase parity,
        IReadOnlyList<string> args
    )
    {
        string owner = Global(parity: parity, name: "OWNER", fallback: "owner");

        return parity.Function switch
        {
            "clear_owner_rate_limit" =>
            [
                ["state", "clear-rate-limit", "--state-dir", state, "--owner", owner],
            ],
            "record_pull_duration" =>
            [
                [
                    "state",
                    "record-pull-duration",
                    "--state-dir",
                    state,
                    "--owner",
                    owner,
                    "--duration",
                    args[0],
                    "--history-size",
                    Global(parity: parity, name: "PULL_DURATION_HISTORY_SIZE", fallback: "10"),
                ],
            ],
            "append_session_denials_line" => [SessionDenials(state: state, owner: owner, parity: parity, args: args)],
            _ => Digest(state: state, parity: parity, args: args),
        };
    }

    // The daily digest's state (the fourth slice): the owner and today (or the day to write) are the function's own
    // arguments, the retention period SESSION_DENIALS_RETENTION_DAYS
    private static IReadOnlyList<IReadOnlyList<string>>? Digest(
        string state,
        StateWritesParityCase parity,
        IReadOnlyList<string> args
    )
    {
        string? query = parity.Function switch
        {
            "daily_digest_first_due_day" => "digest-due",
            "prune_session_denials_files" => "prune-session-denials",
            "save_daily_digest_marker" => "save-digest-marker",
            _ => null,
        };

        if (query is null)
        {
            return null;
        }

        IReadOnlyList<string> owner = ["state", query, "--state-dir", state, "--owner", args[0]];

        return StringComparer.Ordinal.Equals(x: query, y: "save-digest-marker")
            ?
            [
                [.. owner, "--day", args[1]],
            ]
            :
            [
                [
                    .. owner,
                    "--today",
                    args[1],
                    "--retention-days",
                    Global(parity: parity, name: "SESSION_DENIALS_RETENTION_DAYS", fallback: "30"),
                ],
            ];
    }

    // append_session_denials_line: the day and the time from orchestrator_today and date -Iseconds, the denied
    // commands - when there are none
    private static IReadOnlyList<string> SessionDenials(
        string state,
        string owner,
        StateWritesParityCase parity,
        IReadOnlyList<string> args
    )
    {
        string commands = Global(parity: parity, name: "SESSION_DENIED_COMMANDS", fallback: string.Empty);

        return
        [
            "state",
            "append-session-denials",
            "--state-dir",
            state,
            "--owner",
            owner,
            "--day",
            Global(parity: parity, name: "PARITY_DAY", fallback: string.Empty),
            "--time",
            Global(parity: parity, name: "PARITY_NOW", fallback: string.Empty),
            "--repo",
            Global(parity: parity, name: "REPO_FULL", fallback: "owner/repo"),
            "--type",
            args[0],
            "--id",
            args[1],
            "--denials",
            Global(parity: parity, name: "SESSION_DENIAL_COUNT", fallback: string.Empty),
            "--stalled",
            args[2],
            "--quit",
            Global(parity: parity, name: "SESSION_TOOL_DENIED_QUIT", fallback: string.Empty),
            "--commands",
            commands.Length == 0 ? "-" : commands,
        ];
    }

    // record_preflight_failure: the image SHA current_agent_image_sha prints (printf %b text in the fixture) less the
    // trailing newlines $(...) drops, the head - when it is empty or not given
    private static IReadOnlyList<IReadOnlyList<string>>? Preflight(
        string session,
        StateWritesParityCase parity,
        IReadOnlyList<string> args
    )
    {
        if (!StringComparer.Ordinal.Equals(x: parity.Function, y: "record_preflight_failure"))
        {
            return null;
        }

        return
        [
            [
                "state",
                "record-preflight-failure",
                "--session-dir",
                session,
                "--type",
                args[0],
                "--id",
                args[1],
                "--image",
                StateWritesTree
                    .Decoded(Global(parity: parity, name: "PARITY_IMAGE_SHA", fallback: string.Empty))
                    .TrimEnd('\n'),
                "--head",
                args.Count < 3 || args[2].Length == 0 ? "-" : args[2],
            ],
        ];
    }

    private static IReadOnlyList<string> Item(string command, string session, string type, string id, string kind)
    {
        return ["state", command, "--session-dir", session, "--type", type, "--id", id, "--kind", kind];
    }

    private static string Global(StateWritesParityCase parity, string name, string fallback)
    {
        return parity.Globals.GetValueOrDefault(key: name, defaultValue: fallback);
    }
}
