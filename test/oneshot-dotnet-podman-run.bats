#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here
# shellcheck disable=SC2329  # stand-in functions defined in test bodies are called by the functions under test

# The container run under ORCHESTRATOR_DOTNET_PODMAN_WRITES (#252): run_container_with_timeout, the
# timeout --kill-after=<grace> <duration> podman run of the agent session and of the pre-check, asks ORCHESTRATOR_CMD
# podman run-container to run it, with podman's arguments (the prompt among them) on the tool's stdin, and takes
# timeout's status from the status file the tool writes. It never starts the container twice: a tool stopped while the
# container ran is taken at its word. With no answer (a usage error, a refusal, a missing tool) it warns and runs the
# bash version. Since slice 93 of ~109 the run has no dry run of its own: only ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN
# makes it one.
# test/oneshot-podman-run-parity.bats checks what both sides do. No container runs: podman is a stand-in throughout.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# A podman stand-in: keeps its arguments (each ended by a NUL) in ${TEST_TMP}/podman_argv and where its stdin comes
# from in ${TEST_TMP}/podman_stdin, prints "podman stdout" and "podman stderr", and exits with
# ${TEST_TMP}/podman_status (0 when absent)
make_podman_run_stub() {
    make_stub podman 'printf "%s\0" "$@" >> "${TEST_TMP}/podman_argv"
        readlink /proc/self/fd/0 > "${TEST_TMP}/podman_stdin"
        printf "podman stdout\n"
        printf "podman stderr\n" >&2
        if [ -f "${TEST_TMP}/podman_status" ]; then exit "$(cat "${TEST_TMP}/podman_status")"; fi
        exit 0'
}

