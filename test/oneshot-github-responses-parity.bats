#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# Golden parity cases for the reads of the GitHub responses outside the Workflow board in the .NET rewrite (#252,
# main-loop slice 22). The GitHub calls stay in the shell; with ORCHESTRATOR_DOTNET_DISCOVERY on, the tool reads their
# responses in place of gh's own --jq filter (discovery github-response-field, through _wf_gh_read):
# repo_allows_auto_merge's allow-auto-merge, arm_missing_auto_merge's auto-merge-armed and report_unparseable_rate_limit's
# issue-texts. test/fixtures/github-responses-parity.json holds, for each case, the response and what real gh prints
# with the --jq filter and its exit status. A case marked "refuses" is one the tool must refuse (exit 3), so the shell
# fetches it again with the filter; every other case the tool must answer with exactly the golden. This file checks the
# shell side against the fixture, with the switch off, with a tool that refuses everything and with one that answers
# each case with its golden, and Credfeto.Orchestrator.Commands.Tests (src/) asks the tool the same cases.
#
# The goldens were recorded from real gh (2.106.1) by serving each response from localhost and running
# `gh api <url> --jq <filter>`. After a change to the cases, regenerate them the same way and check the tool against
# them. report_unparseable_rate_limit's tracker lookup reads through `discovery issue-number-by-title`, which reads the
# issue list as board-setup-issue does: test/fixtures/board-writes-parity.json's setupIssues cases cover that read.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

GITHUB_RESPONSES_FIXTURE="${BATS_TEST_DIRNAME}/fixtures/github-responses-parity.json"

# The --jq filter each gh read replaces, by field
declare -gA _GR_FILTERS=(
    ["allow-auto-merge"]='.allow_auto_merge // false'
    ["auto-merge-armed"]='.autoMergeRequest != null'
    ["issue-texts"]='.body, .comments[].body'
)

# The pattern each field's caller gives for its answer
declare -gA _GR_PATTERNS=(
    ["allow-auto-merge"]=$'^(true|false)\n$'
    ["auto-merge-armed"]=$'^(true|false)\n$'
    ["issue-texts"]=$'^(.*\n)?$'
)

# Prints field $2 (a jq path) of case $1, as raw text without a trailing newline
_gr_case() {
    jq -j --argjson i "$1" ".githubResponseFields[\$i]$2" "${GITHUB_RESPONSES_FIXTURE}"
}

_gr_count() {
    jq '.githubResponseFields | length' "${GITHUB_RESPONSES_FIXTURE}"
}

# A gh stand-in for one case: with --jq it prints ${TEST_TMP}/gh_golden and exits with ${TEST_TMP}/gh_status, as real
# gh did for the case's response; without it, it prints ${TEST_TMP}/gh_response, as gh prints a response it fetched.
# Each call is appended to ${TEST_TMP}/gh_calls, one line a call.
make_case_gh_stub() {
    make_stub_multiline gh \
        'printf "%s\n" "$*" >> "${TEST_TMP}/gh_calls"' \
        'case " $* " in' \
        '    *" --jq "*) cat "${TEST_TMP}/gh_golden"; exit "$(cat "${TEST_TMP}/gh_status")" ;;' \
        'esac' \
        'cat "${TEST_TMP}/gh_response"'
}

# A stand-in tool that refuses every response (exit 3), recording each call in ${TEST_TMP}/cmd_calls
make_refusing_cmd() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        'cat > /dev/null' \
        'exit 3'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

# A stand-in tool that answers with the golden output of the case whose response and field it is given, as the real
# tool must (Credfeto.Orchestrator.Commands.Tests checks that it does), and refuses the cases marked "refuses"
make_golden_cmd() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        'response=$(cat; printf x); response=${response%x}' \
        'jq -e -j --arg r "${response}" --arg v "$4" '"'"'[.githubResponseFields[] | select(.response == $r and .field == $v)][0] | select(.tool == "answers") | .output'"'"' "'"${GITHUB_RESPONSES_FIXTURE}"'" || exit 3'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

