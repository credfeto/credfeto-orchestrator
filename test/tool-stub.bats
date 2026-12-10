#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2016  # answer bodies are expanded by the stub, not here

# The .NET tool's stand-in for bats (test/tool_stub.bash, #252): what it logs, how it answers, and that
# source_oneshot installs it without turning on an area that still has a switch.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

@test "source_oneshot installs the stub as ORCHESTRATOR_CMD, unexported, and leaves the switched areas in bash" {
    [ "${ORCHESTRATOR_CMD}" = "${STUB_BIN}/orchestrator-tool-stub" ]
    [ -x "${ORCHESTRATOR_CMD}" ]
    run bash -c 'printf "%s" "${ORCHESTRATOR_CMD:-unset}"'
    [ "${output}" = "unset" ]
    [ "${ORCHESTRATOR_DOTNET_GITHUB}" = 0 ]
    [ "${ORCHESTRATOR_DOTNET_DISCORD}" = 0 ]
    [ "${ORCHESTRATOR_DOTNET_PREDICATES}" = 0 ]
    [ -z "$(tool_stub_calls)" ]
}

@test "the stub logs each call's arguments, stdin and --*-file contents" {
    printf '%s' '{"files":[]}' | "${ORCHESTRATOR_CMD}" predicate pr-has-placeholder-file || true
    printf '%s' 'trusted' > "${TEST_TMP}/t.json"
    printf '%s' 'item' | "${ORCHESTRATOR_CMD}" fingerprint pr --trusted-file "${TEST_TMP}/t.json" --schema-version 2 > /dev/null
    "${ORCHESTRATOR_CMD}" predicate pr-is-terminal --review-pipeline-finished $'a\nb' < /dev/null || true
    [ "$(tool_stub_calls)" = "predicate pr-has-placeholder-file
fingerprint pr --trusted-file ${TEST_TMP}/t.json --schema-version 2
predicate pr-is-terminal --review-pipeline-finished a\\nb" ]
    [ "$(tool_stub_stdin 1)" = '{"files":[]}' ]
    [ "$(tool_stub_stdin 2)" = 'item' ]
    [ -z "$(tool_stub_stdin 3)" ]
    [ "$(tool_stub_file 2 trusted-file)" = 'trusted' ]
    [ "$(tool_stub_call_count predicate)" = 2 ]
    [ "$(tool_stub_call_count predicate pr-is-terminal)" = 1 ]
    [ "$(tool_stub_call_count predicate pr-is)" = 0 ]
}

@test "with no answer the stub answers as a tool that knows nothing" {
    run "${ORCHESTRATOR_CMD}" predicate pr-is-terminal <<< '{}'
    [ "${status}" -eq 3 ]
    [ -z "${output}" ]
    run "${ORCHESTRATOR_CMD}" predicate pr-annotate-required-checks --required-file /dev/null <<< '{"a":1}'
    [ "${status}" -eq 0 ]
    [ "${output}" = '{"a":1}' ]
    run "${ORCHESTRATOR_CMD}" predicate pr-latest-trusted-comment-timestamp <<< '{}'
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    run --separate-stderr "${ORCHESTRATOR_CMD}" discord payload work-item < /dev/null
    [ "${status}" -eq 125 ]
    [ "${stderr}" = "tool stub: no answer for discord payload work-item" ]
}

@test "the stub's fingerprint changes exactly when what it was given changes, whatever the temporary file names" {
    local a b c d
    printf 'x' > "${TEST_TMP}/one"
    printf 'x' > "${TEST_TMP}/two"
    a=$(printf 'item' | "${ORCHESTRATOR_CMD}" fingerprint pr --schema-version 2 --trusted-file "${TEST_TMP}/one")
    b=$(printf 'item' | "${ORCHESTRATOR_CMD}" fingerprint pr --schema-version 2 --trusted-file "${TEST_TMP}/two")
    printf 'y' > "${TEST_TMP}/two"
    c=$(printf 'item' | "${ORCHESTRATOR_CMD}" fingerprint pr --schema-version 2 --trusted-file "${TEST_TMP}/two")
    d=$(printf 'other' | "${ORCHESTRATOR_CMD}" fingerprint pr --schema-version 2 --trusted-file "${TEST_TMP}/one")
    [[ "${a}" == "2:stub-"* ]]
    [ "${a}" = "${b}" ]
    [ "${a}" != "${c}" ]
    [ "${a}" != "${d}" ]
}

@test "tool_stub_answer answers calls that start with its words, the newest answer first" {
    tool_stub_answer 0 "first" predicate pr-is-terminal
    run "${ORCHESTRATOR_CMD}" predicate pr-is-terminal --review-pipeline-finished true < /dev/null
    [ "${status}" -eq 0 ]
    [ "${output}" = "first" ]
    tool_stub_answer 1 "second" predicate pr-is-terminal
    run "${ORCHESTRATOR_CMD}" predicate pr-is-terminal < /dev/null
    [ "${status}" -eq 1 ]
    [ "${output}" = "second" ]
    run "${ORCHESTRATOR_CMD}" predicate pr-is-terminal-not < /dev/null
    [ "${status}" -eq 3 ]
}

@test "tool_stub_answer_once answers one call each, in order, before any standing answer" {
    tool_stub_answer 3 "" predicate pr-has-pending-ci-checks
    tool_stub_answer_once 0 "a" predicate pr-has-pending-ci-checks
    tool_stub_answer_once 1 "b" predicate pr-has-pending-ci-checks
    run "${ORCHESTRATOR_CMD}" predicate pr-has-pending-ci-checks < /dev/null
    [ "${status}" -eq 0 ]
    [ "${output}" = "a" ]
    run "${ORCHESTRATOR_CMD}" predicate pr-has-pending-ci-checks < /dev/null
    [ "${status}" -eq 1 ]
    [ "${output}" = "b" ]
    run "${ORCHESTRATOR_CMD}" predicate pr-has-pending-ci-checks < /dev/null
    [ "${status}" -eq 3 ]
    [ -z "${output}" ]
}

@test "tool_stub_answer_run runs its body with the call's arguments and stdin" {
    tool_stub_answer_run 'printf "%s|%s" "$*" "$(cat)"; exit 4' github whoami
    run "${ORCHESTRATOR_CMD}" github whoami --x y <<< 'in'
    [ "${status}" -eq 4 ]
    [ "${output}" = "github whoami --x y|in" ]
}
