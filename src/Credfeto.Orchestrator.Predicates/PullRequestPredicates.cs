using System.Collections.Generic;
using System.Linq;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Predicates;

// The lib/github-status predicates over a pull request's JSON (fetch_pr_json's fields), each a port
// of its jq -e program: input jq fails on, or that is not JSON, answers false with the problem, as
// the shell reads a jq failure
public static class PullRequestPredicates
{
    private const string PLACEHOLDER_FILE = ".deleteme.now";

    // pr_json_has_placeholder_file: (.files // []) | any(.[]; .path == ".deleteme.now")
    public static PredicateAnswer HasPlaceholderFile(string pullRequestJson)
    {
        return Evaluate(pullRequestJson: pullRequestJson, predicate: static pullRequest =>
            JqProgram.Any(items: JqOps.Iterate(Files(pullRequest)), condition: static file =>
                JqBuiltins.Equal(left: Path(file), right: PLACEHOLDER_FILE)
            )
        );
    }

    // pr_json_has_only_passed_checks: every entry a CheckRun that concluded SUCCESS, SKIPPED or NEUTRAL,
    // or a StatusContext in state SUCCESS
    public static PredicateAnswer HasOnlyPassedChecks(string pullRequestJson)
    {
        return Evaluate(pullRequestJson: pullRequestJson, predicate: static pullRequest =>
            JqProgram.All(items: JqOps.Iterate(CheckRuns.Rollup(pullRequest)), condition: static check => Passed(check))
        );
    }

    // pr_json_is_terminal: not a draft, no placeholder file, auto-merge armed (or the review pipeline
    // finished, reviewPipelineFinishedJson being its --argjson value), no CHANGES_REQUESTED, and no
    // latest check run that failed unless it is known not to be required
    public static PredicateAnswer IsTerminal(string pullRequestJson, string reviewPipelineFinishedJson)
    {
        JqValue? finished = JqProgram.TryParse(json: reviewPipelineFinishedJson, problem: out string? problem);

        if (finished is null)
        {
            return new(Holds: false, Problem: problem);
        }

        return Evaluate(pullRequestJson: pullRequestJson, predicate: pullRequest =>
            IsTerminal(pullRequest: pullRequest, finished: finished)
        );
    }

    // pr_json_has_failed_required_check: a latest check run known to be required has failed
    public static PredicateAnswer HasFailedRequiredCheck(string pullRequestJson)
    {
        return HasFailedLatestCheck(pullRequestJson: pullRequestJson, isRequired: JqValue.True);
    }

    // pr_json_has_failed_check_of_unknown_requiredness: a latest check run with no isRequired has failed
    public static PredicateAnswer HasFailedCheckOfUnknownRequiredness(string pullRequestJson)
    {
        return HasFailedLatestCheck(pullRequestJson: pullRequestJson, isRequired: JqValue.Null);
    }

    // pr_json_has_pending_ci_checks: required checks not yet reported, a head check run still running, or
    // a rollup entry not known to be optional that has not finished
    public static PredicateAnswer HasPendingCiChecks(string pullRequestJson)
    {
        return Evaluate(pullRequestJson: pullRequestJson, predicate: static pullRequest =>
            HasPendingCiChecks(pullRequest)
        );
    }

    // pr_json_has_unaddressed_review_request: .reviewDecision == "CHANGES_REQUESTED"
    public static PredicateAnswer HasUnaddressedReviewRequest(string pullRequestJson)
    {
        return HasReviewDecision(pullRequestJson: pullRequestJson, decision: "CHANGES_REQUESTED");
    }

    // pr_json_needs_review_approval: .reviewDecision == "REVIEW_REQUIRED"
    public static PredicateAnswer NeedsReviewApproval(string pullRequestJson)
    {
        return HasReviewDecision(pullRequestJson: pullRequestJson, decision: "REVIEW_REQUIRED");
    }

    // .autoMergeRequest == null, which pr_next_phase_for_board_status and pr_should_arm_missing_auto_merge ask
    public static PredicateAnswer HasNoAutoMergeRequest(string pullRequestJson)
    {
        return Evaluate(pullRequestJson: pullRequestJson, predicate: static pullRequest =>
            JqBuiltins.Equal(left: JqOps.Field(value: pullRequest, name: "autoMergeRequest"), right: JqValue.Null)
        );
    }

