#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2154  # stderr is set by run --separate-stderr

# Tests lib/project-status: converting a board's built-in Status field to the ten workflow states
# (#1519). A gh stub answers each GraphQL request (sent as a JSON body on stdin) from fixture
# files, and logs every request, so each test can check which steps ran and in what order. The
# board reads and request bodies are the .NET tool's (#252): the tool stub (test/tool_stub.bash)
# answers them as a minimal tool would, and the reads themselves are tested in C#.

load test_helper
bats_require_minimum_version 1.5.0

setup() {
    setup_isolated_env
    # shellcheck source=../lib/core disable=SC1091
    source "${REPO_ROOT}/lib/core"
    export PROJECT_STATUS_READBACK_DELAY_SECS=0
    # shellcheck source=../lib/project-status disable=SC1091
    source "${REPO_ROOT}/lib/project-status"
    setup_tool_stub
    FIX="${TEST_TMP}/fixtures"
    mkdir -p "${FIX}"
    export FIX
    : > "${FIX}/gh.log"
    # The two item reads (before copying, and the read-back) are served from items-1.json and
    # items-2.json in turn.
    # shellcheck disable=SC2016  # the stub body expands at stub run time
    make_stub_multiline gh \
        'body=$(cat)' \
        'printf "%s\n" "${body}" >> "${FIX}/gh.log"' \
        'op=other' \
        'case "${body}" in' \
        '    *deleteProjectV2Workflow*) op=delete-workflow ;;' \
        '    *deleteProjectV2Field*) op=delete-field ;;' \
        '    *updateProjectV2ItemFieldValue*) op=set-item ;;' \
        '    *updateProjectV2Field*) op=update-field ;;' \
        '    *"items(first:100"*) op=items ;;' \
        '    *"fields(first:50)"*) op=project ;;' \
        'esac' \
        '[ ! -f "${FIX}/fail-${op}" ] || { printf "boom: %s\n" "${op}" >&2; exit 1; }' \
        '[ ! -f "${FIX}/gone-${op}" ] || { printf "{\"data\":null,\"errors\":[{\"type\":\"NOT_FOUND\",\"message\":\"Could not resolve to a node with the global id of '"'"'X'"'"'.\"}]}"; printf "gh: Could not resolve to a node with the global id of '"'"'X'"'"'.\n" >&2; exit 1; }' \
        'case "${op}" in' \
        '    project) cat "${FIX}/project.json" ;;' \
        '    update-field) cat "${FIX}/update-field.json" ;;' \
        '    items) n=$(( $(cat "${FIX}/items.count" 2>/dev/null || printf 0) + 1 )); printf "%s" "${n}" > "${FIX}/items.count"; f="${FIX}/items-${n}.json"; [ -f "${f}" ] || f=$(ls "${FIX}"/items-*.json | sort -V | tail -1); cat "${f}" ;;' \
        '    set-item) printf "{\"data\":{\"updateProjectV2ItemFieldValue\":{\"projectV2Item\":{\"id\":\"x\"}}}}" ;;' \
        '    delete-field) printf "{\"data\":{\"deleteProjectV2Field\":{\"projectV2Field\":{\"id\":\"x\"}}}}" ;;' \
        '    delete-workflow) printf "{\"data\":{\"deleteProjectV2Workflow\":{\"deletedWorkflowId\":\"x\"}}}" ;;' \
        '    *) exit 1 ;;' \
        'esac'
}

teardown() {
    cleanup_stubs
}

# The ten states as Status options with ids S0..S9, for a converted board.
all_states_json() {
    project_status_names | jq -R . | jq -sc 'to_entries | map({id: "S\(.key)", name: .value, color: "GRAY", description: ""})'
}

# Writes project.json: $1 the Status options, $2 the Workflow Status field or null, $3 the workflows.
write_project() {
    jq -cn --argjson s "$1" --argjson l "$2" --argjson w "$3" \
        '{data: {node: {fields: {nodes: ([{id: "F_STATUS", name: "Status", options: $s}] + (if $l == null then [] else [$l] end))}, workflows: {nodes: $w}}}}' \
        > "${FIX}/project.json"
}

