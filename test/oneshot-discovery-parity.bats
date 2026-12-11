#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# Golden parity cases for work discovery in the .NET rewrite (#252). test/fixtures/discovery-parity.json
# holds, for each case, what the shell function reads and what it must print and return. This file checks
# pr_field (with pr_has_dependency_update_branch and pr_has_dependency_label), issue_field and
# issue_assigned_to_another (lib/github), pr_json_has_blocked_label and issue_json_has_blocked_label
# (lib/github-status) and sync_pr_labels_from_linked_issues (lib/github) against it, and
# Credfeto.Orchestrator.Commands.Tests (src/) checks the tool against the same file, so a change to what either
# side prints fails that side's own suite until the fixture and the other side agree. The priorities feed, the
# trusted logins, the GitHub health gate and the main loop's list reads have no shell side since slice 73 of ~98:
# the C# tests alone check the tool against their cases.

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

@test "pr_field gives the golden fields for every pull request fields parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_DISCOVERY
    local count i name pr field expected actual failures=0
    local -a fields
    count=$(jq '.prFields | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        name=$(_parity ".prFields[${i}].name")
        # Keep a trailing newline in the case's JSON: a command substitution would drop it
        pr=$(_parity ".prFields[${i}].pr"; printf x)
        pr="${pr%x}"
        _PR_FIELDS=()
        fields=()
        for field in state draft merge-state head-branch title head-sha cross-repository comments dependency-branch \
            dependency-label; do
            fields+=("$(pr_field "${field}" "${pr}" 2> /dev/null)") || true
        done
        expected=$(jq -c ".prFields[${i}].fields" "${PARITY_FIXTURE}")
        actual=$(jq -cn '$ARGS.positional' --args "${fields[@]}")
        if [ "${actual}" != "${expected}" ]; then
            printf 'pull request fields case %d (%s): expected %s, got %s\n' "${i}" "${name}" "${expected}" "${actual}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

@test "issue_field and issue_assigned_to_another give the golden answers for every Issue fields parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_DISCOVERY
    local count i name issue me field expected actual assigned failures=0
    local -a fields
    count=$(jq '.issueFields | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        name=$(_parity ".issueFields[${i}].name")
        # Keep a trailing newline in the case's JSON: a command substitution would drop it
        issue=$(_parity ".issueFields[${i}].issue"; printf x)
        issue="${issue%x}"
        _ISSUE_FIELDS=()
        _ISSUE_FIELDS_ME=""
        fields=()
        for field in state title; do
            fields+=("$(issue_field "${field}" "${issue}" 2> /dev/null)") || true
        done
        expected=$(jq -c ".issueFields[${i}].fields" "${PARITY_FIXTURE}")
        actual=$(jq -cn '$ARGS.positional' --args "${fields[@]}")
        if [ "${actual}" != "${expected}" ]; then
            printf 'Issue fields case %d (%s): expected %s, got %s\n' "${i}" "${name}" "${expected}" "${actual}"
            failures=$((failures + 1))
        fi
        if ! jq -e ".issueFields[${i}].me == null" "${PARITY_FIXTURE}" > /dev/null; then
            me=$(_parity ".issueFields[${i}].me")
            assigned=false
            issue_assigned_to_another "${issue}" "${me}" && assigned=true
            expected=$(jq -c ".issueFields[${i}].assignedToAnother" "${PARITY_FIXTURE}")
            if [ "${assigned}" != "${expected}" ]; then
                printf 'Issue fields case %d (%s): assigned to another expected %s, got %s\n' "${i}" "${name}" "${expected}" "${assigned}"
                failures=$((failures + 1))
            fi
        fi
    done
    [ "${failures}" -eq 0 ]
}

@test "pr_json_assigned_to_another gives the golden answer for every pull request assignee parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_DISCOVERY
    local count i name pr me expected assigned failures=0
    count=$(jq '.prAssignment | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        name=$(_parity ".prAssignment[${i}].name")
        # Keep a trailing newline in the case's JSON: a command substitution would drop it
        pr=$(_parity ".prAssignment[${i}].pr"; printf x)
        pr="${pr%x}"
        me=$(_parity ".prAssignment[${i}].me")
        _PR_FIELDS=()
        _PR_FIELDS_ME=""
        assigned=false
        pr_json_assigned_to_another "${pr}" "${me}" "" fields && assigned=true
        expected=$(jq -c ".prAssignment[${i}].assignedToAnother" "${PARITY_FIXTURE}")
        if [ "${assigned}" != "${expected}" ]; then
            printf 'pull request assignee case %d (%s): expected %s, got %s\n' "${i}" "${name}" "${expected}" "${assigned}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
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

# Runs the shell's auto-merge, review and base branch checks on pull request $1 (with "fields" as $2 to take
# _PR_FIELDS_MERGE's answers) and prints "<auto-merge unset> <review gated> <base asked by pr_should_arm_missing_auto_merge>
# <base asked by set_pr_required_checks> <pipeline finished>", the bases each ended by "|" so a leading or embedded
# newline survives, with no GitHub or board call: the lookups those checks make are stubs that record what they were asked.
# shellcheck disable=SC2329  # the stubs are called by the functions under test
_merge_answers() {
    local pr="$1" mode="${2:-}" unset=false gated=false armed_base="-" required_base="-" finished=false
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
    pr_json_auto_merge_unset "${pr}" "${mode}" && unset=true
    pr_json_review_gated "${pr}" "${mode}" && gated=true
    rm -f "${TEST_TMP}/asked_base"
    pr_should_arm_missing_auto_merge "${pr}" "org/repo" "${mode}" || true
    [ -f "${TEST_TMP}/asked_base" ] && armed_base=$(cat "${TEST_TMP}/asked_base")
    rm -f "${TEST_TMP}/asked_base"
    local pr_json="${pr}" pr_required_checks pr_base_requires_checks pr_required_checks_lookup_failed
    set_pr_required_checks 5 "${mode}"
    [ -f "${TEST_TMP}/asked_base" ] && required_base=$(cat "${TEST_TMP}/asked_base")
    pr_review_pipeline_finished_without_auto_merge "${pr}" 5 "${mode}" && finished=true
    printf '%s %s %s %s %s' "${unset}" "${gated}" "${armed_base}" "${required_base}" "${finished}"
}

@test "the auto-merge, review and base branch checks give the golden answers for every parity case, from jq or from the tool's answers (#252)" {
    unset ORCHESTRATOR_DOTNET_DISCOVERY ORCHESTRATOR_DOTNET_PREDICATES
    local count i name pr unset gated base expected armed_base got failures=0
    local decoy='{"autoMergeRequest":{"mergeMethod":"MERGE"},"reviewDecision":"CHANGES_REQUESTED","baseRefName":"decoy"}'
    count=$(jq '.prMergeFields | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        name=$(_parity ".prMergeFields[${i}].name")
        # Keep a trailing newline in the case's JSON: a command substitution would drop it
        pr=$(_parity ".prMergeFields[${i}].pr"; printf x)
        pr="${pr%x}"
        unset=$(jq -c ".prMergeFields[${i}].autoMergeUnset" "${PARITY_FIXTURE}")
        gated=$(jq -c ".prMergeFields[${i}].reviewGated" "${PARITY_FIXTURE}")
        base=$(_parity ".prMergeFields[${i}].baseBranch"; printf x)
        base="${base%x}"
        # pr_should_arm_missing_auto_merge asks for the base branch only when auto-merge is unset and no review gates it
        armed_base="-"
        [ "${unset}" = true ] && [ "${gated}" = false ] && armed_base="${base}|"
        expected="${unset} ${gated} ${armed_base} ${base}| ${unset}"

        # The shell's own jq, as with the switch off or a refused read
        _PR_FIELDS_MERGE=()
        got=$(_merge_answers "${pr}" fields 2> /dev/null)
        if [ "${got}" != "${expected}" ]; then
            printf 'merge case %d (%s) from jq: expected [%s], got [%s]\n' "${i}" "${name}" "${expected}" "${got}"
            failures=$((failures + 1))
        fi
        # The golden answers as the tool prints them, on a pull request whose own JSON says otherwise
        _PR_FIELDS_MERGE=("${unset}" "${gated}" "${base}")
        got=$(_merge_answers "${decoy}" fields 2> /dev/null)
        if [ "${got}" != "${expected}" ]; then
            printf 'merge case %d (%s) from the answers: expected [%s], got [%s]\n' "${i}" "${name}" "${expected}" "${got}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

# Runs the shell's review-decision, merge-state and placeholder checks on pull request $1 (with "fields" as $2 to take
# _PR_FIELDS_ROUTING's answers) and prints "<changes requested> <review required> <dirty or behind> <placeholder>
# <dependency prompt>", the last for a same-repository dependency branch with no failed check and no trusted comment.
# shellcheck disable=SC2329  # the stubs are called by the functions under test
_routing_answers() {
    local pr="$1" mode="${2:-}" changes=false required=false dirty=false placeholder=false dependency=false
    pr_has_dependency_update_branch() { return 0; }
    pr_json_has_failed_required_check() { return 1; }
    pr_json_has_failed_check_of_unknown_requiredness() { return 1; }
    pr_json_has_unaddressed_review_request "${pr}" "${mode}" && changes=true
    pr_json_needs_review_approval "${pr}" "${mode}" && required=true
    pr_json_dirty_or_behind "${pr}" "${mode}" && dirty=true
    pr_json_has_placeholder_file "${pr}" "${mode}" && placeholder=true
    pr_should_use_dependency_prompt "${pr}" false "${mode}" && dependency=true
    printf '%s %s %s %s %s' "${changes}" "${required}" "${dirty}" "${placeholder}" "${dependency}"
}

@test "the review-decision, merge-state and placeholder checks give the golden answers for every parity case, from the predicates or from the tool's answers (#252)" {
    unset ORCHESTRATOR_DOTNET_DISCOVERY ORCHESTRATOR_DOTNET_PREDICATES
    local count i name pr changes required dirty placeholder dependency expected got failures=0
    local decoy='{"reviewDecision":"CHANGES_REQUESTED","mergeStateStatus":"DIRTY","files":[{"path":".deleteme.now"}]}'
    _PR_FIELDS=()
    count=$(jq '.prRoutingFields | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        name=$(_parity ".prRoutingFields[${i}].name")
        # Keep a trailing newline in the case's JSON: a command substitution would drop it
        pr=$(_parity ".prRoutingFields[${i}].pr"; printf x)
        pr="${pr%x}"
        changes=$(jq -c ".prRoutingFields[${i}].changesRequested" "${PARITY_FIXTURE}")
        required=$(jq -c ".prRoutingFields[${i}].reviewRequired" "${PARITY_FIXTURE}")
        dirty=$(jq -c ".prRoutingFields[${i}].dirtyOrBehind" "${PARITY_FIXTURE}")
        placeholder=$(jq -c ".prRoutingFields[${i}].placeholderFile" "${PARITY_FIXTURE}")
        dependency=false
        [ "${changes}" = false ] && [ "${dirty}" = false ] && [ "${placeholder}" = false ] && dependency=true
        expected="${changes} ${required} ${dirty} ${placeholder} ${dependency}"

        # The shell's own answers, as with the switch off or a refused read: they ask the tool-only predicates
        # (#252), so they run only with a real tool as ORCHESTRATOR_PARITY_CMD
        if [ -n "${ORCHESTRATOR_PARITY_CMD:-}" ]; then
            _PR_FIELDS_ROUTING=()
            got=$(ORCHESTRATOR_CMD="${ORCHESTRATOR_PARITY_CMD}" _routing_answers "${pr}" fields 2> /dev/null)
            if [ "${got}" != "${expected}" ]; then
                printf 'routing case %d (%s) from the predicates: expected [%s], got [%s]\n' "${i}" "${name}" \
                    "${expected}" "${got}"
                failures=$((failures + 1))
            fi
            # Without "fields" the same answers
            got=$(ORCHESTRATOR_CMD="${ORCHESTRATOR_PARITY_CMD}" _routing_answers "${pr}" 2> /dev/null)
            if [ "${got}" != "${expected}" ]; then
                printf 'routing case %d (%s) without fields: expected [%s], got [%s]\n' "${i}" "${name}" \
                    "${expected}" "${got}"
                failures=$((failures + 1))
            fi
        fi
        # The golden answers as the tool prints them, on a pull request whose own JSON says otherwise
        _PR_FIELDS_ROUTING=("${changes}" "${required}" "${dirty}" "${placeholder}")
        got=$(_routing_answers "${decoy}" fields 2> /dev/null)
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
    unset ORCHESTRATOR_DOTNET_DISCOVERY ORCHESTRATOR_DOTNET_PREDICATES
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
