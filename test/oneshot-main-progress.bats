#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# --- main: progress accounting, required checks and the idle gate end to end -----------------------

# PR #5's state as fetch_pr_json returns it for these tests: an open, unblocked draft on feat/test at
# head abc, with the given top-level comments and statusCheckRollup (both default to empty).
draft_pr5_json() {
    printf '{"state":"OPEN","isDraft":true,"labels":[],"headRefOid":"abc","headRefName":"feat/test","comments":%s,"reviews":[],"statusCheckRollup":%s,"mergeStateStatus":"CLEAN"}\n' "${1:-[]}" "${2:-[]}"
}

# A direct-PR draft (PR #5, draft_pr5_json) whose fingerprint is unchanged and whose idle budget
# allows another try; a session logs to claude_log.
setup_unchanged_direct_draft_pr() {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    get_trusted_logins() { printf '["credfeto","testuser"]\n'; }
    tool_stub_pr_json "$(draft_pr5_json)"
    tool_stub_pr_rest is_draft true
    tool_stub_pr_rest fp fp-same
    tool_stub_pr_rest saved_fp fp-same
    tool_stub_pr_rest idle_advance 1
    tool_stub_pr_rest counters set
    tool_stub_pr_rest total 2
    tool_stub_pr_rest idle 2
    write_invocation_counts PullRequest 5 2 2
    tool_stub_session_log "${TEST_TMP}/claude_log" 'called\n'
}

@test "main runs the daily digest rollover for its owner even when there is no work" {
    setup_main_mocks
    priorities_feed_stub() { printf '[]\n'; }
    local rollover_log="${TEST_TMP}/rollover.log"
    run_daily_digest_rollover() { printf 'owner=%s\n' "$1" >> "${rollover_log}"; }

    run main --owner org
    [ "${status}" -eq 0 ]
    [ "$(cat "${rollover_log}")" = "owner=org" ]
}
