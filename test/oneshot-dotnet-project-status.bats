#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them

# lib/project-status's reads of the Workflow board and the conversion's requests (#252): the tool reads every JSON
# (discovery project-status-field: board-shape, converted, has-all-states, status, status-node, status-id, legacy-id,
# removed-workflow-id, id) and runs every step of the conversion (discovery project-status-conversion: the GraphQL
# responses, item rows, paging, option lists, item writes and mismatches, and each request body, built from the
# request's values joined by U+001F), through _ps_tool_read. Since slice 75 of ~98 there is no jq fallback: a read the
# tool cannot answer warns and fails. These tests cover the wiring only: the reads themselves are tested in C#
# (DiscoveryParityTests, test/fixtures/project-status-parity.json and project-status-conversion-parity.json), and the
# conversion's fail-closed steps in test/project-status.bats.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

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
