#!/usr/bin/env bats
# shellcheck disable=SC2154  # stderr is set by run --separate-stderr

bats_require_minimum_version 1.5.0

load test_helper

SCRIPT="${REPO_ROOT}/containers/base/development-full/scripts/cfwf-task-wait"

setup() {
    setup_isolated_env
}

@test "cfwf-task-wait exits 0 at once for an output file no process holds, printing finished and the end of the output" {
    local file="${TEST_TMP}/done.output"
    printf 'line %s\n' $(seq 1 50) > "${file}"
    run --separate-stderr "${SCRIPT}" --output "${file}"
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    [[ "${output}" == "finished"$'\n'"line 11"$'\n'* ]]
    [[ "${output}" == *$'\n'"line 50" ]]
}

@test "cfwf-task-wait exits 4 at the timeout while a process still holds the output file, printing the output so far" {
    local file="${TEST_TMP}/running.output" holder fd
    # The file is opened here, before the wait starts, so the background job already holds it.
    exec {fd}> "${file}"
    sleep 30 >&"${fd}" &
    holder=$!
    exec {fd}>&-
    run --separate-stderr "${SCRIPT}" --output "${file}" --timeout 1
    kill "${holder}" 2> /dev/null || true
    [ "${status}" -eq 4 ]
    [[ "${output}" == "still running after 1 seconds; run cfwf-task-wait again to keep waiting"* ]]
}

@test "cfwf-task-wait returns 0 once the process holding the output file exits, before the timeout" {
    local file="${TEST_TMP}/finishing.output" fd
    exec {fd}> "${file}"
    (
        sleep 2
        printf 'done\n'
    ) >&"${fd}" &
    exec {fd}>&-
    run --separate-stderr "${SCRIPT}" --output "${file}" --timeout 20
    [ "${status}" -eq 0 ]
    [[ "${output}" == "finished"$'\n'"done" ]]
}

@test "cfwf-task-wait exits 9 for an output file that does not exist, printing nothing on stdout" {
    run --separate-stderr "${SCRIPT}" --output "${TEST_TMP}/missing.output"
    [ "${status}" -eq 9 ]
    [ -z "${output}" ]
    [ "${stderr}" = "cfwf-task-wait: the output file ${TEST_TMP}/missing.output was not found" ]
}

@test "cfwf-task-wait refuses a background sub-agent's output, a symlink to its transcript, saying its result arrives on its own" {
    local transcripts="${TEST_TMP}/home/.claude/projects/workspace-repo/session/subagents" link="${TEST_TMP}/tasks/a1b2.output"
    mkdir -p "${transcripts}" "${TEST_TMP}/tasks"
    printf '{"type":"user"}\n' > "${transcripts}/agent-a1b2.jsonl"
    ln -s "${transcripts}/agent-a1b2.jsonl" "${link}"
    run --separate-stderr "${SCRIPT}" --output "${link}" --timeout 5
    [ "${status}" -eq 8 ]
    [ -z "${output}" ]
    [ "${stderr}" = "cfwf-task-wait: ${link} is a background sub-agent's output, not a background Bash command's: a sub-agent's result arrives on its own when it finishes, so there is nothing to wait for" ]

    # Refused the same way before the sub-agent has written its transcript.
    rm "${transcripts}/agent-a1b2.jsonl"
    run --separate-stderr "${SCRIPT}" --output "${link}"
    [ "${status}" -eq 8 ]
    [[ "${stderr}" == *"a sub-agent's result arrives on its own"* ]]
}

@test "cfwf-task-wait refuses (exit 2) a missing --output, a bad or out-of-range --timeout, a repeated option and an unknown one" {
    local file="${TEST_TMP}/any.output" args
    : > "${file}"
    for args in "" "--timeout 5" "--output" "--output ${file} --timeout" "--output ${file} --timeout 0" "--output ${file} --timeout 571" "--output ${file} --timeout abc" "--output ${file} --timeout -1" "--output ${file} --output ${file}" "--output ${file} --timeout 5 --timeout 6" "--output ${file} --bogus" "wait --output ${file}"; do
        # shellcheck disable=SC2086  # each case is split into its words on purpose
        run --separate-stderr "${SCRIPT}" ${args}
        if [ "${status}" -ne 2 ] || [ -n "${output}" ]; then
            echo "${args}: ${status}" >&2
            return 1
        fi
    done
    run --separate-stderr "${SCRIPT}" --output "${file}" --timeout 570
    [ "${status}" -eq 0 ]
    run --separate-stderr "${SCRIPT}" --output "${file}" --timeout 0570
    [ "${status}" -eq 0 ]
}

@test "cfwf-task-wait help, from -h and --help, gives the usage and the exit codes" {
    local flag
    for flag in -h --help; do
        run "${SCRIPT}" "${flag}"
        [ "${status}" -eq 0 ]
        [[ "${output}" == "Usage: cfwf-task-wait --output <file> [--timeout <seconds>]"* ]]
        [[ "${output}" == *"4  it is still running at the timeout"* ]]
        [[ "${output}" == *"9  the output file does not exist"* ]]
        [[ "${output}" == *"background Bash commands only"* ]]
    done
}
