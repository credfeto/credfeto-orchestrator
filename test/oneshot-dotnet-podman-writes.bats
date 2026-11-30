#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here
# shellcheck disable=SC2329  # stand-in functions defined in test bodies are called by the functions under test

# ORCHESTRATOR_DOTNET_PODMAN_WRITES (#252): off by default; when on, the lib/podman writes (so far remove_container,
# the podman rm -f of a leftover agent container, of a failed pre-check's container and of a timed-out agent
# container) ask ORCHESTRATOR_CMD podman to do them, take its status when it is the function's own (0 or 1) and run
# their bash version, with a warning, when it is not. With ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN=1, or while
# ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN is anything but 0 (on by default), the tool is asked with --dry-run and
# bash always does the removal. test/oneshot-podman-writes-parity.bats checks what both sides do. No real container
# is ever touched: podman is a stand-in throughout.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# A stand-in for the tool: appends its arguments to ${TEST_TMP}/cmd_args (one a line, then ---), writes "tool stdout"
# to stdout and "tool stderr" to stderr, and exits with ${TEST_TMP}/status (0 when absent)
make_podman_writes_cmd_stub() {
    make_stub_multiline fake-orchestrator \
        '{ printf "%s\n" "$@"; printf -- "---\n"; } >> "${TEST_TMP}/cmd_args"' \
        'printf "tool stdout\n"' \
        'printf "tool stderr\n" >&2' \
        'if [ -f "${TEST_TMP}/status" ]; then exit "$(cat "${TEST_TMP}/status")"; fi' \
        'exit 0'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

# A podman stand-in: logs each call's arguments as one line to ${TEST_TMP}/podman_args, prints the name it removes
# on stdout and "podman stderr" on stderr, and exits with ${TEST_TMP}/podman_status (0 when absent)
make_podman_rm_stub() {
    make_stub podman 'printf "%s\n" "$*" >> "${TEST_TMP}/podman_args"
        printf "%s\n" "${3:-}"
        printf "podman stderr\n" >&2
        if [ -f "${TEST_TMP}/podman_status" ]; then exit "$(cat "${TEST_TMP}/podman_status")"; fi
        exit 0'
}

# The writes the stand-in was asked for, one "<write> <options...>" line each
_asked_writes() {
    [ -f "${TEST_TMP}/cmd_args" ] || return 0
    awk '$0 == "---" { print line; line = ""; next } { line = (line == "" ? $0 : line " " $0) }' "${TEST_TMP}/cmd_args" \
        | sed 's/^podman //'
}

_live() {
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=1
    ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN=0
    ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN=0
}

@test "ORCHESTRATOR_DOTNET_PODMAN_WRITES and its dry run default to off, container removal's own dry run to on (#252)" {
    run env -u ORCHESTRATOR_DOTNET_PODMAN_WRITES -u ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN \
        -u ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN bash -c \
        'source "'"${REPO_ROOT}"'/oneshot"; printf "%s %s %s" "${ORCHESTRATOR_DOTNET_PODMAN_WRITES}" \
            "${ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN}" "${ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "0 0 1" ]
}

@test "remove_container never runs ORCHESTRATOR_CMD while ORCHESTRATOR_DOTNET_PODMAN_WRITES is off, dry run or not (#252)" {
    make_podman_writes_cmd_stub
    make_podman_rm_stub
    local dry_run
    for dry_run in 0 1; do
        ORCHESTRATOR_DOTNET_PODMAN_WRITES=0
        ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN="${dry_run}"
        ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN="${dry_run}"
        run --separate-stderr remove_container orchestrator-org
        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "orchestrator-org
podman stderr" ]
        run --separate-stderr remove_container "a name" quiet
        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ -z "${stderr}" ]
    done
    [ ! -f "${TEST_TMP}/cmd_args" ]
    [ "$(cat "${TEST_TMP}/podman_args")" = "rm -f orchestrator-org
rm -f a name
rm -f orchestrator-org
rm -f a name" ]
}

@test "remove_container returns 1 for any podman failure, shown or quiet, while switched off (#252)" {
    make_podman_rm_stub
    local exit_code
    for exit_code in 1 2 125 137; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/podman_status"
        run --separate-stderr remove_container orchestrator-org
        [ "${status}" -eq 1 ]
        run --separate-stderr remove_container orchestrator-org quiet
        [ "${status}" -eq 1 ]
        [ -z "${stderr}" ]
    done
}

@test "remove_container hands the name to ORCHESTRATOR_CMD podman remove-container when switched on (#252)" {
    make_podman_writes_cmd_stub
    make_podman_rm_stub
    _live
    remove_container orchestrator-org 2> /dev/null
    remove_container "a name" quiet 2> /dev/null
    remove_container "" 2> /dev/null
    [ "$(_asked_writes)" = "remove-container --name orchestrator-org
remove-container --name a name --hide-output
remove-container --name " ]
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "remove_container returns the tool's own status without running podman, the tool's stdout sent to stderr (#252)" {
    make_podman_writes_cmd_stub
    make_podman_rm_stub
    _live
    local exit_code
    for exit_code in 0 1; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        run --separate-stderr remove_container orchestrator-org
        [ "${status}" -eq "${exit_code}" ]
        [ -z "${output}" ]
        [ "${stderr}" = "tool stdout
tool stderr" ]
        run --separate-stderr remove_container orchestrator-org quiet
        [ "${status}" -eq "${exit_code}" ]
        [ -z "${output}" ]
    done
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "remove_container runs podman in bash, with a warning, when ORCHESTRATOR_CMD refuses, fails or is missing (#252)" {
    make_podman_writes_cmd_stub
    make_podman_rm_stub
    _live
    local exit_code
    for exit_code in 2 3 125 130 143; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        run --separate-stderr remove_container orchestrator-org
        [ "${status}" -eq 0 ]
        [[ "${stderr}" == *"fake-orchestrator podman remove-container failed (exit ${exit_code}); running podman in bash instead"* ]]
        [[ "${stderr}" == *$'orchestrator-org\npodman stderr' ]]
        printf '1' > "${TEST_TMP}/podman_status"
        run --separate-stderr remove_container orchestrator-org quiet
        [ "${status}" -eq 1 ]
        [[ "${stderr}" == *"running podman in bash instead" ]]
        rm -f "${TEST_TMP}/podman_status"
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr remove_container orchestrator-org quiet
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"no-such-tool podman remove-container failed (exit 127); running podman in bash instead"* ]]
    [ "$(grep -c '^rm -f orchestrator-org$' "${TEST_TMP}/podman_args")" -eq 11 ]
}

@test "remove_container is a dry run by default: the tool is asked with --dry-run, then bash removes the container (#252)" {
    make_podman_writes_cmd_stub
    make_podman_rm_stub
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=1
    # Both dry-run settings keep the defaults lib/globals gave them
    [ "${ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN}" = 0 ]
    [ "${ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN}" = 1 ]
    run --separate-stderr remove_container orchestrator-org
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ "${stderr}" = "tool stdout
tool stderr
orchestrator-org
podman stderr" ]
    run --separate-stderr remove_container orchestrator-org quiet
    [ "${status}" -eq 0 ]
    [ "${stderr}" = "tool stdout
tool stderr" ]
    [ "$(_asked_writes)" = "remove-container --name orchestrator-org --dry-run
remove-container --name orchestrator-org --hide-output --dry-run" ]
    [ "$(cat "${TEST_TMP}/podman_args")" = "rm -f orchestrator-org
rm -f orchestrator-org" ]
}

@test "remove_container stays a dry run unless ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN is exactly 0, or with the writes' dry run (#252)" {
    make_podman_writes_cmd_stub
    make_podman_rm_stub
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=1
    local remove
    ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN=0
    for remove in 1 "" yes 00 off; do
        ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN="${remove}"
        remove_container orchestrator-org quiet 2> /dev/null
    done
    ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN=0
    ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN=1
    remove_container orchestrator-org quiet 2> /dev/null
    [ "$(_asked_writes | grep -c -- ' --dry-run$')" -eq 6 ]
    [ "$(grep -c '^rm -f orchestrator-org$' "${TEST_TMP}/podman_args")" -eq 6 ]
    ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN=0
    remove_container orchestrator-org quiet 2> /dev/null
    [ "$(_asked_writes | tail -n 1)" = "remove-container --name orchestrator-org --hide-output" ]
    [ "$(grep -c '^rm -f orchestrator-org$' "${TEST_TMP}/podman_args")" -eq 6 ]
}

@test "a dry run that fails warns, and bash still removes the container with podman's own status (#252)" {
    make_podman_writes_cmd_stub
    make_podman_rm_stub
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=1
    ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN=1
    printf '3' > "${TEST_TMP}/status"
    printf '2' > "${TEST_TMP}/podman_status"
    run --separate-stderr remove_container orchestrator-org
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"fake-orchestrator podman remove-container --dry-run failed (exit 3); running podman in bash"* ]]
    [ "$(cat "${TEST_TMP}/podman_args")" = "rm -f orchestrator-org" ]
}

@test "remove_container asks the tool only when its capability list names the command (#252)" {
    make_podman_writes_cmd_stub
    make_podman_rm_stub
    _live
    ORCHESTRATOR_CMD_CHECKED=1
    ORCHESTRATOR_CMD_CAPABILITIES=$'\n''podman container-exists'$'\n'
    run --separate-stderr remove_container orchestrator-org quiet
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
    [ "$(cat "${TEST_TMP}/podman_args")" = "rm -f orchestrator-org" ]
    ORCHESTRATOR_CMD_CAPABILITIES=$'\n''podman remove-container'$'\n'
    run --separate-stderr remove_container orchestrator-org quiet
    [ "$(_asked_writes)" = "remove-container --name orchestrator-org --hide-output" ]
}

@test "the capability check runs when only ORCHESTRATOR_DOTNET_PODMAN_WRITES or ORCHESTRATOR_DOTNET_GIT_WRITES is on (#252)" {
    ORCHESTRATOR_DOTNET_PODMAN=0
    ORCHESTRATOR_DOTNET_GIT=0
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=1
    ORCHESTRATOR_DOTNET_GIT_WRITES=0
    _orchestrator_cmd_area_on podman
    run _orchestrator_cmd_area_on git
    [ "${status}" -eq 1 ]
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=0
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    _orchestrator_cmd_area_on git
    run _orchestrator_cmd_area_on podman
    [ "${status}" -eq 1 ]
    ORCHESTRATOR_DOTNET_PODMAN=1
    _orchestrator_cmd_area_on podman
}

@test "ensure_agent_container_ready removes a leftover container through the tool when switched on (#252)" {
    make_podman_writes_cmd_stub
    make_podman_rm_stub
    agent_container_exists() { return 0; }
    agent_container_running() { return 1; }
    cleanup_dangling_images() { return 0; }
    prune_transcripts() { return 0; }
    prune_codegraph_indexes() { return 0; }
    pull_agent_image_once() { return 0; }
    notify_discord_claude_error() { printf '%s\n' "$*" >> "${TEST_TMP}/notified"; }
    _live
    run --separate-stderr ensure_agent_container_ready orchestrator-org Issue 7
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"Removing leftover (non-running) container orchestrator-org from a previous run"* ]]
    [ "$(_asked_writes)" = "remove-container --name orchestrator-org" ]
    [ ! -f "${TEST_TMP}/podman_args" ]
    # The tool says podman failed, so the launch dies, as it does when bash's podman rm fails
    printf '1' > "${TEST_TMP}/status"
    run --separate-stderr ensure_agent_container_ready orchestrator-org Issue 7
    [ "${status}" -ne 0 ]
    [[ "${stderr}" == *"Failed to remove leftover container orchestrator-org"* ]]
    grep -q "Failed to remove leftover container orchestrator-org" "${TEST_TMP}/notified"
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "run_claude_fresh removes a timed-out agent container through the tool when switched on (#252)" {
    make_podman_writes_cmd_stub
    make_podman_rm_stub
    timeout() { return 124; }
    validate_bind_mounts() { return 0; }
    notify_discord_claude_error() { return 0; }
    record_session_outcome() { return 0; }
    CLAUDE_PROMPT="prompt"
    PODMAN_CONTAINER_NAME=orchestrator-org
    AGENT_TIMEOUT_SECS=1
    AGENT_TIMEOUT_MINUTES=1
    _live
    printf '1' > "${TEST_TMP}/status"
    run --separate-stderr run_claude_fresh "${TEST_TMP}/result.json" Issue 7
    [ "${status}" -ne 0 ]
    [[ "${stderr}" == *"timed out after 1 minutes"* ]]
    [ "$(_asked_writes)" = "remove-container --name orchestrator-org --hide-output" ]
    [ ! -f "${TEST_TMP}/podman_args" ]
}
