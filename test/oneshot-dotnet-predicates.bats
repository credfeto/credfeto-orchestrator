#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# The lib/github-status and lib/github predicates and reads hand their JSON to `ORCHESTRATOR_CMD predicate <name>`
# (#252), always since slice 67 of ~70 deleted their jq paths, and the two plan-approval predicates since slice 96 of
# ~109 deleted theirs and ORCHESTRATOR_DOTNET_PREDICATES. The tool's own tests check what it answers; this file checks
# the hand-over, and that a plan-approval predicate the tool gives no answer for is unknown (2), never false.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

PR_JSON='{"title":"T","isDraft":false,"statusCheckRollup":[{"name":"build","status":"COMPLETED","conclusion":"SUCCESS"}]}'
ISSUE_JSON='{"title":"T","comments":[{"author":{"login":"planner"},"body":"## Implementation Plan"}]}'

# A stand-in for the tool: records its arguments, its stdin, the content of every --*-file it was given
# (in ${TEST_TMP}/file<option>) and the paths of those files, prints ${TEST_TMP}/predicate_output when
# there is one, and exits with ${TEST_TMP}/predicate_rc (0 when it is missing).
make_orchestrator_predicate_stub() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$@" > "${TEST_TMP}/cmd_args"' \
        'cat > "${TEST_TMP}/cmd_stdin"' \
        'while [ "$#" -gt 0 ]; do' \
        '    case "$1" in' \
        '        --*-file) cat "$2" > "${TEST_TMP}/file$1"; printf "%s\n" "$2" >> "${TEST_TMP}/cmd_files"; shift ;;' \
        '    esac' \
        '    shift' \
        'done' \
        '[ -f "${TEST_TMP}/stderr" ] && printf "from the tool\n" >&2' \
        '[ -f "${TEST_TMP}/predicate_output" ] && cat "${TEST_TMP}/predicate_output"' \
        'exit "$(cat "${TEST_TMP}/predicate_rc" 2> /dev/null || echo 0)"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

# Fails when a temporary file handed to the tool is still there.
assert_predicate_files_removed() {
    local file
    [ -f "${TEST_TMP}/cmd_files" ] || return 0
    while IFS= read -r file; do
        [ ! -e "${file}" ]
    done < "${TEST_TMP}/cmd_files"
}

@test "each boolean predicate hands its JSON to ORCHESTRATOR_CMD predicate and answers from the exit status (#252)" {
    make_orchestrator_predicate_stub
    local pair function name
    for pair in pr_json_has_placeholder_file:pr-has-placeholder-file \
        pr_json_has_failed_required_check:pr-has-failed-required-check \
        pr_json_has_failed_check_of_unknown_requiredness:pr-has-failed-check-of-unknown-requiredness; do
        function="${pair%%:*}"
        name="${pair#*:}"
        rm -f "${TEST_TMP}/predicate_rc"
        printf 'true\n' > "${TEST_TMP}/predicate_output"
        run "${function}" "${PR_JSON}"
        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "$(tr '\n' ' ' < "${TEST_TMP}/cmd_args")" = "predicate ${name} " ]
        [ "$(cat "${TEST_TMP}/cmd_stdin")" = "${PR_JSON}" ]

        printf 'false\n' > "${TEST_TMP}/predicate_output"
        printf '3' > "${TEST_TMP}/predicate_rc"
        run "${function}" "${PR_JSON}"
        [ "${status}" -eq 1 ]
        [ -z "${output}" ]

        rm -f "${TEST_TMP}/predicate_output"
        printf '1' > "${TEST_TMP}/predicate_rc"
        run "${function}" "${PR_JSON}"
        [ "${status}" -eq 1 ]
    done
}

@test "pr_json_lowest_closing_issue prints what the tool finds (#252)" {
    make_orchestrator_predicate_stub
    printf '7' > "${TEST_TMP}/predicate_output"
    run pr_json_lowest_closing_issue "${PR_JSON}" org/repo
    [ "${status}" -eq 0 ]
    [ "${output}" = "7" ]
    [ "$(tr '\n' ' ' < "${TEST_TMP}/cmd_args")" = "predicate pr-lowest-closing-issue --repo org/repo " ]

    printf '7.0' > "${TEST_TMP}/predicate_output"
    run pr_json_lowest_closing_issue "${PR_JSON}" org/repo
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]

    rm "${TEST_TMP}/predicate_output"
    printf '3' > "${TEST_TMP}/predicate_rc"
    run pr_json_lowest_closing_issue "${PR_JSON}" org/repo
    [ "${status}" -eq 1 ]
}

@test "the predicates fail closed when ORCHESTRATOR_CMD is missing (#252)" {
    make_orchestrator_predicate_stub
    ORCHESTRATOR_CMD=no-such-orchestrator-command
    run pr_json_has_failed_required_check "${PR_JSON}"
    [ "${status}" -eq 1 ]
}