# Writes items-N.json: $1 N, $2 a JSON array of [id, legacy, status] or [id, legacy, status, state]
# entries, state being the issue or pull request state (OPEN, CLOSED or MERGED; none for a draft).
write_items() {
    jq -cn --argjson i "$2" '{data: {node: {items: {pageInfo: {hasNextPage: false, endCursor: null}, nodes: [$i[] | {id: .[0], content: (if .[3] == null then {} else {state: .[3]} end), legacy: (if .[1] == null then null else {name: .[1]} end), status: (if .[2] == null then null else {name: .[2]} end)}]}}}}' \
        > "${FIX}/items-$1.json"
}

# The response updateProjectV2Field returns: the ten states, keeping the old built-in ids.
write_update_result() {
    jq -cn --argjson s "$(all_states_json)" \
        '{data: {updateProjectV2Field: {projectV2Field: {id: "F_STATUS", name: "Status", options: ($s | map(if .name == "Not Started" then .id = "B_TODO" elif .name == "Development" then .id = "B_PROG" elif .name == "Complete" then .id = "B_DONE" else . end))}}}}' \
        > "${FIX}/update-field.json"
}

NEW_BOARD_STATUS='[{"id":"B_TODO","name":"Todo","color":"GREEN","description":"x"},{"id":"B_PROG","name":"In Progress","color":"YELLOW","description":"x"},{"id":"B_DONE","name":"Done","color":"PURPLE","description":"x"}]'
LEGACY_FIELD='{"id":"F_LEGACY","name":"Workflow Status","options":[{"id":"L1","name":"Approved"}]}'
PR_LINKED='[{"id":"W_ADD","name":"Item added to project","enabled":true},{"id":"W_LINK","name":"Pull request linked to issue","enabled":true}]'

@test "project_status_names lists the ten workflow states in board order" {
    run project_status_names
    [ "${status}" -eq 0 ]
    [ "${output}" = $'Not Started\nPlanning\nApproved\nDevelopment\nAI Simplify\nAI Review\nAI Security Review\nAI Coverage\nHuman Review\nComplete' ]
}

@test "project_status_is_converted is true only with all ten states, no Workflow Status field and no enabled PR-linked workflow" {
    local states
    states=$(all_states_json)
    project_status_is_converted "$(jq -cn --argjson s "${states}" '{status: {options: $s}, legacy: null, workflows: []}')"
    run project_status_is_converted "$(jq -cn --argjson s "${states}" --argjson l "${LEGACY_FIELD}" '{status: {options: $s}, legacy: $l, workflows: []}')"
    [ "${status}" -eq 1 ]
    run project_status_is_converted "$(jq -cn --argjson s "${states}" --argjson w "${PR_LINKED}" '{status: {options: $s}, legacy: null, workflows: $w}')"
    [ "${status}" -eq 1 ]
    run project_status_is_converted "$(jq -cn --argjson s "${NEW_BOARD_STATUS}" '{status: {options: $s}, legacy: null, workflows: []}')"
    [ "${status}" -eq 1 ]
}

@test "the options input renames Todo, In Progress and Done by id and adds the other seven, in board order (#1519)" {
    run _ps_options_input "$(jq -cn --argjson o "${NEW_BOARD_STATUS}" '{id: "F", options: $o}')"
    [ "${status}" -eq 0 ]
    [ "$(printf '%s' "${output}" | jq -r 'map(.name) | join(",")')" = "Not Started,Planning,Approved,Development,AI Simplify,AI Review,AI Security Review,AI Coverage,Human Review,Complete" ]
    [ "$(printf '%s' "${output}" | jq -r 'map(.id // "new") | join(",")')" = "B_TODO,new,new,B_PROG,new,new,new,new,new,B_DONE" ]
}

@test "the options input keeps an option that is not a workflow state, after the ten, and keeps an existing state's id and look (#1519)" {
    run _ps_options_input '{"id":"F","options":[{"id":"K1","name":"Planning","color":"RED","description":"mine"},{"id":"X1","name":"Banana","color":"YELLOW","description":"b"}]}'
    [ "${status}" -eq 0 ]
    [ "$(printf '%s' "${output}" | jq -c '.[1]')" = '{"id":"K1","name":"Planning","color":"RED","description":"mine"}' ]
    [ "$(printf '%s' "${output}" | jq -c '.[10]')" = '{"id":"X1","name":"Banana","color":"YELLOW","description":"b"}' ]
    [ "$(printf '%s' "${output}" | jq 'length')" -eq 11 ]
}

