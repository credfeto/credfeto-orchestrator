#!/usr/bin/env bats

# The oneshot launcher (#252 slice 128 of 128): it checks its arguments, moves a legacy state directory, self-installs
# the tool and replaces itself with the tool's run tick, passing its own signal set and open-files limit. The
# self-install is mocked (its own tests are in test/oneshot-self-install.bats), so no test reaches a feed. The tool is a
# stand-in in the stub directory that logs each call's arguments, one line a call, to ${TEST_TMP}/tool-calls.

bats_require_minimum_version 1.5.0

load test_helper

setup() {
    setup_isolated_env
    # lib/globals then finds no tool named by the environment, as on a host
    unset ORCHESTRATOR_CMD
    # shellcheck source=/dev/null
    source "${REPO_ROOT}/oneshot"
    : > "${TEST_TMP}/tool-calls"
    : > "${TEST_TMP}/installs"
}

teardown() {
    cleanup_stubs
}

# Writes the tool stand-in to $1: --capabilities lists the lines of ${TEST_TMP}/capabilities; any other call is logged
_write_tool() {
    mkdir -p "$(dirname "$1")"
    make_stub_multiline tool \
        "printf '%s\n' \"\$*\" >> '${TEST_TMP}/tool-calls'" \
        "if [ \"\$1\" = --capabilities ]; then" \
        "    printf 'credfeto-orchestrator capabilities 1\n'" \
        "    cat '${TEST_TMP}/capabilities'" \
        "fi" \
        "exit 0"
    mv "${STUB_BIN}/tool" "$1"
}

# Makes the stand-in the self-installed tool, listing the commands given, one an argument, and the self-install a mock
# that logs the version cache minutes it ran with. A self-install with the cache off brings a tool listing the lines of
# ${TEST_TMP}/capabilities-from-feed when that file is there.
_self_installed_tool() {
    ORCHESTRATOR_CMD_INSTALL_DIR="${STUB_BIN}/install"
    ORCHESTRATOR_CMD="${ORCHESTRATOR_CMD_INSTALL_DIR}/current/${ORCHESTRATOR_CMD_BINARY}"
    _write_tool "${ORCHESTRATOR_CMD}"
    printf '%s\n' "$@" > "${TEST_TMP}/capabilities"
    self_install_orchestrator_cmd() {
        printf '%s\n' "${ORCHESTRATOR_CMD_VERSION_CACHE_MINUTES}" >> "${TEST_TMP}/installs"
        if [ "${ORCHESTRATOR_CMD_VERSION_CACHE_MINUTES}" = 0 ] && [ -f "${TEST_TMP}/capabilities-from-feed" ]; then
            cp "${TEST_TMP}/capabilities-from-feed" "${TEST_TMP}/capabilities"
        fi
    }
}

# The run tick call the launcher makes from this test: the checkout, then the owner when given ($1), then this shell's
# signal set as a command it runs sees it and its soft open-files limit
_tick_call() {
    local call="run tick --checkout-dir ${REPO_ROOT}"
    [ -z "${1:-}" ] || call+=" --owner $1"
    printf '%s --ignored-signals %s --open-files %s' "${call}" \
        "$(sed -n 's/^SigIgn:[[:space:]]*//p' /proc/self/status)" "$(ulimit -Sn)"
}

@test "an unknown argument stops the launcher before the self-install (#252)" {
    _self_installed_tool "run tick"
    run --separate-stderr main --bogus
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"Unknown argument: --bogus"* ]]
    [ ! -s "${TEST_TMP}/installs" ]
    [ ! -s "${TEST_TMP}/tool-calls" ]
}

@test "--owner without a value, or with characters an owner cannot have, stops the launcher (#252)" {
    _self_installed_tool "run tick"
    run --separate-stderr main --owner
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"--owner requires a value"* ]]
    run --separate-stderr main --owner 'bad owner'
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"--owner value contains invalid characters: bad owner"* ]]
    run --separate-stderr main --owner -dash
    [ "${status}" -eq 1 ]
    [ ! -s "${TEST_TMP}/installs" ]
    [ ! -s "${TEST_TMP}/tool-calls" ]
}

@test "a tool that lists run tick is exec'd with the checkout directory (#252)" {
    _self_installed_tool "discovery feed-response-field" "run tick"
    run --separate-stderr main
    [ "${status}" -eq 0 ]
    [ "$(cat "${TEST_TMP}/tool-calls")" = "--capabilities"$'\n'"$(_tick_call)" ]
    [ "$(cat "${TEST_TMP}/installs")" = "60" ]
}

@test "the owner is passed to run tick (#252)" {
    _self_installed_tool "run tick"
    run --separate-stderr main --owner my-org.1
    [ "${status}" -eq 0 ]
    [ "$(tail -n 1 "${TEST_TMP}/tool-calls")" = "$(_tick_call my-org.1)" ]
}

