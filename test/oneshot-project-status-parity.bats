#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# Golden parity cases for lib/project-status's reads of the Workflow board in the .NET rewrite (#252, main-loop slice
# 26, area H part 1). The GraphQL requests stay in the shell; with ORCHESTRATOR_DOTNET_DISCOVERY on, the installed tool
# reads the board in place of the shell's jq (discovery project-status-field, through _ps_read and _ps_tool_answer in
# lib/project-status): the board shape of a project node (board-shape), whether the board is converted (converted), whether
# a Status field has every state (has-all-states), the Status field (status, status-node) and its id (status-id), the
# Workflow Status field's id (legacy-id), the enabled "Pull request linked to issue" workflow's id (removed-workflow-id)
# and a field's id (id). test/fixtures/project-status-parity.json holds, for each case, the JSON read and what the
# shell's jq prints for it (-c or -r; the two decisions without -e, so true or false) and its exit status. A case marked
# "refuses" is one the tool must refuse (exit 3), so the shell runs its jq; every other case the tool must answer with
# exactly the golden. This file checks the goldens against jq and the shell side against the fixture, with the switch
# off, with a tool that refuses everything and with one that answers each case with its golden;
# Credfeto.Orchestrator.Commands.Tests (src/) asks the tool the same cases.
#
# Regenerate the goldens after a change to the cases (the fixture's cases are kept, only output and status are
# recorded again): PROJECT_STATUS_PARITY_REGENERATE=<out> bats -f regenerate test/oneshot-project-status-parity.bats

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

PROJECT_STATUS_FIXTURE="${BATS_TEST_DIRNAME}/fixtures/project-status-parity.json"

_PSP_FIELDS=(board-shape converted has-all-states id legacy-id removed-workflow-id status status-id status-node)

# Runs the jq that field $1 replaces over the JSON in $2, as lib/project-status runs it (the two decisions without -e,
# so they print true or false), then prints its exit status after a dot
_psp_jq() {
    local field="$1" input="$2"
    case "${field}" in
        board-shape)
            jq -c --arg legacy "${PROJECT_STATUS_LEGACY_FIELD}" '{status: ([(.fields.nodes // [])[] | select(.name? == "Status")] | first), legacy: ([(.fields.nodes // [])[] | select(.name? == $legacy)] | first), workflows: (.workflows.nodes // [])}'
            ;;
        converted)
            jq -c --argjson names "${PROJECT_STATUS_NAMES_JSON}" --arg wf "${PROJECT_STATUS_REMOVED_WORKFLOW}" "${_PS_JQ_DEF_HAS_ALL_STATES}"'(.status // {} | has_all_states($names)) and (.legacy == null) and (([(.workflows // [])[] | select(.name == $wf and .enabled)] | length) == 0)'
            ;;
        has-all-states)
            jq -c --argjson names "${PROJECT_STATUS_NAMES_JSON}" "${_PS_JQ_DEF_HAS_ALL_STATES}"' has_all_states($names)'
            ;;
        status) jq -c '.status // empty' ;;
        status-node) jq -c '.status' ;;
        status-id) jq -r '.status // empty | .id // empty' ;;
        legacy-id) jq -r '.legacy.id // empty' ;;
        removed-workflow-id)
            jq -r --arg wf "${PROJECT_STATUS_REMOVED_WORKFLOW}" '[(.workflows // [])[] | select(.name == $wf and .enabled) | .id] | first // empty'
            ;;
        *) jq -r '.id // empty' ;;
    esac < <(printf '%s' "${input}") 2> /dev/null
    printf '.%s' "$?"
}

# Prints field $2 (a jq path) of case $1, as raw text without a trailing newline
_psp_case() {
    jq -j --argjson i "$1" ".projectStatusFields[\$i]$2" "${PROJECT_STATUS_FIXTURE}"
}

_psp_count() {
    jq '.projectStatusFields | length' "${PROJECT_STATUS_FIXTURE}"
}

# Runs the lib/project-status read for case $1's field over its JSON and prints its stdout, exit status and stderr, so
# two runs can be compared
_psp_run_case() {
    local i="$1" field input out
    field=$(_psp_case "${i}" .field)
    input=$(
        _psp_case "${i}" .input
        printf x
    )
    input=${input%x}
    out=$(
        case "${field}" in
            board-shape) printf '%s' "${input}" | project_status_board_shape 2> "${TEST_TMP}/err" ;;
            converted) project_status_is_converted "${input}" 2> "${TEST_TMP}/err" ;;
            has-all-states) _ps_has_all_states "${input}" 2> "${TEST_TMP}/err" ;;
            status) _ps_board_status "${input}" 2> "${TEST_TMP}/err" ;;
            status-node) project_status_board_status_node "${input}" 2> "${TEST_TMP}/err" ;;
            status-id) project_status_board_status_id "${input}" 2> "${TEST_TMP}/err" ;;
            legacy-id) _ps_board_legacy_id "${input}" 2> "${TEST_TMP}/err" ;;
            removed-workflow-id) _ps_board_removed_workflow_id "${input}" 2> "${TEST_TMP}/err" ;;
            *) project_status_field_id "${input}" 2> "${TEST_TMP}/err" ;;
        esac
        printf '.%s' "$?"
    )
    printf 'stdout=%q status=%s stderr=%q' "${out%.*}" "${out##*.}" "$(cat "${TEST_TMP}/err")"
}