@test "project_status_convert converts a new project: renames and adds the options, deletes the PR-linked workflow, sets the field (#1519)" {
    write_project "${NEW_BOARD_STATUS}" null "${PR_LINKED}"
    write_update_result
    # Called directly, as the callers do, so the globals it sets are visible here.
    project_status_convert "P1" 2> /dev/null
    [ "$(printf '%s' "${PROJECT_STATUS_FIELD}" | jq -r '.id')" = "F_STATUS" ]
    [ "$(printf '%s' "${PROJECT_STATUS_FIELD}" | jq -r '[.options[] | select(.name == "Not Started") | .id] | first')" = "B_TODO" ]
    [ -z "${PROJECT_STATUS_FAILED_STEP}" ]
    grep -q 'updateProjectV2Field(' "${FIX}/gh.log"
    grep -q '"w":"W_LINK"' "${FIX}/gh.log"
    [ "$(grep -c 'W_ADD' "${FIX}/gh.log")" -eq 0 ]
    [ "$(grep -c 'deleteProjectV2Field' "${FIX}/gh.log")" -eq 0 ]
}

@test "project_status_convert on a converted board makes one read and no change (#1519)" {
    write_project "$(all_states_json)" null '[{"id":"W_ADD","name":"Item added to project","enabled":true}]'
    project_status_convert "P1" 2> /dev/null
    [ "$(wc -l < "${FIX}/gh.log")" -eq 1 ]
    [ "$(printf '%s' "${PROJECT_STATUS_FIELD}" | jq -r '.options | length')" -eq 10 ]
}

@test "project_status_convert keeps the failed step when the option update, run in a subshell, is refused (#1519)" {
    write_project "${NEW_BOARD_STATUS}" null '[]'
    touch "${FIX}/fail-update-field"
    project_status_convert "P1" 2> /dev/null || true
    [ "${PROJECT_STATUS_FAILED_STEP}" = "renaming and adding the Status options" ]
    [ -z "${PROJECT_STATUS_FIELD}" ]
}

@test "project_status_convert copies Workflow Status values onto Status and only then deletes the old field (#1519)" {
    write_project "${NEW_BOARD_STATUS}" "${LEGACY_FIELD}" "${PR_LINKED}"
    write_update_result
    write_items 1 '[["I1","Approved","Not Started"],["I2",null,"Not Started"],["I3","Complete","Complete"]]'
    write_items 2 '[["I1","Approved","Approved"],["I2",null,"Not Started"],["I3","Complete","Complete"]]'
    run --separate-stderr project_status_convert "P1"
    [ "${status}" -eq 0 ]
    # Only I1 differed, so only it is set.
    [ "$(grep -c 'updateProjectV2ItemFieldValue' "${FIX}/gh.log")" -eq 1 ]
    grep -q '"i":"I1"' "${FIX}/gh.log"
    # The field is deleted after the read-back (the second items read).
    [ "$(grep -n 'deleteProjectV2Field' "${FIX}/gh.log" | cut -d: -f1)" -gt "$(grep -n 'items(first:100' "${FIX}/gh.log" | tail -1 | cut -d: -f1)" ]
    grep -q '"f":"F_LEGACY"' "${FIX}/gh.log"
}

@test "project_status_convert sets every closed or merged item to Complete, whatever its Workflow Status said (#1519)" {
    # The repository owner: "Anything closed before the convert should be marked as complete".
    write_project "${NEW_BOARD_STATUS}" "${LEGACY_FIELD}" '[]'
    write_update_result
    write_items 1 '[["I_MERGED","Human Review","Complete","MERGED"],["I_CLOSED","Planning","Complete","CLOSED"],["I_NONE",null,"Not Started","CLOSED"],["I_OPEN","Development","Not Started","OPEN"]]'
    write_items 2 '[["I_MERGED","Human Review","Complete","MERGED"],["I_CLOSED","Planning","Complete","CLOSED"],["I_NONE",null,"Complete","CLOSED"],["I_OPEN","Development","Development","OPEN"]]'
    run --separate-stderr project_status_convert "P1"
    [ "${status}" -eq 0 ]
    # Merged and closed items already on the renamed Done (Complete) need no write; the closed one
    # with no Workflow Status and the open one each get one.
    [ "$(grep -c 'updateProjectV2ItemFieldValue' "${FIX}/gh.log")" -eq 2 ]
    grep 'updateProjectV2ItemFieldValue' "${FIX}/gh.log" | grep -q '"i":"I_NONE","f":"F_STATUS","o":"B_DONE"'
    grep 'updateProjectV2ItemFieldValue' "${FIX}/gh.log" | grep -q '"i":"I_OPEN","f":"F_STATUS","o":"B_PROG"'
    [ "$(grep 'updateProjectV2ItemFieldValue' "${FIX}/gh.log" | grep -c 'I_MERGED\|I_CLOSED')" -eq 0 ]
    grep -q '"f":"F_LEGACY"' "${FIX}/gh.log"
}

