#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# Golden parity cases for the Workflow board conversion's jq in lib/project-status in the .NET rewrite (#252, main-loop
# slice 27, area H part 2). The GraphQL calls stay in the shell; with ORCHESTRATOR_DOTNET_DISCOVERY on, the installed
# tool runs the conversion's jq in its place (discovery project-status-conversion, through _ps_conversion_read,
# _ps_conversion_answer and _ps_request): _ps_graphql's error check (has-errors) and messages (error-messages), the
# project node (project-node), the updated field (updated-field), a page of items (items-page), its rows (item-rows),
# paging (has-next-page, end-cursor), a field's raw id (raw-id), the Status option list (options-input) and the names
# in it that are not states (extra-option-names), the item writes (item-writes) and read-back mismatches (mismatches),
# and the body of each request (read-project-request, update-field-request, read-items-request, set-item-request,
# delete-field-request, delete-workflow-request; the input is the request's values joined by the unit separator, in
# the order of its variables). test/fixtures/project-status-conversion-parity.json holds, for each case, the input and
# what the shell's jq prints for it (has-errors without -e, so true or false) and its exit status. A case marked
# "refuses" is one the tool must refuse (exit 3), so the shell runs its jq; every other case the tool must answer with
# exactly the golden. This file checks the goldens against jq and the shell side against the fixture, with the switch
# off, with a tool that refuses everything and with one that answers each case with its golden;
# Credfeto.Orchestrator.Commands.Tests (src/) asks the tool the same cases.
#
# Regenerate the goldens after a change to the cases (the fixture's cases are kept, only output and status are
# recorded again):
# PROJECT_STATUS_CONVERSION_PARITY_REGENERATE=<out> bats -f regenerate test/oneshot-project-status-conversion-parity.bats

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

PROJECT_STATUS_CONVERSION_FIXTURE="${BATS_TEST_DIRNAME}/fixtures/project-status-conversion-parity.json"

_PSCP_FIELDS=(
    delete-field-request delete-workflow-request end-cursor error-messages extra-option-names has-errors has-next-page
    item-rows item-writes items-page mismatches options-input project-node raw-id read-items-request
    read-project-request set-item-request update-field-request updated-field
)

# The number of values each request takes
_pscp_value_count() {
    case "$1" in
        read-items-request) printf '3' ;;
        update-field-request) printf '2' ;;
        set-item-request) printf '4' ;;
        *) printf '1' ;;
    esac
}

