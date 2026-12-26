using System;

namespace Credfeto.Orchestrator.Run;

// lib/github-status's pull-request reads on the settled and idle-budget lines for PullRequestRest (slice 124 of ~128 of
// #252): the predicates the tool answers on the JSON (each "> /dev/null 2>&1"), the checks queries, and the answers
// read_pr_fields left in _PR_FIELDS_MERGE and _PR_FIELDS_ROUTING
internal static class RestSettledChecks
{
    private const int MERGE_FIELDS = 3;

    private const int ROUTING_FIELDS = 4;

    // pr_merge_state_allows_settled "${pr_json}" "${pr_merge_state}"
    public static bool AllowsSettled(RestRun run)
    {
        (byte[] Output, int Status)? answer = run.ChecksText(
            query: "merge-state-allows-settled",
            input: run.State.Json,
            options: [RestRun.Ascii("--merge-state"), run.State.MergeState]
        );

        return answer is { Status: 0 };
    }

    // pr_json_is_terminal "${pr_json}" "${review_pipeline_finished}"
    public static bool IsTerminal(RestRun run, bool pipelineFinished)
    {
        byte[] finished = pipelineFinished ? "true"u8.ToArray() : "false"u8.ToArray();

        return Holds(run: run, name: "pr-is-terminal", finished: finished);
    }

    // pr_json_has_failed_required_check "${pr_json}"
    public static bool HasFailedRequiredCheck(RestRun run)
    {
        return Holds(run: run, name: "pr-has-failed-required-check", finished: null);
    }

    // pr_json_has_unaddressed_review_request "${pr_json}" fields
    public static bool HasUnaddressedReviewRequest(RestRun run)
    {
        return Routed(run: run, index: RestFields.CHANGES_REQUESTED, name: "pr-has-unaddressed-review-request");
    }

    // pr_json_needs_review_approval "${pr_json}" fields
    public static bool NeedsReviewApproval(RestRun run)
    {
        return Routed(run: run, index: RestFields.REVIEW_REQUIRED, name: "pr-needs-review-approval");
    }

    // _pr_fields_merge_answer <index>: 0 for true, 1 for false, 2 for anything else
    public static int MergeAnswer(RestRun run, int index)
    {
        if (run.Read.Fields.Count - RestFields.MERGE < MERGE_FIELDS)
        {
            return 2;
        }

        ReadOnlyMemory<byte> value = run.Merge(index);

        return Answer(value.Span);
    }

    // _pr_fields_routing_answer <index>
    public static int RoutingAnswer(RestRun run, int index)
    {
        if (run.Read.Fields.Count - RestFields.ROUTING < ROUTING_FIELDS)
        {
            return 2;
        }

        ReadOnlyMemory<byte> value = run.Routing(index);

        return Answer(value.Span);
    }

    // The routing answer when it has one, else the tool's predicate
    private static bool Routed(RestRun run, int index, string name)
    {
        int answer = RoutingAnswer(run: run, index: index);

        return answer == 2 ? Holds(run: run, name: name, finished: null) : answer == 0;
    }

    // _predicate_with_orchestrator_cmd <name> "${pr_json}" [--review-pipeline-finished <value>] > /dev/null 2>&1
    private static bool Holds(RestRun run, string name, byte[]? finished)
    {
        (string Option, ReadOnlyMemory<byte> Value)[] options = finished is null
            ? []
            : [("--review-pipeline-finished", finished)];
        (int status, _) = run.Predicate(
            name: name,
            json: run.State.Json,
            options: options,
            output: ShellOutput.Null,
            errors: ShellErrors.Output
        );

        return status == 0;
    }

    private static int Answer(ReadOnlySpan<byte> value)
    {
        bool truth = value.SequenceEqual("true"u8);
        bool falsity = value.SequenceEqual("false"u8);

        return (truth, falsity) switch
        {
            (true, _) => 0,
            (_, true) => 1,
            _ => 2,
        };
    }
}
