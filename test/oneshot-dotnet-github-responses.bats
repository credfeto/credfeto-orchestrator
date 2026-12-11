#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# The shell's wiring of the reads of the GitHub responses outside the Workflow board in the .NET rewrite (#252). The
# GitHub calls stay in the shell, and the tool reads their responses (discovery github-response-field,
# github-response-names and issue-number-by-title, through _wf_gh_read and _discovery_tool_read):
# repo_allows_auto_merge's allow-auto-merge, arm_missing_auto_merge's auto-merge-armed,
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

@test "repo_allows_auto_merge reads gh's answer through the tool and caches it (#252)" {
    make_stub_multiline gh \
        'printf "%s\n" "$*" >> "${TEST_TMP}/gh_calls"' \
        'printf "{\"allow_auto_merge\":true}\n"'
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        'cat > /dev/null' \
        'printf "true\n"'
    export ORCHESTRATOR_CMD=fake-orchestrator
    _REPO_AUTO_MERGE_ALLOWED=()
    repo_allows_auto_merge org/repo
    repo_allows_auto_merge org/repo
    [ "$(cat "${TEST_TMP}/gh_calls")" = "api repos/org/repo" ]
    [ "$(cat "${TEST_TMP}/cmd_calls")" = "discovery github-response-field --field allow-auto-merge" ]
}

@test "repo_allows_auto_merge returns 2, caching nothing, when gh fails (#252)" {
    make_stub gh 'exit 1'
    make_refusing_cmd
    _REPO_AUTO_MERGE_ALLOWED=()
    run repo_allows_auto_merge org/repo
    [ "${status}" -eq 2 ]
    [ ! -f "${TEST_TMP}/cmd_calls" ]
}

@test "arm_missing_auto_merge takes the head from pr_field and reads the re-read through the tool (#252)" {
    local sha=0123456789abcdef0123456789abcdef01234567
    make_stub_multiline gh \
        'printf "%s\n" "$*" >> "${TEST_TMP}/gh_calls"' \
        'case "$1 $2" in' \
        '    "pr view") printf "{\"autoMergeRequest\":{\"mergeMethod\":\"MERGE\"}}\n" ;;' \
        'esac'
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        'cat > /dev/null' \
        'printf "true\n"'
    export ORCHESTRATOR_CMD=fake-orchestrator
    # The head comes from the caller's field read of the pull request
    _PR_FIELDS=(OPEN false CLEAN feat/7-x T "${sha}" false '[]' false false)
    run arm_missing_auto_merge 7 org/repo
    [ "${status}" -eq 0 ]
    [ "$(sed -n 1p "${TEST_TMP}/gh_calls")" = "pr merge 7 --repo org/repo --auto --merge --match-head-commit ${sha}" ]
    [ "$(sed -n 2p "${TEST_TMP}/gh_calls")" = "pr view 7 --repo org/repo --json autoMergeRequest" ]
    [ "$(cat "${TEST_TMP}/cmd_calls")" = "discovery github-response-field --field auto-merge-armed" ]
}

@test "arm_missing_auto_merge returns 1 when the tool reads the re-read as not armed (#252)" {
    local sha=0123456789abcdef0123456789abcdef01234567
    make_stub gh 'printf "{\"autoMergeRequest\":null}\n"'
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        'cat > /dev/null' \
        'printf "false\n"'
    export ORCHESTRATOR_CMD=fake-orchestrator
    _PR_FIELDS=(OPEN false CLEAN feat/7-x T "${sha}" false '[]' false false)
    run arm_missing_auto_merge 7 org/repo
    [ "${status}" -eq 1 ]
    [ "$(cat "${TEST_TMP}/cmd_calls")" = "discovery github-response-field --field auto-merge-armed" ]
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

@test "sync_pr_labels_from_linked_issues compares the tool's label names, without jq (#252)" {
    make_stub gh 'printf "%s\n" "$*" >> "${TEST_TMP}/gh_calls"'
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        'cat > /dev/null' \
        'printf "AI-Work\nOn Hold\n"'
    export ORCHESTRATOR_CMD=fake-orchestrator
    REPO_FULL=org/repo
    # shellcheck disable=SC2329  # called by sync_pr_labels_from_linked_issues
    fetch_closing_issue_labels() { printf 'AI-Work\nHigh\nOn Hold\n'; }
    jq() { printf 'jq\n' >> "${TEST_TMP}/jq_calls"; command jq "$@"; }
    run sync_pr_labels_from_linked_issues 7 '{"labels":[{"name":"AI-Work"},{"name":"On Hold"}]}'
    [ "${status}" -eq 0 ]
    [ "$(cat "${TEST_TMP}/cmd_calls")" = "discovery github-response-names --field label-names" ]
    [ "$(cat "${TEST_TMP}/gh_calls")" = "pr edit 7 --repo org/repo --add-label High" ]
    [ ! -f "${TEST_TMP}/jq_calls" ]
}

@test "sync_pr_labels_from_linked_issues adds no label, with a warning, when the tool refuses the pull request (#252)" {
    make_stub gh 'printf "%s\n" "$*" >> "${TEST_TMP}/gh_calls"'
    make_refusing_cmd
    REPO_FULL=org/repo
    # shellcheck disable=SC2329  # called by sync_pr_labels_from_linked_issues
    fetch_closing_issue_labels() { printf 'AI-Work\nHigh\n'; }
    run --separate-stderr sync_pr_labels_from_linked_issues 7 '{"labels":[{"name":"AI-Work"}]}'
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"could not read its labels"* ]]
    [ "$(cat "${TEST_TMP}/cmd_calls")" = "discovery github-response-names --field label-names" ]
    [ ! -f "${TEST_TMP}/gh_calls" ]
}

@test "repo_allows_auto_merge returns 2, caching nothing, when the tool cannot read gh's answer (#252)" {
    make_stub_multiline gh \
        'printf "%s\n" "$*" >> "${TEST_TMP}/gh_calls"' \
        'printf "{\"allow_auto_merge\":true}\n"'
    make_refusing_cmd
    _REPO_AUTO_MERGE_ALLOWED=()
    run repo_allows_auto_merge org/repo
    [ "${status}" -eq 2 ]
    repo_allows_auto_merge org/repo || true
    repo_allows_auto_merge org/repo || true
    # Nothing was cached, so each call asked again
    [ "$(grep -c '^discovery github-response-field --field allow-auto-merge$' "${TEST_TMP}/cmd_calls")" -eq 3 ]
}

@test "arm_missing_auto_merge returns 1 when the tool cannot read the re-read (#252)" {
    local sha=0123456789abcdef0123456789abcdef01234567
    make_stub gh 'printf "{\"autoMergeRequest\":{}}\n"'
    make_refusing_cmd
    _PR_FIELDS=(OPEN false CLEAN feat/7-x T "${sha}" false '[]' false false)
    run arm_missing_auto_merge 7 org/repo
    [ "${status}" -eq 1 ]
    [ "$(cat "${TEST_TMP}/cmd_calls")" = "discovery github-response-field --field auto-merge-armed" ]
}
