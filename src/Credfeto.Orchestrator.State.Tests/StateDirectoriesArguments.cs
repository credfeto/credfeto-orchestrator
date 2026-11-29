using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Versioning;

namespace Credfeto.Orchestrator.State.Tests;

// The commands lib/state runs the tool with (_state_tool_wrote) for each function of
// test/fixtures/state-dirs-parity.json, with @STATE@ in an argument standing for the state directory; null for any
// other function
[SupportedOSPlatform("linux")]
internal static class StateDirectoriesArguments
{
    private const string STATE = "@STATE@";

    // lib/globals' TRANSCRIPT_PIVOT_ACTIVITY_FILE_NAME
    private const string ACTIVITY_FILE = ".orchestrator-last-pivot";

    // link_pivot_pr_item_dir's line for a PR directory it keeps, which bash shows when the tool prints kept
    private const string KEPT_LINE = "already has ";

    private static readonly string[] PivotFunctions =
    [
        "link_pivot_pr_item_dir",
        "link_pivot_pr_transcripts",
        "link_pivot_pr_codegraph_index",
    ];

    public static IReadOnlyList<IReadOnlyList<string>>? Commands(string state, StateWritesParityCase parity)
    {
        string session = state + "/owner/repo";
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
                    issue: session + "/transcripts/Issue_" + args[0],
                    pullRequest: session + "/transcripts/PullRequest_" + args[1],
                    directoryCounts: "0",
                    parity: parity
                ),
            ],
            "link_pivot_pr_codegraph_index" =>
            [
                Pivot(
                    issue: session + "/codegraph/Issue_" + args[0],
                    pullRequest: session + "/codegraph/PullRequest_" + args[1],
                    directoryCounts: "1",
                    parity: parity
                ),
            ],
            _ => null,
        };
    }

    // What the tool prints, as printf %b text: the pivot prints kept where bash shows the kept line; the other writes
    // print what the function prints
    public static string Printed(StateWritesParityCase parity)
    {
        if (!PivotFunctions.Contains(value: parity.Function, comparer: StringComparer.Ordinal))
        {
            return parity.Stdout;
        }

        return parity.Stdout.Contains(value: KEPT_LINE, comparisonType: StringComparison.Ordinal)
            ? "kept\\n"
            : string.Empty;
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
