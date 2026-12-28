#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# The CHECKS area (#252) has no switch and no bash fallback since slice 70 of ~95: priority_for_labels
# (lib/workflow-board) always asks ORCHESTRATOR_CMD checks; the routing, label and CI-check reads are the tool's own
# since slice 127 of 128. These tests check only the bash around each call, with the tool stubbed
# (test/tool_stub.bash): the command, its options and stdin, and what the function makes of the tool's output and exit
# status, including the answer it gives when the tool fails. What the tool answers is tested in C#
# (Credfeto.Orchestrator.Predicates.Tests and Credfeto.Orchestrator.Commands.Tests over test/fixtures/checks-parity.json
# and test/fixtures/checks-reads-parity.json).

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# Asks priority_for_labels once, printing its output and status on one line
_ask_each() {
    local out status=0
    out=$(priority_for_labels '[{"name":"High"}]') || status=$?
    printf '%s:%s\n' "${status}" "${out}"
}

@test "the checks area has no switch and the capability check never asks about it (#252)" {
    [ -z "${ORCHESTRATOR_DOTNET_CHECKS+set}" ]
    run grep -c 'ORCHESTRATOR_DOTNET_CHECKS' "${REPO_ROOT}/oneshot" "${REPO_ROOT}"/lib/*
    [[ "${output}" != *:[1-9]* ]]
    grep -q '^checks next-phase$' "${REPO_ROOT}/src/Credfeto.Orchestrator.Install/capabilities.txt"
    [ "$(grep -c '^checks ' "${REPO_ROOT}/src/Credfeto.Orchestrator.Install/capabilities.txt")" -eq 8 ]
}

@test "priority_for_labels prints the tool's text as it is, trailing newline kept (#252)" {
    tool_stub_answer 0 $'Urgent\n' checks priority-for-labels

    run priority_for_labels '[{"name":"urgent"}]'

    [ "${status}" -eq 0 ]
    [ "${output}" = "Urgent" ]
    local kept
    kept=$(
        priority_for_labels '[{"name":"urgent"}]'
        printf x
    )
    [ "${kept}" = $'Urgent\nx' ]
    [ "$(tool_stub_stdin 1)" = '[{"name":"urgent"}]' ]
}

@test "a tool that refuses, fails or is missing is warned about and each read gives its answer for unknown (#252)" {
    local code expected='0:Undefined'
    for code in 3 2 125; do
        tool_stub_answer "${code}" "should not be used" checks

        run --separate-stderr _ask_each

        [ "${status}" -eq 0 ]
        [ "${output}" = "${expected}" ]
        [ "$(printf '%s\n' "${stderr}" | grep -c "^! .*orchestrator-tool-stub checks .* failed (exit ${code})$")" -eq 1 ]
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"

    run --separate-stderr _ask_each

    [ "${output}" = "${expected}" ]
    [ "$(printf '%s\n' "${stderr}" | grep -c 'no-such-tool checks .* failed (exit 127)$')" -eq 1 ]
    [ "$(tool_stub_call_count predicate)" -eq 0 ]
}
