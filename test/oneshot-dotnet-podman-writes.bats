#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here
# shellcheck disable=SC2329  # stand-in functions defined in test bodies are called by the functions under test

# ORCHESTRATOR_DOTNET_PODMAN_WRITES (#252): on by default where ORCHESTRATOR_CMD is found; when on, the lib/podman writes
# that still have a bash version (remove_container, the podman rm -f of a leftover agent container, of a failed
# pre-check's container and of a timed-out agent container; cleanup_dangling_images, the podman image prune --force;
# remove_podman_secrets, the podman secret rm of the launch's secrets) ask ORCHESTRATOR_CMD podman to do them, take its
# status when it is the function's own (0 or 1) and run their bash version, with a warning, when it is not. With
# ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN=1, or for the removal while ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN, for
# the prune while ORCHESTRATOR_DOTNET_PODMAN_PRUNE_DRY_RUN and for the secret removal while
# ORCHESTRATOR_DOTNET_PODMAN_SECRET_REMOVE_DRY_RUN is anything but 0 (all on by default), the tool is asked with
# --dry-run and bash always does the write.
# pull_image, the podman pull of the agent image, and create_secret, the podman secret create of each launch secret,
# always ask the tool since slice 89 of ~109 (podman pull-image, podman create-secret): no switch, no capability check,
# no dry run and no podman in bash; a tool that gives no answer warns and the write fails (1).
# test/oneshot-podman-writes-parity.bats checks what both sides do. No real container or image is ever touched: podman
# is a stand-in throughout.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# A stand-in for the tool: appends its arguments to ${TEST_TMP}/cmd_args (one a line, then ---), writes "tool stdout"
# to stdout and "tool stderr" to stderr, and exits with ${TEST_TMP}/status (0 when absent). Asked for create-secret
# with that status 0 or 1 (podman ran), it appends what it reads on stdin, as the real tool's podman would read it, to
# ${TEST_TMP}/tool_stdin; with any other status it reads nothing, as the real tool reads nothing when it refuses.
make_podman_writes_cmd_stub() {
    make_stub_multiline fake-orchestrator \
        '{ printf "%s\n" "$@"; printf -- "---\n"; } >> "${TEST_TMP}/cmd_args"' \
        'tool_status=0; if [ -f "${TEST_TMP}/status" ]; then tool_status=$(cat "${TEST_TMP}/status"); fi' \
        'if [ "$2" = create-secret ] && { [ "${tool_status}" = 0 ] || [ "${tool_status}" = 1 ]; }; then cat >> "${TEST_TMP}/tool_stdin"; fi' \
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

# A podman stand-in for the pull and the prune: logs each call's arguments as one line to ${TEST_TMP}/podman_args,
# prints "podman stdout" on stdout and "podman stderr" on stderr, and exits with ${TEST_TMP}/podman_status (0 when
# absent)
make_podman_image_stub() {
    make_stub podman 'printf "%s\n" "$*" >> "${TEST_TMP}/podman_args"
        printf "podman stdout\n"
        printf "podman stderr\n" >&2
        if [ -f "${TEST_TMP}/podman_status" ]; then exit "$(cat "${TEST_TMP}/podman_status")"; fi
        exit 0'
}

_live() {
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=1
    ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN=0
    ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN=0
    ORCHESTRATOR_DOTNET_PODMAN_PRUNE_DRY_RUN=0
    ORCHESTRATOR_DOTNET_PODMAN_SECRET_REMOVE_DRY_RUN=0
}

@test "with no ORCHESTRATOR_CMD, ORCHESTRATOR_DOTNET_PODMAN_WRITES falls back to off; its dry run defaults to off, the removal's, prune's and secret removal's own dry runs to on (#252)" {
    run env -u ORCHESTRATOR_CMD -u ORCHESTRATOR_DOTNET_PODMAN_WRITES -u ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN \
        -u ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN -u ORCHESTRATOR_DOTNET_PODMAN_PRUNE_DRY_RUN \
        -u ORCHESTRATOR_DOTNET_PODMAN_SECRET_REMOVE_DRY_RUN bash -c \
        'source "'"${REPO_ROOT}"'/oneshot"; printf "%s %s %s %s %s" "${ORCHESTRATOR_DOTNET_PODMAN_WRITES}" \
            "${ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN}" "${ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN}" \
            "${ORCHESTRATOR_DOTNET_PODMAN_PRUNE_DRY_RUN}" "${ORCHESTRATOR_DOTNET_PODMAN_SECRET_REMOVE_DRY_RUN}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "0 0 1 1 1" ]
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
    # The run itself is asked for its dry run (on by default) before bash's timeout runs it
    [ "$(_asked_writes | grep -v '^run-container ')" = "remove-container --name orchestrator-org --hide-output" ]
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "with the switch off cleanup_dangling_images never runs ORCHESTRATOR_CMD, while pull_image always asks it, dry run or not (#252)" {
    make_podman_writes_cmd_stub
    make_podman_image_stub
    local dry_run
    for dry_run in 0 1; do
        ORCHESTRATOR_DOTNET_PODMAN_WRITES=0
        ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN="${dry_run}"
        ORCHESTRATOR_DOTNET_PODMAN_PRUNE_DRY_RUN="${dry_run}"
        run --separate-stderr pull_image ghcr.io/credfeto/agent:latest
        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "tool stdout
tool stderr" ]
        run --separate-stderr cleanup_dangling_images
        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ -z "${stderr}" ]
    done
    [ "$(_asked_writes)" = "pull-image --image ghcr.io/credfeto/agent:latest
pull-image --image ghcr.io/credfeto/agent:latest" ]
    [ "$(cat "${TEST_TMP}/podman_args")" = "image prune --force
image prune --force" ]
}

@test "cleanup_dangling_images returns 0 for any podman failure while switched off (#252)" {
    make_podman_image_stub
    local exit_code
    for exit_code in 1 2 125 137; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/podman_status"
        run --separate-stderr cleanup_dangling_images
        [ "${status}" -eq 0 ]
        [ -z "${stderr}" ]
    done
}

@test "pull_image and cleanup_dangling_images hand their writes to ORCHESTRATOR_CMD podman when switched on (#252)" {
    make_podman_writes_cmd_stub
    make_podman_image_stub
    _live
    pull_image ghcr.io/credfeto/agent:latest 2> /dev/null
    pull_image "an image" 2> /dev/null
    pull_image "" 2> /dev/null
    cleanup_dangling_images 2> /dev/null
    [ "$(_asked_writes | sed -n 1,2p)" = "pull-image --image ghcr.io/credfeto/agent:latest
pull-image --image an image" ]
    [ "$(_asked_writes | sed -n 3p)" = "pull-image --image " ]
    [ "$(_asked_writes | sed -n 4p)" = "prune-images" ]
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "pull_image returns the tool's own status, cleanup_dangling_images 0, without running podman, the tool's stdout sent to stderr (#252)" {
    make_podman_writes_cmd_stub
    make_podman_image_stub
    _live
    local exit_code
    for exit_code in 0 1; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        run --separate-stderr pull_image agent
        [ "${status}" -eq "${exit_code}" ]
        [ -z "${output}" ]
        [ "${stderr}" = "tool stdout
tool stderr" ]
        run --separate-stderr cleanup_dangling_images
        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "tool stdout
tool stderr" ]
    done
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "pull_image warns and fails, running no podman, when ORCHESTRATOR_CMD refuses, fails or is missing; cleanup_dangling_images still prunes in bash (#252)" {
    make_podman_writes_cmd_stub
    make_podman_image_stub
    _live
    local exit_code
    for exit_code in 2 3 125 130 143; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        run --separate-stderr pull_image agent
        [ "${status}" -eq 1 ]
        [ -z "${output}" ]
        [ "${stderr}" = "tool stdout
tool stderr

! fake-orchestrator podman pull-image failed (exit ${exit_code}); the pull not done" ]
        run --separate-stderr cleanup_dangling_images
        [ "${status}" -eq 0 ]
        [[ "${stderr}" == *"fake-orchestrator podman prune-images failed (exit ${exit_code}); running podman in bash instead" ]]
        [[ "${stderr}" != *"podman stderr"* ]]
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr pull_image agent
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"/no-such-tool podman pull-image failed (exit 127); the pull not done" ]]
    run --separate-stderr cleanup_dangling_images
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"no-such-tool podman prune-images failed (exit 127); running podman in bash instead"* ]]
    [ "$(grep -c '^pull' "${TEST_TMP}/podman_args")" -eq 0 ]
    [ "$(grep -c '^image prune --force$' "${TEST_TMP}/podman_args")" -eq 6 ]
}

@test "the prune is a dry run by default: the tool is asked with --dry-run, then bash prunes (#252)" {
    make_podman_writes_cmd_stub
    make_podman_image_stub
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=1
    # Every dry-run setting keeps the default lib/globals gave it
    [ "${ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN}" = 0 ]
    [ "${ORCHESTRATOR_DOTNET_PODMAN_PRUNE_DRY_RUN}" = 1 ]
    run --separate-stderr cleanup_dangling_images
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ "${stderr}" = "tool stdout
tool stderr" ]
    [ "$(_asked_writes)" = "prune-images --dry-run" ]
    [ "$(cat "${TEST_TMP}/podman_args")" = "image prune --force" ]
}

@test "the prune stays a dry run unless ORCHESTRATOR_DOTNET_PODMAN_PRUNE_DRY_RUN is exactly 0, or with the writes' dry run (#252)" {
    make_podman_writes_cmd_stub
    make_podman_image_stub
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=1
    ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN=0
    local prune
    ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN=0
    for prune in 1 "" yes 00 off; do
        ORCHESTRATOR_DOTNET_PODMAN_PRUNE_DRY_RUN="${prune}"
        cleanup_dangling_images 2> /dev/null
    done
    ORCHESTRATOR_DOTNET_PODMAN_PRUNE_DRY_RUN=0
    ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN=1
    cleanup_dangling_images 2> /dev/null
    [ "$(_asked_writes | grep -c -- '^prune-images --dry-run$')" -eq 6 ]
    [ "$(grep -c '^image prune --force$' "${TEST_TMP}/podman_args")" -eq 6 ]
    ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN=0
    cleanup_dangling_images 2> /dev/null
    [ "$(_asked_writes | tail -n 1)" = "prune-images" ]
    [ "$(grep -c '^image prune --force$' "${TEST_TMP}/podman_args")" -eq 6 ]
}

@test "the pull has no dry run: the writes', removal's and prune's dry runs all leave it live, never --dry-run (#252)" {
    make_podman_writes_cmd_stub
    make_podman_image_stub
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=1
    ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN=1
    ORCHESTRATOR_DOTNET_PODMAN_PRUNE_DRY_RUN=1
    local dry_run
    for dry_run in 0 1 yes; do
        ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN="${dry_run}"
        printf '1' > "${TEST_TMP}/status"
        run --separate-stderr pull_image agent
        [ "${status}" -eq 1 ]
        [ "${stderr}" = "tool stdout
tool stderr" ]
        rm -f "${TEST_TMP}/status"
        run --separate-stderr pull_image agent
        [ "${status}" -eq 0 ]
    done
    [ "$(_asked_writes | grep -c '^pull-image --image agent$')" -eq 6 ]
    [ "$(_asked_writes | grep -c -- '--dry-run')" -eq 0 ]
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "a prune dry run that fails warns, and bash still prunes (#252)" {
    make_podman_writes_cmd_stub
    make_podman_image_stub
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=1
    ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN=1
    printf '3' > "${TEST_TMP}/status"
    printf '2' > "${TEST_TMP}/podman_status"
    run --separate-stderr cleanup_dangling_images
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"fake-orchestrator podman prune-images --dry-run failed (exit 3); running podman in bash" ]]
    [ "$(cat "${TEST_TMP}/podman_args")" = "image prune --force" ]
}

@test "cleanup_dangling_images asks the tool only when its capability list names the command, pull_image whatever it lists (#252)" {
    make_podman_writes_cmd_stub
    make_podman_image_stub
    _live
    ORCHESTRATOR_CMD_CHECKED=1
    ORCHESTRATOR_CMD_CAPABILITIES=$'\n''podman remove-container'$'\n'
    run --separate-stderr pull_image agent
    [ "${status}" -eq 0 ]
    [ "${stderr}" = "tool stdout
tool stderr" ]
    run --separate-stderr cleanup_dangling_images
    [ -z "${stderr}" ]
    [ "$(_asked_writes)" = "pull-image --image agent" ]
    [ "$(cat "${TEST_TMP}/podman_args")" = "image prune --force" ]
    ORCHESTRATOR_CMD_CAPABILITIES=$'\n''podman pull-image'$'\n''podman prune-images'$'\n'
    run --separate-stderr pull_image agent
    run --separate-stderr cleanup_dangling_images
    [ "$(_asked_writes)" = "pull-image --image agent
pull-image --image agent
prune-images" ]
}

@test "pull_agent_image_once pulls through the tool when switched on, and falls back to the cached image when the tool says the pull failed (#252)" {
    make_podman_writes_cmd_stub
    make_podman_image_stub
    pull_duration_exceeds_baseline() { return 1; }
    record_pull_duration() { printf '%s\n' "$1" >> "${TEST_TMP}/durations"; }
    agent_image_cached() { printf '%s\n' "$1" >> "${TEST_TMP}/cached"; }
    notify_discord_pull_failed() { printf '%s\n' "$*" >> "${TEST_TMP}/notified"; }
    ORCHESTRATOR_IMAGE=ghcr.io/credfeto/agent:latest
    ORCHESTRATOR_IMAGE_PULLED_THIS_RUN=0
    _live
    pull_agent_image_once Issue 7 2> "${TEST_TMP}/stderr"
    [ "${ORCHESTRATOR_IMAGE_PULLED_THIS_RUN}" = 1 ]
    [ "$(_asked_writes)" = "pull-image --image ghcr.io/credfeto/agent:latest" ]
    [ "$(wc -l < "${TEST_TMP}/durations")" -eq 1 ]
    grep -q "Pulling latest image ghcr.io/credfeto/agent:latest" "${TEST_TMP}/stderr"
    # The tool says podman failed: the cached image is used and the next item retries the pull
    ORCHESTRATOR_IMAGE_PULLED_THIS_RUN=0
    printf '1' > "${TEST_TMP}/status"
    run --separate-stderr pull_agent_image_once Issue 7
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"Failed to pull ghcr.io/credfeto/agent:latest — falling back to the cached local image"* ]]
    [ "$(cat "${TEST_TMP}/cached")" = "ghcr.io/credfeto/agent:latest" ]
    [ ! -f "${TEST_TMP}/podman_args" ]
    [ ! -f "${TEST_TMP}/notified" ]
}

@test "pull_agent_image_once takes a pull the tool gives no answer for as failed: the cached image or a notified death, never marked pulled (#252)" {
    make_podman_writes_cmd_stub
    make_podman_image_stub
    pull_duration_exceeds_baseline() { return 1; }
    record_pull_duration() { printf '%s\n' "$1" >> "${TEST_TMP}/durations"; }
    notify_discord_pull_failed() { printf '%s\n' "$*" >> "${TEST_TMP}/notified"; }
    ORCHESTRATOR_IMAGE=ghcr.io/credfeto/agent:latest
    local exit_code
    for exit_code in 2 3 125 127; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        agent_image_cached() { return 0; }
        ORCHESTRATOR_IMAGE_PULLED_THIS_RUN=0
        pull_agent_image_once Issue 7 2> "${TEST_TMP}/stderr"
        [ "${ORCHESTRATOR_IMAGE_PULLED_THIS_RUN}" = 0 ]
        grep -qF "fake-orchestrator podman pull-image failed (exit ${exit_code}); the pull not done" "${TEST_TMP}/stderr"
        grep -qF "Failed to pull ghcr.io/credfeto/agent:latest — falling back to the cached local image" \
            "${TEST_TMP}/stderr"
        # With no cached image (or none the tool can see) the run notifies and dies
        agent_image_cached() { return 2; }
        run --separate-stderr pull_agent_image_once Issue 7
        [ "${status}" -ne 0 ]
        [[ "${stderr}" == *"Failed to pull ghcr.io/credfeto/agent:latest and no cached local image is available"* ]]
        [ "${ORCHESTRATOR_IMAGE_PULLED_THIS_RUN}" = 0 ]
    done
    [ "$(grep -c 'Failed to pull ghcr.io/credfeto/agent:latest and no cached local image is available' \
        "${TEST_TMP}/notified")" -eq 4 ]
    [ ! -f "${TEST_TMP}/durations" ]
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "ensure_agent_container_ready prunes and pulls through the tool when switched on (#252)" {
    make_podman_writes_cmd_stub
    make_podman_image_stub
    agent_container_exists() { return 1; }
    prune_transcripts() { return 0; }
    prune_codegraph_indexes() { return 0; }
    pull_duration_exceeds_baseline() { return 1; }
    record_pull_duration() { return 0; }
    ORCHESTRATOR_IMAGE=ghcr.io/credfeto/agent:latest
    ORCHESTRATOR_IMAGE_PULLED_THIS_RUN=0
    _live
    run --separate-stderr ensure_agent_container_ready orchestrator-org Issue 7
    [ "${status}" -eq 0 ]
    [ "$(_asked_writes)" = "prune-images
pull-image --image ghcr.io/credfeto/agent:latest" ]
    [ ! -f "${TEST_TMP}/podman_args" ]
}

# A podman stand-in for the secrets: logs each call's arguments as one line to ${TEST_TMP}/podman_args, appends what a
# secret create reads on stdin to ${TEST_TMP}/podman_stdin, prints "podman stdout" on stdout and "podman stderr" on
# stderr, and exits with ${TEST_TMP}/podman_status (0 when absent)
make_podman_secret_stub() {
    make_stub podman 'printf "%s\n" "$*" >> "${TEST_TMP}/podman_args"
        if [ "$1 $2" = "secret create" ]; then cat >> "${TEST_TMP}/podman_stdin"; fi
        printf "podman stdout\n"
        printf "podman stderr\n" >&2
        if [ -f "${TEST_TMP}/podman_status" ]; then exit "$(cat "${TEST_TMP}/podman_status")"; fi
        exit 0'
}

# A secret with a final newline, a tab and no trailing newline of its own: the pipe must carry it byte for byte
_test_secret() {
    printf 'not-a-real\tsecret\nsecond line'
}

@test "with the switch off remove_podman_secrets never runs ORCHESTRATOR_CMD, while create_secret always asks it with the secret on stdin, dry run or not (#252)" {
    make_podman_writes_cmd_stub
    make_podman_secret_stub
    local dry_run
    for dry_run in 0 1; do
        ORCHESTRATOR_DOTNET_PODMAN_WRITES=0
        ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN="${dry_run}"
        ORCHESTRATOR_DOTNET_PODMAN_SECRET_REMOVE_DRY_RUN="${dry_run}"
        run --separate-stderr remove_podman_secrets claude-oauth-org "gh enterprise"
        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ -z "${stderr}" ]
        _test_secret > "${TEST_TMP}/secret"
        run --separate-stderr create_secret claude-oauth-org < "${TEST_TMP}/secret"
        [ "${status}" -eq 0 ]
        [ "${output}" = "tool stdout" ]
        [ "${stderr}" = "tool stderr" ]
    done
    [ "$(_asked_writes)" = "create-secret --name claude-oauth-org
create-secret --name claude-oauth-org" ]
    [ "$(cat "${TEST_TMP}/tool_stdin")" = "$(_test_secret)$(_test_secret)" ]
    [ "$(cat "${TEST_TMP}/podman_args")" = "secret rm claude-oauth-org gh enterprise
secret rm claude-oauth-org gh enterprise" ]
    [ ! -f "${TEST_TMP}/podman_stdin" ]
}

@test "remove_podman_secrets returns 0 for any podman failure while switched off (#252)" {
    make_podman_secret_stub
    local exit_code
    for exit_code in 1 2 125 137; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/podman_status"
        run --separate-stderr remove_podman_secrets claude-oauth-org
        [ "${status}" -eq 0 ]
        [ -z "${stderr}" ]
    done
}

@test "remove_podman_secret does nothing for an empty name and removes one name through remove_podman_secrets (#252)" {
    make_podman_writes_cmd_stub
    make_podman_secret_stub
    _live
    remove_podman_secret "" 2> /dev/null
    [ ! -f "${TEST_TMP}/cmd_args" ]
    remove_podman_secret claude-oauth-org 2> /dev/null
    [ "$(_asked_writes)" = "remove-secrets --name claude-oauth-org" ]
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=0
    remove_podman_secret "" 2> /dev/null
    remove_podman_secret claude-oauth-org 2> /dev/null
    [ "$(cat "${TEST_TMP}/podman_args")" = "secret rm claude-oauth-org" ]
}

@test "remove_podman_secrets hands every name to ORCHESTRATOR_CMD podman remove-secrets and returns 0 (#252)" {
    make_podman_writes_cmd_stub
    make_podman_secret_stub
    _live
    local exit_code
    for exit_code in 0 1; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        run --separate-stderr remove_podman_secrets "" claude-oauth-org "gh enterprise"
        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "tool stdout
tool stderr" ]
    done
    [ "$(_asked_writes)" = "remove-secrets --name  --name claude-oauth-org --name gh enterprise
remove-secrets --name  --name claude-oauth-org --name gh enterprise" ]
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "create_secret hands the secret to ORCHESTRATOR_CMD podman create-secret on stdin, its stdout kept, and returns its status (#252)" {
    make_podman_writes_cmd_stub
    make_podman_secret_stub
    _live
    local exit_code
    for exit_code in 0 1; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        _test_secret > "${TEST_TMP}/secret"
        run --separate-stderr create_secret "claude oauth" < "${TEST_TMP}/secret"
        [ "${status}" -eq "${exit_code}" ]
        [ "${output}" = "tool stdout" ]
        [ "${stderr}" = "tool stderr" ]
    done
    [ "$(_asked_writes)" = "create-secret --name claude oauth
create-secret --name claude oauth" ]
    [ "$(cat "${TEST_TMP}/tool_stdin")" = "$(_test_secret)$(_test_secret)" ]
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "create_secret warns and fails, running no podman and reading no secret, when ORCHESTRATOR_CMD refuses, fails or is missing; remove_podman_secrets still removes in bash (#252)" {
    make_podman_writes_cmd_stub
    make_podman_secret_stub
    _live
    local exit_code
    _test_secret > "${TEST_TMP}/secret"
    for exit_code in 2 3 125 130 143; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        run --separate-stderr remove_podman_secrets claude-oauth-org
        [ "${status}" -eq 0 ]
        [[ "${stderr}" == *"fake-orchestrator podman remove-secrets failed (exit ${exit_code}); running podman in bash instead" ]]
        run --separate-stderr create_secret claude-oauth-org < "${TEST_TMP}/secret"
        [ "${status}" -eq 1 ]
        [ "${output}" = "tool stdout" ]
        [ "${stderr}" = "tool stderr

! fake-orchestrator podman create-secret failed (exit ${exit_code}); the secret's creation not done" ]
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr create_secret claude-oauth-org < "${TEST_TMP}/secret"
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [[ "${stderr}" == *"/no-such-tool podman create-secret failed (exit 127); the secret's creation not done" ]]
    run --separate-stderr remove_podman_secrets claude-oauth-org
    [[ "${stderr}" == *"no-such-tool podman remove-secrets failed (exit 127); running podman in bash instead"* ]]
    [ "$(grep -c '^secret rm claude-oauth-org$' "${TEST_TMP}/podman_args")" -eq 6 ]
    [ "$(grep -c '^secret create' "${TEST_TMP}/podman_args")" -eq 0 ]
    # Neither the tool nor podman read the secret
    [ ! -f "${TEST_TMP}/tool_stdin" ]
    [ ! -f "${TEST_TMP}/podman_stdin" ]
}

@test "the secret removal is a dry run by default: the tool is asked with --dry-run, then bash removes the secrets (#252)" {
    make_podman_writes_cmd_stub
    make_podman_secret_stub
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=1
    # Every dry-run setting keeps the default lib/globals gave it
    [ "${ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN}" = 0 ]
    [ "${ORCHESTRATOR_DOTNET_PODMAN_SECRET_REMOVE_DRY_RUN}" = 1 ]
    run --separate-stderr remove_podman_secrets claude-oauth-org gh-enterprise-token
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ "${stderr}" = "tool stdout
tool stderr" ]
    [ "$(_asked_writes)" = "remove-secrets --name claude-oauth-org --name gh-enterprise-token --dry-run" ]
    [ "$(cat "${TEST_TMP}/podman_args")" = "secret rm claude-oauth-org gh-enterprise-token" ]
}

@test "the secret removal stays a dry run unless ORCHESTRATOR_DOTNET_PODMAN_SECRET_REMOVE_DRY_RUN is exactly 0, or with the writes' dry run (#252)" {
    make_podman_writes_cmd_stub
    make_podman_secret_stub
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=1
    ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN=0
    ORCHESTRATOR_DOTNET_PODMAN_PRUNE_DRY_RUN=0
    local remove
    ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN=0
    for remove in 1 "" yes 00 off; do
        ORCHESTRATOR_DOTNET_PODMAN_SECRET_REMOVE_DRY_RUN="${remove}"
        remove_podman_secrets claude-oauth-org 2> /dev/null
    done
    ORCHESTRATOR_DOTNET_PODMAN_SECRET_REMOVE_DRY_RUN=0
    ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN=1
    remove_podman_secrets claude-oauth-org 2> /dev/null
    [ "$(_asked_writes | grep -c -- '^remove-secrets --name claude-oauth-org --dry-run$')" -eq 6 ]
    [ "$(grep -c '^secret rm claude-oauth-org$' "${TEST_TMP}/podman_args")" -eq 6 ]
    ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN=0
    remove_podman_secrets claude-oauth-org 2> /dev/null
    [ "$(_asked_writes | tail -n 1)" = "remove-secrets --name claude-oauth-org" ]
    [ "$(grep -c '^secret rm claude-oauth-org$' "${TEST_TMP}/podman_args")" -eq 6 ]
}

@test "the secret's creation has no dry run: every dry-run setting leaves it live, the secret on the tool's stdin, never --dry-run (#252)" {
    make_podman_writes_cmd_stub
    make_podman_secret_stub
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=1
    ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN=1
    ORCHESTRATOR_DOTNET_PODMAN_PRUNE_DRY_RUN=1
    ORCHESTRATOR_DOTNET_PODMAN_SECRET_REMOVE_DRY_RUN=1
    _test_secret > "${TEST_TMP}/secret"
    local dry_run
    for dry_run in 0 1 yes; do
        ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN="${dry_run}"
        printf '1' > "${TEST_TMP}/status"
        run --separate-stderr create_secret claude-oauth-org < "${TEST_TMP}/secret"
        [ "${status}" -eq 1 ]
        [ "${output}" = "tool stdout" ]
        [ "${stderr}" = "tool stderr" ]
    done
    [ "$(_asked_writes | grep -c '^create-secret --name claude-oauth-org$')" -eq 3 ]
    [ "$(_asked_writes | grep -c -- '--dry-run')" -eq 0 ]
    [ "$(cat "${TEST_TMP}/tool_stdin")" = "$(_test_secret)$(_test_secret)$(_test_secret)" ]
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "a secret removal's dry run that fails warns, and bash still removes the secrets (#252)" {
    make_podman_writes_cmd_stub
    make_podman_secret_stub
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=1
    ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN=1
    printf '3' > "${TEST_TMP}/status"
    run --separate-stderr remove_podman_secrets claude-oauth-org
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"fake-orchestrator podman remove-secrets --dry-run failed (exit 3); running podman in bash" ]]
    [ "$(cat "${TEST_TMP}/podman_args")" = "secret rm claude-oauth-org" ]
}

@test "remove_podman_secrets asks the tool only when its capability list names the command, create_secret whatever it lists (#252)" {
    make_podman_writes_cmd_stub
    make_podman_secret_stub
    _live
    ORCHESTRATOR_CMD_CHECKED=1
    ORCHESTRATOR_CMD_CAPABILITIES=$'\n''podman remove-container'$'\n'
    _test_secret > "${TEST_TMP}/secret"
    run --separate-stderr create_secret claude-oauth-org < "${TEST_TMP}/secret"
    [ "${status}" -eq 0 ]
    [ "${output}" = "tool stdout" ]
    [ "${stderr}" = "tool stderr" ]
    run --separate-stderr remove_podman_secrets claude-oauth-org
    [ -z "${stderr}" ]
    [ "$(_asked_writes)" = "create-secret --name claude-oauth-org" ]
    [ "$(cat "${TEST_TMP}/podman_args")" = "secret rm claude-oauth-org" ]
    ORCHESTRATOR_CMD_CAPABILITIES=$'\n''podman create-secret'$'\n''podman remove-secrets'$'\n'
    run --separate-stderr create_secret claude-oauth-org < "${TEST_TMP}/secret"
    run --separate-stderr remove_podman_secrets claude-oauth-org
    [ "$(_asked_writes)" = "create-secret --name claude-oauth-org
create-secret --name claude-oauth-org
remove-secrets --name claude-oauth-org" ]
}

@test "create_podman_secret pipes the token to the tool and adds the --secret argument, and dies when the tool says podman failed (#252)" {
    make_podman_writes_cmd_stub
    make_podman_secret_stub
    notify_discord_claude_error() { printf '%s\n' "$*" >> "${TEST_TMP}/notified"; }
    _live
    PODMAN_RUN_ARGS=()
    create_podman_secret Issue 7 claude-oauth-org "not-a-real-token" "type=env,target=X" "Claude OAuth token" \
        > /dev/null 2>&1
    [ "${PODMAN_RUN_ARGS[*]}" = "--secret claude-oauth-org,type=env,target=X" ]
    [ "$(_asked_writes)" = "remove-secrets --name claude-oauth-org
create-secret --name claude-oauth-org" ]
    [ "$(cat "${TEST_TMP}/tool_stdin")" = "not-a-real-token" ]
    [ ! -f "${TEST_TMP}/podman_args" ]
    printf '1' > "${TEST_TMP}/status"
    run --separate-stderr create_podman_secret Issue 7 claude-oauth-org "not-a-real-token" "type=env,target=X" \
        "Claude OAuth token"
    [ "${status}" -ne 0 ]
    [[ "${stderr}" == *"Failed to create Podman secret for Claude OAuth token"* ]]
    grep -q "Failed to create Podman secret for Claude OAuth token" "${TEST_TMP}/notified"
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "create_podman_secret notifies and dies, adding no --secret argument, when the tool gives no answer (#252)" {
    make_podman_writes_cmd_stub
    make_podman_secret_stub
    notify_discord_claude_error() { printf '%s\n' "$*" >> "${TEST_TMP}/notified"; }
    _live
    local exit_code
    for exit_code in 2 3 125; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        PODMAN_RUN_ARGS=()
        # A subshell, so die ends only it and PODMAN_RUN_ARGS can be read after
        (
            create_podman_secret Issue 7 claude-oauth-org "not-a-real-token" "type=env,target=X" "Claude OAuth token"
            printf '%s\n' "${PODMAN_RUN_ARGS[@]}" > "${TEST_TMP}/run_args"
        ) > /dev/null 2> "${TEST_TMP}/stderr" && false
        [ ! -f "${TEST_TMP}/run_args" ]
        grep -qF "fake-orchestrator podman create-secret failed (exit ${exit_code}); the secret's creation not done" \
            "${TEST_TMP}/stderr"
        grep -qF "Failed to create Podman secret for Claude OAuth token" "${TEST_TMP}/stderr"
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr create_podman_secret Issue 7 claude-oauth-org "not-a-real-token" "type=env,target=X" \
        "Claude OAuth token"
    [ "${status}" -ne 0 ]
    [[ "${stderr}" == *"no-such-tool podman create-secret failed (exit 127); the secret's creation not done"* ]]
    [[ "${stderr}" == *"Failed to create Podman secret for Claude OAuth token"* ]]
    [ "$(grep -c "Failed to create Podman secret for Claude OAuth token" "${TEST_TMP}/notified")" -eq 4 ]
    [ ! -f "${TEST_TMP}/tool_stdin" ]
    # The removal before it ran in bash after the tool's failure; nothing created a secret
    [ "$(grep -c '^secret create' "${TEST_TMP}/podman_args")" -eq 0 ]
}
