#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# Golden parity cases for work discovery in the .NET rewrite (#252). test/fixtures/discovery-parity.json
# holds, for each case, what the shell function reads (the githubstatus.com summary body, the priorities
# feed's response to each attempt, the repository's collaborators) and what it must print and return.
# This file checks github_incident_open (lib/github-health), fetch_all_priorities, get_trusted_logins
# read_work_list_with_jq, read_work_item_fields_with_jq, item_gate_with_shell, standoff_candidates_with_jq, queued_items_in_repo_with_jq, pr_field (with pr_has_dependency_update_branch and pr_has_dependency_label), issue_field, issue_assigned_to_another and item_json_claimed_by_another (lib/github), pr_json_has_blocked_label and issue_json_has_blocked_label (lib/github-status) and sync_pr_labels_from_linked_issues (lib/github) against it, and Credfeto.Orchestrator.Commands.Tests (src/) checks the tool against the
# same file, so a change to what either side prints fails that side's own suite until the fixture and
# the other side agree. A null body or response means that read fails.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

PARITY_FIXTURE="${BATS_TEST_DIRNAME}/fixtures/discovery-parity.json"

# Prints the value at jq path $1 of the fixture as raw text, without a trailing newline.
_parity() {
    jq -j "$1" "${PARITY_FIXTURE}"
}

# Writes the value at jq path $1 to file $2 as raw text, or removes the file when it is null, so the
# read of that file fails.
_parity_file() {
    if jq -e "$1 == null" "${PARITY_FIXTURE}" > /dev/null; then
        rm -f "$2"
    else
        jq -j "$1" "${PARITY_FIXTURE}" > "$2"
    fi
}

@test "the GitHub health parity lists are lib/globals' lists (#252)" {
    [ "$(jq -c '.githubHealth.components' "${PARITY_FIXTURE}")" = "$(jq -cn '$ARGS.positional' --args "${GITHUB_HEALTH_COMPONENTS[@]}")" ]
    [ "$(jq -c '.githubHealth.seriousImpacts' "${PARITY_FIXTURE}")" = "$(jq -cn '$ARGS.positional' --args "${GITHUB_HEALTH_SERIOUS_IMPACTS[@]}")" ]
    [ "$(jq -c '.githubHealth.outageStatuses' "${PARITY_FIXTURE}")" = "$(jq -cn '$ARGS.positional' --args "${GITHUB_HEALTH_OUTAGE_STATUSES[@]}")" ]
}

