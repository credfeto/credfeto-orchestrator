#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# Golden parity cases for the Workflow board reads in the .NET rewrite (#252): the jq programs lib/workflow-board runs
# over one GraphQL response, which ORCHESTRATOR_DOTNET_DISCOVERY hands to the tool's discovery board-approved-items,
# board-item-statuses and board-item-card. test/fixtures/board-reads-parity.json holds, for each case, the response
# (a page of the board's items listing, or one item's project cards) and the option or project id, and what the jq
# read gives: for a page, the lines board_approved_page_with_jq or board_item_statuses_page_with_jq print (the
# pagination lines as head -1 and tail -1 give them, empty or listed for the statuses, then the item lines); for a card,
# the presence and option id _wf_read_item_card_with_jq leaves. A case marked "refuses" is one the tool must refuse
# (exit 3), so jq reads it; every other case the tool must answer with exactly the golden.
# This file checks the shell side against the fixture, with the switch off and with a tool that refuses everything,
# and Credfeto.Orchestrator.Commands.Tests (src/) asks the tool the same cases.
#
# The fixture's goldens were recorded from these jq reads; after a change to the cases, regenerate them the same way
# (each case's response through the _with_jq function, the response held as $(...) holds gh's answer) and check the
# tool against them before committing.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

BOARD_READS_FIXTURE="${BATS_TEST_DIRNAME}/fixtures/board-reads-parity.json"

# Prints field $3 (a jq path) of case $2 of collection $1, as raw text without a trailing newline
_br_case() {
    jq -j --argjson i "$2" ".$1[\$i]$3" "${BOARD_READS_FIXTURE}"
}

# Prints the golden lines of page case $2 of collection $1, each ended by a newline
_br_golden_lines() {
    jq -j --argjson i "$2" ".$1[\$i].lines[] | . + \"\\n\"" "${BOARD_READS_FIXTURE}"
}

# A stand-in tool that refuses every response (exit 3), recording each call in ${TEST_TMP}/cmd_calls
make_refusing_board_cmd() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        'cat > /dev/null' \
        'exit 3'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