@test "project_status_convert moves a closed item off a stale in-progress value onto Complete (#1519)" {
    write_project "$(all_states_json)" "${LEGACY_FIELD}" '[]'
    write_items 1 '[["I1","Human Review","Human Review","MERGED"]]'
    write_items 2 '[["I1","Human Review","Complete","MERGED"]]'
    run --separate-stderr project_status_convert "P1"
    [ "${status}" -eq 0 ]
    grep 'updateProjectV2ItemFieldValue' "${FIX}/gh.log" | grep -q '"i":"I1","f":"F_STATUS","o":"S9"'
}

@test "the item read asks for each item's issue or pull request state and treats a draft as open (#1519)" {
    write_items 1 '[["I1",null,null,"MERGED"],["I2",null,null,"CLOSED"],["I3",null,null,"OPEN"],["I4",null,null]]'
    run _ps_read_items "P1"
    [ "${status}" -eq 0 ]
    [ "$(printf '%s\n' "${output}" | jq -rs 'map("\(.id)=\(.closed)") | join(",")')" = "I1=true,I2=true,I3=false,I4=false" ]
    grep -q 'content{... on Issue{state} ... on PullRequest{state}}' "${FIX}/gh.log"
}

@test "project_status_convert keeps the Workflow Status field when a value does not read back, and names the step (#1519)" {
    # Two read-backs still retry once before giving up; the default 20 is tested on its own below.
    # shellcheck disable=SC2034  # read by lib/project-status
    PROJECT_STATUS_READBACK_ATTEMPTS=2
    write_project "$(all_states_json)" "${LEGACY_FIELD}" '[]'
    write_items 1 '[["I1","Approved","Not Started"]]'
    write_items 2 '[["I1","Approved","Not Started"]]'
    run --separate-stderr project_status_convert "P1"
    [ "${status}" -eq 1 ]
    [ "$(grep -c 'deleteProjectV2Field' "${FIX}/gh.log")" -eq 0 ]
    [[ "${stderr}" == *"checking the copied values"* ]]
}

@test "project_status_convert reads the copied values back again when GitHub still shows the old ones, then deletes the old field (#1519)" {
    # Seen on the credfeto/scratch canary: a read straight after the copy still returned the values
    # from before it, because GitHub's reads lag its writes.
    write_project "$(all_states_json)" "${LEGACY_FIELD}" '[]'
    write_items 1 '[["I1","Approved","Not Started"]]'
    write_items 2 '[["I1","Approved","Not Started"]]'
    write_items 3 '[["I1","Approved","Approved"]]'
    run --separate-stderr project_status_convert "P1"
    [ "${status}" -eq 0 ]
    [ "$(grep -c 'items(first:100' "${FIX}/gh.log")" -eq 3 ]
    grep -q '"f":"F_LEGACY"' "${FIX}/gh.log"
    # Each wait says what it is waiting for, so a pause in the log is explained.
    [[ "${stderr}" == *"for GitHub to show the copied values (read 1 of 20 still differs)"* ]]
}

@test "the read-back waits 15 seconds between reads by default (#1519)" {
    run bash -c 'unset PROJECT_STATUS_READBACK_DELAY_SECS; source "$1"; source "$2"; printf "%s" "${PROJECT_STATUS_READBACK_DELAY_SECS}"' _ "${REPO_ROOT}/lib/core" "${REPO_ROOT}/lib/project-status"
    [ "${output}" = "15" ]
}

@test "the read-back makes 20 attempts by default, and falls back to 20 for an invalid value (#1523)" {
    run bash -c 'unset PROJECT_STATUS_READBACK_ATTEMPTS; source "$1"; source "$2"; printf "%s" "${PROJECT_STATUS_READBACK_ATTEMPTS}"' _ "${REPO_ROOT}/lib/core" "${REPO_ROOT}/lib/project-status"
    [ "${output}" = "20" ]
    run bash -c 'PROJECT_STATUS_READBACK_ATTEMPTS=banana; source "$1"; source "$2"; printf "%s" "${PROJECT_STATUS_READBACK_ATTEMPTS}"' _ "${REPO_ROOT}/lib/core" "${REPO_ROOT}/lib/project-status"
    [ "${output}" = "20" ]
}

