#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# The CHECKS area (#252) has no switch and no bash fallback since slice 70 of ~95: the lib/github-status routing and
# label reads, priority_for_labels (lib/workflow-board) and the two CI-check reads of lib/github always ask
# ORCHESTRATOR_CMD checks. These tests check only the bash around each call, with the tool stubbed
# (test/tool_stub.bash): the command, its options and stdin, and what the function makes of the tool's output and exit
# status, including the answer it gives when the tool fails. What the tool answers is tested in C#
# (Credfeto.Orchestrator.Predicates.Tests and Credfeto.Orchestrator.Commands.Tests over test/fixtures/checks-parity.json
# and test/fixtures/checks-reads-parity.json).

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

PR_JSON='{"reviewDecision":"REVIEW_REQUIRED","autoMergeRequest":null,"labels":[{"name":"Blocked"}]}'

# Asks each routing and label read once, printing its output and status on one line
_ask_each() {
    local out status call
    local -a parts
    for call in \
        "pr_next_phase_for_board_status|AI Review|${PR_JSON}" \
        "pr_merge_state_allows_settled|${PR_JSON}|BEHIND" \
        "pr_session_progress_reason|AI Review|AI Coverage|||a|a" \
        "pr_clean_review_status_comment|AI Coverage" \
        "pr_json_has_blocked_label|${PR_JSON}" \
        "issue_json_has_blocked_label|${PR_JSON}" \
        "priority_for_labels|[{\"name\":\"High\"}]"; do
        IFS='|' read -r -a parts <<< "${call}"
        status=0
        out=$("${parts[@]}") || status=$?
        printf '%s:%s\n' "${status}" "${out}"
    done
}