# Runs page reader $1 (board_approved_page or board_item_statuses_page, or their _with_jq) over page case $3 of
# collection $2 and compares its output with the golden lines; prints a line for each case that differs
_br_check_pages() {
    local reader="$1" collection="$2" count i name page option actual expected failures=0
    count=$(jq ".${collection} | length" "${BOARD_READS_FIXTURE}")
    [ "${count}" -gt 0 ] || return 1
    for ((i = 0; i < count; i++)); do
        name=$(_br_case "${collection}" "${i}" .name)
        page=$(_br_case "${collection}" "${i}" .page)
        option=$(_br_case "${collection}" "${i}" '.optionId // ""')
        expected=$(
            _br_golden_lines "${collection}" "${i}"
            printf x
        )
        actual=$(
            if [ "${collection}" = approvedPages ]; then
                "${reader}" "${page}" "${option}"
            else
                "${reader}" "${page}"
            fi
            printf x
        )
        if [ "${actual}" != "${expected}" ]; then
            printf '%s case %d (%s): expected %q, got %q\n' "${collection}" "${i}" "${name}" "${expected}" "${actual}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

# Runs card reader $1 (_wf_read_item_card or _wf_read_item_card_with_jq) over every card case and compares the
# presence and option id it leaves with the golden; prints a line for each case that differs
_br_check_cards() {
    local reader="$1" count i name response presence opt_id expected failures=0
    count=$(jq '.itemCards | length' "${BOARD_READS_FIXTURE}")
    [ "${count}" -gt 0 ] || return 1
    for ((i = 0; i < count; i++)); do
        name=$(_br_case itemCards "${i}" .name)
        response=$(_br_case itemCards "${i}" .response)
        _WF_PROJECT_ID=$(_br_case itemCards "${i}" .projectId)
        # As _wf_lookup_item_on_board sets them before it reads
        presence=before
        opt_id=""
        "${reader}" "${response}"
        expected="$(_br_case itemCards "${i}" .presence)|$(_br_case itemCards "${i}" .optionId)"
        if [ "${presence}|${opt_id}" != "${expected}" ]; then
            printf 'card case %d (%s): expected %q, got %q\n' "${i}" "${name}" "${expected}" "${presence}|${opt_id}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

@test "the board reads parity fixture has cases the tool answers and cases it refuses in every collection (#252)" {
    local collection
    for collection in approvedPages statusPages itemCards; do
        [ "$(jq "[.${collection}[] | select(.tool == \"answers\")] | length" "${BOARD_READS_FIXTURE}")" -gt 5 ]
        [ "$(jq "[.${collection}[] | select(.tool == \"refuses\")] | length" "${BOARD_READS_FIXTURE}")" -gt 5 ]
        [ "$(jq "[.${collection}[] | select(.tool != \"answers\" and .tool != \"refuses\")] | length" \
            "${BOARD_READS_FIXTURE}")" -eq 0 ]
    done
}

@test "board_approved_page_with_jq gives the golden lines for every approved page parity case (#252)" {
    _br_check_pages board_approved_page_with_jq approvedPages
}

@test "board_item_statuses_page_with_jq gives the golden lines for every status page parity case (#252)" {
    _br_check_pages board_item_statuses_page_with_jq statusPages
}

@test "_wf_read_item_card_with_jq leaves the golden presence and option id for every card parity case (#252)" {
    _br_check_cards _wf_read_item_card_with_jq
}

@test "the board readers give the golden answers with ORCHESTRATOR_DOTNET_DISCOVERY off, without asking the tool (#252)" {
    make_refusing_board_cmd
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    _br_check_pages board_approved_page approvedPages
    _br_check_pages board_item_statuses_page statusPages
    _br_check_cards _wf_read_item_card
    [ ! -f "${TEST_TMP}/cmd_calls" ]
}

@test "the board readers give the golden answers when the tool refuses every response (#252)" {
    make_refusing_board_cmd
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _br_check_pages board_approved_page approvedPages
    _br_check_pages board_item_statuses_page statusPages
    _br_check_cards _wf_read_item_card
    [ "$(grep -c '^discovery board-approved-items --option-id ' "${TEST_TMP}/cmd_calls")" \
        -eq "$(jq '.approvedPages | length' "${BOARD_READS_FIXTURE}")" ]
    [ "$(grep -c '^discovery board-item-statuses$' "${TEST_TMP}/cmd_calls")" \
        -eq "$(jq '.statusPages | length' "${BOARD_READS_FIXTURE}")" ]
    [ "$(grep -c '^discovery board-item-card --project-id ' "${TEST_TMP}/cmd_calls")" \
        -eq "$(jq '.itemCards | length' "${BOARD_READS_FIXTURE}")" ]
}

@test "the board readers give the golden answers when the tool answers each case with its golden (#252)" {
    # A stand-in that answers with the golden output of the case whose response it is given, as the real tool
    # must (Credfeto.Orchestrator.Commands.Tests checks that it does), and refuses the cases marked "refuses"
    make_stub_multiline fake-orchestrator \
        'response=$(cat; printf x); response=${response%x}' \
        'case "$2" in board-approved-items) c=approvedPages; f=page ;; board-item-statuses) c=statusPages; f=page ;; *) c=itemCards; f=response ;; esac' \
        'jq -e -j --arg r "${response}" --arg c "${c}" --arg f "${f}" '"'"'[.[$c][] | select(.[$f] == $r)][0] | select(.tool == "answers") | if $c == "itemCards" then .presence + "\n" + .optionId + "\n" else (.lines | map(. + "\n") | join("")) end'"'"' "'"${BOARD_READS_FIXTURE}"'" || exit 3'
    export ORCHESTRATOR_CMD=fake-orchestrator
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _br_check_pages board_approved_page approvedPages
    _br_check_pages board_item_statuses_page statusPages
    _br_check_cards _wf_read_item_card
}
