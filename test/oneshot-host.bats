#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# --- add_gpg_podman_args unit tests --------------------------------------------

# --- preload_ssh_keys unit tests ----------------------------------------------
# Whether the agent holds a key is the tool's answer (ssh_agent_key_state, agent ssh-key-state; judged in C#). These
# check what preload_ssh_keys does with each status ssh_agent_key_state returns.

# Binds a socket at ${TEST_TMP}/ssh-agent.sock (nothing listens on it), exports it as SSH_AUTH_SOCK, logs every
# ssh-add call's arguments to ${TEST_TMP}/ssh-add.log (exit ${TEST_TMP}/ssh-add.status, 0 when absent) and every
# host-health alert to ${TEST_TMP}/discord.log
_preload_fixture() {
    local ssh_sock="${TEST_TMP}/ssh-agent.sock"
    python3 -c "import socket, sys; socket.socket(socket.AF_UNIX).bind(sys.argv[1])" "${ssh_sock}"
    export SSH_AUTH_SOCK="${ssh_sock}"
    # shellcheck disable=SC2016  # expanded by the stub, not here
    make_stub ssh-add 'printf "%s\n" "$*" >> "${TEST_TMP}/ssh-add.log"
        if [ -f "${TEST_TMP}/ssh-add.status" ]; then exit "$(cat "${TEST_TMP}/ssh-add.status")"; fi
        exit 0'
    notify_discord_host_health() { printf '%s\n' "$*" >> "${TEST_TMP}/discord.log"; }
}

@test "preload_ssh_keys is a no-op when SSH_AUTH_SOCK is unset" {
    unset SSH_AUTH_SOCK
    make_stub ssh-add 'exit 1'
    run preload_ssh_keys
    [ "${status}" -eq 0 ]
    [ "$(tool_stub_call_count agent)" -eq 0 ]
}

@test "preload_ssh_keys is a no-op when SSH_AUTH_SOCK is not a socket" {
    export SSH_AUTH_SOCK="${TEST_TMP}/not-a-socket"
    make_stub ssh-add 'exit 1'
    run preload_ssh_keys
    [ "${status}" -eq 0 ]
    [ "$(tool_stub_call_count agent)" -eq 0 ]
}

@test "preload_ssh_keys is a no-op when the agent already holds a key (the tool exits 0)" {
    _preload_fixture
    tool_stub_answer 0 "" agent ssh-key-state
    run preload_ssh_keys
    [ "${status}" -eq 0 ]
    [ "$(tool_stub_calls)" = "agent ssh-key-state --socket ${SSH_AUTH_SOCK}" ]
    [ ! -f "${TEST_TMP}/ssh-add.log" ]
    [ ! -f "${TEST_TMP}/discord.log" ]
}

@test "preload_ssh_keys calls ssh-add -q when the agent holds no keys (the tool exits 1)" {
    _preload_fixture
    tool_stub_answer 1 "" agent ssh-key-state
    run preload_ssh_keys
    [ "${status}" -eq 0 ]
    [ "$(cat "${TEST_TMP}/ssh-add.log")" = "-q" ]
    [ ! -f "${TEST_TMP}/discord.log" ]
}

@test "preload_ssh_keys dies when ssh-add fails to load keys" {
    _preload_fixture
    tool_stub_answer 1 "" agent ssh-key-state
    printf '1' > "${TEST_TMP}/ssh-add.status"
    run preload_ssh_keys
    [ "${status}" -ne 0 ]
    [[ "${output}" == *"no SSH keys could be loaded"* ]]
    grep -q "ssh_agent_no_keys" "${TEST_TMP}/discord.log"
}

