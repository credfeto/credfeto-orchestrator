#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here
# shellcheck disable=SC2329  # functions overridden in test bodies are invoked indirectly by the code under test

# ORCHESTRATOR_DOTNET_DISCOVERY (#252) and the Workflow board writes: every GitHub call, and so every board write,
# stays in the shell. When on, update_workflow_status, fetch_single_item_workflow_status and
# report_missing_workflow_project run gh without its --jq filter and hand the response to ORCHESTRATOR_CMD discovery
# board-response-field or board-setup-issue (through _wf_gh_read), and _wf_invite_trusted_collaborators hands the
# trusted logins and the user-node lookup to discovery board-collaborator-lookup and board-collaborator-invite. A
# response the tool refuses (silently), fails on or answers in a form the shell cannot read (with a warning) is
# fetched again with the --jq filter, or read with jq. These tests check that the gh calls, the writes among them,
# are the same with the switch off and on. test/oneshot-board-writes-parity.bats checks what both sides read.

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

@test "update_workflow_status makes the same gh calls, the board writes among them, with the switch off and on, for every status (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    local status off on
    for status in "${_WF_STATUS_ORDER[@]}"; do
        ORCHESTRATOR_DOTNET_DISCOVERY=0
        update_workflow_status Issue 42 "${status}" > /dev/null 2>&1
        grep -q -- ' --jq .node_id$' "${TEST_TMP}/gh_calls"
        off=$(take_gh_calls_without_filters)
        ORCHESTRATOR_DOTNET_DISCOVERY=1
        update_workflow_status Issue 42 "${status}" > /dev/null 2>&1
        [ "$(grep -c -- ' --jq ' "${TEST_TMP}/gh_calls")" -eq 0 ]
        on=$(take_gh_calls_without_filters)
        [ "${off}" = "${on}" ]
        [ "$(printf '%s\n' "${on}" | wc -l)" -eq 3 ]
        [[ "${on}" == *"-f p=PVT_board -f i=PVTI_item -f f=PVTSSF_status -f v=${_WF_OPTION_IDS[${status}]}" ]]
    done
    [ "$(grep -c '^discovery board-response-field --field node-id$' "${TEST_TMP}/cmd_args")" -eq 10 ]
    [ "$(grep -c '^discovery board-response-field --field added-item-id$' "${TEST_TMP}/cmd_args")" -eq 10 ]
    [ ! -f "${TEST_TMP}/invalidated" ]
}

@test "update_workflow_status hands gh's responses to the tool and writes what it reads (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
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

@test "update_workflow_status fetches again with the filter, without a warning, when the tool refuses (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    printf '3' > "${TEST_TMP}/status"
    run --separate-stderr update_workflow_status Issue 42 Approved
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 5 ]
    [ "$(grep -c -- ' --jq ' "${TEST_TMP}/gh_calls")" -eq 2 ]
    [[ "$(tail -1 "${TEST_TMP}/gh_calls")" == *"-f i=PVTI_item -f f=PVTSSF_status -f v=${_WF_OPTION_IDS[Approved]}" ]]
}

@test "update_workflow_status fetches again with the filter, with a warning, when the tool fails or answers badly (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    printf '1' > "${TEST_TMP}/status"
    run --separate-stderr update_workflow_status Issue 42 Approved
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"fake-orchestrator discovery board-response-field failed (exit 1) — calling gh with its --jq filter instead"* ]]
    [[ "$(tail -1 "${TEST_TMP}/gh_calls")" == *"-f i=PVTI_item -f f=PVTSSF_status -f v=${_WF_OPTION_IDS[Approved]}" ]]

    rm -f "${TEST_TMP}/status" "${TEST_TMP}/gh_calls"
    printf 'N_a\nN_b\n' > "${TEST_TMP}/answer_board-response-field_node-id"
    run --separate-stderr update_workflow_status Issue 42 Approved
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"fake-orchestrator discovery board-response-field printed an answer the shell cannot read — calling gh with its --jq filter instead"* ]]
    [[ "$(sed -n 3p "${TEST_TMP}/gh_calls")" == *"-f c=N_node" ]]
}

