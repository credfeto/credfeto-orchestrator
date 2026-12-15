#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here
# shellcheck disable=SC2329  # stand-in functions defined in test bodies are called by the functions under test

# The container run (#252): run_container_with_timeout, the timeout --kill-after=<grace> <duration> podman run of the
# agent session and of the pre-check, always asks ORCHESTRATOR_CMD podman run-container to run it (since slice 95 of
# ~109 there is no switch, capability check, dry run or bash version), with podman's arguments (the prompt among them)
# on the tool's stdin, and takes timeout's status from the status file the tool writes. It never starts the container
# twice: a tool stopped while the container ran is taken at its word. With no answer (a usage error, a refusal, a
# missing tool) the container never started: it warns and returns 125, what the tool printed left in the two files.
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

@test "run_container_with_timeout runs timeout podman through the tool with /dev/null as stdin and the two files, and returns the container's status (#252)" {
    _run_globals
    make_podman_run_tool_stub
    make_podman_run_stub
    printf '7' > "${TEST_TMP}/podman_status"
    run --separate-stderr run_container_with_timeout 90 "${TEST_TMP}/out" "${TEST_TMP}/err" image:1 --print $'the\nprompt'
    [ "${status}" -eq 7 ]
    [ -z "${output}" ]
    [ -z "${stderr}" ]
    [ "$(cat "${TEST_TMP}/out")" = "podman stdout" ]
    [ "$(cat "${TEST_TMP}/err")" = "podman stderr" ]
    [ "$(cat "${TEST_TMP}/podman_stdin")" = /dev/null ]
    [ "$(_nul_words "${TEST_TMP}/podman_argv")" = "run --name orchestrator-org --rm --env A=b\\ c image:1 --print \$'the\\nprompt'" ]
    [ "$(grep -c '^podman run-container --timeout 90 --kill-after 60s --logged-arguments 7 --status-file ' "${TEST_TMP}/cmd_args")" = 1 ]
}

