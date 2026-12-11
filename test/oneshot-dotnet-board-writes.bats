#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here
# shellcheck disable=SC2329  # functions overridden in test bodies are invoked indirectly by the code under test

# The Workflow board writes (#252): every GitHub call, and so every board write, stays in the shell.
# update_workflow_status, fetch_single_item_workflow_status and report_missing_workflow_project run gh without a --jq
# filter and hand the response to ORCHESTRATOR_CMD discovery board-response-field or board-setup-issue (through
# _wf_gh_read), and _wf_invite_trusted_collaborators hands the trusted logins and the user-node lookup to discovery
# board-collaborator-lookup and board-collaborator-invite. Since slice 72 of ~95 there is no switch and no fallback: a
# response the tool refuses, fails on or answers in a form the shell cannot read is a failed read, with a warning, and
# the write it was for is skipped. What the tool reads is tested in C# (test/fixtures/board-writes-parity.json).

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# A gh stand-in for the board writes. Each call is appended to ${TEST_TMP}/gh_calls (its arguments, one line a call)
# and a call with --input - also appends its stdin to ${TEST_TMP}/gh_input. It answers each read with a response
# (${TEST_TMP}/<name> overrides the default), through jq when called with --jq <filter> as gh applies its own filter,
# and fails (exit 1, the file's text on stderr) a call whose ${TEST_TMP}/fail_<name> exists.
make_board_writes_gh_stub() {
    make_stub_multiline gh \
        'printf "%s\n" "$*" >> "${TEST_TMP}/gh_calls"' \
        'filter=""; prev=""' \
        'for a; do [ "${prev}" = --jq ] && filter="${a}"; prev="${a}"; done' \
        'case "$*" in' \
        '    *"repos/o/r/issues/"* | *"repos/o/r/pulls/"*) name=node; raw="{\"node_id\":\"N_node\",\"number\":42}" ;;' \
        '    *addProjectV2ItemById*) name=add; raw="{\"data\":{\"addProjectV2ItemById\":{\"item\":{\"id\":\"PVTI_item\"}}}}" ;;' \
        '    *fieldValueByName*) name=card; raw="{\"data\":{\"node\":{\"fieldValueByName\":{\"optionId\":\"opt_dev\"}}}}" ;;' \
        '    *updateProjectV2ItemFieldValue*) name=field; raw="{\"data\":{}}" ;;' \
        '    *"issue list"*) name=issues; raw="[]" ;;' \
        '    *"issue create"*) name=create; raw="https://github.com/o/r/issues/7" ;;' \
        '    *"query{u0"*) name=lookup; raw="{\"data\":{\"u0\":{\"id\":\"U_a\"},\"u1\":{\"id\":\"U_b\"}}}" ;;' \
        '    *"--input -"*) name=invite; raw="{}"; cat >> "${TEST_TMP}/gh_input" ;;' \
        '    *) exit 9 ;;' \
        'esac' \
        'if [ -f "${TEST_TMP}/fail_${name}" ]; then cat "${TEST_TMP}/fail_${name}" >&2; exit 1; fi' \
        '[ -f "${TEST_TMP}/${name}" ] && raw=$(cat "${TEST_TMP}/${name}")' \
        'if [ -n "${filter}" ]; then printf "%s" "${raw}" | jq -r "${filter}"; else printf "%s\n" "${raw}"; fi'
}

# A stand-in for the tool: appends its arguments (one line a call) to ${TEST_TMP}/cmd_args and its stdin (then ---)
# to ${TEST_TMP}/cmd_stdin; prints ${TEST_TMP}/answer_<read>_<first option value>, or ${TEST_TMP}/answer_<read>, and
# exits with ${TEST_TMP}/status (0 when absent)
make_board_writes_cmd_stub() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_args"' \
        '{ cat; printf -- "\n---\n"; } >> "${TEST_TMP}/cmd_stdin"' \
        'if [ -f "${TEST_TMP}/answer_$2_$4" ]; then cat "${TEST_TMP}/answer_$2_$4"; elif [ -f "${TEST_TMP}/answer_$2" ]; then cat "${TEST_TMP}/answer_$2"; fi' \
        'exit "$(cat "${TEST_TMP}/status" 2> /dev/null || echo 0)"'
    export ORCHESTRATOR_CMD=fake-orchestrator
    # The answers the tool gives for the stand-in gh's default responses
    printf 'N_node\n' > "${TEST_TMP}/answer_board-response-field_node-id"
    printf 'PVTI_item\n' > "${TEST_TMP}/answer_board-response-field_added-item-id"
    printf 'opt_dev\n' > "${TEST_TMP}/answer_board-response-field_status-option-id"
    printf '' > "${TEST_TMP}/answer_board-setup-issue"
    printf '2\nquery{u0:user(login:"a"){id}u1:user(login:"b"){id}}\n' > "${TEST_TMP}/answer_board-collaborator-lookup"
    jq -c -n --arg q 'mutation($p:ID!,$c:[ProjectV2Collaborator!]!){updateProjectV2Collaborators(input:{projectId:$p,collaborators:$c}){collaborators(first:5){nodes{...on User{login}}}}}' \
        '{query:$q,variables:{p:"PVT_board",c:[{userId:"U_a",role:"WRITER"},{userId:"U_b",role:"WRITER"}]}}' \
        > "${TEST_TMP}/answer_board-collaborator-invite"
}