@test "update_workflow_status does not ask a tool that lacks discovery board-response-field (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    ORCHESTRATOR_CMD_CHECKED=1
    ORCHESTRATOR_CMD_CAPABILITIES=$'\ndiscovery board-item-card\n'
    run --separate-stderr update_workflow_status Issue 42 Approved
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    [ "$(grep -c -- ' --jq ' "${TEST_TMP}/gh_calls")" -eq 2 ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
}

@test "update_workflow_status keeps gh's error and drops the project cache when addProjectV2ItemById fails, switched on (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    printf 'GraphQL: Could not resolve to a node' > "${TEST_TMP}/fail_add"
    run --separate-stderr update_workflow_status Issue 42 Approved
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"Workflow: failed to add Issue #42 to project — GraphQL: Could not resolve to a node — skipping board update"* ]]
    [ "$(cat "${TEST_TMP}/invalidated")" = invalidated ]
    # No field write, and the failed response never reached the tool
    [ "$(grep -c updateProjectV2ItemFieldValue "${TEST_TMP}/gh_calls")" -eq 0 ]
    [ "$(wc -l < "${TEST_TMP}/cmd_args")" -eq 1 ]
}

@test "update_workflow_status warns and writes nothing when the node id read fails, switched on (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    printf 'HTTP 404' > "${TEST_TMP}/fail_node"
    run --separate-stderr update_workflow_status Issue 42 Approved
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"Workflow: failed to get node ID for Issue #42 — skipping board update"* ]]
    [[ "${stderr}" != *"HTTP 404"* ]]
    [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 1 ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
}

@test "fetch_single_item_workflow_status makes the same gh calls and reads the same status with the switch off and on (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    local off on
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    [ "$(fetch_single_item_workflow_status PullRequest 42)" = Development ]
    off=$(take_gh_calls_without_filters)
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    [ "$(fetch_single_item_workflow_status PullRequest 42)" = Development ]
    on=$(take_gh_calls_without_filters)
    [ "${off}" = "${on}" ]
    [ "$(printf '%s\n' "${on}" | wc -l)" -eq 3 ]
    [ "$(grep -c '^discovery board-response-field --field status-option-id$' "${TEST_TMP}/cmd_args")" -eq 1 ]
}

@test "fetch_single_item_workflow_status reads Unknown for a card with no status, switched on (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    printf '{"data":{"node":{"fieldValueByName":null}}}' > "${TEST_TMP}/card"
    printf '' > "${TEST_TMP}/answer_board-response-field_status-option-id"
    run --separate-stderr fetch_single_item_workflow_status Issue 42
    [ "${output}" = Unknown ]
    [ -z "${stderr}" ]
    [ "$(grep -c -- ' --jq ' "${TEST_TMP}/gh_calls")" -eq 0 ]
    grep -q '"fieldValueByName":null' "${TEST_TMP}/cmd_stdin"
}

@test "fetch_single_item_workflow_status reads Unknown when addProjectV2ItemById fails, switched on (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    printf 'boom' > "${TEST_TMP}/fail_add"
    run --separate-stderr fetch_single_item_workflow_status Issue 42
    [ "${output}" = Unknown ]
    [ -z "${stderr}" ]
    [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 2 ]
}

@test "report_missing_workflow_project makes the same gh calls with the switch off and on (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    local off on
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    report_missing_workflow_project > /dev/null 2>&1
    off=$(take_gh_calls_without_filters)
    _WF_REPORTED_REPOS=""
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    report_missing_workflow_project > /dev/null 2>&1
    on=$(take_gh_calls_without_filters)
    [ "${off}" = "${on}" ]
    [ "$(printf '%s\n' "${on}" | grep -c '^issue create --repo o/r --title Workflow project setup required --label AI-Work --body ')" -eq 1 ]
    [ "$(grep -c "^discovery board-setup-issue --title ${WF_SETUP_ISSUE_TITLE}$" "${TEST_TMP}/cmd_args")" -eq 1 ]
}

