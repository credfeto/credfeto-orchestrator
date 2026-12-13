using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Versioning;

namespace Credfeto.Orchestrator.State.Tests;

// The commands lib/state runs the tool with for each function of test/fixtures/state-dirs-parity.json and
// state-dirs-steps-parity.json, with @STATE@ in an argument standing for the state directory; null for any
// other function
[SupportedOSPlatform("linux")]
internal static class StateDirectoriesArguments
{
    private const string STATE = "@STATE@";

    // lib/globals' TRANSCRIPT_PIVOT_ACTIVITY_FILE_NAME
    private const string ACTIVITY_FILE = ".orchestrator-last-pivot";

    public static IReadOnlyList<IReadOnlyList<string>>? Commands(string state, StateWritesParityCase parity)
    {
        // transcript_dir_path and codegraph_index_dir_path start from SESSION_BASE_DIR, and the command substitution
        // that takes their path drops its trailing newlines
        string session = parity.Globals.TryGetValue(key: "SESSION_BASE_DIR", value: out string? global)
            ? StateWritesTree.Decoded(global).Replace(oldValue: STATE, newValue: state, StringComparison.Ordinal)
            : state + "/owner/repo";
        IReadOnlyList<string> args =
        [
            .. parity.Arguments.Select(argument =>
                StateWritesTree.Decoded(argument).Replace(oldValue: STATE, newValue: state, StringComparison.Ordinal)
            ),
        ];

        return parity.Function switch
        {
            "ensure_item_state_dir" =>
            [
                ["state", "ensure-item-dir", "--dir", args[0]],
            ],
            "link_pivot_pr_item_dir" =>
            [
                Pivot(issue: args[0], pullRequest: args[1], directoryCounts: args[6], parity: parity),
            ],
            "link_pivot_pr_transcripts" =>
            [
                Pivot(
                    issue: (session + "/transcripts/Issue_" + args[0]).TrimEnd('\n'),
                    pullRequest: (session + "/transcripts/PullRequest_" + args[1]).TrimEnd('\n'),
                    directoryCounts: "0",
                    parity: parity
                ),
            ],
            "link_pivot_pr_codegraph_index" =>
            [
                Pivot(
                    issue: (session + "/codegraph/Issue_" + args[0]).TrimEnd('\n'),
                    pullRequest: (session + "/codegraph/PullRequest_" + args[1]).TrimEnd('\n'),
                    directoryCounts: "1",
                    parity: parity
                ),
            ],
            _ => null,
        };
    }

    // dir_mtime_counts 1 touches the Issue's directory itself, anything else the activity file in it
    private static IReadOnlyList<string> Pivot(
        string issue,
        string pullRequest,
        string directoryCounts,
        StateWritesParityCase parity
    )
    {
        string name = parity.Globals.GetValueOrDefault(
            key: "TRANSCRIPT_PIVOT_ACTIVITY_FILE_NAME",
            defaultValue: ACTIVITY_FILE
        );
        string activity = StringComparer.Ordinal.Equals(x: directoryCounts, y: "1") ? issue : issue + "/" + name;

        return ["state", "link-pivot-dir", "--issue-dir", issue, "--pr-dir", pullRequest, "--activity", activity];
    }
}