@test "project_status_convert gives up after PROJECT_STATUS_READBACK_ATTEMPTS reads that still differ (#1519)" {
    # shellcheck disable=SC2034  # read by lib/project-status
    PROJECT_STATUS_READBACK_ATTEMPTS=3
    write_project "$(all_states_json)" "${LEGACY_FIELD}" '[]'
    write_items 1 '[["I1","Approved","Not Started"]]'
    run --separate-stderr project_status_convert "P1"
    [ "${status}" -eq 1 ]
    # One read before copying, then three read-backs.
    [ "$(grep -c 'items(first:100' "${FIX}/gh.log")" -eq 4 ]
    [[ "${stderr}" == *"after 3 read(s)"* ]]
    [ "$(grep -c 'deleteProjectV2Field' "${FIX}/gh.log")" -eq 0 ]
}

@test "project_status_convert keeps the Workflow Status field when an item's value is not a workflow state (#1519)" {
    write_project "$(all_states_json)" "${LEGACY_FIELD}" '[]'
    write_items 1 '[["I1","Banana",null]]'
    run --separate-stderr project_status_convert "P1"
    [ "${status}" -eq 1 ]
    [ "$(grep -c 'deleteProjectV2Field' "${FIX}/gh.log")" -eq 0 ]
    [ "$(grep -c 'updateProjectV2ItemFieldValue' "${FIX}/gh.log")" -eq 0 ]
    [[ "${stderr}" == *'"Banana", which is not a Status option'* ]]
}

@test "project_status_convert reports the step and makes no later change when the option update is refused (#1519)" {
    write_project "${NEW_BOARD_STATUS}" "${LEGACY_FIELD}" "${PR_LINKED}"
    touch "${FIX}/fail-update-field"
    run --separate-stderr project_status_convert "P1"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"renaming and adding the Status options"* ]]
    [[ "${stderr}" == *"boom: update-field"* ]]
    [ "$(grep -c 'items(first:100\|deleteProjectV2' "${FIX}/gh.log")" -eq 0 ]
}

@test "project_status_convert treats a field or workflow GitHub no longer finds as already deleted (#1519)" {
    # Seen on the credfeto/scratch canary: a read shortly after a conversion still listed the deleted
    # Workflow Status field, so a re-run tried to delete it again.
    write_project "$(all_states_json)" "${LEGACY_FIELD}" "${PR_LINKED}"
    write_items 1 '[["I1","Approved","Approved"]]'
    touch "${FIX}/gone-delete-field" "${FIX}/gone-delete-workflow"
    project_status_convert "P1" 2> /dev/null
    [ -z "${PROJECT_STATUS_FAILED_STEP}" ]
    [ "$(printf '%s' "${PROJECT_STATUS_FIELD}" | jq -r '.id')" = "F_STATUS" ]
}

@test "project_status_convert still fails on any other refusal of a delete (#1519)" {
    write_project "$(all_states_json)" "${LEGACY_FIELD}" '[]'
    write_items 1 '[["I1","Approved","Approved"]]'
    touch "${FIX}/fail-delete-field"
    run --separate-stderr project_status_convert "P1"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"boom: delete-field"* ]]
    [[ "${stderr}" == *"deleting the Workflow Status field"* ]]
}

@test "project_status_convert sets PROJECT_STATUS_FAILED_STEP for the caller's message (#1519)" {
    write_project "$(all_states_json)" null "${PR_LINKED}"
    touch "${FIX}/fail-delete-workflow"
    project_status_convert "P1" > /dev/null 2>&1 || true
    [ "${PROJECT_STATUS_FAILED_STEP}" = 'deleting the "Pull request linked to issue" workflow' ]
}

@test "project_status_convert fails when the project has no built-in Status field (#1519)" {
    printf '%s' '{"data":{"node":{"fields":{"nodes":[]},"workflows":{"nodes":[]}}}}' > "${FIX}/project.json"
    run --separate-stderr project_status_convert "P1"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"no built-in Status field"* ]]
}

@test "project_status_convert treats a response that carries errors as a failure (#1519)" {
    write_project "${NEW_BOARD_STATUS}" null '[]'
    printf '%s' '{"data":{"updateProjectV2Field":null},"errors":[{"message":"Resource not accessible"}]}' > "${FIX}/update-field.json"
    run --separate-stderr project_status_convert "P1"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"Resource not accessible"* ]]
}