@test "preload_ssh_keys dies rather than silently passing when nothing answers at the agent's socket (the tool exits 4, #1103)" {
    _preload_fixture
    # 4 = ssh-add's 2, "cannot connect to the agent": a dead/stale socket. This must not be treated
    # like 0 (already loaded); it must fail fast on the host instead of letting a dead socket get
    # mounted into every agent container.
    tool_stub_answer 4 "" agent ssh-key-state
    run preload_ssh_keys
    [ "${status}" -ne 0 ]
    [[ "${output}" == *"cannot connect to the agent"* ]]
    [ "$(cat "${TEST_TMP}/discord.log")" = "ssh_agent_down Cannot preload SSH keys: the agent at \`${SSH_AUTH_SOCK}\` is unreachable - the socket exists but nothing is listening on it." ]
    [ ! -f "${TEST_TMP}/ssh-add.log" ]
}

@test "preload_ssh_keys fails closed when the tool cannot tell whether the agent holds a key (#252)" {
    _preload_fixture
    local tool_status
    for tool_status in 2 3 125 130; do
        rm -f "${TEST_TMP}/discord.log"
        tool_stub_answer "${tool_status}" "" agent ssh-key-state
        run --separate-stderr preload_ssh_keys
        [ "${status}" -eq 1 ]
        [ -z "${output}" ]
        [[ "${stderr}" == *"agent ssh-key-state failed (exit ${tool_status}); cannot tell whether the agent holds a key"* ]]
        [[ "${stderr}" == *"✗ Cannot tell whether the agent at ${SSH_AUTH_SOCK} holds a key - ${ORCHESTRATOR_CMD} agent ssh-key-state gave no answer" ]]
        [ "$(cat "${TEST_TMP}/discord.log")" = "ssh_agent_unknown Cannot preload SSH keys: the keys of the agent at \`${SSH_AUTH_SOCK}\` could not be checked - \`${ORCHESTRATOR_CMD} agent ssh-key-state\` gave no answer (its exit status is in the run's log)." ]
    done
    [ ! -f "${TEST_TMP}/ssh-add.log" ]
}

@test "preload_ssh_keys fails closed on any status ssh_agent_key_state is not meant to return (#252)" {
    _preload_fixture
    ssh_agent_key_state() { return 5; }
    run preload_ssh_keys
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"Cannot tell whether the agent at ${SSH_AUTH_SOCK} holds a key"* ]]
    grep -q "^ssh_agent_unknown " "${TEST_TMP}/discord.log"
    [ ! -f "${TEST_TMP}/ssh-add.log" ]
}

# --- stop_ssh_agent unit tests ------------------------------------------------
# Which processes get stopped (only the agent on this run's own socket, #1122) is the tool's: tested in C#
# (test/fixtures/agents-stop-parity.json). These check only that the tool is asked, with the exact socket.

@test "stop_ssh_agent is a no-op when SSH_AUTH_SOCK is unset" {
    unset SSH_AUTH_SOCK
    run stop_ssh_agent
    [ "${status}" -eq 0 ]
    [ -z "$(tool_stub_calls)" ]
}

@test "stop_ssh_agent asks the tool to stop the agent on its own socket for its own user (#1122)" {
    export SSH_AUTH_SOCK="${TEST_TMP}/ssh-agent.sock"
    run stop_ssh_agent
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ "$(tool_stub_calls)" = "agent stop-ssh-agent --socket ${SSH_AUTH_SOCK} --user $(id -un)" ]
}

# --- cleanup_dangling_images unit tests ---------------------------------------

@test "cleanup_dangling_images calls podman image prune --force" {
    local args_log="${TEST_TMP}/podman_args"
    cat > "${STUB_BIN}/podman" << STUBEOF
#!/usr/bin/env bash
[ "\$1" = "image" ] && printf '%s\n' "\$@" >> "${args_log}" && exit 0
exit 0
STUBEOF
    chmod +x "${STUB_BIN}/podman"
    cleanup_dangling_images
    [ -f "${args_log}" ]
    grep -qFx 'image' "${args_log}"
    grep -qFx 'prune' "${args_log}"
    grep -qFx -- '--force' "${args_log}"
}

@test "cleanup_dangling_images succeeds even when podman image prune fails" {
    make_stub podman 'exit 1'
    run cleanup_dangling_images
    [ "${status}" -eq 0 ]
}

# --- verify_gpg_signing_ready unit tests --------------------------------------