_board_writes_globals() {
    set_repo_context "o/r"
    _WF_PROJECT_ID=PVT_board
    _WF_STATUS_FIELD_ID=PVTSSF_status
    local i
    for ((i = 0; i < ${#_WF_STATUS_ORDER[@]}; i++)); do
        _WF_OPTION_IDS["${_WF_STATUS_ORDER[i]}"]="opt_${i}"
    done
    _WF_OPTION_IDS["Development"]=opt_dev
    discover_or_create_workflow_project() { return 0; }
    invalidate_project_cache() { printf 'invalidated\n' >> "${TEST_TMP}/invalidated"; }
    get_trusted_logins() { printf '%s' '["copilot-pull-request-reviewer","a","","b"]'; }
}

# The gh calls so far with any --jq filter taken off the end, then cleared
take_gh_calls_without_filters() {
    sed 's/ --jq .*$//' "${TEST_TMP}/gh_calls"
    rm -f "${TEST_TMP}/gh_calls"
}

@test "update_workflow_status makes its gh calls without a --jq filter, the board write last, for every status (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    local status calls
    for status in "${_WF_STATUS_ORDER[@]}"; do
        update_workflow_status Issue 42 "${status}" > /dev/null 2>&1
        [ "$(grep -c -- ' --jq ' "${TEST_TMP}/gh_calls")" -eq 0 ]
        calls=$(take_gh_calls_without_filters)
        [ "$(printf '%s\n' "${calls}" | wc -l)" -eq 3 ]
        [ "$(printf '%s\n' "${calls}" | sed -n 1p)" = "api repos/o/r/issues/42" ]
        [[ "${calls}" == *"-f p=PVT_board -f i=PVTI_item -f f=PVTSSF_status -f v=${_WF_OPTION_IDS[${status}]}" ]]
    done
    [ "$(grep -c '^discovery board-response-field --field node-id$' "${TEST_TMP}/cmd_args")" -eq 10 ]
    [ "$(grep -c '^discovery board-response-field --field added-item-id$' "${TEST_TMP}/cmd_args")" -eq 10 ]
    [ ! -f "${TEST_TMP}/invalidated" ]
}

@test "update_workflow_status hands gh's responses to the tool and writes what it reads (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    printf 'N_other\n' > "${TEST_TMP}/answer_board-response-field_node-id"
    printf 'PVTI_other\n' > "${TEST_TMP}/answer_board-response-field_added-item-id"
    run --separate-stderr update_workflow_status PullRequest 7 Planning
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    [ "$(sed -n 1p "${TEST_TMP}/gh_calls")" = "api repos/o/r/pulls/7" ]
    [[ "$(sed -n 2p "${TEST_TMP}/gh_calls")" == *"-f c=N_other" ]]
    [[ "$(sed -n 3p "${TEST_TMP}/gh_calls")" == *"-f i=PVTI_other -f f=PVTSSF_status -f v=${_WF_OPTION_IDS[Planning]}" ]]
    # The tool read the responses gh printed
    grep -q '"node_id":"N_node"' "${TEST_TMP}/cmd_stdin"
    grep -q '"id":"PVTI_item"' "${TEST_TMP}/cmd_stdin"
}

@test "update_workflow_status writes nothing, with a warning, when the tool cannot read the node id response (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    local code
    for code in 3 1; do
        rm -f "${TEST_TMP}/gh_calls"
        printf '%s' "${code}" > "${TEST_TMP}/status"
        run --separate-stderr update_workflow_status Issue 42 Approved
        [ "${status}" -eq 0 ]
        [[ "${stderr}" == *"fake-orchestrator discovery board-response-field could not read the response (exit ${code})"* ]]
        [[ "${stderr}" == *"Workflow: failed to get node ID for Issue #42 — skipping board update"* ]]
        [ "$(cat "${TEST_TMP}/gh_calls")" = "api repos/o/r/issues/42" ]
    done
}