@test "run_container_with_timeout writes both streams to one file when both name it, and returns timeout's own 124 (#252)" {
    _run_globals
    make_podman_run_tool_stub
    make_stub podman 'printf "out\n"; printf "err\n" >&2; sleep 30'
    run --separate-stderr run_container_with_timeout 1 "${TEST_TMP}/log" "${TEST_TMP}/log" image:1 --version
    [ "${status}" -eq 124 ]
    [ "$(cat "${TEST_TMP}/log")" = "out
err" ]
}

@test "run_container_with_timeout hands podman's arguments to ORCHESTRATOR_CMD podman run-container on stdin and returns the status the tool wrote (#252)" {
    _run_globals
    make_podman_run_cmd_stub
    make_podman_run_stub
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
    run --separate-stderr run_container_with_timeout 1200 "${TEST_TMP}/log" "${TEST_TMP}/log" image:1 --version
    [ "${status}" -eq 0 ]
    [ "$(cat "${TEST_TMP}/log")" = "tool stdout
tool stderr" ]
}

@test "a tool stopped while the container ran is taken at its status, with a warning, and the container is never started again (#252)" {
    _run_globals
    make_podman_run_cmd_stub
    make_podman_run_stub
    printf 'stopped' > "${TEST_TMP}/run_mode"
    printf '143' > "${TEST_TMP}/status"
    run --separate-stderr run_container_with_timeout 5400 "${TEST_TMP}/out" "${TEST_TMP}/err" image:1 --print prompt
    [ "${status}" -eq 143 ]
    [[ "${stderr}" == *"fake-orchestrator podman run-container stopped while the container ran (exit 143); not running it again" ]]
    [ ! -f "${TEST_TMP}/podman_argv" ]
}

@test "with no answer from ORCHESTRATOR_CMD the run warns and returns 125, the container never started and what the tool printed left in the files (#252)" {
    _run_globals
    make_podman_run_cmd_stub
    make_podman_run_stub
    printf 'none' > "${TEST_TMP}/run_mode"
    local exit_code
    for exit_code in 0 1 2 3 125 130; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        run --separate-stderr run_container_with_timeout 5400 "${TEST_TMP}/out" "${TEST_TMP}/err" image:1 --print prompt
        [ "${status}" -eq 125 ]
        [ -z "${output}" ]
        [ "${stderr}" = "! fake-orchestrator podman run-container failed (exit ${exit_code}); the run not done" ]
        [ "$(cat "${TEST_TMP}/out")" = "tool stdout" ]
        [ "$(cat "${TEST_TMP}/err")" = "tool stderr" ]
        # One log for both streams keeps both
        run --separate-stderr run_container_with_timeout 1200 "${TEST_TMP}/log" "${TEST_TMP}/log" image:1 --version
        [ "${status}" -eq 125 ]
        [ "$(cat "${TEST_TMP}/log")" = "tool stdout
tool stderr" ]
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr run_container_with_timeout 5400 "${TEST_TMP}/out" "${TEST_TMP}/err" image:1
    [ "${status}" -eq 125 ]
    [[ "${stderr}" == *"/no-such-tool podman run-container failed (exit 127); the run not done" ]]
    [ ! -f "${TEST_TMP}/podman_argv" ]
}

@test "the run is never a dry run, whatever a leftover switch or dry-run setting says (#252)" {
    _run_globals
    make_podman_run_cmd_stub
    make_podman_run_stub
    local value name
    local -a leftovers=("ORCHESTRATOR_DOTNET_PODMAN_""WRITES" "ORCHESTRATOR_DOTNET_PODMAN_WRITES_""DRY_RUN"
        "ORCHESTRATOR_DOTNET_PODMAN_RUN_""DRY_RUN")
    for value in 0 1 yes '' unset; do
        for name in "${leftovers[@]}"; do
            if [ "${value}" = unset ]; then
                unset "${name}"
            else
                printf -v "${name}" '%s' "${value}"
            fi
        done
        rm -f "${TEST_TMP}/cmd_args"
        run --separate-stderr run_container_with_timeout 5400 "${TEST_TMP}/out" "${TEST_TMP}/err" image:1
        [ "${status}" -eq 0 ]
        [ "$(_asked_runs)" = "run-container --timeout 5400 --kill-after 60s --logged-arguments 7 --status-file STATUS" ]
    done
    [ ! -f "${TEST_TMP}/podman_argv" ]
}

@test "the run asks the tool whatever its capability list names (#252)" {
    _run_globals
    make_podman_run_cmd_stub
    make_podman_run_stub
    ORCHESTRATOR_CMD_CHECKED=1
    local capabilities
    for capabilities in $'\n''podman remove-container'$'\n' $'\n''podman run-container'$'\n'; do
        rm -f "${TEST_TMP}/cmd_args"
        ORCHESTRATOR_CMD_CAPABILITIES="${capabilities}"
        run --separate-stderr run_container_with_timeout 5400 "${TEST_TMP}/out" "${TEST_TMP}/err" image:1
        [ "${status}" -eq 0 ]
        [ -z "${stderr}" ]
        [ "$(_asked_runs)" = "run-container --timeout 5400 --kill-after 60s --logged-arguments 7 --status-file STATUS" ]
    done
    [ ! -f "${TEST_TMP}/podman_argv" ]
}

@test "run_claude_fresh runs the agent session through the tool, the prompt on its stdin (#252)" {
    _run_globals
    make_podman_run_tool_stub
    make_podman_run_stub
    validate_bind_mounts() { return 0; }
    CLAUDE_PROMPT=$'the prompt\nwith a second line'
    PODMAN_CONTAINER_NAME=orchestrator-org
    PODMAN_CLAUDE_ARGS=(--print -- "${CLAUDE_PROMPT}")
    AGENT_TIMEOUT_SECS=60
    make_stub podman 'printf "%s\0" "$@" > "${TEST_TMP}/podman_argv"
        printf "{\"type\":\"result\",\"is_error\":false,\"result\":\"done\"}\n"
        exit 0'
    run --separate-stderr run_claude_fresh "${TEST_TMP}/result.json" Issue 7
    [ "${status}" -eq 0 ]
    [ "$(jq -r .result "${TEST_TMP}/result.json")" = "done" ]
    [ "$(grep -c '^podman run-container --timeout 60 --kill-after 60s --logged-arguments 7 --status-file ' "${TEST_TMP}/cmd_args")" = 1 ]
    cmp "${TEST_TMP}/tool_stdin" "${TEST_TMP}/podman_argv"
    [[ "$(_nul_words "${TEST_TMP}/podman_argv")" == *" --print -- \$'the prompt\\nwith a second line'" ]]
    [[ "${stderr}" != *"the run not done"* ]]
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

@test "run_claude_fresh takes a run the tool gives no answer for as a pre-flight failure: return 2, never a die, the container never started (#252)" {
    _run_globals
    make_podman_run_stub
    # The tool prints nothing on stdout when it gives no answer: its refusal goes to stderr
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_args"' \
        'printf "tool stderr\n" >&2' \
        'exit "$(cat "${TEST_TMP}/status")"'
    export ORCHESTRATOR_CMD=fake-orchestrator
    validate_bind_mounts() { return 0; }
    notify_discord_claude_error() { printf '%s\n' "$*" >> "${TEST_TMP}/notified"; }
    record_session_outcome() { printf '%s\n' "$*" >> "${TEST_TMP}/recorded"; }
    CLAUDE_PROMPT="prompt"
    PODMAN_CONTAINER_NAME=orchestrator-org
    PODMAN_CLAUDE_ARGS=(--print -- prompt)
    AGENT_TIMEOUT_SECS=60
    printf 'none' > "${TEST_TMP}/run_mode"
    local exit_code
    for exit_code in 2 3 125 127; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        printf 'stale' > "${TEST_TMP}/result.json"
        run --separate-stderr run_claude_fresh "${TEST_TMP}/result.json" Issue 7
        [ "${status}" -eq 2 ]
        [[ "${stderr}" == *"fake-orchestrator podman run-container failed (exit ${exit_code}); the run not done"* ]]
        [[ "${stderr}" == *"tool stderr"* ]]
        [ ! -f "${TEST_TMP}/result.json" ]
    done
    [ ! -f "${TEST_TMP}/podman_argv" ]
    [ ! -f "${TEST_TMP}/notified" ]
    [ ! -f "${TEST_TMP}/recorded" ]
    [ "$(grep -c '^podman run-container ' "${TEST_TMP}/cmd_args")" = 4 ]
    [ "$(grep -c 'remove-container' "${TEST_TMP}/cmd_args")" = 0 ]
}