@test "the checks area has no switch and the capability check never asks about it (#252)" {
    [ -z "${ORCHESTRATOR_DOTNET_CHECKS+set}" ]
    run grep -c 'ORCHESTRATOR_DOTNET_CHECKS' "${REPO_ROOT}/oneshot" "${REPO_ROOT}"/lib/*
    [[ "${output}" != *:[1-9]* ]]
    ORCHESTRATOR_DOTNET_CHECKS=1
    run _orchestrator_cmd_area_on checks
    [ "${status}" -eq 1 ]
    grep -q '^checks next-phase$' "${REPO_ROOT}/src/Credfeto.Orchestrator.Install/capabilities.txt"
    [ "$(grep -c '^checks ' "${REPO_ROOT}/src/Credfeto.Orchestrator.Install/capabilities.txt")" -eq 8 ]
}

@test "next-phase sends the board status, the required-checks flag and the PR JSON, and takes the tool's phase (#252)" {
    tool_stub_answer 0 "PHASE X (from the tool)" checks next-phase

    run --separate-stderr pr_next_phase_for_board_status "AI Review" "${PR_JSON}" true

    [ "${status}" -eq 0 ]
    [ "${output}" = "PHASE X (from the tool)" ]
    [ -z "${stderr}" ]
    [ "$(tool_stub_calls)" = "checks next-phase --board-status AI Review --required-checks-unknown true" ]
    [ "$(tool_stub_stdin 1)" = "${PR_JSON}" ]
}

@test "next-phase defaults the required-checks flag to false, and the tool's exit 1 is the function's no-phase 2 (#252)" {
    tool_stub_answer 1 "" checks next-phase

    run --separate-stderr pr_next_phase_for_board_status "AI Review" "${PR_JSON}"

    [ "${status}" -eq 2 ]
    [ -z "${output}" ]
    [ -z "${stderr}" ]
    [ "$(tool_stub_calls)" = "checks next-phase --board-status AI Review --required-checks-unknown false" ]
}

@test "the yes-or-no checks reads return the tool's status (#252)" {
    tool_stub_answer 1 "" checks

    run pr_merge_state_allows_settled "${PR_JSON}" CLEAN
    [ "${status}" -eq 1 ]
    run pr_json_has_blocked_label "${PR_JSON}"
    [ "${status}" -eq 1 ]
    run issue_json_has_blocked_label "${PR_JSON}"
    [ "${status}" -eq 1 ]

    tool_stub_answer 0 "" checks
    run pr_merge_state_allows_settled "${PR_JSON}" DIRTY
    [ "${status}" -eq 0 ]
    run pr_json_has_blocked_label '{"labels":[]}'
    [ "${status}" -eq 0 ]

    [ "$(tool_stub_calls)" = "checks merge-state-allows-settled --merge-state CLEAN
checks has-blocked-label
checks has-blocked-label
checks merge-state-allows-settled --merge-state DIRTY
checks has-blocked-label" ]
    [ "$(tool_stub_stdin 1)" = "${PR_JSON}" ]
    [ "$(tool_stub_stdin 5)" = '{"labels":[]}' ]
}

@test "session-progress-reason and clean-review-comment send their arguments as options and read no JSON (#252)" {
    tool_stub_answer 0 "from the tool" checks

    run --separate-stderr pr_session_progress_reason "AI Review" "AI Review" "2026-01-01T00:00:00Z" "" abc def

    [ "${status}" -eq 0 ]
    [ "${output}" = "from the tool" ]

    run --separate-stderr pr_clean_review_status_comment "AI Coverage"

    [ "${status}" -eq 0 ]
    [ "${output}" = "from the tool" ]
    [ "$(tool_stub_calls)" = "checks session-progress-reason --pre-board AI Review --post-board AI Review --pre-comment-ts 2026-01-01T00:00:00Z --post-comment-ts  --pre-head abc --post-head def
checks clean-review-comment --status AI Coverage" ]
    [ -z "$(tool_stub_stdin 1 | tr -d '\n')" ]
    [ -z "$(tool_stub_stdin 2 | tr -d '\n')" ]
}

@test "priority_for_labels prints the tool's text as it is, trailing newline kept (#252)" {
    tool_stub_answer 0 $'Urgent\n' checks priority-for-labels

    run priority_for_labels '[{"name":"urgent"}]'

    [ "${status}" -eq 0 ]
    [ "${output}" = "Urgent" ]
    local kept
    kept=$(
        priority_for_labels '[{"name":"urgent"}]'
        printf x
    )
    [ "${kept}" = $'Urgent\nx' ]
    [ "$(tool_stub_stdin 1)" = '[{"name":"urgent"}]' ]
}

@test "a tool that refuses, fails or is missing is warned about and each read gives its answer for unknown (#252)" {
    local code expected='2:
1:
1:
1:
1:
1:
0:Undefined'
    for code in 3 2 125; do
        tool_stub_answer "${code}" "should not be used" checks

        run --separate-stderr _ask_each

        [ "${status}" -eq 0 ]
        [ "${output}" = "${expected}" ]
        [ "$(printf '%s\n' "${stderr}" | grep -c "^! .*orchestrator-tool-stub checks .* failed (exit ${code})$")" -eq 7 ]
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"

    run --separate-stderr _ask_each

    [ "${output}" = "${expected}" ]
    [ "$(printf '%s\n' "${stderr}" | grep -c 'no-such-tool checks .* failed (exit 127)$')" -eq 7 ]
    [ "$(tool_stub_call_count predicate)" -eq 0 ]
}

@test "the CI-check reads ask the tool with the cfwf MCP URL, never gh, and keep its printed line and stderr (#252)" {
    make_stub gh 'touch "${TEST_TMP}/gh-called"; exit 1'
    ORCHESTRATOR_CFWF_MCP_URL=https://mcp.example.test/mcp
    tool_stub_answer_run 'printf "%s\n" "${ORCHESTRATOR_CFWF_MCP_URL}" > "${TOOL_STUB_DIR}/url"; printf "[\"from-tool\"]\n"; printf "tool stderr\n" >&2' \
        checks required-check-names
    local kept

    kept=$(
        fetch_pr_required_check_names 7 org/repo 2> "${TEST_TMP}/stderr"
        printf x
    )

    [ "${kept}" = $'["from-tool"]\nx' ]
    [ "$(cat "${TEST_TMP}/stderr")" = "tool stderr" ]
    [ "$(cat "${TOOL_STUB_DIR}/url")" = "https://mcp.example.test/mcp" ]
    REPO_FULL=org/default
    fetch_pr_required_check_names 8 > /dev/null 2>&1
    [ "$(tool_stub_calls)" = "checks required-check-names --repo org/repo --pr 7
checks required-check-names --repo org/default --pr 8" ]
    [ -z "$(tool_stub_stdin 1)" ]
    [ ! -e "${TEST_TMP}/gh-called" ]
}

@test "fetch_pr_required_check_names fails with the tool's status and prints nothing else (#252)" {
    local code
    for code in 1 3 125; do
        tool_stub_answer "${code}" "" checks required-check-names

        run --separate-stderr fetch_pr_required_check_names 7 org/repo

        [ "${status}" -eq "${code}" ]
        [ -z "${output}" ]
    done
}

@test "head_commit_has_running_check_runs keeps the tool's 0 or 1, reads any other status as a failed lookup, and asks nothing without a repository and a commit (#252)" {
    local code
    for code in 0 1; do
        tool_stub_answer "${code}" "" checks has-running-check-runs
        run --separate-stderr head_commit_has_running_check_runs org/repo 0123abcd
        [ "${status}" -eq "${code}" ]
        [ -z "${output}" ]
    done
    for code in 2 3 125; do
        tool_stub_answer "${code}" "" checks has-running-check-runs
        run --separate-stderr head_commit_has_running_check_runs org/repo 0123abcd
        [ "${status}" -eq 2 ]
    done
    [ "$(tool_stub_call_count checks has-running-check-runs --repo org/repo --sha 0123abcd)" -eq 5 ]

    run head_commit_has_running_check_runs "" 0123abcd
    [ "${status}" -eq 2 ]
    run head_commit_has_running_check_runs org/repo ""
    [ "${status}" -eq 2 ]
    [ "$(tool_stub_call_count checks)" -eq 5 ]
}