# A stand-in for the tool: appends its arguments to ${TEST_TMP}/cmd_args (one a line, then ---), keeps its stdin in
# ${TEST_TMP}/tool_stdin, writes "tool stdout" and "tool stderr", and exits with ${TEST_TMP}/status (0 when absent).
# Given --status-file, it writes what ${TEST_TMP}/run_mode says (answer, the default: "started" and its status;
# stopped: "started" alone; none: nothing).
make_podman_run_cmd_stub() {
    make_stub_multiline fake-orchestrator \
        '{ printf "%s\n" "$@"; printf -- "---\n"; } >> "${TEST_TMP}/cmd_args"' \
        'cat > "${TEST_TMP}/tool_stdin"' \
        'tool_status=0; if [ -f "${TEST_TMP}/status" ]; then tool_status=$(cat "${TEST_TMP}/status"); fi' \
        'mode=answer; if [ -f "${TEST_TMP}/run_mode" ]; then mode=$(cat "${TEST_TMP}/run_mode"); fi' \
        'status_file=""; while [ $# -gt 0 ]; do [ "$1" = --status-file ] && status_file=$2; shift; done' \
        'if [ -n "${status_file}" ] && [ "${mode}" != none ]; then printf "started\n" > "${status_file}"; fi' \
        'if [ -n "${status_file}" ] && [ "${mode}" = answer ]; then printf "%s\n" "${tool_status}" >> "${status_file}"; fi' \
        'printf "tool stdout\n"' \
        'printf "tool stderr\n" >&2' \
        'exit "${tool_status}"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

# A stand-in for the tool's run-container that does what the tool does with bash's own timeout: logs its arguments
# as one line to ${TEST_TMP}/cmd_args, keeps its stdin in ${TEST_TMP}/tool_stdin, writes "started" to the status file,
# runs timeout --kill-after=<k> <duration> podman <arguments> with /dev/null as stdin, then writes timeout's status
# there and exits with it
make_podman_run_tool_stub() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_args"' \
        '[ "$2" = run-container ] || exit 0' \
        'cat > "${TEST_TMP}/tool_stdin"' \
        'while [ $# -gt 0 ]; do case "$1" in --timeout) d=$2 ;; --kill-after) k=$2 ;; --status-file) f=$2 ;; esac; shift; done' \
        'mapfile -d "" -t args < "${TEST_TMP}/tool_stdin"' \
        'printf "started\n" > "${f}"' \
        'timeout --kill-after="${k}" "${d}" podman "${args[@]}" < /dev/null' \
        'status=$?' \
        'printf "%s\n" "${status}" >> "${f}"' \
        'exit "${status}"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

# The tool commands the stand-in was asked for, one "<command> <options...>" line each, the status file's path shown
# as STATUS
_asked_runs() {
    [ -f "${TEST_TMP}/cmd_args" ] || return 0
    awk '$0 == "---" { print line; line = ""; next } { line = (line == "" ? $0 : line " " $0) }' "${TEST_TMP}/cmd_args" \
        | sed -e 's/^podman //' -e 's#--status-file [^ ]*#--status-file STATUS#'
}

# The podman arguments the run would give, each ended by a NUL, as printf %q words on one line
_nul_words() {
    local word
    local -a words=()
    while IFS= read -r -d '' word; do
        words+=("$(printf '%q' "${word}")")
    done < "$1"
    printf '%s' "${words[*]}"
}

_live_run() {
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=1
    ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN=0
}

# The run arguments every test's run is given, and the grace lib/globals sets
_run_globals() {
    PODMAN_RUN_ARGS=(run --name orchestrator-org --rm --env "A=b c")
    AGENT_CONTAINER_KILL_AFTER=60s
}

@test "the container run's own dry run is gone, and the grace defaults to 60s (#252)" {
    local run_dry_run="ORCHESTRATOR_DOTNET_PODMAN_RUN_""DRY_RUN"
    run env -u "${run_dry_run}" REMOVED_SETTING="${run_dry_run}" bash -c \
        'source "'"${REPO_ROOT}"'/oneshot"; printf "%s %s" "${!REMOVED_SETTING-unset}" "${AGENT_CONTAINER_KILL_AFTER}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unset 60s" ]
}

@test "run_container_with_timeout runs timeout podman with /dev/null as stdin and the two files, and never asks ORCHESTRATOR_CMD while switched off (#252)" {
    _run_globals
    make_podman_run_cmd_stub
    make_podman_run_stub
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=0
    printf '7' > "${TEST_TMP}/podman_status"
    run --separate-stderr run_container_with_timeout 90 "${TEST_TMP}/out" "${TEST_TMP}/err" image:1 --print $'the\nprompt'
    [ "${status}" -eq 7 ]
    [ -z "${output}" ]
    [ -z "${stderr}" ]
    [ "$(cat "${TEST_TMP}/out")" = "podman stdout" ]
    [ "$(cat "${TEST_TMP}/err")" = "podman stderr" ]
    [ "$(cat "${TEST_TMP}/podman_stdin")" = /dev/null ]
    [ "$(_nul_words "${TEST_TMP}/podman_argv")" = "run --name orchestrator-org --rm --env A=b\\ c image:1 --print \$'the\\nprompt'" ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
}

@test "run_container_with_timeout writes both streams to one file when both name it, and returns timeout's own 124 (#252)" {
    _run_globals
    make_podman_run_stub
    make_stub podman 'printf "out\n"; printf "err\n" >&2; sleep 30'
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=0
    run --separate-stderr run_container_with_timeout 1 "${TEST_TMP}/log" "${TEST_TMP}/log" image:1 --version
    [ "${status}" -eq 124 ]
    [ "$(cat "${TEST_TMP}/log")" = "out
err" ]
}

@test "run_container_with_timeout hands podman's arguments to ORCHESTRATOR_CMD podman run-container on stdin and returns the status the tool wrote (#252)" {
    _run_globals
    make_podman_run_cmd_stub
    make_podman_run_stub
    _live_run
    local exit_code
    for exit_code in 0 1 124 137 200; do
        rm -f "${TEST_TMP}/cmd_args"
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        run --separate-stderr run_container_with_timeout 5400 "${TEST_TMP}/out" "${TEST_TMP}/err" image:1 --print 'it'\''s the prompt'
        [ "${status}" -eq "${exit_code}" ]
        [ -z "${output}" ]
        [ -z "${stderr}" ]
        [ "$(cat "${TEST_TMP}/out")" = "tool stdout" ]
        [ "$(cat "${TEST_TMP}/err")" = "tool stderr" ]
        [ "$(_asked_runs)" = "run-container --timeout 5400 --kill-after 60s --logged-arguments 7 --status-file STATUS" ]
        [ "$(_nul_words "${TEST_TMP}/tool_stdin")" = "run --name orchestrator-org --rm --env A=b\\ c image:1 --print it\\'s\\ the\\ prompt" ]
    done
    [ ! -f "${TEST_TMP}/podman_argv" ]
}

@test "the tool's run shares one file for both streams when both name it (#252)" {
    _run_globals
    make_podman_run_cmd_stub
    make_podman_run_stub
    _live_run
    run --separate-stderr run_container_with_timeout 1200 "${TEST_TMP}/log" "${TEST_TMP}/log" image:1 --version
    [ "${status}" -eq 0 ]
    [ "$(cat "${TEST_TMP}/log")" = "tool stdout
tool stderr" ]
}

@test "a tool stopped while the container ran is taken at its status, with a warning, and the container is never started again (#252)" {
    _run_globals
    make_podman_run_cmd_stub
    make_podman_run_stub
    _live_run
    printf 'stopped' > "${TEST_TMP}/run_mode"
    printf '143' > "${TEST_TMP}/status"
    run --separate-stderr run_container_with_timeout 5400 "${TEST_TMP}/out" "${TEST_TMP}/err" image:1 --print prompt
    [ "${status}" -eq 143 ]
    [[ "${stderr}" == *"fake-orchestrator podman run-container stopped while the container ran (exit 143); not running it again" ]]
    [ ! -f "${TEST_TMP}/podman_argv" ]
}

@test "with no answer from ORCHESTRATOR_CMD the run warns, shows what the tool printed and runs podman in bash (#252)" {
    _run_globals
    make_podman_run_cmd_stub
    make_podman_run_stub
    _live_run
    printf 'none' > "${TEST_TMP}/run_mode"
    printf '5' > "${TEST_TMP}/podman_status"
    local exit_code
    for exit_code in 0 2 3 125 130; do
        rm -f "${TEST_TMP}/podman_argv"
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        run --separate-stderr run_container_with_timeout 5400 "${TEST_TMP}/out" "${TEST_TMP}/err" image:1 --print prompt
        [ "${status}" -eq 5 ]
        [[ "${stderr}" == "tool stderr"*"! fake-orchestrator podman run-container failed (exit ${exit_code}); running podman in bash instead" ]]
        # bash's run recreated both files
        [ "$(cat "${TEST_TMP}/out")" = "podman stdout" ]
        [ "$(cat "${TEST_TMP}/err")" = "podman stderr" ]
        [ "$(_nul_words "${TEST_TMP}/podman_argv")" = "run --name orchestrator-org --rm --env A=b\\ c image:1 --print prompt" ]
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr run_container_with_timeout 5400 "${TEST_TMP}/out" "${TEST_TMP}/err" image:1
    [ "${status}" -eq 5 ]
    [[ "${stderr}" == *"no-such-tool podman run-container failed (exit 127); running podman in bash instead" ]]
}

@test "the run is live by default: the tool runs the container and bash runs no podman (#252)" {
    _run_globals
    make_podman_run_cmd_stub
    make_podman_run_stub
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=1
    # The writes' dry run keeps the default lib/globals gave it
    [ "${ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN}" = 0 ]
    run --separate-stderr run_container_with_timeout 5400 "${TEST_TMP}/out" "${TEST_TMP}/err" image:1 --print prompt
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ -z "${stderr}" ]
    [ "$(_asked_runs)" = "run-container --timeout 5400 --kill-after 60s --logged-arguments 7 --status-file STATUS" ]
    [ "$(_nul_words "${TEST_TMP}/tool_stdin")" = "run --name orchestrator-org --rm --env A=b\\ c image:1 --print prompt" ]
    [ "$(cat "${TEST_TMP}/out")" = "tool stdout" ]
    [ "$(cat "${TEST_TMP}/err")" = "tool stderr" ]
    [ ! -f "${TEST_TMP}/podman_argv" ]
}

@test "the run is a dry run only while the writes' dry run is on, whatever a leftover run dry run setting says (#252)" {
    _run_globals
    make_podman_run_cmd_stub
    make_podman_run_stub
    local writes_dry_run value leftover="ORCHESTRATOR_DOTNET_PODMAN_RUN_""DRY_RUN"
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=1
    for writes_dry_run in 0 1; do
        for value in 0 1 yes '' unset; do
            rm -f "${TEST_TMP}/cmd_args" "${TEST_TMP}/podman_argv"
            ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN="${writes_dry_run}"
            if [ "${value}" = unset ]; then
                unset "${leftover}"
            else
                printf -v "${leftover}" '%s' "${value}"
            fi
            run --separate-stderr run_container_with_timeout 5400 "${TEST_TMP}/out" "${TEST_TMP}/err" image:1
            [ "${status}" -eq 0 ]
            if [ "${writes_dry_run}" = 1 ]; then
                [ "$(_asked_runs)" = "run-container --timeout 5400 --kill-after 60s --logged-arguments 7 --dry-run" ]
                [ -f "${TEST_TMP}/podman_argv" ]
            else
                [ "$(_asked_runs)" = "run-container --timeout 5400 --kill-after 60s --logged-arguments 7 --status-file STATUS" ]
                [ ! -f "${TEST_TMP}/podman_argv" ]
            fi
        done
    done
}

@test "a failed dry run warns, and bash still runs the container (#252)" {
    _run_globals
    make_podman_run_cmd_stub
    make_podman_run_stub
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=1
    ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN=1
    printf '3' > "${TEST_TMP}/status"
    run --separate-stderr run_container_with_timeout 5400 "${TEST_TMP}/out" "${TEST_TMP}/err" image:1
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"fake-orchestrator podman run-container --dry-run failed (exit 3); running podman in bash" ]]
    [ "$(cat "${TEST_TMP}/out")" = "podman stdout" ]
}

@test "the run asks the tool only when its capability list names run-container (#252)" {
    _run_globals
    make_podman_run_cmd_stub
    make_podman_run_stub
    _live_run
    ORCHESTRATOR_CMD_CHECKED=1
    ORCHESTRATOR_CMD_CAPABILITIES=$'\n''podman remove-container'$'\n'
    run --separate-stderr run_container_with_timeout 5400 "${TEST_TMP}/out" "${TEST_TMP}/err" image:1
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
    [ -f "${TEST_TMP}/podman_argv" ]
    rm -f "${TEST_TMP}/podman_argv"
    ORCHESTRATOR_CMD_CAPABILITIES=$'\n''podman run-container'$'\n'
    run --separate-stderr run_container_with_timeout 5400 "${TEST_TMP}/out" "${TEST_TMP}/err" image:1
    [ "$(_asked_runs)" = "run-container --timeout 5400 --kill-after 60s --logged-arguments 7 --status-file STATUS" ]
    [ ! -f "${TEST_TMP}/podman_argv" ]
}

@test "run_claude_fresh runs the agent session through the tool when switched on, the prompt on its stdin (#252)" {
    _run_globals
    make_podman_run_tool_stub
    make_podman_run_stub
    validate_bind_mounts() { return 0; }
    CLAUDE_PROMPT=$'the prompt\nwith a second line'
    PODMAN_CONTAINER_NAME=orchestrator-org
    PODMAN_CLAUDE_ARGS=(--print -- "${CLAUDE_PROMPT}")
    AGENT_TIMEOUT_SECS=60
    _live_run
    make_stub podman 'printf "%s\0" "$@" > "${TEST_TMP}/podman_argv"
        printf "{\"type\":\"result\",\"is_error\":false,\"result\":\"done\"}\n"
        exit 0'
    run --separate-stderr run_claude_fresh "${TEST_TMP}/result.json" Issue 7
    [ "${status}" -eq 0 ]
    [ "$(jq -r .result "${TEST_TMP}/result.json")" = "done" ]
    [ "$(grep -c '^podman run-container --timeout 60 --kill-after 60s --logged-arguments 7 --status-file ' "${TEST_TMP}/cmd_args")" = 1 ]
    cmp "${TEST_TMP}/tool_stdin" "${TEST_TMP}/podman_argv"
    [[ "$(_nul_words "${TEST_TMP}/podman_argv")" == *" --print -- \$'the prompt\\nwith a second line'" ]]
    [[ "${stderr}" != *"running podman in bash instead"* ]]
}

@test "run_claude_fresh handles a timeout through the tool as bash's: the container removed, the session recorded, and a die (#252)" {
    _run_globals
    make_podman_run_tool_stub
    make_stub podman 'case "$1" in run) printf "partial\n" >&2; sleep 30 ;; *) printf "%s\n" "$*" >> "${TEST_TMP}/podman_other" ;; esac'
    validate_bind_mounts() { return 0; }
    notify_discord_claude_error() { printf '%s\n' "$*" >> "${TEST_TMP}/notified"; }
    record_session_outcome() { printf '%s\n' "$*" >> "${TEST_TMP}/recorded"; }
    CLAUDE_PROMPT="prompt"
    PODMAN_CONTAINER_NAME=orchestrator-org
    PODMAN_CLAUDE_ARGS=(--print -- prompt)
    AGENT_TIMEOUT_SECS=1
    AGENT_TIMEOUT_MINUTES=1
    AGENT_CONTAINER_KILL_AFTER=1s
    _live_run
    run --separate-stderr run_claude_fresh "${TEST_TMP}/result.json" Issue 7
    [ "${status}" -ne 0 ]
    [[ "${stderr}" == *"partial"* ]]
    [[ "${stderr}" == *"timed out after 1 minutes"* ]]
    grep -q "timed out after 1 minutes" "${TEST_TMP}/notified"
    [ "$(cat "${TEST_TMP}/recorded")" = "Issue 7 0" ]
    # The timed-out container is removed through the tool too (no dry run of its own since slice 93 of ~109)
    [ "$(grep -c '^podman remove-container --name orchestrator-org --hide-output$' "${TEST_TMP}/cmd_args")" = 1 ]
    [ ! -f "${TEST_TMP}/podman_other" ]
    [ "$(grep -c '^podman run-container ' "${TEST_TMP}/cmd_args")" = 1 ]
}
