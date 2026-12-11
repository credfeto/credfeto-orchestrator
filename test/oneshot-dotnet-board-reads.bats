#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# The Workflow board reads (#252): fetch_board_approved_items and fetch_board_item_statuses hand each page gh reads to
# ORCHESTRATOR_CMD discovery board-approved-items and board-item-statuses, and _wf_lookup_item_on_board hands the
# item's cards to discovery board-item-card. Since slice 72 of ~95 there is no switch and no jq fallback: a response
# the tool refuses, fails on or answers in a form the shell cannot read is a failed read, with a warning (no key
# approved, no status listed, an unknown card). What the tool reads is tested in C# (test/fixtures/board-reads-parity.json).

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# Two pages of the board's items listing: the first claims a second, at cursor c1. jq reads Issue 1 as Approved on the
# first page and Issue 2 on the second.
_PAGE_ONE='{"data":{"node":{"items":{"pageInfo":{"endCursor":"c1","hasNextPage":true},"nodes":[{"content":{"number":1,"repository":{"nameWithOwner":"o/r"}},"fieldValues":{"nodes":[{"optionId":"opt_approved","field":{"name":"Status"}}]}}]}}}}'
_PAGE_TWO='{"data":{"node":{"items":{"pageInfo":{"endCursor":"c2","hasNextPage":false},"nodes":[{"content":{"number":2,"repository":{"nameWithOwner":"o/r"}},"fieldValues":{"nodes":[{"optionId":"opt_dev","field":{"name":"Status"}}]}}]}}}}'

# A gh stand-in serving _PAGE_ONE, or _PAGE_TWO when asked for cursor c1, and appending each call to
# ${TEST_TMP}/gh_calls
make_board_gh_stub() {
    printf '%s' "${_PAGE_ONE}" > "${TEST_TMP}/page_one"
    printf '%s' "${_PAGE_TWO}" > "${TEST_TMP}/page_two"
    make_stub_multiline gh \
        'printf "%s\n" "$*" >> "${TEST_TMP}/gh_calls"' \
        'case "$*" in *cursor=c1*) cat "${TEST_TMP}/page_two" ;; *) cat "${TEST_TMP}/page_one" ;; esac'
}

# A stand-in for the tool: appends its arguments (one line a call) to ${TEST_TMP}/cmd_args and its stdin (then ---)
# to ${TEST_TMP}/cmd_stdin; prints ${TEST_TMP}/answer_<n> for its nth call (or ${TEST_TMP}/answer) and exits with
# ${TEST_TMP}/status (0 when absent)
make_board_cmd_stub() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_args"' \
        '{ cat; printf -- "\n---\n"; } >> "${TEST_TMP}/cmd_stdin"' \
        'n=$(wc -l < "${TEST_TMP}/cmd_args")' \
        'if [ -f "${TEST_TMP}/answer_${n}" ]; then cat "${TEST_TMP}/answer_${n}"; elif [ -f "${TEST_TMP}/answer" ]; then cat "${TEST_TMP}/answer"; fi' \
        'exit "$(cat "${TEST_TMP}/status" 2> /dev/null || echo 0)"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

_board_globals() {
    REPO_FULL=o/r
    _WF_PROJECT_ID=PVT_board
    _WF_OPTION_IDS["Approved"]=opt_approved
    _WF_OPTION_IDS["Development"]=opt_dev
}

# Runs fetch_board_approved_items and prints the approved keys, sorted, one a line
run_approved() {
    local key
    fetch_board_approved_items
    for key in "${!_WF_APPROVED_ITEMS[@]}"; do
        printf '%s\n' "${key}"
    done | LC_ALL=C sort
}

# Runs fetch_board_item_statuses and prints each key and option id, sorted, one a line
run_statuses() {
    local key
    fetch_board_item_statuses
    for key in "${!_WF_ITEM_STATUS_OPTION_ID[@]}"; do
        printf '%s=%s\n' "${key}" "${_WF_ITEM_STATUS_OPTION_ID[${key}]}"
    done | LC_ALL=C sort
}

@test "fetch_board_approved_items hands each page and the Approved option id to ORCHESTRATOR_CMD discovery board-approved-items (#252)" {
    make_board_gh_stub
    make_board_cmd_stub
    _board_globals
    # The tool's keys and cursor are used, not jq's: it names Issue 7 and the cursor c9 on the first page
    printf 'true\nc9\no/r/7\no/other/8\n' > "${TEST_TMP}/answer_1"
    printf 'false\nfalse\n' > "${TEST_TMP}/answer_2"
    run --separate-stderr run_approved
    [ "${status}" -eq 0 ]
    [ "${output}" = $'o/other/8\no/r/7' ]
    [ -z "${stderr}" ]
    [ "$(cat "${TEST_TMP}/cmd_args")" = $'discovery board-approved-items --option-id opt_approved\ndiscovery board-approved-items --option-id opt_approved' ]
    [ "$(cat "${TEST_TMP}/cmd_stdin")" = "${_PAGE_ONE}"$'\n---\n'"${_PAGE_ONE}"$'\n---' ]
    [[ "$(sed -n 2p "${TEST_TMP}/gh_calls")" == *"cursor=c9"* ]]
}