@test "github_incident_open prints and returns the golden result for every GitHub health parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_DISCOVERY
    local count i name expected_status expected actual status failures=0
    count=$(jq '.githubHealth.cases | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    GITHUB_STATUS_URL="file://${TEST_TMP}/status.json"
    for ((i = 0; i < count; i++)); do
        name=$(_parity ".githubHealth.cases[${i}].name")
        expected_status=$(_parity ".githubHealth.cases[${i}].status")
        expected=$(_parity ".githubHealth.cases[${i}].output")
        _parity_file ".githubHealth.cases[${i}].body" "${TEST_TMP}/status.json"
        status=0
        actual=$(github_incident_open 2> /dev/null) || status=$?
        if [ "${status}" != "${expected_status}" ] || [ "${actual}" != "${expected}" ]; then
            printf 'GitHub health case %d (%s): expected %s %q, got %s %q\n' "${i}" "${name}" "${expected_status}" "${expected}" "${status}" "${actual}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

# A curl stand-in serving the case's responses in order, one an attempt (resp.1, resp.2, ...): it
# records the URL it was asked for, and a missing response file fails the attempt as an unreachable
# host does.
make_parity_curl_stub() {
    make_stub_multiline curl \
        'n=$(cat "${TEST_TMP}/curl_count" 2> /dev/null || echo 0)' \
        'n=$((n + 1))' \
        'echo "${n}" > "${TEST_TMP}/curl_count"' \
        'printf "%s\n" "${@: -1}" >> "${TEST_TMP}/curl_urls"' \
        '[ -f "${TEST_TMP}/resp.${n}" ] || exit 7' \
        'cat "${TEST_TMP}/resp.${n}"'
}

@test "fetch_all_priorities prints and returns the golden result for every priorities parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_DISCOVERY
    local count i j responses name user expected_status expected expected_url expected_requests actual status failures=0
    make_parity_curl_stub
    make_stub gh 'exit 1'
    PRIORITIES_URL=$(_parity .priorityFeedUrl)
    PRIORITIES_FETCH_RETRY_DELAY_SECS=0
    GH_USER_RETRY_ATTEMPTS=1
    GH_USER_RETRY_DELAY_SECS=0
    count=$(jq '.priorities | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        name=$(_parity ".priorities[${i}].name")
        user=$(_parity ".priorities[${i}].user // \"\"")
        PRIORITIES_FETCH_RETRY_ATTEMPTS=$(_parity ".priorities[${i}].attempts")
        expected_status=$(_parity ".priorities[${i}].status")
        expected=$(_parity ".priorities[${i}].output")
        expected_url=$(_parity ".priorities[${i}].url")
        expected_requests=$(_parity ".priorities[${i}].requests")
        rm -f "${TEST_TMP}"/resp.* "${TEST_TMP}/curl_count" "${TEST_TMP}/curl_urls"
        responses=$(jq '.priorities['"${i}"'].responses | length' "${PARITY_FIXTURE}")
        for ((j = 0; j < responses; j++)); do
            _parity_file ".priorities[${i}].responses[${j}]" "${TEST_TMP}/resp.$((j + 1))"
        done
        _GH_ME="${user}"
        status=0
        actual=$(fetch_all_priorities 2> /dev/null) || status=$?
        if [ "${status}" != "${expected_status}" ] || [ "${actual}" != "${expected}" ] \
            || [ "$(sort -u "${TEST_TMP}/curl_urls")" != "${expected_url}" ] \
            || [ "$(cat "${TEST_TMP}/curl_count")" != "${expected_requests}" ]; then
            printf 'priorities case %d (%s): expected %s %q from %s requests of %s, got %s %q from %s requests of %s\n' \
                "${i}" "${name}" "${expected_status}" "${expected}" "${expected_requests}" "${expected_url}" \
                "${status}" "${actual}" "$(cat "${TEST_TMP}/curl_count")" "$(sort -u "${TEST_TMP}/curl_urls")"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

# A gh stand-in for the collaborators read: it fails the first ${TEST_TMP}/gh_failures calls, then
# prints ${TEST_TMP}/collaborators, one login a line, as gh's --jq '.[].login' does.
make_parity_collaborators_stub() {
    make_stub_multiline gh \
        'n=$(cat "${TEST_TMP}/gh_count" 2> /dev/null || echo 0)' \
        'n=$((n + 1))' \
        'echo "${n}" > "${TEST_TMP}/gh_count"' \
        'printf "%s\n" "$*" >> "${TEST_TMP}/gh_calls"' \
        '[ "${n}" -gt "$(cat "${TEST_TMP}/gh_failures")" ] || exit 1' \
        'cat "${TEST_TMP}/collaborators"'
}

@test "get_trusted_logins prints and returns the golden result for every trusted logins parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_DISCOVERY
    local count i name expected_status expected expected_requests actual status failures=0
    make_parity_collaborators_stub
    GH_COLLABORATORS_RETRY_DELAY_SECS=0
    count=$(jq '.trustedLogins | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        name=$(_parity ".trustedLogins[${i}].name")
        REPO_FULL=$(_parity ".trustedLogins[${i}].repo")
        OWNER=$(_parity ".trustedLogins[${i}].owner")
        WHITELISTED_USERS=$(_parity ".trustedLogins[${i}].whitelist")
        TRUSTED_APPS=$(_parity ".trustedLogins[${i}].apps // \"\"")
        PR_CREATOR_LOGIN=$(_parity ".trustedLogins[${i}].creator")
        GH_COLLABORATORS_RETRY_ATTEMPTS=$(_parity ".trustedLogins[${i}].attempts")
        expected_status=$(_parity ".trustedLogins[${i}].status")
        expected=$(_parity ".trustedLogins[${i}].output")
        expected_requests=$(_parity ".trustedLogins[${i}].requests")
        _parity ".trustedLogins[${i}].failures" > "${TEST_TMP}/gh_failures"
        jq -r ".trustedLogins[${i}].collaborators[]" "${PARITY_FIXTURE}" > "${TEST_TMP}/collaborators"
        rm -f "${TEST_TMP}/gh_count" "${TEST_TMP}/gh_calls"
        _TRUSTED_LOGINS_JSON=""
        status=0
        actual=$(get_trusted_logins 2> /dev/null) || status=$?
        if [ "${status}" != "${expected_status}" ] || [ "${actual}" != "${expected}" ] \
            || [ "$(cat "${TEST_TMP}/gh_count")" != "${expected_requests}" ] \
            || [ "$(sort -u "${TEST_TMP}/gh_calls")" != "api repos/${REPO_FULL}/collaborators --paginate --jq .[].login" ]; then
            printf 'trusted logins case %d (%s): expected %s %q from %s reads, got %s %q from %s reads\n' \
                "${i}" "${name}" "${expected_status}" "${expected}" "${expected_requests}" \
                "${status}" "${actual}" "$(cat "${TEST_TMP}/gh_count")"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

@test "read_work_item_fields_with_jq gives the golden fields for every work items parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_DISCOVERY
    local count i index item_count name items expected actual failures=0
    count=$(jq '.workItems | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        name=$(_parity ".workItems[${i}].name")
        items=$(_parity ".workItems[${i}].items")
        item_count=$(printf '%s' "${items}" | jq 'length')
        _WORK_ITEM_FIELDS=()
        for ((index = 0; index < item_count; index++)); do
            read_work_item_fields_with_jq "${items}" "${index}" 2> /dev/null || true
        done
        expected=$(jq -c ".workItems[${i}].fields" "${PARITY_FIXTURE}")
        actual=$(jq -cn '$ARGS.positional' --args "${_WORK_ITEM_FIELDS[@]+"${_WORK_ITEM_FIELDS[@]}"}")
        if [ "${actual}" != "${expected}" ]; then
            printf 'work items case %d (%s): expected %s, got %s\n' "${i}" "${name}" "${expected}" "${actual}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

@test "read_work_list_with_jq gives the golden count and list for every work list parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_DISCOVERY
    local count i name owner items status list expected actual failures=0
    count=$(jq '.workList | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        name=$(_parity ".workList[${i}].name")
        owner=$(_parity ".workList[${i}].owner")
        items=$(_parity ".workList[${i}].items")
        _WORK_LIST_JSON=""
        _WORK_LIST_COUNT=""
        status=0
        read_work_list_with_jq "${items}" "${owner}" 2> /dev/null || status=$?
        list=""
        if [ -n "${owner}" ]; then
            list="${_WORK_LIST_JSON}"
        fi
        expected=$(jq -c ".workList[${i}] | [.rc, .count, .list]" "${PARITY_FIXTURE}")
        actual=$(jq -cn --argjson rc "${status}" --arg count "${_WORK_LIST_COUNT}" --arg list "${list}" '[$rc, $count, $list]')
        if [ "${actual}" != "${expected}" ]; then
            printf 'work list case %d (%s): expected %s, got %s\n' "${i}" "${name}" "${expected}" "${actual}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

@test "item_gate_with_shell gives the golden gates for every item gates parity case (#252)" {
    local count i k name items n expected actual failures=0
    local -a gates
    count=$(jq '.itemGates | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        name=$(_parity ".itemGates[${i}].name")
        items=$(_parity ".itemGates[${i}].items")
        ORCHESTRATOR_SKIP_REPOS=$(_parity ".itemGates[${i}].skipRepos")
        _SKIP_REPOS_PARSED=0
        gates=()
        if [ "$(printf '%s' "${items}" | jq -r type 2> /dev/null)" = array ]; then
            n=$(printf '%s' "${items}" | jq length)
            _WORK_ITEM_FIELDS=()
            for ((k = 0; k < n; k++)); do
                read_work_item_fields_with_jq "${items}" "${k}" 2> /dev/null || true
                item_gate_with_shell "${_WORK_ITEM_FIELDS[k * 4]}" "${_WORK_ITEM_FIELDS[k * 4 + 1]}" \
                    "${_WORK_ITEM_FIELDS[k * 4 + 2]}" 2> /dev/null
                gates+=("${_ITEM_GATE}")
            done
        fi
        expected=$(jq -c ".itemGates[${i}].gates" "${PARITY_FIXTURE}")
        actual=$(jq -cn '$ARGS.positional' --args "${gates[@]+"${gates[@]}"}")
        if [ "${actual}" != "${expected}" ]; then
            printf 'item gates case %d (%s): expected %s, got %s\n' "${i}" "${name}" "${expected}" "${actual}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

@test "standoff_candidates_with_jq gives the golden candidates for every stand-off parity case (#252)" {
    local count i name prs issue trusted expected actual rc failures=0
    count=$(jq '.standOffCandidates | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        name=$(_parity ".standOffCandidates[${i}].name")
        prs=$(_parity ".standOffCandidates[${i}].prs")
        issue=$(_parity ".standOffCandidates[${i}].issue")
        trusted=$(_parity ".standOffCandidates[${i}].trusted")
        _GH_ME=$(_parity ".standOffCandidates[${i}].me")
        PR_CREATOR_LOGIN=$(_parity ".standOffCandidates[${i}].creator")
        rc=0
        actual=$(standoff_candidates_with_jq "${prs}" "${issue}" "${trusted}" 2> /dev/null) || rc=$?
        if [ "${rc}" -ne 0 ]; then
            actual=null
        else
            actual=$(jq -cn --arg out "${actual}" '$out | if . == "" then [] else split("\n") end')
        fi
        expected=$(jq -c ".standOffCandidates[${i}].candidates" "${PARITY_FIXTURE}")
        if [ "${actual}" != "${expected}" ]; then
            printf 'stand-off candidates case %d (%s): expected %s, got %s\n' "${i}" "${name}" "${expected}" "${actual}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

@test "queued_items_in_repo_with_jq gives the golden lines for every queued items parity case (#252)" {
    local count i name items repo expected actual failures=0
    count=$(jq '.queuedItems | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        name=$(_parity ".queuedItems[${i}].name")
        items=$(_parity ".queuedItems[${i}].items")
        repo=$(_parity ".queuedItems[${i}].repo")
        actual=$(queued_items_in_repo_with_jq "${items}" "${repo}") || true
        actual=$(jq -cn --arg out "${actual}" '$out | if . == "" then [] else split("\n") end')
        expected=$(jq -c ".queuedItems[${i}].lines" "${PARITY_FIXTURE}")
        if [ "${actual}" != "${expected}" ]; then
            printf 'queued items case %d (%s): expected %s, got %s\n' "${i}" "${name}" "${expected}" "${actual}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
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

@test "item_json_claimed_by_another gives the golden answer for every claim label parity case, and a claim stands off an Issue or PR (#2193)" {
    unset ORCHESTRATOR_DOTNET_DISCOVERY
    local count i name item me expected claimed failures=0
    count=$(jq '.claimLabel | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        name=$(_parity ".claimLabel[${i}].name")
        item=$(_parity ".claimLabel[${i}].item")
        me=$(_parity ".claimLabel[${i}].me")
        claimed=false
        item_json_claimed_by_another "${item}" "${me}" && claimed=true
        expected=$(jq -c ".claimLabel[${i}].claimedByAnother" "${PARITY_FIXTURE}")
        if [ "${claimed}" != "${expected}" ]; then
            printf 'claim label case %d (%s): expected %s, got %s\n' "${i}" "${name}" "${expected}" "${claimed}"
            failures=$((failures + 1))
        fi
        # A claim by someone else stands off the item, a maintainer-adopted dependency PR included
        _ISSUE_FIELDS=()
        _PR_FIELDS=()
        if [ "${claimed}" = true ] && ! issue_assigned_to_another "${item}" "${me}"; then
            printf 'claim label case %d (%s): the Issue is not stood off\n' "${i}" "${name}"
            failures=$((failures + 1))
        fi
        if [ "${claimed}" = true ] && ! pr_json_assigned_to_another "${item}" "${me}" '["credfeto"]'; then
            printf 'claim label case %d (%s): the pull request is not stood off\n' "${i}" "${name}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

@test "pr_json_has_blocked_label and issue_json_has_blocked_label give the golden answer for every Blocked parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_DISCOVERY ORCHESTRATOR_DOTNET_CHECKS
    # The golden answers are grep's in C.UTF-8; the cases the tool leaves to the shell depend on the locale
    export LC_ALL=C.UTF-8
    local count i name item expected pr_blocked issue_blocked failures=0
    count=$(jq '.blockedLabel | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        name=$(_parity ".blockedLabel[${i}].name")
        item=$(_parity ".blockedLabel[${i}].item"; printf x)
        item="${item%x}"
        expected=$(jq -c ".blockedLabel[${i}].blocked" "${PARITY_FIXTURE}")
        # With no answer from the tool, "fields" still leaves it to the labels
        _PR_FIELDS_BLOCKED=""
        _ISSUE_FIELDS_BLOCKED=""
        pr_blocked=false
        pr_json_has_blocked_label "${item}" fields && pr_blocked=true
        issue_blocked=false
        issue_json_has_blocked_label "${item}" fields && issue_blocked=true
        if [ "${pr_blocked}" != "${expected}" ] || [ "${issue_blocked}" != "${expected}" ]; then
            printf 'Blocked case %d (%s): expected %s, got %s (pull request) and %s (Issue)\n' "${i}" "${name}" "${expected}" "${pr_blocked}" "${issue_blocked}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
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

@test "the review-decision, merge-state and placeholder checks give the golden answers for every parity case, from jq or from the tool's answers (#252)" {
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

        # The shell's own jq, as with the switch off or a refused read
        _PR_FIELDS_ROUTING=()
        got=$(_routing_answers "${pr}" fields 2> /dev/null)
        if [ "${got}" != "${expected}" ]; then
            printf 'routing case %d (%s) from jq: expected [%s], got [%s]\n' "${i}" "${name}" "${expected}" "${got}"
            failures=$((failures + 1))
        fi
        # Without "fields" the same jq answers
        got=$(_routing_answers "${pr}" 2> /dev/null)
        if [ "${got}" != "${expected}" ]; then
            printf 'routing case %d (%s) without fields: expected [%s], got [%s]\n' "${i}" "${name}" "${expected}" "${got}"
            failures=$((failures + 1))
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

@test "the label sync adds the golden labels for every parity case, from jq or from the tool's label answers (#252)" {
    unset ORCHESTRATOR_DOTNET_DISCOVERY ORCHESTRATOR_DOTNET_PREDICATES
    set_repo_context "org/repo"
    local count i name pr linked expected got known names failures=0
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

        # The shell's own jq, as with the switch off or a refused read
        _PR_FIELDS_LABELS=()
        got=$(_labels_added "${pr}" fields "${linked}")
        if [ "${got}" != "${expected}" ]; then
            printf 'label case %d (%s) from jq: expected [%s], got [%s]\n' "${i}" "${name}" "${expected}" "${got}"
            failures=$((failures + 1))
        fi
        # Without "fields" the same jq answers
        got=$(_labels_added "${pr}" "" "${linked}")
        if [ "${got}" != "${expected}" ]; then
            printf 'label case %d (%s) without fields: expected [%s], got [%s]\n' "${i}" "${name}" "${expected}" "${got}"
            failures=$((failures + 1))
        fi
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
