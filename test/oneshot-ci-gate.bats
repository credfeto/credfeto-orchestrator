#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# --- CI pending gate ---------------------------------------------------------

@test "main invokes agent when PR CI checks are all COMPLETED" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    tool_stub_session_log "${TEST_TMP}/claude_log" 'called\n'

    run main
    [ "${status}" -eq 0 ]
    [ -f "${TEST_TMP}/claude_log" ]
}

@test "main skips (does not die on, and does not hand off to agent for) a get_trusted_logins failure in the direct-PR path (#1094)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    get_trusted_logins() { return 1; }
    tool_stub_session_log "${TEST_TMP}/claude_log" 'called\n'

    run main
    [ "${status}" -eq 0 ]
    [ ! -f "${TEST_TMP}/claude_log" ]
    [ ! -f "${TEST_TMP}/fp_called" ]
    [[ "${output}" == *"Failed to fetch trusted collaborators for org/repo"* ]]
}

@test "main invokes the agent for a BEHIND PR with an unaddressed trusted comment instead of a non-agentic rebase (#1307)" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 2026-08-12T10:05:07Z predicate pr-latest-trusted-comment-timestamp
    tool_stub_answer 0 '- credfeto (comment, 2026-08-12T10:05:07Z):' predicate pr-unaddressed-trusted-comments
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    : > "${TOOL_STUB_DIR}/rebase-ok"
    tool_stub_session_log "${TEST_TMP}/claude_log" 'called\n'

    run main
    [ "${status}" -eq 0 ]
    [ ! -f "${TOOL_STUB_DIR}/rebase-attempts" ]
    [ -f "${TEST_TMP}/claude_log" ]
    [[ "${output}" != *"rebased non-agentically"* ]]
}