@test "the item read pages through every page of a large board (#1519)" {
    printf '%s' '{"data":{"node":{"items":{"pageInfo":{"hasNextPage":true,"endCursor":"C1"},"nodes":[{"id":"I1","legacy":null,"status":null}]}}}}' > "${FIX}/items-1.json"
    printf '%s' '{"data":{"node":{"items":{"pageInfo":{"hasNextPage":false,"endCursor":null},"nodes":[{"id":"I2","legacy":null,"status":null}]}}}}' > "${FIX}/items-2.json"
    run _ps_read_items "P1"
    [ "${status}" -eq 0 ]
    [ "$(printf '%s\n' "${output}" | jq -rs 'map(.id) | join(",")')" = "I1,I2" ]
    grep -q '"c":"C1"' "${FIX}/gh.log"
}

@test "a read the tool cannot answer warns once, naming the read, the field and the exit status, and prints nothing (#252)" {
    tool_stub_answer 5 'PVTSSF_x' discovery project-status-field --field id
    run --separate-stderr project_status_field_id '{"id":"PVTSSF_1"}'
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [ "$(grep -c 'discovery project-status-field --field id could not read its input (exit 5)' <<< "${stderr}")" -eq 1 ]
}

@test "a read whose answer the shell cannot read fails, with a warning (#252)" {
    tool_stub_answer 0 $'two\nlines\n' discovery project-status-field --field id
    run --separate-stderr project_status_field_id '{"id":"PVTSSF_1"}'
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [[ "${stderr}" == *"discovery project-status-field --field id printed an answer the shell cannot read"* ]]
}

@test "project_status_is_converted and the has-all-states check return 2 when the tool cannot tell (#252)" {
    tool_stub_answer 3 '' discovery project-status-field --field converted
    tool_stub_answer 0 $'maybe\n' discovery project-status-field --field has-all-states
    run project_status_is_converted '{}'
    [ "${status}" -eq 2 ]
    run _ps_has_all_states '{}'
    [ "${status}" -eq 2 ]
}

@test "project_status_convert writes nothing and names the step when it cannot tell whether the board is converted (#252)" {
    write_project "${NEW_BOARD_STATUS}" "${LEGACY_FIELD}" "${PR_LINKED}"
    tool_stub_answer 1 '' discovery project-status-field --field converted
    project_status_convert "P1" 2> /dev/null || true
    [ "${PROJECT_STATUS_FAILED_STEP}" = "reading whether the board is converted" ]
    [ -z "${PROJECT_STATUS_FIELD}" ]
    # The one project read, and no write
    [ "$(wc -l < "${FIX}/gh.log")" -eq 1 ]
}

@test "project_status_convert writes nothing and names the step when it cannot read the Status options (#252)" {
    write_project "${NEW_BOARD_STATUS}" null '[]'
    tool_stub_answer 1 '' discovery project-status-field --field has-all-states
    project_status_convert "P1" 2> /dev/null || true
    [ "${PROJECT_STATUS_FAILED_STEP}" = "reading the Status options" ]
    [ "$(wc -l < "${FIX}/gh.log")" -eq 1 ]
}

@test "project_status_convert stops before copying when it cannot read the Workflow Status field (#252)" {
    write_project "${NEW_BOARD_STATUS}" "${LEGACY_FIELD}" '[]'
    write_update_result
    tool_stub_answer 1 '' discovery project-status-field --field legacy-id
    project_status_convert "P1" 2> /dev/null || true
    [ "${PROJECT_STATUS_FAILED_STEP}" = "reading the Workflow Status field" ]
    [ "$(grep -c 'items(first:100' "${FIX}/gh.log")" -eq 0 ]
    [ "$(grep -c 'deleteProjectV2' "${FIX}/gh.log")" -eq 0 ]
}

@test "a response whose errors the tool cannot read is treated as failed (#252)" {
    tool_stub_answer 3 '' discovery project-status-conversion --field has-errors
    run _ps_response_has_errors '{"data":{}}'
    [ "${status}" -eq 0 ]
    write_project "$(all_states_json)" null '[]'
    run --separate-stderr project_status_convert "P1"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"reading the project"* ]]
}

@test "_ps_graphql refuses an empty request body without asking gh (#252)" {
    run --separate-stderr _ps_graphql < /dev/null
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"could not be built"* ]]
    [ ! -s "${FIX}/gh.log" ]
}