# Splits request values $2 into _PSCP_VALUES, $1 of them: each but the last ends at the next unit separator, the last
# takes the rest (so a separator inside it stays there, as it would in the value the shell joined)
_pscp_split() {
    local count="$1" rest="$2" i
    _PSCP_VALUES=()
    for ((i = 1; i < count; i++)); do
        _PSCP_VALUES+=("${rest%%$'\x1f'*}")
        if [[ "${rest}" == *$'\x1f'* ]]; then
            rest=${rest#*$'\x1f'}
        else
            rest=""
        fi
    done
    _PSCP_VALUES+=("${rest}")
}

# Runs the jq that field $1 replaces over input $2, as lib/project-status runs it (has-errors without -e, so it prints
# true or false), then prints its exit status after a dot
_pscp_jq() {
    local field="$1" input="$2" v
    _pscp_split "$(_pscp_value_count "${field}")" "${input}"
    v=("${_PSCP_VALUES[@]}")
    case "${field}" in
        has-errors) jq -c '(.errors // []) | length > 0' < <(printf '%s' "${input}") ;;
        error-messages) jq -r '(.errors // [])[].message' < <(printf '%s' "${input}") ;;
        project-node) jq -c '.data.node' < <(printf '%s' "${input}") ;;
        updated-field) jq -c '.data.updateProjectV2Field.projectV2Field // empty' < <(printf '%s' "${input}") ;;
        items-page) jq -c '.data.node.items // empty' < <(printf '%s' "${input}") ;;
        item-rows)
            jq -c '.nodes[] | {id, closed: ((.content.state // "") as $s | $s == "CLOSED" or $s == "MERGED"), legacy: (.legacy.name // null), status: (.status.name // null)}' < <(printf '%s' "${input}")
            ;;
        has-next-page) jq -r '.pageInfo.hasNextPage' < <(printf '%s' "${input}") ;;
        end-cursor) jq -r '.pageInfo.endCursor' < <(printf '%s' "${input}") ;;
        raw-id) jq -r '.id' < <(printf '%s' "${input}") ;;
        options-input) ORCHESTRATOR_DOTNET_DISCOVERY=0 _ps_options_input "${input}" ;;
        extra-option-names)
            jq -r --argjson n "${PROJECT_STATUS_NAMES_JSON}" '[.[] | select((.name as $x | $n | index($x)) == null) | .name] | join(", ")' < <(printf '%s' "${input}")
            ;;
        item-writes)
            local rows=${input#*$'\n'}
            ORCHESTRATOR_DOTNET_DISCOVERY=0 _ps_item_writes "${input%%$'\n'*}" "${rows%$'\n'}"
            ;;
        mismatches) ORCHESTRATOR_DOTNET_DISCOVERY=0 _ps_item_mismatches "${input%$'\n'}" ;;
        read-project-request) ORCHESTRATOR_DOTNET_DISCOVERY=0 _ps_request_read_project "${v[0]}" ;;
        update-field-request) ORCHESTRATOR_DOTNET_DISCOVERY=0 _ps_request_update_field "${v[0]}" "${v[1]}" ;;
        read-items-request)
            PROJECT_STATUS_LEGACY_FIELD="${v[2]}" ORCHESTRATOR_DOTNET_DISCOVERY=0 _ps_request_read_items "${v[0]}" "${v[1]}"
            ;;
        set-item-request) ORCHESTRATOR_DOTNET_DISCOVERY=0 _ps_request_set_item "${v[0]}" "${v[1]}" "${v[2]}" "${v[3]}" ;;
        delete-field-request) ORCHESTRATOR_DOTNET_DISCOVERY=0 _ps_request_delete_field "${v[0]}" ;;
        *) ORCHESTRATOR_DOTNET_DISCOVERY=0 _ps_request_delete_workflow "${v[0]}" ;;
    esac 2> /dev/null
    printf '.%s' "$?"
}

# Prints field $2 (a jq path) of case $1, as raw text without a trailing newline
_pscp_case() {
    jq -j --argjson i "$1" ".projectStatusConversion[\$i]$2" "${PROJECT_STATUS_CONVERSION_FIXTURE}"
}

_pscp_count() {
    jq '.projectStatusConversion | length' "${PROJECT_STATUS_CONVERSION_FIXTURE}"
}

# Case $1's input, kept whole (trailing newlines included)
_pscp_input() {
    local input
    input=$(
        _pscp_case "$1" .input
        printf x
    )
    printf '%s' "${input%x}"
}

# Runs the lib/project-status read for case $1's field over its input and prints its stdout, exit status and stderr,
# so two runs can be compared
_pscp_run_case() {
    local i="$1" field input out rows v
    field=$(_pscp_case "${i}" .field)
    input=$(
        _pscp_input "${i}"
        printf x
    )
    input=${input%x}
    _pscp_split "$(_pscp_value_count "${field}")" "${input}"
    v=("${_PSCP_VALUES[@]}")
    rows=${input#*$'\n'}
    out=$(
        case "${field}" in
            has-errors) _ps_response_has_errors "${input}" 2> "${TEST_TMP}/err" ;;
            error-messages) _ps_response_error_messages "${input}" 2> "${TEST_TMP}/err" ;;
            project-node) _ps_response_project_node "${input}" 2> "${TEST_TMP}/err" ;;
            updated-field) _ps_response_updated_field "${input}" 2> "${TEST_TMP}/err" ;;
            items-page) _ps_response_items_page "${input}" 2> "${TEST_TMP}/err" ;;
            item-rows) _ps_items_page_rows "${input}" 2> "${TEST_TMP}/err" ;;
            has-next-page) _ps_items_page_has_next "${input}" 2> "${TEST_TMP}/err" ;;
            end-cursor) _ps_items_page_end_cursor "${input}" 2> "${TEST_TMP}/err" ;;
            raw-id) _ps_field_raw_id "${input}" 2> "${TEST_TMP}/err" ;;
            options-input) _ps_options_input "${input}" 2> "${TEST_TMP}/err" ;;
            extra-option-names) _ps_extra_option_names "${input}" 2> "${TEST_TMP}/err" ;;
            item-writes) _ps_item_writes "${input%%$'\n'*}" "${rows%$'\n'}" 2> "${TEST_TMP}/err" ;;
            mismatches) _ps_item_mismatches "${input%$'\n'}" 2> "${TEST_TMP}/err" ;;
            read-project-request) _ps_request_read_project "${v[0]}" 2> "${TEST_TMP}/err" ;;
            update-field-request) _ps_request_update_field "${v[0]}" "${v[1]}" 2> "${TEST_TMP}/err" ;;
            read-items-request)
                PROJECT_STATUS_LEGACY_FIELD="${v[2]}" _ps_request_read_items "${v[0]}" "${v[1]}" 2> "${TEST_TMP}/err"
                ;;
            set-item-request) _ps_request_set_item "${v[0]}" "${v[1]}" "${v[2]}" "${v[3]}" 2> "${TEST_TMP}/err" ;;
            delete-field-request) _ps_request_delete_field "${v[0]}" 2> "${TEST_TMP}/err" ;;
            *) _ps_request_delete_workflow "${v[0]}" 2> "${TEST_TMP}/err" ;;
        esac
        printf '.%s' "$?"
    )
    printf 'stdout=%q status=%s stderr=%q' "${out%.*}" "${out##*.}" "$(cat "${TEST_TMP}/err")"
}

