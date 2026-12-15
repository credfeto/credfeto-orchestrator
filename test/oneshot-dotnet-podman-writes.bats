#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here
# shellcheck disable=SC2329  # stand-in functions defined in test bodies are called by the functions under test

# The lib/podman writes (#252) always ask ORCHESTRATOR_CMD podman to do them: remove_container, the podman rm -f of a
# leftover agent container, of a failed pre-check's container and of a timed-out agent container (remove-container);
# cleanup_dangling_images, the podman image prune --force (prune-images); remove_podman_secrets, the podman secret rm of
# the launch's secrets (remove-secrets), since slice 95 of ~109; pull_image, the podman pull of the agent image
# (pull-image), and create_secret, the podman secret create of each launch secret (create-secret), since slice 89 of
# ~109. None has a switch, a capability check, a dry run or a podman in bash: they take the tool's status when it is
# the function's own (0 or 1), and a tool that gives no answer warns that the write was not done, which fails
# remove_container, pull_image and create_secret (1) and leaves cleanup_dangling_images and remove_podman_secrets at 0.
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

# The deleted switch and dry-run settings (slice 95 of ~109 and before), named in pieces to keep them out of git grep
_LEFTOVER_SETTINGS=("ORCHESTRATOR_DOTNET_PODMAN_""WRITES" "ORCHESTRATOR_DOTNET_PODMAN_WRITES_""DRY_RUN"
    "ORCHESTRATOR_DOTNET_PODMAN_REMOVE_""DRY_RUN" "ORCHESTRATOR_DOTNET_PODMAN_PRUNE_""DRY_RUN"
    "ORCHESTRATOR_DOTNET_PODMAN_SECRET_REMOVE_""DRY_RUN" "ORCHESTRATOR_DOTNET_PODMAN_RUN_""DRY_RUN")

# Sets every deleted setting to $1, or unsets them all when $1 is "unset"
_set_leftovers() {
    local name
    for name in "${_LEFTOVER_SETTINGS[@]}"; do
        if [ "$1" = unset ]; then
            unset "${name}"
        else
            printf -v "${name}" '%s' "$1"
        fi
    done
}

@test "the podman writes' switch and its dry runs are gone: lib/globals sets none of them, with or without ORCHESTRATOR_CMD (#252)" {
    local names="${_LEFTOVER_SETTINGS[*]}"
    run env -u ORCHESTRATOR_CMD LEFTOVERS="${names}" bash -c \
        'source "'"${REPO_ROOT}"'/oneshot"; for n in ${LEFTOVERS}; do printf "%s " "${!n-unset}"; done'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unset unset unset unset unset unset " ]
    make_stub fake-orchestrator 'exit 0'
    run env ORCHESTRATOR_CMD=fake-orchestrator LEFTOVERS="${names}" bash -c \
        'source "'"${REPO_ROOT}"'/oneshot"; for n in ${LEFTOVERS}; do printf "%s " "${!n-unset}"; done'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unset unset unset unset unset unset " ]
}

