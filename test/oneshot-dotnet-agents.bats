#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# The ssh-agent calls of #252. ssh_agent_key_state has no switch and no ssh-add fallback (slice 78 of ~100): it always
# asks ORCHESTRATOR_CMD agent ssh-key-state, returns its 0 and 1 as they are and 2 for its 4, and on any other status
# warns and returns 3 (preload_ssh_keys then fails closed; its arms are in test/oneshot-host.bats). How the tool judges
# an agent's reply is tested in C# (test/fixtures/agents-parity.json, test/fixtures/agents-certificate-parity.json).
# stop_ssh_agent has no switch (slice 76 of ~99): it always asks ORCHESTRATOR_CMD agent stop-ssh-agent and, unless it
# exits 0, warns and signals nothing. Which processes the tool stops is tested in C# (test/fixtures/agents-stop-parity.json).

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# A stand-in for the tool: appends its arguments to ${TEST_TMP}/cmd_args (one a line, then ---), writes "tool output"
# to stdout and "tool stderr" to stderr, and exits with ${TEST_TMP}/status (0 when absent)
make_agents_cmd_stub() {
    make_stub_multiline fake-orchestrator \
        '{ printf "%s\n" "$@"; printf -- "---\n"; } >> "${TEST_TMP}/cmd_args"' \
        'printf "tool output\n"' \
        'printf "tool stderr\n" >&2' \
        'if [ -f "${TEST_TMP}/status" ]; then exit "$(cat "${TEST_TMP}/status")"; fi' \
        'exit 0'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

_tool_exits() {
    printf '%s' "$1" > "${TEST_TMP}/status"
}

# An ssh-add that logs its arguments to ${TEST_TMP}/ssh_add_args and exits 0: ssh_agent_key_state must never run it
make_ssh_add_stub() {
    make_stub ssh-add 'printf "%s\n" "$*" >> "${TEST_TMP}/ssh_add_args"
        exit 0'
}

# Has the tool stub answer agent ssh-key-state with exit $1, after writing to stdout and stderr and appending its
# argument count and arguments, one a line, to ${TOOL_STUB_DIR}/argv
_key_state_answers() {
    tool_stub_answer_run 'printf "%s\n" "$#" "$@" >> "${TOOL_STUB_DIR}/argv"
        printf "tool output\n"
        printf "tool stderr\n" >&2
        exit '"$1" agent ssh-key-state
}

# Runs ssh_agent_key_state and prints what it wrote to stdout, then its status after a dot
_key_state() {
    ssh_agent_key_state
    printf '.%s' "$?"
}

@test "the agent area has no switch and the capability check never asks about it (#252)" {
    run _orchestrator_cmd_area_on agent
    [ "${status}" -eq 1 ]
    grep -q '^agent ssh-key-state$' "${REPO_ROOT}/src/Credfeto.Orchestrator.Install/capabilities.txt"
    grep -q '^agent stop-ssh-agent$' "${REPO_ROOT}/src/Credfeto.Orchestrator.Install/capabilities.txt"
}

@test "ssh_agent_key_state hands the socket to ORCHESTRATOR_CMD agent ssh-key-state, with nothing on stdin (#252)" {
    make_ssh_add_stub
    _key_state_answers 1
    export SSH_AUTH_SOCK="${TEST_TMP}/a dir/--socket"
    run --separate-stderr _key_state
    [ "${output}" = ".1" ]
    [ -z "${stderr}" ]
    [ "$(cat "${TOOL_STUB_DIR}/argv")" = "4
agent
ssh-key-state
--socket
${TEST_TMP}/a dir/--socket" ]
    [ -z "$(tool_stub_stdin 1)" ]
    [ ! -f "${TEST_TMP}/ssh_add_args" ]
}

@test "ssh_agent_key_state asks the tool without checking its capabilities (#252)" {
    make_ssh_add_stub
    _key_state_answers 0
    export SSH_AUTH_SOCK="${TEST_TMP}/agent.sock"
    ORCHESTRATOR_CMD_CHECKED=1
    ORCHESTRATOR_CMD_CAPABILITIES="credfeto-orchestrator capabilities 1"
    run --separate-stderr _key_state
    [ "${output}" = ".0" ]
    [ -z "${stderr}" ]
    [ "$(tool_stub_call_count agent ssh-key-state)" -eq 1 ]
    [ ! -f "${TEST_TMP}/ssh_add_args" ]
}

@test "ssh_agent_key_state hands an unset or empty SSH_AUTH_SOCK to the tool as an empty --socket (#252)" {
    make_ssh_add_stub
    _key_state_answers 4
    unset SSH_AUTH_SOCK
    run --separate-stderr _key_state
    [ "${output}" = ".2" ]
    [ -z "${stderr}" ]
    export SSH_AUTH_SOCK=""
    run --separate-stderr _key_state
    [ "${output}" = ".2" ]
    [ -z "${stderr}" ]
    # The count, 4, shows the empty path is passed as an argument of its own
    [ "$(cat "${TOOL_STUB_DIR}/argv")" = $'4\nagent\nssh-key-state\n--socket\n\n4\nagent\nssh-key-state\n--socket' ]
    [ ! -f "${TEST_TMP}/ssh_add_args" ]
}

@test "ssh_agent_key_state returns the tool's 0 and 1, and 2 for the tool's 4, printing nothing (#252)" {
    make_ssh_add_stub
    export SSH_AUTH_SOCK="${TEST_TMP}/agent.sock"
    local answer
    for answer in 0:0 1:1 4:2; do
        _key_state_answers "${answer%%:*}"
        run --separate-stderr _key_state
        [ "${output}" = ".${answer##*:}" ]
        [ -z "${stderr}" ]
    done
    [ ! -f "${TEST_TMP}/ssh_add_args" ]
}

@test "ssh_agent_key_state warns and returns 3, never asking ssh-add, when the tool gives no answer (#252)" {
    make_ssh_add_stub
    export SSH_AUTH_SOCK="${TEST_TMP}/agent.sock"
    local tool_status
    for tool_status in 2 3 5 125 126 130; do
        _key_state_answers "${tool_status}"
        run --separate-stderr _key_state
        [ "${output}" = ".3" ]
        [ "${stderr}" = "! ${ORCHESTRATOR_CMD} agent ssh-key-state failed (exit ${tool_status}); cannot tell whether the agent holds a key" ]
    done
    [ "$(tool_stub_call_count agent ssh-key-state)" -eq 6 ]
    [ ! -f "${TEST_TMP}/ssh_add_args" ]
}

@test "ssh_agent_key_state warns and returns 3 when ORCHESTRATOR_CMD is missing or empty (#252)" {
    make_ssh_add_stub
    export SSH_AUTH_SOCK="${TEST_TMP}/agent.sock"
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr _key_state
    [ "${output}" = ".3" ]
    [[ "${stderr}" == *"no-such-tool agent ssh-key-state failed (exit 127); cannot tell whether the agent holds a key" ]]
    ORCHESTRATOR_CMD=""
    run --separate-stderr _key_state
    [ "${output}" = ".3" ]
    [[ "${stderr}" == *"ORCHESTRATOR_CMD agent ssh-key-state failed (exit 127); cannot tell whether the agent holds a key" ]]
    [ ! -f "${TEST_TMP}/ssh_add_args" ]
}

# A pkill that logs its arguments to ${TEST_TMP}/pkill_args and exits 0: stop_ssh_agent must never run it
make_pkill_stub() {
    make_stub pkill 'printf "%s\n" "$*" >> "${TEST_TMP}/pkill_args"
        exit 0'
}

# Runs stop_ssh_agent and prints what it wrote to stdout, then its status after a dot
_stop_agent() {
    stop_ssh_agent
    printf '.%s' "$?"
}

@test "stop_ssh_agent hands the socket and user to ORCHESTRATOR_CMD agent stop-ssh-agent (#252)" {
    make_agents_cmd_stub
    make_pkill_stub
    export SSH_AUTH_SOCK="${TEST_TMP}/a dir/--user"
    run --separate-stderr _stop_agent
    [ "${output}" = ".0" ]
    [ -z "${stderr}" ]
    [ "$(cat "${TEST_TMP}/cmd_args")" = "agent
stop-ssh-agent
--socket
${TEST_TMP}/a dir/--user
--user
$(id -un)
---" ]
    [ ! -f "${TEST_TMP}/pkill_args" ]
}

@test "stop_ssh_agent warns and signals nothing when the tool does not stop the agent (#252)" {
    make_agents_cmd_stub
    make_pkill_stub
    export SSH_AUTH_SOCK="${TEST_TMP}/agent.sock"
    local tool_status
    for tool_status in 1 2 3 4 125 126 130; do
        _tool_exits "${tool_status}"
        run --separate-stderr _stop_agent
        [ "${output}" = ".0" ]
        [ "${stderr}" = "! fake-orchestrator agent stop-ssh-agent failed (exit ${tool_status}); leaving the agent running" ]
    done
    [ "$(grep -c -x -e "--socket" "${TEST_TMP}/cmd_args")" -eq 7 ]
    [ ! -f "${TEST_TMP}/pkill_args" ]
}

@test "stop_ssh_agent warns and signals nothing when ORCHESTRATOR_CMD is missing or empty (#252)" {
    make_pkill_stub
    export SSH_AUTH_SOCK="${TEST_TMP}/agent.sock"
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr _stop_agent
    [ "${output}" = ".0" ]
    [[ "${stderr}" == *"no-such-tool agent stop-ssh-agent failed (exit 127); leaving the agent running" ]]
    ORCHESTRATOR_CMD=""
    run --separate-stderr _stop_agent
    [ "${output}" = ".0" ]
    [[ "${stderr}" == *"ORCHESTRATOR_CMD agent stop-ssh-agent failed (exit 127); leaving the agent running" ]]
    [ ! -f "${TEST_TMP}/pkill_args" ]
}

@test "stop_ssh_agent does nothing for an unset or empty SSH_AUTH_SOCK (#252)" {
    make_agents_cmd_stub
    make_pkill_stub
    unset SSH_AUTH_SOCK
    run --separate-stderr _stop_agent
    [ "${output}" = ".0" ]
    export SSH_AUTH_SOCK=""
    run --separate-stderr _stop_agent
    [ "${output}" = ".0" ]
    [ -z "${stderr}" ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
    [ ! -f "${TEST_TMP}/pkill_args" ]
}