@test "fetch_board_approved_items finds nothing approved, and stops, on a page the tool cannot read (#252)" {
    make_board_gh_stub
    make_board_cmd_stub
    _board_globals
    local code
    for code in 3 1; do
        rm -f "${TEST_TMP}/gh_calls" "${TEST_TMP}/cmd_args"
        printf '%s' "${code}" > "${TEST_TMP}/status"
        printf 'true\nc1\no/r/99\n' > "${TEST_TMP}/answer"
        _WF_APPROVED_FETCHED=()
        _WF_APPROVED_ITEMS=()
        run --separate-stderr run_approved
        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [[ "${stderr}" == *"discovery board-approved-items could not read the response (exit ${code})"* ]]
        [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 1 ]
    done

    local answer
    printf '0' > "${TEST_TMP}/status"
    for answer in '' 'maybe\nc\n' 'true\n' 'true\nc1\n\n' 'true\nc1\no/r/99' 'true\nc1\no/r/99\n\n'; do
        rm -f "${TEST_TMP}/gh_calls"
        printf '%b' "${answer}" > "${TEST_TMP}/answer"
        _WF_APPROVED_FETCHED=()
        _WF_APPROVED_ITEMS=()
        run --separate-stderr run_approved
        [ -z "${output}" ]
        [[ "${stderr}" == *"discovery board-approved-items printed an answer the shell cannot read"* ]]
        [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 1 ]
    done
}

@test "issue_plan_approved reads the board's Approved Issues through ORCHESTRATOR_CMD (#252)" {
    make_board_gh_stub
    make_board_cmd_stub
    _board_globals
    printf 'false\nfalse\no/r/7\n' > "${TEST_TMP}/answer"
    run issue_plan_approved o/r 7
    [ "${output}" = "true" ]
    run issue_plan_approved o/r 1
    [ "${output}" = "false" ]
}

@test "fetch_board_item_statuses hands each page to ORCHESTRATOR_CMD discovery board-item-statuses (#252)" {
    make_board_gh_stub
    make_board_cmd_stub
    _board_globals
    printf 'true\nc1\nlisted\no/r/7\topt_dev\no/r/8\t\n' > "${TEST_TMP}/answer_1"
    printf 'false\nfalse\nlisted\no/r/9\topt_approved\n' > "${TEST_TMP}/answer_2"
    run --separate-stderr run_statuses
    [ "${status}" -eq 0 ]
    [ "${output}" = $'o/r/7=opt_dev\no/r/8=\no/r/9=opt_approved' ]
    [ -z "${stderr}" ]
    [ "$(cat "${TEST_TMP}/cmd_args")" = $'discovery board-item-statuses\ndiscovery board-item-statuses' ]
    [ "$(cat "${TEST_TMP}/cmd_stdin")" = "${_PAGE_ONE}"$'\n---\n'"${_PAGE_TWO}"$'\n---' ]
}

@test "fetch_board_item_statuses warns of an empty page the tool reads (#252)" {
    make_board_gh_stub
    make_board_cmd_stub
    _board_globals
    printf 'true\nc1\nempty\n' > "${TEST_TMP}/answer_1"
    printf 'false\nfalse\nlisted\n' > "${TEST_TMP}/answer_2"
    run --separate-stderr run_statuses
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [[ "${stderr}" == *"board listing for o/r returned an empty page"* ]]

    rm -f "${TEST_TMP}/cmd_args" "${TEST_TMP}/gh_calls"
    _WF_ITEM_STATUS_FETCHED=()
    printf 'false\nfalse\nempty\n' > "${TEST_TMP}/answer_1"
    run --separate-stderr run_statuses
    [ -z "${output}" ]
    [ -z "${stderr}" ]
    [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 1 ]
}