    private static PredicateAnswer HasReviewDecision(string pullRequestJson, string decision)
    {
        return Evaluate(pullRequestJson: pullRequestJson, predicate: pullRequest =>
            JqBuiltins.Equal(left: JqOps.Field(value: pullRequest, name: "reviewDecision"), right: decision)
        );
    }

    private static PredicateAnswer HasFailedLatestCheck(string pullRequestJson, JqValue isRequired)
    {
        return Evaluate(pullRequestJson: pullRequestJson, predicate: pullRequest =>
            JqProgram.Any(items: CheckRuns.Latest(CheckRuns.Rollup(pullRequest)), condition: check =>
                JqBuiltins.Equal(left: JqOps.Field(value: check, name: "isRequired"), right: isRequired)
                && CheckRuns.Failed(check)
            )
        );
    }

    private static bool IsTerminal(JqValue pullRequest, JqValue finished)
    {
        return !JqBuiltins.Equal(left: JqOps.Field(value: pullRequest, name: "isDraft"), right: JqValue.True)
            && JqProgram.All(items: JqOps.Iterate(Files(pullRequest)), condition: static file =>
                !JqBuiltins.Equal(left: Path(file), right: PLACEHOLDER_FILE)
            )
            && (
                !JqBuiltins.Equal(left: JqOps.Field(value: pullRequest, name: "autoMergeRequest"), right: JqValue.Null)
                || finished.IsTruthy
            )
            && !JqBuiltins.Equal(
                left: JqOps.Field(value: pullRequest, name: "reviewDecision"),
                right: "CHANGES_REQUESTED"
            )
            && JqProgram.All(items: CheckRuns.Latest(CheckRuns.Rollup(pullRequest)), condition: static check =>
                JqBuiltins.Equal(left: JqOps.Field(value: check, name: "isRequired"), right: JqValue.False)
                || !CheckRuns.Failed(check)
            );
    }

    private static bool HasPendingCiChecks(JqValue pullRequest)
    {
        if (
            JqBuiltins.Equal(
                left: JqOps.Field(value: pullRequest, name: "requiredChecksNotYetReported"),
                right: JqValue.True
            )
        )
        {
            return true;
        }

        if (JqBuiltins.Equal(left: JqOps.Field(value: pullRequest, name: "headCheckRunsRunning"), right: JqValue.True))
        {
            return true;
        }

        JqValue rollup = CheckRuns.Rollup(pullRequest);

        return JqBuiltins.Compare(left: JqOps.Length(rollup), right: JqValue.FromInteger(0)) > 0
            && JqProgram.Any(items: JqOps.Iterate(rollup), condition: static check =>
                !JqBuiltins.Equal(left: JqOps.Field(value: check, name: "isRequired"), right: JqValue.False)
                && Pending(check)
            );
    }

    // A CheckRun is pending while neither its status nor its conclusion says it is done
    private static bool Pending(JqValue check)
    {
        JqValue status = JqOps.Field(value: check, name: "status");

        if (!JqBuiltins.Equal(left: status, right: JqValue.Null))
        {
            return !JqBuiltins.Equal(left: status, right: "COMPLETED")
                && JqBuiltins.Equal(
                    left: JqOps.Alternative(value: JqOps.Field(value: check, name: "conclusion"), fallback: ""),
                    right: ""
                );
        }

        JqValue state = JqOps.Alternative(value: JqOps.Field(value: check, name: "state"), fallback: "");

        return JqBuiltins.Equal(left: state, right: "PENDING") || JqBuiltins.Equal(left: state, right: "EXPECTED");
    }

    private static bool Passed(JqValue check)
    {
        if (!JqBuiltins.Equal(left: JqOps.Field(value: check, name: "status"), right: JqValue.Null))
        {
            JqValue conclusion = JqOps.Alternative(value: JqOps.Field(value: check, name: "conclusion"), fallback: "");

            return JqBuiltins.Equal(left: conclusion, right: "SUCCESS")
                || JqBuiltins.Equal(left: conclusion, right: "SKIPPED")
                || JqBuiltins.Equal(left: conclusion, right: "NEUTRAL");
        }

        return JqBuiltins.Equal(
            left: JqOps.Alternative(value: JqOps.Field(value: check, name: "state"), fallback: ""),
            right: "SUCCESS"
        );
    }

    private static JqValue Files(JqValue pullRequest)
    {
        return JqProgram.Or(value: JqOps.Field(value: pullRequest, name: "files"), fallback: JqValue.EmptyArray);
    }

