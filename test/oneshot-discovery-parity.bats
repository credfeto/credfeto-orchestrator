#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# Golden parity cases for work discovery in the .NET rewrite (#252). test/fixtures/discovery-parity.json
# holds, for each case, what the shell function read and what it printed and returned, and
# Credfeto.Orchestrator.Commands.Tests (src/) checks the tool against it. The priorities feed, the trusted logins, the
# GitHub health gate and the main loop's list reads have no shell side since slice 73 of ~98, and the pull request and
# Issue field reads none since slice 74: the C# tests alone check the tool against their cases. This file checks only
# the shell around the answers: that pr_json_has_blocked_label and issue_json_has_blocked_label (lib/github-status)
# hand the item to the tool without a field read, that the auto-merge, review, base branch, review-decision,
# merge-state and placeholder checks take the field read's golden answers, and that sync_pr_labels_from_linked_issues
# (lib/github) adds the golden labels.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

PARITY_FIXTURE="${BATS_TEST_DIRNAME}/fixtures/discovery-parity.json"

# Prints the value at jq path $1 of the fixture as raw text, without a trailing newline.
_parity() {
    jq -j "$1" "${PARITY_FIXTURE}"
}

@test "the GitHub health parity lists are lib/globals' lists (#252)" {
    [ "$(jq -c '.githubHealth.components' "${PARITY_FIXTURE}")" = "$(jq -cn '$ARGS.positional' --args "${GITHUB_HEALTH_COMPONENTS[@]}")" ]
    [ "$(jq -c '.githubHealth.seriousImpacts' "${PARITY_FIXTURE}")" = "$(jq -cn '$ARGS.positional' --args "${GITHUB_HEALTH_SERIOUS_IMPACTS[@]}")" ]
    [ "$(jq -c '.githubHealth.outageStatuses' "${PARITY_FIXTURE}")" = "$(jq -cn '$ARGS.positional' --args "${GITHUB_HEALTH_OUTAGE_STATUSES[@]}")" ]
}

@test "with no Blocked answer from the field read, pr_json_has_blocked_label and issue_json_has_blocked_label ask the tool for every Blocked parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_DISCOVERY
    # What the tool answers is tested in C# over the same cases; here only that the item reaches it and its answer
    # comes back
    local count i name item expected pr_blocked issue_blocked calls failures=0
    count=$(jq '.blockedLabel | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        name=$(_parity ".blockedLabel[${i}].name")
        item=$(_parity ".blockedLabel[${i}].item"; printf x)
        item="${item%x}"
        expected=$(jq -c ".blockedLabel[${i}].blocked" "${PARITY_FIXTURE}")
        if [ "${expected}" = true ]; then
            tool_stub_answer 0 "" checks has-blocked-label
        else
            tool_stub_answer 1 "" checks has-blocked-label
        fi
        _PR_FIELDS_BLOCKED=""
        _ISSUE_FIELDS_BLOCKED=""
        pr_blocked=false
        pr_json_has_blocked_label "${item}" fields && pr_blocked=true
        issue_blocked=false
        issue_json_has_blocked_label "${item}" fields && issue_blocked=true
        calls=$(tool_stub_calls | wc -l)
        printf '%s\n' "${item}" > "${TEST_TMP}/item"
        tool_stub_stdin $((calls - 1)) > "${TEST_TMP}/pr_stdin"
        tool_stub_stdin "${calls}" > "${TEST_TMP}/issue_stdin"
        if [ "${pr_blocked}" != "${expected}" ] || [ "${issue_blocked}" != "${expected}" ] \
            || ! cmp -s "${TEST_TMP}/item" "${TEST_TMP}/pr_stdin" || ! cmp -s "${TEST_TMP}/item" "${TEST_TMP}/issue_stdin"; then
            printf 'Blocked case %d (%s): expected %s, got %s (pull request) and %s (Issue)\n' "${i}" "${name}" "${expected}" "${pr_blocked}" "${issue_blocked}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
    [ "$(tool_stub_call_count checks has-blocked-label)" -eq $((count * 2)) ]
}