@test "a request the tool cannot build is never sent (#252)" {
    tool_stub_answer 1 '' discovery project-status-conversion --field read-project-request
    run --separate-stderr project_status_convert "P1"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"reading the project"* ]]
    [ ! -s "${FIX}/gh.log" ]
}

@test "a request value holding the unit separator fails the request without asking the tool (#252)" {
    run --separate-stderr _ps_request_delete_field $'F\x1fX'
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [[ "${stderr}" == *"holds the unit separator"* ]]
    [ "$(tool_stub_call_count discovery)" -eq 0 ]
}

@test "the item read fails, rather than reading the first page again, when another page follows without a cursor (#252)" {
    local cursor
    for cursor in null '""'; do
        : > "${FIX}/gh.log"
        rm -f "${FIX}/items.count"
        printf '{"data":{"node":{"items":{"pageInfo":{"hasNextPage":true,"endCursor":%s},"nodes":[{"id":"I1","legacy":null,"status":null}]}}}}' \
            "${cursor}" > "${FIX}/items-1.json"
        run --separate-stderr _ps_read_items "P1"
        [ "${status}" -eq 1 ]
        [[ "${stderr}" == *"gives no cursor"* ]]
        [ "$(grep -c 'items(first:100' "${FIX}/gh.log")" -eq 1 ]
    done
}

@test "the item read fails when a page's rows or whether another page follows cannot be read (#252)" {
    write_items 1 '[["I1",null,null]]'
    tool_stub_answer_once 3 '' discovery project-status-conversion --field item-rows
    run _ps_read_items "P1"
    [ "${status}" -eq 1 ]
    tool_stub_answer_once 3 '' discovery project-status-conversion --field has-next-page
    run _ps_read_items "P1"
    [ "${status}" -eq 1 ]
    tool_stub_answer_once 0 $'null\n' discovery project-status-conversion --field has-next-page
    run _ps_read_items "P1"
    [ "${status}" -eq 1 ]
}

@test "project_status_convert stops before any write when the Status field's id or the mismatches cannot be read (#252)" {
    write_project "$(all_states_json)" "${LEGACY_FIELD}" '[]'
    write_items 1 '[["I1","Approved","Not Started"]]'
    tool_stub_answer_once 3 '' discovery project-status-conversion --field raw-id
    project_status_convert "P1" 2> /dev/null || true
    [ "${PROJECT_STATUS_FAILED_STEP}" = "reading the Status field" ]
    [ "$(grep -c 'updateProjectV2ItemFieldValue' "${FIX}/gh.log")" -eq 0 ]

    : > "${FIX}/gh.log"
    write_items 1 '[["I1","Approved","Approved"]]'
    tool_stub_answer_once 3 '' discovery project-status-conversion --field mismatches
    project_status_convert "P1" 2> /dev/null || true
    [ "${PROJECT_STATUS_FAILED_STEP}" = "checking the copied values" ]
    [ "$(grep -c 'deleteProjectV2Field' "${FIX}/gh.log")" -eq 0 ]
}

@test "the item writes fail when the Status field is not on one line, since the tool reads it with the items (#252)" {
    run --separate-stderr _ps_item_writes $'{"options":\n[{"id":"o9","name":"Complete"}]}' '{"id":"I1","closed":true,"legacy":null,"status":null}'
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [ "$(tool_stub_call_count discovery)" -eq 0 ]
}

# lib/project-status's reads of the Workflow board and the conversion's requests (#252): the tool reads every JSON
# (discovery project-status-field: board-shape, converted, has-all-states, status, status-node, status-id, legacy-id,
# removed-workflow-id, id) and runs every step of the conversion (discovery project-status-conversion: the GraphQL
# responses, item rows, paging, option lists, item writes and mismatches, and each request body, built from the
# request's values joined by U+001F), through _ps_tool_read. Since slice 75 of ~98 there is no jq fallback: a read the
# tool cannot answer warns and fails. These tests cover the wiring only: the reads themselves are tested in C#
# (DiscoveryParityTests, test/fixtures/project-status-parity.json and project-status-conversion-parity.json); the
# conversion's fail-closed steps are the tests above.