@test "fetch_board_item_statuses lists nothing, and stops, from a page the tool cannot read (#252)" {
    make_board_gh_stub
    make_board_cmd_stub
    _board_globals
    local code
    for code in 3 2; do
        rm -f "${TEST_TMP}/gh_calls"
        printf '%s' "${code}" > "${TEST_TMP}/status"
        _WF_ITEM_STATUS_FETCHED=()
        run --separate-stderr run_statuses
        [ -z "${output}" ]
        [[ "${stderr}" == *"discovery board-item-statuses could not read the response (exit ${code})"* ]]
        [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 1 ]
    done

    local answer
    printf '0' > "${TEST_TMP}/status"
    for answer in 'true\nc1\n' 'true\nc1\nnone\n' 'true\nc1\nlisted\no/r/7\n' 'true\nc1\nlisted\no/r/7\ta\tb\n' 'true\nc1\nlisted\n\topt\n'; do
        rm -f "${TEST_TMP}/gh_calls"
        printf '%b' "${answer}" > "${TEST_TMP}/answer"
        _WF_ITEM_STATUS_FETCHED=()
        run --separate-stderr run_statuses
        [ -z "${output}" ]
        [[ "${stderr}" == *"discovery board-item-statuses printed an answer the shell cannot read"* ]]
        [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 1 ]
    done
}

# A gh stand-in for the item's own cards: the item has a card on PVT_board with option opt_dev
make_card_gh_stub() {
    printf '%s' '{"data":{"repository":{"issueOrPullRequest":{"projectItems":{"nodes":[{"project":{"id":"PVT_board"},"fieldValueByName":{"optionId":"opt_dev"}}]}}}}}' \
        > "${TEST_TMP}/card"
    make_stub_multiline gh \
        'printf "%s\n" "$*" >> "${TEST_TMP}/gh_calls"' \
        'cat "${TEST_TMP}/card"'
}

# Runs _wf_lookup_item_on_board for item $1 directly (so its records survive) and prints its presence, then the
# presence and option id it recorded
run_lookup() {
    local presence
    presence=$(_wf_lookup_item_on_board "$1")
    _wf_lookup_item_on_board "$1" > /dev/null
    printf '%s|%s|%s' "${presence}" "${_WF_ITEM_BOARD_PRESENCE["o/r/$1"]:-}" "${_WF_ITEM_STATUS_OPTION_ID["o/r/$1"]:-}"
}

@test "_wf_lookup_item_on_board hands the item's cards and the board to ORCHESTRATOR_CMD discovery board-item-card (#252)" {
    make_card_gh_stub
    make_board_cmd_stub
    _board_globals
    printf 'present\nopt_tool\n' > "${TEST_TMP}/answer"
    run --separate-stderr run_lookup 5
    [ "${output}" = "present|present|opt_tool" ]
    [ -z "${stderr}" ]
    [ "$(head -1 "${TEST_TMP}/cmd_args")" = "discovery board-item-card --project-id PVT_board" ]
    [ "$(sed -n 1p "${TEST_TMP}/cmd_stdin")" = "$(cat "${TEST_TMP}/card")" ]

    rm -f "${TEST_TMP}/cmd_args"
    printf 'present\n\n' > "${TEST_TMP}/answer"
    run run_lookup 6
    [ "${output}" = "present|present|" ]

    printf 'absent\n\n' > "${TEST_TMP}/answer"
    run run_lookup 7
    [ "${output}" = "absent|absent|" ]

    printf 'unknown\n\n' > "${TEST_TMP}/answer"
    run run_lookup 8
    [ "${output}" = "unknown|unknown|" ]
}

@test "_wf_lookup_item_on_board leaves the card unknown when the tool cannot read the item's cards (#252)" {
    make_card_gh_stub
    make_board_cmd_stub
    _board_globals
    local code n=5
    for code in 3 1; do
        printf '%s' "${code}" > "${TEST_TMP}/status"
        printf 'present\nopt_tool\n' > "${TEST_TMP}/answer"
        run --separate-stderr run_lookup "${n}"
        [ "${output}" = "unknown|unknown|" ]
        [[ "${stderr}" == *"discovery board-item-card could not read the response (exit ${code})"* ]]
        n=$((n + 1))
    done

    local answer
    printf '0' > "${TEST_TMP}/status"
    for answer in '' 'present\n' 'absent\nopt\n' 'maybe\n\n' 'present\na\nb\n' 'unknown\n\n\n'; do
        printf '%b' "${answer}" > "${TEST_TMP}/answer"
        run --separate-stderr run_lookup "${n}"
        [ "${output}" = "unknown|unknown|" ]
        [[ "${stderr}" == *"discovery board-item-card printed an answer the shell cannot read"* ]]
        n=$((n + 1))
    done
}

@test "board_substatus_for_item reads a miss's own card through ORCHESTRATOR_CMD (#252)" {
    make_card_gh_stub
    make_board_cmd_stub
    _board_globals
    _WF_CACHED_REPO=o/r
    _WF_ITEM_STATUS_FETCHED["o/r"]=1
    printf 'present\nopt_approved\n' > "${TEST_TMP}/answer"
    run board_substatus_for_item 5
    [ "${output}" = "Approved" ]
    [ "$(cat "${TEST_TMP}/cmd_args")" = "discovery board-item-card --project-id PVT_board" ]
}