# Prints each case's run, one line a case, under the switches and tool the caller set
_pscp_run_all() {
    local count i
    count=$(_pscp_count)
    for ((i = 0; i < count; i++)); do
        printf '%d %s\n' "${i}" "$(_pscp_run_case "${i}")"
    done
}

# A stand-in tool whose --capabilities lists the read, refusing every input (exit 3); calls go to cmd_calls
make_refusing_cmd() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        '[ "$1" = --capabilities ] && { printf "credfeto-orchestrator capabilities 1\ndiscovery project-status-conversion\n"; exit 0; }' \
        'cat > /dev/null' \
        'exit 3'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

# A stand-in tool that answers with the golden output of the case whose input and field it is given, as the real tool
# must (Credfeto.Orchestrator.Commands.Tests checks that it does), and refuses the cases marked "refuses"
make_golden_cmd() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        '[ "$1" = --capabilities ] && { printf "credfeto-orchestrator capabilities 1\ndiscovery project-status-conversion\n"; exit 0; }' \
        'input=$(cat; printf x); input=${input%x}' \
        'jq -e -j --arg r "${input}" --arg v "$4" '"'"'[.projectStatusConversion[] | select(.input == $r and .field == $v)][0] | select(.tool == "answers") | .output'"'"' "'"${PROJECT_STATUS_CONVERSION_FIXTURE}"'" || exit 3'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

@test "regenerate the project status conversion parity goldens (only with PROJECT_STATUS_CONVERSION_PARITY_REGENERATE set)" {
    [ -n "${PROJECT_STATUS_CONVERSION_PARITY_REGENERATE:-}" ] \
        || skip "set PROJECT_STATUS_CONVERSION_PARITY_REGENERATE=<out> to regenerate"
    local count i field input out goldens="[]"
    count=$(_pscp_count)
    for ((i = 0; i < count; i++)); do
        field=$(_pscp_case "${i}" .field)
        input=$(
            _pscp_input "${i}"
            printf x
        )
        out=$(_pscp_jq "${field}" "${input%x}")
        goldens=$(jq -c --arg o "${out%.*}" --argjson s "${out##*.}" '. + [{output: $o, status: $s}]' <<< "${goldens}")
    done
    jq -a --indent 2 --argjson g "${goldens}" \
        '.projectStatusConversion |= [to_entries[] | .value + {output: $g[.key].output, status: $g[.key].status}]' \
        "${PROJECT_STATUS_CONVERSION_FIXTURE}" > "${PROJECT_STATUS_CONVERSION_PARITY_REGENERATE}"
}

