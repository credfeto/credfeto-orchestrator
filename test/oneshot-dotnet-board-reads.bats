#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# ORCHESTRATOR_DOTNET_DISCOVERY (#252) and the Workflow board reads: when on, fetch_board_approved_items and
# fetch_board_item_statuses hand each page gh reads to ORCHESTRATOR_CMD discovery board-approved-items and
# board-item-statuses, and _wf_lookup_item_on_board hands the item's cards to discovery board-item-card, each reading
# the response with jq instead when the tool refuses it (silently), fails or answers in a form the shell cannot read
# (with a warning). test/oneshot-board-reads-parity.bats checks what both sides read.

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

@test "fetch_board_approved_items reads each page with jq while ORCHESTRATOR_DOTNET_DISCOVERY is off (#252)" {
    make_board_gh_stub
    make_board_cmd_stub
    _board_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    run --separate-stderr run_approved
    [ "${status}" -eq 0 ]
    [ "${output}" = "o/r/1" ]
    [ -z "${stderr}" ]
    [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 2 ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
}

@test "fetch_board_approved_items hands each page and the Approved option id to ORCHESTRATOR_CMD discovery board-approved-items when switched on (#252)" {
    make_board_gh_stub
    make_board_cmd_stub
    _board_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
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

@test "fetch_board_approved_items reads a page with jq, without a warning, when ORCHESTRATOR_CMD refuses it (#252)" {
    make_board_gh_stub
    make_board_cmd_stub
    _board_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    printf '3' > "${TEST_TMP}/status"
    run --separate-stderr run_approved
    [ "${status}" -eq 0 ]
    [ "${output}" = "o/r/1" ]
    [ -z "${stderr}" ]
    [ "$(wc -l < "${TEST_TMP}/cmd_args")" -eq 2 ]
}

@test "fetch_board_approved_items reads a page with jq, with a warning, when ORCHESTRATOR_CMD fails or answers badly (#252)" {
    make_board_gh_stub
    make_board_cmd_stub
    _board_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    printf '1' > "${TEST_TMP}/status"
    printf 'false\nfalse\no/r/99\n' > "${TEST_TMP}/answer"
    run --separate-stderr run_approved
    [ "${output}" = "o/r/1" ]
    [[ "${stderr}" == *"discovery board-approved-items failed (exit 1) — reading the board with jq instead"* ]]

    local answer
    printf '0' > "${TEST_TMP}/status"
    for answer in '' 'maybe\nc\n' 'true\n' 'false\nc\n\n' 'false\nc\no/r/99' 'false\nc\no/r/99\n\n'; do
        rm -f "${TEST_TMP}/gh_calls"
        printf '%b' "${answer}" > "${TEST_TMP}/answer"
        _WF_APPROVED_FETCHED=()
        _WF_APPROVED_ITEMS=()
        run --separate-stderr run_approved
        [ "${output}" = "o/r/1" ]
        [[ "${stderr}" == *"discovery board-approved-items printed an answer the shell cannot read — reading the board with jq instead"* ]]
    done
}

@test "fetch_board_approved_items does not ask a tool that lacks discovery board-approved-items (#252)" {
    make_board_gh_stub
    make_board_cmd_stub
    _board_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    ORCHESTRATOR_CMD_CHECKED=1
    ORCHESTRATOR_CMD_CAPABILITIES=$'\ndiscovery queued-items\n'
    run --separate-stderr run_approved
    [ "${output}" = "o/r/1" ]
    [ -z "${stderr}" ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
}

@test "issue_plan_approved reads the board's Approved Issues through ORCHESTRATOR_CMD when switched on (#252)" {
    make_board_gh_stub
    make_board_cmd_stub
    _board_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    printf 'false\nfalse\no/r/7\n' > "${TEST_TMP}/answer"
    run issue_plan_approved o/r 7
    [ "${output}" = "true" ]
    run issue_plan_approved o/r 1
    [ "${output}" = "false" ]
}

@test "fetch_board_item_statuses hands each page to ORCHESTRATOR_CMD discovery board-item-statuses when switched on (#252)" {
    make_board_gh_stub
    make_board_cmd_stub
    _board_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    printf 'true\nc1\nlisted\no/r/7\topt_dev\no/r/8\t\n' > "${TEST_TMP}/answer_1"
    printf 'false\nfalse\nlisted\no/r/9\topt_approved\n' > "${TEST_TMP}/answer_2"
    run --separate-stderr run_statuses
    [ "${status}" -eq 0 ]
    [ "${output}" = $'o/r/7=opt_dev\no/r/8=\no/r/9=opt_approved' ]
    [ -z "${stderr}" ]
    [ "$(cat "${TEST_TMP}/cmd_args")" = $'discovery board-item-statuses\ndiscovery board-item-statuses' ]
    [ "$(cat "${TEST_TMP}/cmd_stdin")" = "${_PAGE_ONE}"$'\n---\n'"${_PAGE_TWO}"$'\n---' ]
}

@test "fetch_board_item_statuses warns of an empty page from the tool's answer as from jq's (#252)" {
    make_board_gh_stub
    make_board_cmd_stub
    _board_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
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

@test "fetch_board_item_statuses reads a page with jq when ORCHESTRATOR_CMD refuses, fails or answers badly (#252)" {
    make_board_gh_stub
    make_board_cmd_stub
    _board_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    printf '3' > "${TEST_TMP}/status"
    run --separate-stderr run_statuses
    [ "${output}" = $'o/r/1=opt_approved\no/r/2=opt_dev' ]
    [ -z "${stderr}" ]

    printf '2' > "${TEST_TMP}/status"
    run --separate-stderr run_statuses
    [ "${output}" = $'o/r/1=opt_approved\no/r/2=opt_dev' ]
    [[ "${stderr}" == *"discovery board-item-statuses failed (exit 2)"* ]]

    local answer
    printf '0' > "${TEST_TMP}/status"
    for answer in 'false\nfalse\n' 'false\nfalse\nnone\n' 'false\nfalse\nlisted\no/r/7\n' 'false\nfalse\nlisted\no/r/7\ta\tb\n' 'false\nfalse\nlisted\n\topt\n'; do
        printf '%b' "${answer}" > "${TEST_TMP}/answer"
        run --separate-stderr run_statuses
        [ "${output}" = $'o/r/1=opt_approved\no/r/2=opt_dev' ]
        [[ "${stderr}" == *"discovery board-item-statuses printed an answer the shell cannot read"* ]]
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

@test "_wf_lookup_item_on_board reads the item's cards with jq while ORCHESTRATOR_DOTNET_DISCOVERY is off (#252)" {
    make_card_gh_stub
    make_board_cmd_stub
    _board_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    run --separate-stderr run_lookup 5
    [ "${output}" = "present|present|opt_dev" ]
    [ -z "${stderr}" ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
}

@test "_wf_lookup_item_on_board hands the item's cards and the board to ORCHESTRATOR_CMD discovery board-item-card when switched on (#252)" {
    make_card_gh_stub
    make_board_cmd_stub
    _board_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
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

@test "_wf_lookup_item_on_board reads the item's cards with jq when ORCHESTRATOR_CMD refuses, fails or answers badly (#252)" {
    make_card_gh_stub
    make_board_cmd_stub
    _board_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    printf '3' > "${TEST_TMP}/status"
    run --separate-stderr run_lookup 5
    [ "${output}" = "present|present|opt_dev" ]
    [ -z "${stderr}" ]

    printf '1' > "${TEST_TMP}/status"
    run --separate-stderr run_lookup 5
    [ "${output}" = "present|present|opt_dev" ]
    [[ "${stderr}" == *"discovery board-item-card failed (exit 1)"* ]]

    local answer
    printf '0' > "${TEST_TMP}/status"
    for answer in '' 'present\n' 'absent\nopt\n' 'maybe\n\n' 'present\na\nb\n' 'unknown\n\n\n'; do
        printf '%b' "${answer}" > "${TEST_TMP}/answer"
        run --separate-stderr run_lookup 5
        [ "${output}" = "present|present|opt_dev" ]
        [[ "${stderr}" == *"discovery board-item-card printed an answer the shell cannot read"* ]]
    done
}

@test "board_substatus_for_item reads a miss's own card through ORCHESTRATOR_CMD when switched on (#252)" {
    make_card_gh_stub
    make_board_cmd_stub
    _board_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _WF_CACHED_REPO=o/r
    _WF_ITEM_STATUS_FETCHED["o/r"]=1
    printf 'present\nopt_approved\n' > "${TEST_TMP}/answer"
    run board_substatus_for_item 5
    [ "${output}" = "Approved" ]
    [ "$(cat "${TEST_TMP}/cmd_args")" = "discovery board-item-card --project-id PVT_board" ]
}