# Runs _wf_gh_read over every case against the case gh stub and compares what it prints, and its exit status, with the
# golden; prints a line for each case that differs
_gr_check_gh_reads() {
    local count i name field expected actual status golden_status failures=0
    count=$(_gr_count)
    [ "${count}" -gt 0 ] || return 1
    make_case_gh_stub
    for ((i = 0; i < count; i++)); do
        name=$(_gr_case "${i}" .name)
        field=$(_gr_case "${i}" .field)
        _gr_case "${i}" .output > "${TEST_TMP}/gh_golden"
        _gr_case "${i}" .status > "${TEST_TMP}/gh_status"
        _gr_case "${i}" .response > "${TEST_TMP}/gh_response"
        golden_status=$(cat "${TEST_TMP}/gh_status")
        expected="$(
            cat "${TEST_TMP}/gh_golden"
            printf x
        )"
        actual=$(
            _wf_gh_read /dev/null github-response-field --field "${field}" "${_GR_FILTERS[${field}]}" \
                "${_GR_PATTERNS[${field}]}" api repos/org/repo
            printf '%s.x' "$?"
        )
        status=${actual%.x}
        status=${status##*[!0-9]}
        actual="${actual%"${status}".x}x"
        if [ "${actual}" != "${expected}" ] || [ "${status}" != "${golden_status}" ]; then
            printf 'case %d (%s): expected %q (exit %s), got %q (exit %s)\n' "${i}" "${name}" \
                "${expected}" "${golden_status}" "${actual}" "${status}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

@test "the GitHub responses parity fixture has cases the tool answers and cases it refuses for every field (#252)" {
    local field
    for field in allow-auto-merge auto-merge-armed issue-texts; do
        [ "$(jq --arg f "${field}" '[.githubResponseFields[] | select(.field == $f and .tool == "answers")] | length' \
            "${GITHUB_RESPONSES_FIXTURE}")" -gt 2 ]
        [ "$(jq --arg f "${field}" '[.githubResponseFields[] | select(.field == $f and .tool == "refuses")] | length' \
            "${GITHUB_RESPONSES_FIXTURE}")" -gt 2 ]
    done
    [ "$(jq '[.githubResponseFields[] | select(.tool != "answers" and .tool != "refuses")] | length' \
        "${GITHUB_RESPONSES_FIXTURE}")" -eq 0 ]
    # Every case the tool answers is one gh answered without failing
    [ "$(jq '[.githubResponseFields[] | select(.tool == "answers" and .status != 0)] | length' \
        "${GITHUB_RESPONSES_FIXTURE}")" -eq 0 ]
}

@test "the GitHub response reads give the golden answers with ORCHESTRATOR_DOTNET_DISCOVERY off, without asking the tool (#252)" {
    make_refusing_cmd
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    _gr_check_gh_reads
    [ ! -f "${TEST_TMP}/cmd_calls" ]
    # Each read is the one gh call with its --jq filter, as before #252
    [ "$(grep -c -- ' --jq ' "${TEST_TMP}/gh_calls")" -eq "$(_gr_count)" ]
    [ "$(wc -l < "${TEST_TMP}/gh_calls")" -eq "$(_gr_count)" ]
}

@test "the GitHub response reads give the golden answers when the tool refuses every response (#252)" {
    make_refusing_cmd
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _gr_check_gh_reads
    [ "$(grep -c '^discovery github-response-field --field ' "${TEST_TMP}/cmd_calls")" -eq "$(_gr_count)" ]
    # Each read fetched the response once without --jq, then again with it for the refusal
    [ "$(grep -c -- ' --jq ' "${TEST_TMP}/gh_calls")" -eq "$(_gr_count)" ]
    [ "$(grep -vc -- ' --jq ' "${TEST_TMP}/gh_calls")" -eq "$(_gr_count)" ]
}

@test "the GitHub response reads give the golden answers when the tool answers each case with its golden (#252)" {
    make_golden_cmd
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _gr_check_gh_reads
    # gh ran with --jq only for the cases the tool refuses
    [ "$(grep -c -- ' --jq ' "${TEST_TMP}/gh_calls")" \
        -eq "$(jq '[.githubResponseFields[] | select(.tool == "refuses")] | length' "${GITHUB_RESPONSES_FIXTURE}")" ]
}

@test "repo_allows_auto_merge reads gh's answer through the tool and caches it when switched on (#252)" {
    make_stub_multiline gh \
        'printf "%s\n" "$*" >> "${TEST_TMP}/gh_calls"' \
        'printf "{\"allow_auto_merge\":true}\n"'
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        'cat > /dev/null' \
        'printf "true\n"'
    export ORCHESTRATOR_CMD=fake-orchestrator
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _REPO_AUTO_MERGE_ALLOWED=()
    repo_allows_auto_merge org/repo
    repo_allows_auto_merge org/repo
    [ "$(cat "${TEST_TMP}/gh_calls")" = "api repos/org/repo" ]
    [ "$(cat "${TEST_TMP}/cmd_calls")" = "discovery github-response-field --field allow-auto-merge" ]
}

@test "repo_allows_auto_merge returns 2, caching nothing, when gh fails with the switch on (#252)" {
    make_stub gh 'exit 1'
    make_refusing_cmd
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _REPO_AUTO_MERGE_ALLOWED=()
    run repo_allows_auto_merge org/repo
    [ "${status}" -eq 2 ]
    [ ! -f "${TEST_TMP}/cmd_calls" ]
}

@test "arm_missing_auto_merge takes the head from pr_field and reads the re-read through the tool when switched on (#252)" {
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
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    pr_field() { [ "$1" = head-sha ] && printf '%s' "${sha}"; }
    run arm_missing_auto_merge 7 org/repo '{"headRefOid":"not-this-one"}' fields
    [ "${status}" -eq 0 ]
    [ "$(sed -n 1p "${TEST_TMP}/gh_calls")" = "pr merge 7 --repo org/repo --auto --merge --match-head-commit ${sha}" ]
    [ "$(sed -n 2p "${TEST_TMP}/gh_calls")" = "pr view 7 --repo org/repo --json autoMergeRequest" ]
    [ "$(cat "${TEST_TMP}/cmd_calls")" = "discovery github-response-field --field auto-merge-armed" ]
}

@test "arm_missing_auto_merge returns 1 when the tool reads the re-read as not armed (#252)" {
    local sha=0123456789abcdef0123456789abcdef01234567
    make_stub gh 'printf "{\"autoMergeRequest\":null}\n"'
    make_stub_multiline fake-orchestrator 'cat > /dev/null' 'printf "false\n"'
    export ORCHESTRATOR_CMD=fake-orchestrator
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    run arm_missing_auto_merge 7 org/repo "{\"headRefOid\":\"${sha}\"}"
    [ "${status}" -eq 1 ]
}

@test "report_unparseable_rate_limit reads the tracker lookup and its texts through the tool when switched on (#252)" {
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
    ORCHESTRATOR_DOTNET_DISCOVERY=1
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

@test "report_unparseable_rate_limit falls back to gh's --jq filters, with RL_TITLE set, when the tool refuses (#252)" {
    make_stub_multiline gh \
        'printf "%s|%s\n" "$*" "${RL_TITLE:-}" >> "${TEST_TMP}/gh_calls"' \
        'case "$1 $2 $*" in' \
        '    "issue list"*--jq*) printf "12\n" ;;' \
        '    "issue view"*--jq*) printf "b\nalready seen\n" ;;' \
        '    "issue list"*) printf "[]\n" ;;' \
        '    *) printf "{}\n" ;;' \
        'esac'
    make_refusing_cmd
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    RATE_LIMIT_ISSUE_REPO=org/orchestrator
    RATE_LIMIT_ISSUE_TITLE='Unparseable rate limit'
    run report_unparseable_rate_limit Issue 5 'already seen'
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"already reported in issue #12"* ]]
    [ "$(grep -c -- '--jq' "${TEST_TMP}/gh_calls")" -eq 2 ]
    grep -q -- '--jq map(select(.title==env.RL_TITLE)) | .\[0\].number // empty|Unparseable rate limit$' "${TEST_TMP}/gh_calls"
}
