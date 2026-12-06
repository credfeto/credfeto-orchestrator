#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# Golden parity cases for the reads around the Workflow board writes in the .NET rewrite (#252). The GitHub calls stay
# in the shell; with ORCHESTRATOR_DOTNET_DISCOVERY on, the tool reads their responses: discovery board-response-field
# and board-setup-issue in place of gh's own --jq filter (update_workflow_status, fetch_single_item_workflow_status,
# report_missing_workflow_project, through _wf_gh_read), and board-collaborator-lookup and board-collaborator-invite in
# place of _wf_invite_trusted_collaborators' jq reads. test/fixtures/board-writes-parity.json holds, for each case, the
# response and what the shell's read gives: for a gh read, what real gh prints with the --jq filter and its exit
# status; for a collaborator read, what the _with_jq function prints. A case marked "refuses" is one the tool must
# refuse (exit 3), so the shell reads it its own way; every other case the tool must answer with exactly the golden.
# This file checks the shell side against the fixture, with the switch off, with a tool that refuses everything and
# with one that answers each case with its golden, and Credfeto.Orchestrator.Commands.Tests (src/) asks the tool the
# same cases.
#
# The gh goldens were recorded from real gh (2.106.1) by serving each response from localhost and running
# `gh api <url> --jq <filter>` (WF_TITLE set for the setup issue filter); the collaborator goldens from the _with_jq
# functions below. After a change to the cases, regenerate them the same way and check the tool against them.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

BOARD_WRITES_FIXTURE="${BATS_TEST_DIRNAME}/fixtures/board-writes-parity.json"

# The --jq filter each gh read replaces, by field
declare -gA _BW_FILTERS=(
    ["node-id"]='.node_id'
    ["added-item-id"]='.data.addProjectV2ItemById.item.id'
    ["status-option-id"]='.data.node.fieldValueByName.optionId // empty'
)

# The pattern _wf_gh_read's callers give for each field's answer
declare -gA _BW_PATTERNS=(
    ["node-id"]=$'^[^\n]*\n$'
    ["added-item-id"]=$'^[^\n]*\n$'
    ["status-option-id"]=$'^([^\n]*\n)?$'
)

_BW_SETUP_FILTER='map(select(.title==env.WF_TITLE)) | .[0].number // empty'

# Prints field $3 (a jq path) of case $2 of collection $1, as raw text without a trailing newline
_bw_case() {
    jq -j --argjson i "$2" ".$1[\$i]$3" "${BOARD_WRITES_FIXTURE}"
}

_bw_count() {
    jq ".$1 | length" "${BOARD_WRITES_FIXTURE}"
}

# A gh stand-in for one case: with --jq it prints ${TEST_TMP}/gh_golden and exits with ${TEST_TMP}/gh_status, as real
# gh did for the case's response; without it, it prints ${TEST_TMP}/gh_response, as gh prints a response it fetched.
# Each call is appended to ${TEST_TMP}/gh_calls, one line a call.
make_case_gh_stub() {
    make_stub_multiline gh \
        'printf "%s\n" "$*" >> "${TEST_TMP}/gh_calls"' \
        'case " $* " in' \
        '    *" --jq "*) cat "${TEST_TMP}/gh_golden"; exit "$(cat "${TEST_TMP}/gh_status")" ;;' \
        'esac' \
        'cat "${TEST_TMP}/gh_response"'
}

# A stand-in tool that refuses every response (exit 3), recording each call in ${TEST_TMP}/cmd_calls
make_refusing_cmd() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        'cat > /dev/null' \
        'exit 3'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

# A stand-in tool that answers with the golden output of the case whose response and options it is given, as the real
# tool must (Credfeto.Orchestrator.Commands.Tests checks that it does), and refuses the cases marked "refuses"
make_golden_cmd() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        'response=$(cat; printf x); response=${response%x}' \
        'k=name; v=""; n=""' \
        'case "$2" in' \
        '    board-response-field) c=responseFields; f=response; k=field; v="$4" ;;' \
        '    board-setup-issue) c=setupIssues; f=issues; k=title; v="$4" ;;' \
        '    board-collaborator-lookup) c=collaboratorLookups; f=trusted ;;' \
        '    *) c=collaboratorInvites; f=lookup; k=projectId; v="$4"; n="$6" ;;' \
        'esac' \
        'jq -e -j --arg r "${response}" --arg c "${c}" --arg f "${f}" --arg k "${k}" --arg v "${v}" --arg n "${n}" '"'"'[.[$c][] | select(.[$f] == $r and ($k == "name" or .[$k] == $v) and ($n == "" or (.count | tostring) == $n))][0] | select(.tool == "answers") | .output'"'"' "'"${BOARD_WRITES_FIXTURE}"'" || exit 3'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