# Runs the shell's auto-merge, review and base branch checks on pull request $1, taking _PR_FIELDS_MERGE's answers, and
# prints "<auto-merge unset> <review gated> <base asked by pr_should_arm_missing_auto_merge> <base asked by
# set_pr_required_checks> <pipeline finished>", the bases each ended by "|" so a leading or embedded newline survives,
# with no GitHub or board call: the lookups those checks make are stubs that record what they were asked.
# shellcheck disable=SC2329  # the stubs are called by the functions under test
_merge_answers() {
    local pr="$1" unset=false gated=false armed_base="-" required_base="-" finished=false
    pr_json_is_terminal() { return 0; }
    repo_allows_auto_merge() { return 0; }
    board_substatus_for_item() { printf 'Human Review'; }
    pr_json_has_only_passed_checks() { return 1; }
    fetch_pr_required_check_names() { printf '[]'; }
    annotate_pr_json_required_checks() { printf '%s' "$1"; }
    fetch_branch_requires_status_checks() {
        printf '%s|' "$1" > "${TEST_TMP}/asked_base"
        printf 'false'
    }
    pr_json_auto_merge_unset && unset=true
    pr_json_review_gated && gated=true
    rm -f "${TEST_TMP}/asked_base"
    pr_should_arm_missing_auto_merge "${pr}" "org/repo" || true
    [ -f "${TEST_TMP}/asked_base" ] && armed_base=$(cat "${TEST_TMP}/asked_base")
    rm -f "${TEST_TMP}/asked_base"
    local pr_json="${pr}" pr_required_checks pr_base_requires_checks pr_required_checks_lookup_failed
    set_pr_required_checks 5 2> /dev/null
    [ -f "${TEST_TMP}/asked_base" ] && required_base=$(cat "${TEST_TMP}/asked_base")
    pr_review_pipeline_finished_without_auto_merge 5 && finished=true
    printf '%s %s %s %s %s' "${unset}" "${gated}" "${armed_base}" "${required_base}" "${finished}"
}