# Prints each case's run, one line a case, under the switches and tool the caller set
_psp_run_all() {
    local count i
    count=$(_psp_count)
    for ((i = 0; i < count; i++)); do
        printf '%d %s\n' "${i}" "$(_psp_run_case "${i}")"
    done
}

# A stand-in tool whose --capabilities lists the read, refusing every input (exit 3); calls go to cmd_calls
make_refusing_cmd() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        '[ "$1" = --capabilities ] && { printf "credfeto-orchestrator capabilities 1\ndiscovery project-status-field\n"; exit 0; }' \
        'cat > /dev/null' \
        'exit 3'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

# A stand-in tool that answers with the golden output of the case whose input and field it is given, as the real tool
# must (Credfeto.Orchestrator.Commands.Tests checks that it does), and refuses the cases marked "refuses"
make_golden_cmd() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        '[ "$1" = --capabilities ] && { printf "credfeto-orchestrator capabilities 1\ndiscovery project-status-field\n"; exit 0; }' \
        'input=$(cat; printf x); input=${input%x}' \
        'jq -e -j --arg r "${input}" --arg v "$4" '"'"'[.projectStatusFields[] | select(.input == $r and .field == $v)][0] | select(.tool == "answers") | .output'"'"' "'"${PROJECT_STATUS_FIXTURE}"'" || exit 3'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

@test "regenerate the project status parity goldens (only with PROJECT_STATUS_PARITY_REGENERATE set)" {
    [ -n "${PROJECT_STATUS_PARITY_REGENERATE:-}" ] || skip "set PROJECT_STATUS_PARITY_REGENERATE=<out> to regenerate"
    local count i field input out goldens="[]"
    count=$(_psp_count)
    for ((i = 0; i < count; i++)); do
        field=$(_psp_case "${i}" .field)
        input=$(
            _psp_case "${i}" .input
            printf x
        )
        out=$(_psp_jq "${field}" "${input%x}")
        goldens=$(jq -c --arg o "${out%.*}" --argjson s "${out##*.}" '. + [{output: $o, status: $s}]' <<< "${goldens}")
    done
    jq -a --indent 2 --argjson g "${goldens}" \
        '.projectStatusFields |= [to_entries[] | .value + {output: $g[.key].output, status: $g[.key].status}]' \
        "${PROJECT_STATUS_FIXTURE}" > "${PROJECT_STATUS_PARITY_REGENERATE}"
}

@test "the project status parity fixture has cases the tool answers and cases it refuses for every field (#252)" {
    local field
    for field in "${_PSP_FIELDS[@]}"; do
        [ "$(jq --arg f "${field}" '[.projectStatusFields[] | select(.field == $f and .tool == "answers")] | length' \
            "${PROJECT_STATUS_FIXTURE}")" -gt 2 ]
        [ "$(jq --arg f "${field}" '[.projectStatusFields[] | select(.field == $f and .tool == "refuses")] | length' \
            "${PROJECT_STATUS_FIXTURE}")" -gt 2 ]
    done
    [ "$(jq '[.projectStatusFields[] | select(.tool != "answers" and .tool != "refuses")] | length' \
        "${PROJECT_STATUS_FIXTURE}")" -eq 0 ]
    # Every case the tool answers is one jq answered without failing
    [ "$(jq '[.projectStatusFields[] | select(.tool == "answers" and .status != 0)] | length' \
        "${PROJECT_STATUS_FIXTURE}")" -eq 0 ]
}