@test "a tool without run tick makes the launcher ask the self-install again, then warn and exit 0 (#252)" {
    _self_installed_tool "run session"
    run --separate-stderr main --owner my-org
    [ "${status}" -eq 0 ]
    [ "$(grep -c '^! ' <<< "${stderr}")" -eq 1 ]
    [[ "${stderr}" == *"(${ORCHESTRATOR_CMD}) does not list run tick and the self-install found no newer version - skipping this tick"* ]]
    # The second install skips the version cache
    [ "$(cat "${TEST_TMP}/installs")" = $'60\n0' ]
    [ "$(cat "${TEST_TMP}/tool-calls")" = $'--capabilities\n--capabilities' ]
}

@test "a tool the second self-install brings with run tick is exec'd (#252)" {
    _self_installed_tool "run session"
    printf 'run tick\n' > "${TEST_TMP}/capabilities-from-feed"
    run --separate-stderr main
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    [ "$(cat "${TEST_TMP}/installs")" = $'60\n0' ]
    [ "$(tail -n 1 "${TEST_TMP}/tool-calls")" = "$(_tick_call)" ]
}

@test "an ORCHESTRATOR_CMD from the environment is exec'd without asking its capabilities (#252)" {
    _write_tool "${STUB_BIN}/env-tool/tool"
    printf 'run session\n' > "${TEST_TMP}/capabilities"
    run --separate-stderr env ORCHESTRATOR_CMD="${STUB_BIN}/env-tool/tool" bash -c \
        "source \"\$1\"; self_install_orchestrator_cmd() { :; }; main --owner my-org" _ "${REPO_ROOT}/oneshot"
    [ "${status}" -eq 0 ]
    [ "$(cat "${TEST_TMP}/tool-calls")" = "$(_tick_call my-org)" ]
}

@test "the EXIT trap stops the ssh-agent when the launcher ends before the exec (#1103, #252)" {
    _self_installed_tool "run session"
    local sock="${TEST_TMP}/agent.sock"
    SSH_AUTH_SOCK="${sock}" run --separate-stderr main --bogus
    [ "${status}" -eq 1 ]
    [ "$(cat "${TEST_TMP}/tool-calls")" = "agent stop-ssh-agent --socket ${sock} --user $(id -un)" ]
    : > "${TEST_TMP}/tool-calls"
    SSH_AUTH_SOCK="${sock}" run --separate-stderr main
    [ "${status}" -eq 0 ]
    [ "$(tail -n 1 "${TEST_TMP}/tool-calls")" = "agent stop-ssh-agent --socket ${sock} --user $(id -un)" ]
}

@test "the EXIT trap does nothing once the tool is exec'd, or with no ssh-agent (#1103, #252)" {
    _self_installed_tool "run tick"
    SSH_AUTH_SOCK="${TEST_TMP}/agent.sock" run --separate-stderr main
    [ "${status}" -eq 0 ]
    [ "$(cat "${TEST_TMP}/tool-calls")" = "--capabilities"$'\n'"$(_tick_call)" ]
    : > "${TEST_TMP}/tool-calls"
    run --separate-stderr main --bogus
    [ "${status}" -eq 1 ]
    [ ! -s "${TEST_TMP}/tool-calls" ]
}

@test "the launcher passes the tool the signals its commands ignore and its open-files limit (#252)" {
    _self_installed_tool "run tick"
    # SIGPIPE (signal 13) ignored here, as systemd's IgnoreSIGPIPE= default leaves it, and a lower soft limit
    trap '' PIPE
    ulimit -Sn 256
    run --separate-stderr main
    trap - PIPE
    [ "${status}" -eq 0 ]
    local call ignored
    call=$(tail -n 1 "${TEST_TMP}/tool-calls")
    [[ "${call}" == "run tick --checkout-dir ${REPO_ROOT} --ignored-signals "*" --open-files 256" ]]
    ignored="${call#* --ignored-signals }"
    ignored="${ignored%% *}"
    [[ "${ignored}" =~ ^[0-9a-f]{16}$ ]]
    [ $((16#${ignored} & 16#1000)) -ne 0 ]
}

@test "a legacy ~/.orchestrator is moved to the state directory before the self-install (#52, #252)" {
    _self_installed_tool "run tick"
    ORCHESTRATOR_STATE_DIR="${XDG_STATE_HOME}/orchestrator"
    seed_legacy_orchestrator_dir
    run --separate-stderr main
    [ "${status}" -eq 0 ]
    [ ! -e "${HOME}/.orchestrator" ]
    [ "$(cat "${ORCHESTRATOR_STATE_DIR}/myorg/myrepo/Issue_1.fingerprint")" = "session-data" ]
}

@test "oneshot run as a script reaches main: an unknown argument fails (#252)" {
    run --separate-stderr "${REPO_ROOT}/oneshot" --bogus
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"Unknown argument: --bogus"* ]]
}