@test "report_missing_workflow_project files nothing when the tool reads an open setup issue (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    printf '[{"number":12,"title":"%s"}]' "${WF_SETUP_ISSUE_TITLE}" > "${TEST_TMP}/issues"
    printf '12\n' > "${TEST_TMP}/answer_board-setup-issue"
    report_missing_workflow_project
    [ "$(grep -c 'issue create' "${TEST_TMP}/gh_calls")" -eq 0 ]
    [ "${_WF_REPORTED_REPOS}" = " o/r" ]
    grep -q '"number":12' "${TEST_TMP}/cmd_stdin"
}

@test "report_missing_workflow_project's filter still sees WF_TITLE when the tool refuses (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    printf '3' > "${TEST_TMP}/status"
    printf '[{"number":5,"title":"other"},{"number":12,"title":"%s"}]' "${WF_SETUP_ISSUE_TITLE}" > "${TEST_TMP}/issues"
    report_missing_workflow_project
    [ "$(grep -c -- ' --jq ' "${TEST_TMP}/gh_calls")" -eq 1 ]
    [ "$(grep -c 'issue create' "${TEST_TMP}/gh_calls")" -eq 0 ]
    [ "${_WF_REPORTED_REPOS}" = " o/r" ]
}

@test "_wf_invite_trusted_collaborators sends the same lookup and the same invite with the switch off and on (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    local off on off_input on_input
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    _wf_invite_trusted_collaborators PVT_board > /dev/null 2>&1
    off=$(take_gh_calls_without_filters)
    off_input=$(
        cat "${TEST_TMP}/gh_input"
        printf x
    )
    rm -f "${TEST_TMP}/gh_input"
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _wf_invite_trusted_collaborators PVT_board > /dev/null 2>&1
    on=$(take_gh_calls_without_filters)
    on_input=$(
        cat "${TEST_TMP}/gh_input"
        printf x
    )
    [ "${off}" = "${on}" ]
    [ "${off_input}" = "${on_input}" ]
    [ "$(printf '%s\n' "${on}" | sed -n 1p)" = 'api graphql -f query=query{u0:user(login:"a"){id}u1:user(login:"b"){id}}' ]
    [[ "${on_input}" == *'"c":[{"userId":"U_a","role":"WRITER"},{"userId":"U_b","role":"WRITER"}]}}'$'\n'x ]]
    grep -q '^discovery board-collaborator-lookup$' "${TEST_TMP}/cmd_args"
    grep -q '^discovery board-collaborator-invite --project-id PVT_board --count 2$' "${TEST_TMP}/cmd_args"
}

@test "_wf_invite_trusted_collaborators reads with jq, sending the same invite, when the tool refuses (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    printf '3' > "${TEST_TMP}/status"
    run --separate-stderr _wf_invite_trusted_collaborators PVT_board
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 2 ]
    [ "$(cat "${TEST_TMP}/gh_input")" = "$(cat "${TEST_TMP}/answer_board-collaborator-invite")" ]
}

@test "_wf_invite_trusted_collaborators makes no gh call when the tool counts no login to invite (#252)" {
    make_board_writes_gh_stub
    make_board_writes_cmd_stub
    _board_writes_globals
    ORCHESTRATOR_DOTNET_DISCOVERY=1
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
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    printf '' > "${TEST_TMP}/answer_board-collaborator-invite"
    run --separate-stderr _wf_invite_trusted_collaborators PVT_board
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 1 ]

    rm -f "${TEST_TMP}/gh_calls"
    printf 'not json\n' > "${TEST_TMP}/answer_board-collaborator-invite"
    run --separate-stderr _wf_invite_trusted_collaborators PVT_board
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"fake-orchestrator discovery board-collaborator-invite printed an answer the shell cannot read — reading the user-node lookup with jq instead"* ]]
    [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 2 ]
}