@test "update_workflow_status writes nothing when the tool answers badly, and drops the project cache for the added item (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    printf 'N_a\nN_b\n' > "${TEST_TMP}/answer_board-response-field_node-id"
    run --separate-stderr update_workflow_status Issue 42 Approved
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"fake-orchestrator discovery board-response-field printed an answer the shell cannot read"* ]]
    [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 1 ]

    rm -f "${TEST_TMP}/gh_calls"
    printf 'N_node\n' > "${TEST_TMP}/answer_board-response-field_node-id"
    printf 'PVTI_a\nPVTI_b\n' > "${TEST_TMP}/answer_board-response-field_added-item-id"
    run --separate-stderr update_workflow_status Issue 42 Approved
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"Workflow: failed to add Issue #42 to project — skipping board update"* ]]
    [ "$(cat "${TEST_TMP}/invalidated")" = invalidated ]
    [ "$(grep -c updateProjectV2ItemFieldValue "${TEST_TMP}/gh_calls")" -eq 0 ]
}

@test "update_workflow_status keeps gh's error and drops the project cache when addProjectV2ItemById fails (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    printf 'GraphQL: Could not resolve to a node' > "${TEST_TMP}/fail_add"
    run --separate-stderr update_workflow_status Issue 42 Approved
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"Workflow: failed to add Issue #42 to project — GraphQL: Could not resolve to a node — skipping board update"* ]]
    [ "$(cat "${TEST_TMP}/invalidated")" = invalidated ]
    # No field write, and the failed response never reached the tool
    [ "$(grep -c updateProjectV2ItemFieldValue "${TEST_TMP}/gh_calls")" -eq 0 ]
    [ "$(wc -l < "${TEST_TMP}/cmd_args")" -eq 1 ]
}

@test "update_workflow_status warns and writes nothing when the node id read fails (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    printf 'HTTP 404' > "${TEST_TMP}/fail_node"
    run --separate-stderr update_workflow_status Issue 42 Approved
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"Workflow: failed to get node ID for Issue #42 — skipping board update"* ]]
    [[ "${stderr}" != *"HTTP 404"* ]]
    [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 1 ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
}

@test "fetch_single_item_workflow_status makes its gh calls without a --jq filter and reads the status the tool reads (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    [ "$(fetch_single_item_workflow_status PullRequest 42)" = Development ]
    [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 3 ]
    [ "$(grep -c -- ' --jq ' "${TEST_TMP}/gh_calls")" -eq 0 ]
    [ "$(grep -c '^discovery board-response-field --field status-option-id$' "${TEST_TMP}/cmd_args")" -eq 1 ]

    rm -f "${TEST_TMP}/gh_calls"
    printf 'opt_2\n' > "${TEST_TMP}/answer_board-response-field_status-option-id"
    [ "$(fetch_single_item_workflow_status PullRequest 42)" = "${_WF_STATUS_ORDER[2]}" ]
}

@test "fetch_single_item_workflow_status reads Unknown when the tool cannot read a response (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    printf '3' > "${TEST_TMP}/status"
    run --separate-stderr fetch_single_item_workflow_status PullRequest 42
    [ "${output}" = Unknown ]
    [[ "${stderr}" == *"discovery board-response-field could not read the response (exit 3)"* ]]
    [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 1 ]
}

@test "fetch_single_item_workflow_status reads Unknown for a card with no status (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    printf '{"data":{"node":{"fieldValueByName":null}}}' > "${TEST_TMP}/card"
    printf '' > "${TEST_TMP}/answer_board-response-field_status-option-id"
    run --separate-stderr fetch_single_item_workflow_status Issue 42
    [ "${output}" = Unknown ]
    [ -z "${stderr}" ]
    [ "$(grep -c -- ' --jq ' "${TEST_TMP}/gh_calls")" -eq 0 ]
    grep -q '"fieldValueByName":null' "${TEST_TMP}/cmd_stdin"
}

@test "fetch_single_item_workflow_status reads Unknown when addProjectV2ItemById fails (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    printf 'boom' > "${TEST_TMP}/fail_add"
    run --separate-stderr fetch_single_item_workflow_status Issue 42
    [ "${output}" = Unknown ]
    [ -z "${stderr}" ]
    [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 2 ]
}