# Runs _wf_gh_read over every case of collection $1 (responseFields or setupIssues) against the case gh stub and
# compares what it prints, and its exit status, with the golden; prints a line for each case that differs
_bw_check_gh_reads() {
    local collection="$1" count i name expected actual status golden_status failures=0
    count=$(_bw_count "${collection}")
    [ "${count}" -gt 0 ] || return 1
    make_case_gh_stub
    for ((i = 0; i < count; i++)); do
        name=$(_bw_case "${collection}" "${i}" .name)
        _bw_case "${collection}" "${i}" .output > "${TEST_TMP}/gh_golden"
        _bw_case "${collection}" "${i}" .status > "${TEST_TMP}/gh_status"
        golden_status=$(cat "${TEST_TMP}/gh_status")
        expected="$(
            cat "${TEST_TMP}/gh_golden"
            printf x
        )"
        if [ "${collection}" = responseFields ]; then
            _bw_case "${collection}" "${i}" .response > "${TEST_TMP}/gh_response"
            local field
            field=$(_bw_case "${collection}" "${i}" .field)
            actual=$(
                _wf_gh_read /dev/null board-response-field --field "${field}" "${_BW_FILTERS[${field}]}" \
                    "${_BW_PATTERNS[${field}]}" api graphql -f query=q
                printf '%s.x' "$?"
            )
        else
            _bw_case "${collection}" "${i}" .issues > "${TEST_TMP}/gh_response"
            actual=$(
                WF_TITLE=$(_bw_case "${collection}" "${i}" .title) _wf_gh_read /dev/null board-setup-issue \
                    --title "$(_bw_case "${collection}" "${i}" .title)" "${_BW_SETUP_FILTER}" $'^([0-9]+\n)?$' \
                    issue list --json number,title
                printf '%s.x' "$?"
            )
        fi
        status=${actual%.x}
        status=${status##*[!0-9]}
        actual="${actual%"${status}".x}x"
        if [ "${actual}" != "${expected}" ] || [ "${status}" != "${golden_status}" ]; then
            printf '%s case %d (%s): expected %q (exit %s), got %q (exit %s)\n' "${collection}" "${i}" "${name}" \
                "${expected}" "${golden_status}" "${actual}" "${status}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

# Runs collaborator reader $1 (_wf_collaborator_lookup or its _with_jq) over every lookup case and compares its output
# with the golden; prints a line for each case that differs
_bw_check_lookups() {
    local reader="$1" count i name expected actual failures=0
    count=$(_bw_count collaboratorLookups)
    [ "${count}" -gt 0 ] || return 1
    for ((i = 0; i < count; i++)); do
        name=$(_bw_case collaboratorLookups "${i}" .name)
        expected=$(
            _bw_case collaboratorLookups "${i}" .output
            printf x
        )
        actual=$(
            "${reader}" "$(_bw_case collaboratorLookups "${i}" .trusted)"
            printf x
        )
        if [ "${actual}" != "${expected}" ]; then
            printf 'lookup case %d (%s): expected %q, got %q\n' "${i}" "${name}" "${expected}" "${actual}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

# Runs collaborator reader $1 (_wf_collaborator_invite_input or its _with_jq) over every invite case and compares its
# output with the golden; prints a line for each case that differs
_bw_check_invites() {
    local reader="$1" count i name expected actual failures=0
    count=$(_bw_count collaboratorInvites)
    [ "${count}" -gt 0 ] || return 1
    for ((i = 0; i < count; i++)); do
        name=$(_bw_case collaboratorInvites "${i}" .name)
        expected=$(
            _bw_case collaboratorInvites "${i}" .output
            printf x
        )
        actual=$(
            "${reader}" "$(_bw_case collaboratorInvites "${i}" .lookup)" \
                "$(_bw_case collaboratorInvites "${i}" .projectId)" "$(_bw_case collaboratorInvites "${i}" .count)"
            printf x
        )
        if [ "${actual}" != "${expected}" ]; then
            printf 'invite case %d (%s): expected %q, got %q\n' "${i}" "${name}" "${expected}" "${actual}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

@test "the board writes parity fixture has cases the tool answers and cases it refuses in every collection (#252)" {
    local collection
    for collection in responseFields setupIssues collaboratorLookups collaboratorInvites; do
        [ "$(jq "[.${collection}[] | select(.tool == \"answers\")] | length" "${BOARD_WRITES_FIXTURE}")" -gt 5 ]
        [ "$(jq "[.${collection}[] | select(.tool == \"refuses\")] | length" "${BOARD_WRITES_FIXTURE}")" -gt 5 ]
        [ "$(jq "[.${collection}[] | select(.tool != \"answers\" and .tool != \"refuses\")] | length" \
            "${BOARD_WRITES_FIXTURE}")" -eq 0 ]
    done
    # Every gh read the tool answers is one gh answered without failing
    [ "$(jq '[(.responseFields, .setupIssues)[] | select(.tool == "answers" and .status != 0)] | length' \
        "${BOARD_WRITES_FIXTURE}")" -eq 0 ]
}

@test "_wf_collaborator_lookup_with_jq gives the golden answer for every lookup parity case (#252)" {
    _bw_check_lookups _wf_collaborator_lookup_with_jq
}

@test "_wf_collaborator_invite_input_with_jq gives the golden answer for every invite parity case (#252)" {
    _bw_check_invites _wf_collaborator_invite_input_with_jq
}

@test "the board write reads give the golden answers with ORCHESTRATOR_DOTNET_DISCOVERY off, without asking the tool (#252)" {
    make_refusing_cmd
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    _bw_check_gh_reads responseFields
    _bw_check_gh_reads setupIssues
    _bw_check_lookups _wf_collaborator_lookup
    _bw_check_invites _wf_collaborator_invite_input
    [ ! -f "${TEST_TMP}/cmd_calls" ]
    # Each gh read is the one gh call with its --jq filter, as before #252
    [ "$(grep -c -- ' --jq ' "${TEST_TMP}/gh_calls")" -eq "$(wc -l < "${TEST_TMP}/gh_calls")" ]
    [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq $(($(_bw_count responseFields) + $(_bw_count setupIssues))) ]
}

@test "the board write reads give the golden answers when the tool refuses every response (#252)" {
    make_refusing_cmd
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _bw_check_gh_reads responseFields
    _bw_check_gh_reads setupIssues
    _bw_check_lookups _wf_collaborator_lookup
    _bw_check_invites _wf_collaborator_invite_input
    [ "$(grep -c '^discovery board-response-field --field ' "${TEST_TMP}/cmd_calls")" -eq "$(_bw_count responseFields)" ]
    [ "$(grep -c '^discovery board-setup-issue --title ' "${TEST_TMP}/cmd_calls")" -eq "$(_bw_count setupIssues)" ]
    [ "$(grep -c '^discovery board-collaborator-lookup$' "${TEST_TMP}/cmd_calls")" \
        -eq "$(_bw_count collaboratorLookups)" ]
    [ "$(grep -c '^discovery board-collaborator-invite --project-id ' "${TEST_TMP}/cmd_calls")" \
        -eq "$(_bw_count collaboratorInvites)" ]
    # Each gh read fetched the response once without --jq, then again with it for the refusal
    [ "$(grep -c -- ' --jq ' "${TEST_TMP}/gh_calls")" -eq $(($(_bw_count responseFields) + $(_bw_count setupIssues))) ]
    [ "$(grep -vc -- ' --jq ' "${TEST_TMP}/gh_calls")" -eq $(($(_bw_count responseFields) + $(_bw_count setupIssues))) ]
}

@test "the board write reads give the golden answers when the tool answers each case with its golden (#252)" {
    make_golden_cmd
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _bw_check_gh_reads responseFields
    _bw_check_gh_reads setupIssues
    _bw_check_lookups _wf_collaborator_lookup
    _bw_check_invites _wf_collaborator_invite_input
    # gh ran with --jq only for the cases the tool refuses
    [ "$(grep -c -- ' --jq ' "${TEST_TMP}/gh_calls")" \
        -eq "$(jq '[(.responseFields, .setupIssues)[] | select(.tool == "refuses")] | length' "${BOARD_WRITES_FIXTURE}")" ]
}