@test "the project status conversion parity fixture has cases the tool answers and refuses for every field (#252)" {
    local field
    for field in "${_PSCP_FIELDS[@]}"; do
        [ "$(jq --arg f "${field}" '[.projectStatusConversion[] | select(.field == $f and .tool == "answers")] | length' \
            "${PROJECT_STATUS_CONVERSION_FIXTURE}")" -gt 2 ]
        [ "$(jq --arg f "${field}" '[.projectStatusConversion[] | select(.field == $f and .tool == "refuses")] | length' \
            "${PROJECT_STATUS_CONVERSION_FIXTURE}")" -gt 2 ]
    done
    [ "$(jq '[.projectStatusConversion[] | select(.tool != "answers" and .tool != "refuses")] | length' \
        "${PROJECT_STATUS_CONVERSION_FIXTURE}")" -eq 0 ]
    # Every case the tool answers is one jq answered without failing
    [ "$(jq '[.projectStatusConversion[] | select(.tool == "answers" and .status != 0)] | length' \
        "${PROJECT_STATUS_CONVERSION_FIXTURE}")" -eq 0 ]
}

@test "each project status conversion golden is what lib/project-status's jq prints (#252)" {
    local count i field input out failures=0
    count=$(_pscp_count)
    for ((i = 0; i < count; i++)); do
        field=$(_pscp_case "${i}" .field)
        input=$(
            _pscp_input "${i}"
            printf x
        )
        out=$(_pscp_jq "${field}" "${input%x}")
        if [ "${out%.*}x" != "$(
            _pscp_case "${i}" .output
            printf x
        )" ] || [ "${out##*.}" != "$(_pscp_case "${i}" .status)" ]; then
            printf 'case %d (%s): jq printed %q and exited %s\n' "${i}" "$(_pscp_case "${i}" .name)" "${out%.*}" "${out##*.}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

@test "the conversion's reads do not ask the tool with ORCHESTRATOR_DOTNET_DISCOVERY off (#252)" {
    make_refusing_cmd
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    _pscp_run_all > "${TEST_TMP}/off"
    [ ! -f "${TEST_TMP}/cmd_calls" ]
    [ "$(wc -l < "${TEST_TMP}/off")" -eq "$(_pscp_count)" ]
}

@test "the conversion's reads give what they give switched off when the tool refuses every input (#252)" {
    local field
    make_refusing_cmd
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    _pscp_run_all > "${TEST_TMP}/off"
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _pscp_run_all > "${TEST_TMP}/on"
    diff "${TEST_TMP}/off" "${TEST_TMP}/on"
    for field in "${_PSCP_FIELDS[@]}"; do
        grep -q "^discovery project-status-conversion --field ${field}\$" "${TEST_TMP}/cmd_calls"
    done
}

@test "the conversion's reads give what they give switched off when the tool answers with the goldens (#252)" {
    make_golden_cmd
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    _pscp_run_all > "${TEST_TMP}/off"
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _pscp_run_all > "${TEST_TMP}/on"
    diff "${TEST_TMP}/off" "${TEST_TMP}/on"
}

@test "the conversion's reads use the tool's answer and do not run jq when it answers (#252)" {
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    jq() {
        printf 'jq\n' >> "${TEST_TMP}/jq_calls"
        command jq "$@"
    }
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        '[ "$1" = --capabilities ] && { printf "credfeto-orchestrator capabilities 1\ndiscovery project-status-conversion\n"; exit 0; }' \
        'cat > /dev/null' \
        'case "$4" in has-errors) printf "true\n" ;; delete-field-request) printf "{\"query\":\"tool\"}\n" ;; *) printf "PVTSSF_tool\n" ;; esac'
    export ORCHESTRATOR_CMD=fake-orchestrator
    run _ps_field_raw_id '{"id":"PVTSSF_jq"}'
    [ "${status}" -eq 0 ]
    [ "${output}" = "PVTSSF_tool" ]
    # The tool's true wins over what jq would say of a response without errors
    run _ps_response_has_errors '{"data":{}}'
    [ "${status}" -eq 0 ]
    run _ps_request_delete_field PVTSSF_1
    [ "${status}" -eq 0 ]
    [ "${output}" = '{"query":"tool"}' ]
    [ ! -f "${TEST_TMP}/jq_calls" ]
    [ "$(cat "${TEST_TMP}/cmd_calls")" = $'discovery project-status-conversion --field raw-id\ndiscovery project-status-conversion --field has-errors\ndiscovery project-status-conversion --field delete-field-request' ]
}

@test "the conversion's request values reach the tool joined by the unit separator, trailing empties kept (#252)" {
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    make_stub_multiline fake-orchestrator \
        '[ "$1" = --capabilities ] && { printf "credfeto-orchestrator capabilities 1\ndiscovery project-status-conversion\n"; exit 0; }' \
        'cat > "${TEST_TMP}/stdin"' \
        'exit 3'
    export ORCHESTRATOR_CMD=fake-orchestrator
    _ps_request_read_items PVT_1 "" > /dev/null
    [ "$(od -An -c "${TEST_TMP}/stdin" | tr -s ' ')" = "$(printf 'PVT_1\x1f\x1fWorkflow Status' | od -An -c | tr -s ' ')" ]
    _ps_request_set_item PVT_1 PVTI_1 PVTSSF_1 "" > /dev/null
    [ "$(od -An -c "${TEST_TMP}/stdin" | tr -s ' ')" = "$(printf 'PVT_1\x1fPVTI_1\x1fPVTSSF_1\x1f' | od -An -c | tr -s ' ')" ]
}

@test "the item writes go to jq without asking the tool when the Status field is not on one line (#252)" {
    make_refusing_cmd
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    run _ps_item_writes $'{"options":\n[{"id":"o9","name":"Complete"}]}' '{"id":"I1","closed":true,"legacy":null,"status":null}'
    [ "${status}" -eq 0 ]
    [ "${output}" = $'I1\x1fo9\x1fComplete' ]
    [ ! -f "${TEST_TMP}/cmd_calls" ]
}

@test "the conversion's reads run jq when the tool fails, and say so (#252)" {
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    make_stub_multiline fake-orchestrator \
        '[ "$1" = --capabilities ] && { printf "credfeto-orchestrator capabilities 1\ndiscovery project-status-conversion\n"; exit 0; }' \
        'cat > /dev/null' \
        'exit 1'
    export ORCHESTRATOR_CMD=fake-orchestrator
    run --separate-stderr _ps_field_raw_id '{"id":"PVTSSF_jq"}'
    [ "${status}" -eq 0 ]
    [ "${output}" = "PVTSSF_jq" ]
    [[ "${stderr}" == *"discovery project-status-conversion failed (exit 1)"* ]]
}

@test "the conversion's reads do not ask a tool whose capabilities lack the read, and log nothing (#252)" {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        'cat > /dev/null' \
        'printf "PVTSSF_tool\n"'
    export ORCHESTRATOR_CMD=fake-orchestrator
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    ORCHESTRATOR_CMD_CHECKED=1
    ORCHESTRATOR_CMD_CAPABILITIES=$'\ndiscovery project-status-field\n'
    run --separate-stderr _ps_field_raw_id '{"id":"PVTSSF_jq"}'
    [ "${status}" -eq 0 ]
    [ "${output}" = "PVTSSF_jq" ]
    [ -z "${stderr}" ]
    run --separate-stderr _ps_response_has_errors '{"data":{}}'
    [ "${status}" -eq 1 ]
    [ -z "${stderr}" ]
    [ ! -f "${TEST_TMP}/cmd_calls" ]
}

@test "the conversion's reads use jq when lib/project-status is sourced on its own, as create-project sources it (#252)" {
    make_refusing_cmd
    run --separate-stderr env ORCHESTRATOR_DOTNET_DISCOVERY=1 ORCHESTRATOR_CMD=fake-orchestrator PATH="${PATH}" bash -c \
        'source "$1"; source "$2"; _ps_field_raw_id "{\"id\":\"PVTSSF_jq\"}"; _ps_request_delete_workflow PWF_1' \
        _ "${REPO_ROOT}/lib/core" "${REPO_ROOT}/lib/project-status"
    [ "${status}" -eq 0 ]
    [ "${output}" = $'PVTSSF_jq\n{"query":"mutation($w:ID!){deleteProjectV2Workflow(input:{workflowId:$w}){deletedWorkflowId}}","variables":{"w":"PWF_1"}}' ]
    [ -z "${stderr}" ]
    [ ! -f "${TEST_TMP}/cmd_calls" ]
}