@test "report_missing_workflow_project files the setup issue when the tool reads no open one (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    report_missing_workflow_project > /dev/null 2>&1
    [ "$(grep -c -- ' --jq ' "${TEST_TMP}/gh_calls")" -eq 0 ]
    [[ "$(sed -n 1p "${TEST_TMP}/gh_calls")" == "issue list --state open --search repo:o/r ${WF_SETUP_ISSUE_TITLE} in:title --limit 100 --json number,title" ]]
    [ "$(grep -c '^issue create --repo o/r --title Workflow project setup required --label AI-Work --body ' "${TEST_TMP}/gh_calls")" -eq 1 ]
    [ "$(grep -c "^discovery board-setup-issue --title ${WF_SETUP_ISSUE_TITLE}$" "${TEST_TMP}/cmd_args")" -eq 1 ]
    [ "${_WF_REPORTED_REPOS}" = " o/r" ]
}

@test "report_missing_workflow_project files nothing when the tool reads an open setup issue (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    printf '[{"number":12,"title":"%s"}]' "${WF_SETUP_ISSUE_TITLE}" > "${TEST_TMP}/issues"
    printf '12\n' > "${TEST_TMP}/answer_board-setup-issue"
    report_missing_workflow_project
    [ "$(grep -c 'issue create' "${TEST_TMP}/gh_calls")" -eq 0 ]
    [ "${_WF_REPORTED_REPOS}" = " o/r" ]
    grep -q '"number":12' "${TEST_TMP}/cmd_stdin"
}

@test "report_missing_workflow_project files nothing when the tool cannot read the issue list (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    printf '3' > "${TEST_TMP}/status"
    run --separate-stderr report_missing_workflow_project
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"discovery board-setup-issue could not read the response (exit 3)"* ]]
    [ "$(grep -c 'issue create' "${TEST_TMP}/gh_calls")" -eq 0 ]
    [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 1 ]
}

@test "_wf_invite_trusted_collaborators sends the lookup and the invite the tool builds (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    local input
    _wf_invite_trusted_collaborators PVT_board > /dev/null 2>&1
    input=$(
        cat "${TEST_TMP}/gh_input"
        printf x
    )
    [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 2 ]
    [ "$(sed -n 1p "${TEST_TMP}/gh_calls")" = 'api graphql -f query=query{u0:user(login:"a"){id}u1:user(login:"b"){id}}' ]
    [ "$(sed -n 2p "${TEST_TMP}/gh_calls")" = 'api graphql --input -' ]
    [ "${input}" = "$(cat "${TEST_TMP}/answer_board-collaborator-invite")"$'\n'x ]
    [ "$(sed -n 1p "${TEST_TMP}/cmd_stdin")" = '["a","","b"]' ]
    grep -q '^discovery board-collaborator-lookup$' "${TEST_TMP}/cmd_args"
    grep -q '^discovery board-collaborator-invite --project-id PVT_board --count 2$' "${TEST_TMP}/cmd_args"
}

@test "_wf_invite_trusted_collaborators makes no gh call, with a warning, when the tool cannot read the trusted logins (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    printf '3' > "${TEST_TMP}/status"
    run --separate-stderr _wf_invite_trusted_collaborators PVT_board
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"discovery board-collaborator-lookup could not read the response (exit 3)"* ]]
    [ ! -f "${TEST_TMP}/gh_calls" ]
}

@test "_wf_invite_trusted_collaborators makes no gh call when the tool counts no login to invite (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    printf '0\n' > "${TEST_TMP}/answer_board-collaborator-lookup"
    run --separate-stderr _wf_invite_trusted_collaborators PVT_board
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    [ ! -f "${TEST_TMP}/gh_calls" ]
}

@test "_wf_invite_trusted_collaborators sends no invite when the tool finds no node id, and warns of a bad answer (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    printf '' > "${TEST_TMP}/answer_board-collaborator-invite"
    run --separate-stderr _wf_invite_trusted_collaborators PVT_board
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 1 ]

    rm -f "${TEST_TMP}/gh_calls"
    printf 'not json\n' > "${TEST_TMP}/answer_board-collaborator-invite"
    run --separate-stderr _wf_invite_trusted_collaborators PVT_board
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"fake-orchestrator discovery board-collaborator-invite printed an answer the shell cannot read"* ]]
    [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 1 ]
}