@test "remove_container hands the name to ORCHESTRATOR_CMD podman remove-container (#252)" {
    make_podman_writes_cmd_stub
    make_podman_rm_stub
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

@test "remove_container warns and fails, running no podman, when ORCHESTRATOR_CMD refuses, fails or is missing (#252)" {
    make_podman_writes_cmd_stub
    make_podman_rm_stub
    local exit_code
    for exit_code in 2 3 125 130 143; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        run --separate-stderr remove_container orchestrator-org
        [ "${status}" -eq 1 ]
        [ -z "${output}" ]
        [ "${stderr}" = "tool stdout
tool stderr

! fake-orchestrator podman remove-container failed (exit ${exit_code}); the removal not done" ]
        run --separate-stderr remove_container orchestrator-org quiet
        [ "${status}" -eq 1 ]
        [[ "${stderr}" == *"fake-orchestrator podman remove-container failed (exit ${exit_code}); the removal not done" ]]
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr remove_container orchestrator-org quiet
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"/no-such-tool podman remove-container failed (exit 127); the removal not done" ]]
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "the removal, the prune and the secret removal are never dry runs, whatever a leftover switch or dry-run setting says (#252)" {
    make_podman_writes_cmd_stub
    make_podman_rm_stub
    local value
    for value in 0 1 yes '' unset; do
        rm -f "${TEST_TMP}/cmd_args"
        _set_leftovers "${value}"
        remove_container orchestrator-org quiet 2> /dev/null
        cleanup_dangling_images 2> /dev/null
        remove_podman_secrets claude-oauth-org 2> /dev/null
        [ "$(_asked_writes)" = "remove-container --name orchestrator-org --hide-output
prune-images
remove-secrets --name claude-oauth-org" ]
    done
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "remove_container, the prune and the secret removal ask the tool whatever its capability list names (#252)" {
    make_podman_writes_cmd_stub
    make_podman_rm_stub
    ORCHESTRATOR_CMD_CHECKED=1
    local capabilities
    for capabilities in $'\n''podman container-exists'$'\n' $'\n' \
        $'\n''podman remove-container'$'\n''podman prune-images'$'\n''podman remove-secrets'$'\n'; do
        rm -f "${TEST_TMP}/cmd_args"
        ORCHESTRATOR_CMD_CAPABILITIES="${capabilities}"
        run --separate-stderr remove_container orchestrator-org quiet
        [ "${status}" -eq 0 ]
        run --separate-stderr cleanup_dangling_images
        run --separate-stderr remove_podman_secrets claude-oauth-org
        [ "$(_asked_writes)" = "remove-container --name orchestrator-org --hide-output
prune-images
remove-secrets --name claude-oauth-org" ]
    done
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "the capability check names neither podman nor git as a switched area, whatever a leftover writes switch says (#252)" {
    local value
    for value in 1 0 unset; do
        _set_leftovers "${value}"
        run _orchestrator_cmd_area_on podman
        [ "${status}" -eq 1 ]
        run _orchestrator_cmd_area_on git
        [ "${status}" -eq 1 ]
    done
}

@test "ensure_agent_container_ready removes a leftover container through the tool, and dies when it is not removed (#252)" {
    make_podman_writes_cmd_stub
    make_podman_rm_stub
    agent_container_exists() { return 0; }
    agent_container_running() { return 1; }
    cleanup_dangling_images() { return 0; }
    prune_transcripts() { return 0; }
    prune_codegraph_indexes() { return 0; }
    pull_agent_image_once() { return 0; }
    notify_discord_claude_error() { printf '%s\n' "$*" >> "${TEST_TMP}/notified"; }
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
    # The tool gives no answer: the removal is not done, so the launch dies the same way
    rm -f "${TEST_TMP}/notified"
    printf '3' > "${TEST_TMP}/status"
    run --separate-stderr ensure_agent_container_ready orchestrator-org Issue 7
    [ "${status}" -ne 0 ]
    [[ "${stderr}" == *"fake-orchestrator podman remove-container failed (exit 3); the removal not done"* ]]
    [[ "${stderr}" == *"Failed to remove leftover container orchestrator-org"* ]]
    grep -q "Failed to remove leftover container orchestrator-org" "${TEST_TMP}/notified"
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "run_claude_fresh removes a timed-out agent container through the tool, and still dies when it is not removed (#252)" {
    make_podman_writes_cmd_stub
    make_podman_rm_stub
    run_container_with_timeout() { return 124; }
    validate_bind_mounts() { return 0; }
    notify_discord_claude_error() { return 0; }
    record_session_outcome() { return 0; }
    CLAUDE_PROMPT="prompt"
    PODMAN_CONTAINER_NAME=orchestrator-org
    AGENT_TIMEOUT_SECS=1
    AGENT_TIMEOUT_MINUTES=1
    local exit_code
    for exit_code in 1 3; do
        rm -f "${TEST_TMP}/cmd_args"
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        run --separate-stderr run_claude_fresh "${TEST_TMP}/result.json" Issue 7
        [ "${status}" -ne 0 ]
        [[ "${stderr}" == *"timed out after 1 minutes"* ]]
        [ "$(_asked_writes)" = "remove-container --name orchestrator-org --hide-output" ]
    done
    [[ "${stderr}" == *"fake-orchestrator podman remove-container failed (exit 3); the removal not done"* ]]
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "pull_image and cleanup_dangling_images always ask ORCHESTRATOR_CMD, whatever a leftover switch or dry-run setting says (#252)" {
    make_podman_writes_cmd_stub
    make_podman_image_stub
    local value
    for value in 0 1 unset; do
        _set_leftovers "${value}"
        run --separate-stderr pull_image ghcr.io/credfeto/agent:latest
        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "tool stdout
tool stderr" ]
        run --separate-stderr cleanup_dangling_images
        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "tool stdout
tool stderr" ]
    done
    [ "$(_asked_writes | sort | uniq -c | sed 's/^ *//')" = "3 prune-images
3 pull-image --image ghcr.io/credfeto/agent:latest" ]
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "pull_image and cleanup_dangling_images hand their writes to ORCHESTRATOR_CMD podman (#252)" {
    make_podman_writes_cmd_stub
    make_podman_image_stub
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

@test "pull_image warns and fails, and cleanup_dangling_images warns and returns 0, running no podman, when ORCHESTRATOR_CMD refuses, fails or is missing (#252)" {
    make_podman_writes_cmd_stub
    make_podman_image_stub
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
        [ "${stderr}" = "tool stdout
tool stderr

! fake-orchestrator podman prune-images failed (exit ${exit_code}); the prune not done" ]
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr pull_image agent
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"/no-such-tool podman pull-image failed (exit 127); the pull not done" ]]
    run --separate-stderr cleanup_dangling_images
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"/no-such-tool podman prune-images failed (exit 127); the prune not done" ]]
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "the pull has no dry run: a leftover dry-run setting leaves it live, never --dry-run (#252)" {
    make_podman_writes_cmd_stub
    make_podman_image_stub
    local dry_run
    for dry_run in 0 1 yes; do
        _set_leftovers "${dry_run}"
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

@test "pull_image and cleanup_dangling_images ask the tool whatever its capability list names (#252)" {
    make_podman_writes_cmd_stub
    make_podman_image_stub
    ORCHESTRATOR_CMD_CHECKED=1
    ORCHESTRATOR_CMD_CAPABILITIES=$'\n''podman remove-container'$'\n'
    run --separate-stderr pull_image agent
    [ "${status}" -eq 0 ]
    [ "${stderr}" = "tool stdout
tool stderr" ]
    run --separate-stderr cleanup_dangling_images
    [ "${stderr}" = "tool stdout
tool stderr" ]
    [ "$(_asked_writes)" = "pull-image --image agent
prune-images" ]
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "pull_agent_image_once pulls through the tool, and falls back to the cached image when the tool says the pull failed (#252)" {
    make_podman_writes_cmd_stub
    make_podman_image_stub
    pull_duration_exceeds_baseline() { return 1; }
    record_pull_duration() { printf '%s\n' "$1" >> "${TEST_TMP}/durations"; }
    agent_image_cached() { printf '%s\n' "$1" >> "${TEST_TMP}/cached"; }
    notify_discord_pull_failed() { printf '%s\n' "$*" >> "${TEST_TMP}/notified"; }
    ORCHESTRATOR_IMAGE=ghcr.io/credfeto/agent:latest
    ORCHESTRATOR_IMAGE_PULLED_THIS_RUN=0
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

@test "ensure_agent_container_ready prunes and pulls through the tool (#252)" {
    make_podman_writes_cmd_stub
    make_podman_image_stub
    agent_container_exists() { return 1; }
    prune_transcripts() { return 0; }
    prune_codegraph_indexes() { return 0; }
    pull_duration_exceeds_baseline() { return 1; }
    record_pull_duration() { return 0; }
    ORCHESTRATOR_IMAGE=ghcr.io/credfeto/agent:latest
    ORCHESTRATOR_IMAGE_PULLED_THIS_RUN=0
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

@test "remove_podman_secrets and create_secret always ask ORCHESTRATOR_CMD, the secret on stdin, whatever a leftover switch or dry-run setting says (#252)" {
    make_podman_writes_cmd_stub
    make_podman_secret_stub
    local value
    for value in 0 1 unset; do
        _set_leftovers "${value}"
        run --separate-stderr remove_podman_secrets claude-oauth-org "gh enterprise"
        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "tool stdout
tool stderr" ]
        _test_secret > "${TEST_TMP}/secret"
        run --separate-stderr create_secret claude-oauth-org < "${TEST_TMP}/secret"
        [ "${status}" -eq 0 ]
        [ "${output}" = "tool stdout" ]
        [ "${stderr}" = "tool stderr" ]
    done
    [ "$(_asked_writes | sort | uniq -c | sed 's/^ *//')" = "3 create-secret --name claude-oauth-org
3 remove-secrets --name claude-oauth-org --name gh enterprise" ]
    [ "$(cat "${TEST_TMP}/tool_stdin")" = "$(_test_secret)$(_test_secret)$(_test_secret)" ]
    [ ! -f "${TEST_TMP}/podman_args" ]
    [ ! -f "${TEST_TMP}/podman_stdin" ]
}

@test "remove_podman_secret does nothing for an empty name and removes one name through remove_podman_secrets (#252)" {
    make_podman_writes_cmd_stub
    make_podman_secret_stub
    remove_podman_secret "" 2> /dev/null
    [ ! -f "${TEST_TMP}/cmd_args" ]
    remove_podman_secret claude-oauth-org 2> /dev/null
    [ "$(_asked_writes)" = "remove-secrets --name claude-oauth-org" ]
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "remove_podman_secrets hands every name to ORCHESTRATOR_CMD podman remove-secrets and returns 0 (#252)" {
    make_podman_writes_cmd_stub
    make_podman_secret_stub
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

@test "create_secret warns and fails, and remove_podman_secrets warns and returns 0, running no podman and reading no secret, when ORCHESTRATOR_CMD refuses, fails or is missing (#252)" {
    make_podman_writes_cmd_stub
    make_podman_secret_stub
    local exit_code
    _test_secret > "${TEST_TMP}/secret"
    for exit_code in 2 3 125 130 143; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        run --separate-stderr remove_podman_secrets claude-oauth-org
        [ "${status}" -eq 0 ]
        [ "${stderr}" = "tool stdout
tool stderr

! fake-orchestrator podman remove-secrets failed (exit ${exit_code}); the secrets' removal not done" ]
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
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"/no-such-tool podman remove-secrets failed (exit 127); the secrets' removal not done" ]]
    [ ! -f "${TEST_TMP}/podman_args" ]
    # Neither the tool nor podman read the secret
    [ ! -f "${TEST_TMP}/tool_stdin" ]
    [ ! -f "${TEST_TMP}/podman_stdin" ]
}

@test "the secret's creation has no dry run: every leftover dry-run setting leaves it live, the secret on the tool's stdin, never --dry-run (#252)" {
    make_podman_writes_cmd_stub
    make_podman_secret_stub
    _test_secret > "${TEST_TMP}/secret"
    local dry_run
    for dry_run in 0 1 yes; do
        _set_leftovers "${dry_run}"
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

@test "remove_podman_secrets and create_secret ask the tool whatever its capability list names (#252)" {
    make_podman_writes_cmd_stub
    make_podman_secret_stub
    ORCHESTRATOR_CMD_CHECKED=1
    ORCHESTRATOR_CMD_CAPABILITIES=$'\n''podman remove-container'$'\n'
    _test_secret > "${TEST_TMP}/secret"
    run --separate-stderr create_secret claude-oauth-org < "${TEST_TMP}/secret"
    [ "${status}" -eq 0 ]
    [ "${output}" = "tool stdout" ]
    [ "${stderr}" = "tool stderr" ]
    run --separate-stderr remove_podman_secrets claude-oauth-org
    [ "${stderr}" = "tool stdout
tool stderr" ]
    [ "$(_asked_writes)" = "create-secret --name claude-oauth-org
remove-secrets --name claude-oauth-org" ]
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "create_podman_secret pipes the token to the tool and adds the --secret argument, and dies when the tool says podman failed (#252)" {
    make_podman_writes_cmd_stub
    make_podman_secret_stub
    notify_discord_claude_error() { printf '%s\n' "$*" >> "${TEST_TMP}/notified"; }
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
    # Neither the removal before it nor the creation ran podman
    [ ! -f "${TEST_TMP}/podman_args" ]
}