@test "the auto-merge, review and base branch checks give the golden answers for every parity case from the field read, and fail closed without one (#252)" {
    unset ORCHESTRATOR_DOTNET_PREDICATES
    local count i name unset gated base expected armed_base got failures=0
    local decoy='{"autoMergeRequest":{"mergeMethod":"MERGE"},"reviewDecision":"CHANGES_REQUESTED","baseRefName":"decoy"}'
    count=$(jq '.prMergeFields | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        # A case jq failed on fails the read: the loop skips the item before any check
        [ "$(_parity ".prMergeFields[${i}].tool")" = answers ] || continue
        name=$(_parity ".prMergeFields[${i}].name")
        unset=$(jq -c ".prMergeFields[${i}].autoMergeUnset" "${PARITY_FIXTURE}")
        gated=$(jq -c ".prMergeFields[${i}].reviewGated" "${PARITY_FIXTURE}")
        base=$(_parity ".prMergeFields[${i}].baseBranch"; printf x)
        base="${base%x}"
        # pr_should_arm_missing_auto_merge asks for the base branch only when auto-merge is unset and no review gates it
        armed_base="-"
        [ "${unset}" = true ] && [ "${gated}" = false ] && armed_base="${base}|"
        expected="${unset} ${gated} ${armed_base} ${base}| ${unset}"

        # The golden answers as the tool prints them, on a pull request whose own JSON says otherwise
        _PR_FIELDS_MERGE=("${unset}" "${gated}" "${base}")
        got=$(_merge_answers "${decoy}" 2> /dev/null)
        if [ "${got}" != "${expected}" ]; then
            printf 'merge case %d (%s) from the answers: expected [%s], got [%s]\n' "${i}" "${name}" "${expected}" "${got}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
    # Without a field read nothing is armed, no base branch is asked about and the pipeline is not finished
    _PR_FIELDS_MERGE=()
    [ "$(_merge_answers "${decoy}" 2> /dev/null)" = "false false - - false" ]
}

# Runs the shell's review-decision, merge-state and placeholder checks, taking _PR_FIELDS_ROUTING's answers, on pull
# request $1 and prints "<changes requested> <review required> <dirty or behind> <placeholder> <dependency prompt>",
# the last for a same-repository dependency branch with no failed check and no trusted comment.
# shellcheck disable=SC2329  # the stubs are called by the functions under test
_routing_answers() {
    local pr="$1" changes=false required=false dirty=false placeholder=false dependency=false
    _PR_FIELDS=(OPEN false CLEAN depends/x T sha false '[]' true false)
    pr_json_has_failed_required_check() { return 1; }
    pr_json_has_failed_check_of_unknown_requiredness() { return 1; }
    pr_json_has_unaddressed_review_request "${pr}" fields && changes=true
    pr_json_needs_review_approval "${pr}" fields && required=true
    pr_json_dirty_or_behind && dirty=true
    pr_json_has_placeholder_file "${pr}" fields && placeholder=true
    pr_should_use_dependency_prompt "${pr}" false && dependency=true
    printf '%s %s %s %s %s' "${changes}" "${required}" "${dirty}" "${placeholder}" "${dependency}"
}

@test "the review-decision, merge-state and placeholder checks give the golden answers for every parity case from the field read (#252)" {
    unset ORCHESTRATOR_DOTNET_PREDICATES
    local count i name changes required dirty placeholder dependency expected got failures=0
    local decoy='{"reviewDecision":"CHANGES_REQUESTED","mergeStateStatus":"DIRTY","files":[{"path":".deleteme.now"}]}'
    count=$(jq '.prRoutingFields | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        [ "$(_parity ".prRoutingFields[${i}].tool")" = answers ] || continue
        name=$(_parity ".prRoutingFields[${i}].name")
        changes=$(jq -c ".prRoutingFields[${i}].changesRequested" "${PARITY_FIXTURE}")
        required=$(jq -c ".prRoutingFields[${i}].reviewRequired" "${PARITY_FIXTURE}")
        dirty=$(jq -c ".prRoutingFields[${i}].dirtyOrBehind" "${PARITY_FIXTURE}")
        placeholder=$(jq -c ".prRoutingFields[${i}].placeholderFile" "${PARITY_FIXTURE}")
        dependency=false
        [ "${changes}" = false ] && [ "${dirty}" = false ] && [ "${placeholder}" = false ] && dependency=true
        expected="${changes} ${required} ${dirty} ${placeholder} ${dependency}"

        # The golden answers as the tool prints them, on a pull request whose own JSON says otherwise
        _PR_FIELDS_ROUTING=("${changes}" "${required}" "${dirty}" "${placeholder}")
        got=$(_routing_answers "${decoy}" 2> /dev/null)
        if [ "${got}" != "${expected}" ]; then
            printf 'routing case %d (%s) from the answers: expected [%s], got [%s]\n' "${i}" "${name}" "${expected}" "${got}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

# Runs sync_pr_labels_from_linked_issues on pull request $1 (with "fields" as $2 to take _PR_FIELDS_LABELS' answers)
# against linked labels $3 (one per line) and prints the labels it adds, one per line.
# shellcheck disable=SC2329  # the stubs are called by the function under test
_labels_added() {
    local pr="$1" mode="${2:-}" linked="$3" log="${TEST_TMP}/label_edits"
    : > "${log}"
    fetch_closing_issue_labels() { printf '%s\n' "${linked}"; }
    gh() {
        [ "$1 $2" = "pr edit" ] && printf '%s\n' "${*: -1}" >> "${log}"
        return 0
    }
    sync_pr_labels_from_linked_issues 42 "${pr}" "${mode}" > /dev/null 2>&1
    cat "${log}"
}

@test "the label sync adds the golden labels for every parity case from the tool's label answers, and nothing when it refuses (#252)" {
    unset ORCHESTRATOR_DOTNET_PREDICATES
    set_repo_context "org/repo"
    local count i name pr linked expected want got known names mode failures=0
    local decoy='{"labels":[{"name":"AI-Work"},{"name":"bug"},{"name":"5"},{"name":"*"},{"name":"Bug"}]}'
    count=$(jq '.prLabelFields | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        name=$(_parity ".prLabelFields[${i}].name")
        # Keep a trailing newline in the case's JSON: a command substitution would drop it
        pr=$(_parity ".prLabelFields[${i}].pr"; printf x)
        pr="${pr%x}"
        linked=$(jq -r ".prLabelFields[${i}].linked[]" "${PARITY_FIXTURE}")
        expected=$(jq -r ".prLabelFields[${i}].added[]" "${PARITY_FIXTURE}")
        known=$(jq -r ".prLabelFields[${i}].labelsKnown" "${PARITY_FIXTURE}")
        names=$(_parity ".prLabelFields[${i}].labelNames"; printf x)
        names="${names%x}"

        # The tool's golden label answer to the pull request's JSON, with or without "fields". Its refusal (the
        # labels are unknown) syncs nothing: since slice 72 there is no jq fallback (#252)
        _PR_FIELDS_LABELS=()
        if [ "${known}" = true ]; then
            # label-names ends each name with a newline, where the fields answer only separates them
            tool_stub_answer 0 "${names}${names:+$'\n'}" discovery github-response-names --field label-names
            want="${expected}"
            # The shell refuses a name holding a control character (GitHub allows none), so syncs nothing
            [[ "${names//$'\n'/}" =~ [[:cntrl:]] ]] && want=""
        else
            tool_stub_answer 3 "" discovery github-response-names --field label-names
            want=""
        fi
        for mode in fields ""; do
            got=$(_labels_added "${pr}" "${mode}" "${linked}")
            if [ "${got}" != "${want}" ]; then
                printf 'label case %d (%s) from the tool (mode [%s]): expected [%s], got [%s]\n' "${i}" "${name}" "${mode}" "${want}" "${got}"
                failures=$((failures + 1))
            fi
        done
        # The golden answers as the tool prints them, on a pull request whose own JSON says otherwise
        if [ "${known}" = true ]; then
            _PR_FIELDS_LABELS=(true "${names}")
            got=$(_labels_added "${decoy}" fields "${linked}")
            if [ "${got}" != "${expected}" ]; then
                printf 'label case %d (%s) from the answers: expected [%s], got [%s]\n' "${i}" "${name}" "${expected}" "${got}"
                failures=$((failures + 1))
            fi
        fi
    done
    [ "${failures}" -eq 0 ]
}