@test "each project status golden is what lib/project-status's jq prints (#252)" {
    local count i field input out failures=0
    count=$(_psp_count)
    for ((i = 0; i < count; i++)); do
        field=$(_psp_case "${i}" .field)
        input=$(
            _psp_case "${i}" .input
            printf x
        )
        out=$(_psp_jq "${field}" "${input%x}")
        if [ "${out%.*}x" != "$(
            _psp_case "${i}" .output
            printf x
        )" ] || [ "${out##*.}" != "$(_psp_case "${i}" .status)" ]; then
            printf 'case %d (%s): jq printed %q and exited %s\n' "${i}" "$(_psp_case "${i}" .name)" "${out%.*}" "${out##*.}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

@test "lib/project-status's board reads do not ask the tool with ORCHESTRATOR_DOTNET_DISCOVERY off (#252)" {
    make_refusing_cmd
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    _psp_run_all > "${TEST_TMP}/off"
    [ ! -f "${TEST_TMP}/cmd_calls" ]
    [ "$(wc -l < "${TEST_TMP}/off")" -eq "$(_psp_count)" ]
}

@test "lib/project-status's board reads give what they give switched off when the tool refuses every input (#252)" {
    local field
    make_refusing_cmd
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    _psp_run_all > "${TEST_TMP}/off"
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _psp_run_all > "${TEST_TMP}/on"
    diff "${TEST_TMP}/off" "${TEST_TMP}/on"
    for field in "${_PSP_FIELDS[@]}"; do
        grep -q "^discovery project-status-field --field ${field}\$" "${TEST_TMP}/cmd_calls"
    done
}

@test "lib/project-status's board reads give what they give switched off when the tool answers with the goldens (#252)" {
    make_golden_cmd
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    _psp_run_all > "${TEST_TMP}/off"
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _psp_run_all > "${TEST_TMP}/on"
    diff "${TEST_TMP}/off" "${TEST_TMP}/on"
}

@test "lib/project-status's board reads use the tool's answer and do not run jq when it answers (#252)" {
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    jq() {
        printf 'jq\n' >> "${TEST_TMP}/jq_calls"
        command jq "$@"
    }
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        '[ "$1" = --capabilities ] && { printf "credfeto-orchestrator capabilities 1\ndiscovery project-status-field\n"; exit 0; }' \
        'cat > /dev/null' \
        'case "$4" in converted) printf "true\n" ;; *) printf "PVTSSF_tool\n" ;; esac'
    export ORCHESTRATOR_CMD=fake-orchestrator
    run project_status_field_id '{"id":"PVTSSF_jq"}'
    [ "${status}" -eq 0 ]
    [ "${output}" = "PVTSSF_tool" ]
    # The tool's true wins over what jq would say of an empty shape (not converted)
    run project_status_is_converted '{}'
    [ "${status}" -eq 0 ]
    [ ! -f "${TEST_TMP}/jq_calls" ]
    [ "$(cat "${TEST_TMP}/cmd_calls")" = $'discovery project-status-field --field id\ndiscovery project-status-field --field converted' ]
}

@test "lib/project-status's board reads run jq when the tool fails, and say so (#252)" {
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    make_stub_multiline fake-orchestrator \
        '[ "$1" = --capabilities ] && { printf "credfeto-orchestrator capabilities 1\ndiscovery project-status-field\n"; exit 0; }' \
        'cat > /dev/null' \
        'exit 1'
    export ORCHESTRATOR_CMD=fake-orchestrator
    run --separate-stderr project_status_field_id '{"id":"PVTSSF_jq"}'
    [ "${status}" -eq 0 ]
    [ "${output}" = "PVTSSF_jq" ]
    [[ "${stderr}" == *"discovery project-status-field failed (exit 1)"* ]]
}

@test "lib/project-status's board reads do not ask a tool whose capabilities lack the read, and log nothing (#252)" {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        'cat > /dev/null' \
        'printf "PVTSSF_tool\n"'
    export ORCHESTRATOR_CMD=fake-orchestrator
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    ORCHESTRATOR_CMD_CHECKED=1
    ORCHESTRATOR_CMD_CAPABILITIES=$'\ndiscovery github-response-field\n'
    run --separate-stderr project_status_field_id '{"id":"PVTSSF_jq"}'
    [ "${status}" -eq 0 ]
    [ "${output}" = "PVTSSF_jq" ]
    [ -z "${stderr}" ]
    run --separate-stderr project_status_is_converted '{}'
    [ "${status}" -eq 1 ]
    [ -z "${stderr}" ]
    [ ! -f "${TEST_TMP}/cmd_calls" ]
}

@test "lib/project-status's board reads use jq when sourced on its own, as create-project sources it (#252)" {
    make_refusing_cmd
    run --separate-stderr env ORCHESTRATOR_DOTNET_DISCOVERY=1 ORCHESTRATOR_CMD=fake-orchestrator PATH="${PATH}" bash -c \
        'source "$1"; source "$2"; project_status_field_id "{\"id\":\"PVTSSF_jq\"}"; project_status_is_converted "{}" || printf "not converted\n"' \
        _ "${REPO_ROOT}/lib/core" "${REPO_ROOT}/lib/project-status"
    [ "${status}" -eq 0 ]
    [ "${output}" = $'PVTSSF_jq\nnot converted' ]
    [ -z "${stderr}" ]
    [ ! -f "${TEST_TMP}/cmd_calls" ]
}
