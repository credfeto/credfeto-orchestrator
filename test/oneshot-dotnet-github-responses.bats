#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# The shell's wiring of the reads of the GitHub responses outside the Workflow board in the .NET rewrite (#252). The
# GitHub calls stay in the shell, and the tool reads their responses (discovery github-response-field,
# github-response-names and issue-number-by-title, through _wf_gh_read and _discovery_tool_read):
# report_unparseable_rate_limit's tracker lookup and issue-texts, and the label names
# sync_pr_labels_from_linked_issues compares. Since slice 72 there is no jq or gh --jq fallback: a read the tool
# refuses is a failed read, and each caller fails closed. What the tool answers for each response is checked against
# real gh's goldens (test/fixtures/github-responses-parity.json) by Credfeto.Orchestrator.Commands.Tests (src/).

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# A stand-in tool that refuses every response (exit 3), recording each call in ${TEST_TMP}/cmd_calls
make_refusing_cmd() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        'cat > /dev/null' \
        'exit 3'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

@test "report_unparseable_rate_limit reads the tracker lookup and its texts through the tool (#252)" {
    make_stub_multiline gh \
        'printf "%s\n" "$*" >> "${TEST_TMP}/gh_calls"' \
        'case "$1 $2" in' \
        '    "issue list") printf "[{\"number\":12,\"title\":\"t\"}]\n" ;;' \
        '    "issue view") printf "{\"body\":\"b\",\"comments\":[{\"body\":\"already seen\"}]}\n" ;;' \
        'esac'
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        'cat > /dev/null' \
        'case "$2" in' \
        '    issue-number-by-title) printf "12\n" ;;' \
        '    *) printf "b\nalready seen\n" ;;' \
        'esac'
    export ORCHESTRATOR_CMD=fake-orchestrator
    RATE_LIMIT_ISSUE_REPO=org/orchestrator
    RATE_LIMIT_ISSUE_TITLE='Unparseable rate limit'
    run report_unparseable_rate_limit Issue 5 'already seen'
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"already reported in issue #12"* ]]
    [ "$(sed -n 1p "${TEST_TMP}/cmd_calls")" = "discovery issue-number-by-title --title Unparseable rate limit" ]
    [ "$(sed -n 2p "${TEST_TMP}/cmd_calls")" = "discovery github-response-field --field issue-texts" ]
    # Nothing was posted, and neither gh read used --jq
    [ "$(grep -c -- '--jq' "${TEST_TMP}/gh_calls")" -eq 0 ]
    [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 2 ]
}

@test "report_unparseable_rate_limit files and posts nothing, returning 1, when the tool cannot read the tracker lookup (#252)" {
    make_stub_multiline gh \
        'printf "%s\n" "$*" >> "${TEST_TMP}/gh_calls"' \
        'printf "[]\n"'
    make_refusing_cmd
    RATE_LIMIT_ISSUE_REPO=org/orchestrator
    RATE_LIMIT_ISSUE_TITLE='Unparseable rate limit'
    run --separate-stderr report_unparseable_rate_limit Issue 5 'some message'
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"discovery issue-number-by-title could not read the response (exit 3)"* ]]
    [[ "${stderr}" == *"Failed to look up the unparseable rate-limit tracking issue"* ]]
    # The one gh call is the lookup, without --jq: no issue was created or commented on
    [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq 1 ]
    [ "$(grep -c -- '--jq' "${TEST_TMP}/gh_calls")" -eq 0 ]
    grep -q '^issue list ' "${TEST_TMP}/gh_calls"
}

@test "report_unparseable_rate_limit posts nothing, returning 1, when the tool cannot read the tracker's texts (#252)" {
    make_stub_multiline gh \
        'printf "%s\n" "$*" >> "${TEST_TMP}/gh_calls"' \
        'printf "{}\n"'
    make_stub_multiline fake-orchestrator \
        'cat > /dev/null' \
        'case "$2" in' \
        '    issue-number-by-title) printf "12\n" ;;' \
        '    *) exit 3 ;;' \
        'esac'
    export ORCHESTRATOR_CMD=fake-orchestrator
    RATE_LIMIT_ISSUE_REPO=org/orchestrator
    RATE_LIMIT_ISSUE_TITLE='Unparseable rate limit'
    run --separate-stderr report_unparseable_rate_limit Issue 5 'some message'
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"Failed to read issue #12"* ]]
    [ "$(grep -c '^issue comment\|^issue create' "${TEST_TMP}/gh_calls")" -eq 0 ]
}