    private static JqValue Path(JqValue file)
    {
        return JqOps.Field(value: file, name: "path");
    }

    // commits_json_has_author_identity (lib/github): whether a commit in the JSON's .commits (a pull request's, or the
    // commit list fetch_pr_commits_json reads) has an author whose resolved login is meLogin, or, when GitHub resolved
    // none of that commit's authors, an author whose email is myEmail without regard to ASCII case (never for an
    // empty myEmail)
    public static PredicateAnswer HasCommitAuthorIdentity(string json, string meLogin, string myEmail)
    {
        JqValue me = JqValue.FromString(meLogin);
        JqValue email = JqValue.FromString(myEmail);

        return Evaluate(pullRequestJson: json, predicate: value =>
            HasCommitAuthorIdentity(value: value, me: me, email: email)
        );
    }

    // [(.commits // [])[] | ...] | any: jq builds the whole array first, so a commit it fails on fails the answer
    // even after one that holds
    private static bool HasCommitAuthorIdentity(JqValue value, JqValue me, JqValue email)
    {
        IReadOnlyList<JqValue> commits = JqOps.Iterate(
            JqProgram.Or(value: JqOps.Field(value: value, name: "commits"), fallback: JqValue.EmptyArray)
        );
        IReadOnlyList<bool> answers =
        [
            .. commits.Select(commit => CommitHasAuthorIdentity(commit: commit, me: me, email: email)),
        ];

        return answers.Any(static answer => answer);
    }

    // ((.authors // []) | map(.login // "") | map(select(. != ""))) as $resolved_logins
    // | ($resolved_logins | index($me) != null)
    //   or (($my_email != "") and ($resolved_logins | length == 0)
    //       and ((.authors // []) | any((.email // "" | ascii_downcase) == ($my_email | ascii_downcase))))
    private static bool CommitHasAuthorIdentity(JqValue commit, JqValue me, JqValue email)
    {
        JqValue authors = JqProgram.Or(
            value: JqOps.Field(value: commit, name: "authors"),
            fallback: JqValue.EmptyArray
        );
        JqValue resolved = JqValue.FromArray([
            .. JqOps
                .Iterate(authors)
                .Select(static author =>
                    JqOps.Alternative(value: JqOps.Field(value: author, name: "login"), fallback: string.Empty)
                )
                .Where(static login => !JqBuiltins.Equal(left: login, right: string.Empty)),
        ]);

        if (JqBuiltins.HasIndex(value: resolved, item: me))
        {
            return true;
        }

        if (JqBuiltins.Equal(left: email, right: string.Empty) || resolved.Items.Count != 0)
        {
            return false;
        }

        JqValue wanted = JqBuiltins.AsciiDowncase(email);

        // any/2 stops at the first author that matches
        foreach (JqValue author in JqOps.Iterate(authors))
        {
            JqValue address = JqBuiltins.AsciiDowncase(
                JqOps.Alternative(value: JqOps.Field(value: author, name: "email"), fallback: string.Empty)
            );

            if (JqBuiltins.Equal(left: address, right: wanted))
            {
                return true;
            }
        }

        return false;
    }

    // json_labels_include_blocked (lib/github): whether the JSON's .labels hold one named Blocked in any ASCII case,
    // as [(.labels // [])[] | .name | ascii_downcase] | any(. == "blocked") says. jq builds the whole array first, so a
    // label it fails on (one that is not an object or null, or whose name is not a string) fails the answer even after
    // one that holds
    public static PredicateAnswer LabelsIncludeBlocked(string json)
    {
        return Evaluate(pullRequestJson: json, predicate: static value => LabelsIncludeBlocked(value));
    }

    private static bool LabelsIncludeBlocked(JqValue value)
    {
        IReadOnlyList<JqValue> names =
        [
            .. JqOps
                .Iterate(JqProgram.Or(value: JqOps.Field(value: value, name: "labels"), fallback: JqValue.EmptyArray))
                .Select(static label => JqBuiltins.AsciiDowncase(JqOps.Field(value: label, name: "name"))),
        ];

        return names.Any(static name => JqBuiltins.Equal(left: name, right: "blocked"));
    }

    private static PredicateAnswer Evaluate(string pullRequestJson, System.Func<JqValue, bool> predicate)
    {
        return JqProgram.Holds(
            JqProgram.Run(input: pullRequestJson, program: pullRequest => JqValue.FromBoolean(predicate(pullRequest)))
        );
    }
}