@test "lib/project-status's board reads use the tool's answer (#252)" {
    tool_stub_answer 0 $'PVTSSF_tool\n' discovery project-status-field --field id
    tool_stub_answer 0 $'true\n' discovery project-status-field --field converted
    run project_status_field_id '{"id":"PVTSSF_other"}'
    [ "${status}" -eq 0 ]
    [ "${output}" = "PVTSSF_tool" ]
    # The tool's true is the answer, whatever the shape holds
    run project_status_is_converted '{}'
    [ "${status}" -eq 0 ]
    [ "$(tool_stub_calls)" = $'discovery project-status-field --field id\ndiscovery project-status-field --field converted' ]
    [ "$(tool_stub_stdin 1)" = '{"id":"PVTSSF_other"}' ]
}

@test "the conversion's reads and requests use the tool's answer (#252)" {
    tool_stub_answer 0 $'PVTSSF_tool\n' discovery project-status-conversion --field raw-id
    tool_stub_answer 0 $'true\n' discovery project-status-conversion --field has-errors
    tool_stub_answer 0 $'{"query":"tool"}\n' discovery project-status-conversion --field delete-field-request
    run _ps_field_raw_id '{"id":"PVTSSF_other"}'
    [ "${status}" -eq 0 ]
    [ "${output}" = "PVTSSF_tool" ]
    # The tool's true wins over a response without errors
    run _ps_response_has_errors '{"data":{}}'
    [ "${status}" -eq 0 ]
    run _ps_request_delete_field PVTSSF_1
    [ "${status}" -eq 0 ]
    [ "${output}" = '{"query":"tool"}' ]
    [ "$(tool_stub_calls)" = $'discovery project-status-conversion --field raw-id\ndiscovery project-status-conversion --field has-errors\ndiscovery project-status-conversion --field delete-field-request' ]
}

@test "lib/project-status's board reads fail, printing nothing, when the tool fails, and say so (#252)" {
    tool_stub_answer 1 'PVTSSF_partial' discovery project-status-field
    run --separate-stderr project_status_field_id '{"id":"PVTSSF_1"}'
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [[ "${stderr}" == *"discovery project-status-field --field id could not read its input (exit 1)"* ]]
}

@test "the conversion's reads fail, printing nothing, when the tool fails, and say so (#252)" {
    tool_stub_answer 1 'PVTSSF_partial' discovery project-status-conversion
    run --separate-stderr _ps_field_raw_id '{"id":"PVTSSF_1"}'
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [[ "${stderr}" == *"discovery project-status-conversion --field raw-id could not read its input (exit 1)"* ]]
    run --separate-stderr _ps_request_delete_workflow PWF_1
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
}

@test "the conversion's request values reach the tool joined by the unit separator, trailing empties kept (#252)" {
    _ps_request_read_items PVT_1 "" > /dev/null
    [ "$(tool_stub_stdin 1 | od -An -c | tr -s ' ')" = "$(printf 'PVT_1\x1f\x1fWorkflow Status' | od -An -c | tr -s ' ')" ]
    _ps_request_set_item PVT_1 PVTI_1 PVTSSF_1 "" > /dev/null
    [ "$(tool_stub_stdin 2 | od -An -c | tr -s ' ')" = "$(printf 'PVT_1\x1fPVTI_1\x1fPVTSSF_1\x1f' | od -An -c | tr -s ' ')" ]
    _ps_request_update_field PVTSSF_1 '[{"name":"Planning"}]' > /dev/null
    [ "$(tool_stub_stdin 3 | od -An -c | tr -s ' ')" = "$(printf 'PVTSSF_1\x1f[{"name":"Planning"}]' | od -An -c | tr -s ' ')" ]
    _ps_request_delete_workflow PWF_1 > /dev/null
    [ "$(tool_stub_stdin 4)" = PWF_1 ]
    [ "$(tool_stub_calls)" = $'discovery project-status-conversion --field read-items-request\ndiscovery project-status-conversion --field set-item-request\ndiscovery project-status-conversion --field update-field-request\ndiscovery project-status-conversion --field delete-workflow-request' ]
}

@test "the item writes reach the tool as the Status field and the rows, one a line (#252)" {
    run _ps_item_writes '{"options":[{"id":"o9","name":"Complete"}]}' '{"id":"I1","closed":true,"legacy":null,"status":null}'
    [ "${status}" -eq 0 ]
    [ "${output}" = $'I1\x1fo9\x1fComplete' ]
    [ "$(tool_stub_stdin 1)" = $'{"options":[{"id":"o9","name":"Complete"}]}\n{"id":"I1","closed":true,"legacy":null,"status":null}' ]
}
