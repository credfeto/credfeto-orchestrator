#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# --- required checks that never report on a branch older than its base's workflows (#2313) ---------------------
# A pull_request run uses the branch's own workflow files, so a required check the base renamed or split never
# reports on a branch made before the change. pr_stale_workflow_route (lib/github-status) has such a branch rebased
# as BEHIND, or asks Dependabot to rebase or recreate its own, with no idle budget charged and no Blocked. The
# counts it reads (checks stale-workflow) are tested in C#; these tests give the tool stub's answer.

# stale_pr_json [head] [branch] [merge state] [labels JSON] [cross-repository]
stale_pr_json() {
    printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":%s,"headRefOid":"%s","headRefName":"%s","baseRefName":"main","comments":[],"reviews":[],"statusCheckRollup":[{"name":"lint-code","status":"COMPLETED","conclusion":"SUCCESS"}],"mergeable":"MERGEABLE","mergeStateStatus":"%s","isCrossRepository":%s}\n' \
        "${4:-[]}" "${1:-abc}" "${2:-feat/old}" "${3:-BLOCKED}" "${5:-false}"
}

# Succeeds when no gh call logged in GH_CALL_LOG matches the pattern (none at all when nothing was logged).
no_gh_call_matching() {
    [ ! -f "${GH_CALL_LOG}" ] || [ "$(grep -c -e "$1" "${GH_CALL_LOG}")" -eq 0 ]
}

# Mocks main() for one direct PR #5 in org/repo whose JSON is stale_pr_json's with the given arguments, logging gh
# calls, rebases, compares and sessions under TEST_TMP. The fingerprint is unchanged and the idle budget is spent.
setup_stale_pr_main() {
    setup_main_mocks
    STALE_PR_ARGS=("$@")
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json() { stale_pr_json "${STALE_PR_ARGS[@]+"${STALE_PR_ARGS[@]}"}"; }
    fingerprint_pr_json() { printf 'fp-same\n'; }
    load_pr_fingerprint() { printf 'fp-same\n'; }
    pr_branch_behind_base() {
        printf 'compared\n' >> "${TEST_TMP}/compare_log"
        return 0
    }
    try_nonagentic_rebase() {
        printf 'rebased %s\n' "$1" >> "${TEST_TMP}/rebase_log"
        return 0
    }
    invoke_claude() {
        printf 'called\n' >> "${TEST_TMP}/claude_log"
        printf '12345678-1234-1234-1234-123456789abc\n'
    }
    save_pr_invocation_counts 5 7 "${MAX_PR_IDLE_INVOCATIONS}"
    export GH_CALL_LOG="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "${GH_CALL_LOG}"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
}

@test "main rebases a stale branch as BEHIND instead of blocking it for its spent idle budget (#2313)" {
    tool_stub_answer 0 "33 16 0" checks stale-workflow
    setup_stale_pr_main

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo: required checks never reported on a branch behind its base (its workflows predate the base's) — treating as BEHIND"* ]]
    [[ "${output}" == *"rebased non-agentically — idle budget reset"* ]]
    [[ "${output}" != *"idle budget exhausted"* ]]
    [ "$(cat "${TEST_TMP}/rebase_log")" = "rebased feat/old" ]
    [ ! -f "${TEST_TMP}/claude_log" ]
    [ "$(tool_stub_calls | grep -c '^checks stale-workflow --repo org/repo --pr 5$')" -eq 1 ]
    no_gh_call_matching 'Blocked'
    load_pr_invocation_counts 5
    [ "${PR_INVOCATION_IDLE}" -eq 0 ]
    [ "${PR_INVOCATION_TOTAL}" -eq 7 ]
}

@test "main rebases a stale branch while its required checks are pending instead of deferring it (#2313)" {
    tool_stub_answer 0 "" predicate pr-has-pending-ci-checks
    tool_stub_answer 0 "2 5 0" checks stale-workflow
    setup_stale_pr_main
    save_pr_head_oid 5 abc "$(($(date +%s) - 120))"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"treating as BEHIND"* ]]
    [[ "${output}" != *"CI checks pending — deferring"* ]]
    [ "$(cat "${TEST_TMP}/rebase_log")" = "rebased feat/old" ]
    [ ! -f "$(pr_head_oid_file_path 5)" ]
}

@test "main resets a stale branch's idle budget once per head commit, so a rebase that keeps conflicting still blocks (#2313)" {
    tool_stub_answer 0 "33 16 0" checks stale-workflow
    setup_stale_pr_main
    try_nonagentic_rebase() {
        printf 'conflict\n' >> "${TEST_TMP}/rebase_log"
        return 1
    }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"treating as BEHIND"* ]]
    [[ "${output}" == *"re-running"* ]]
    [ -f "${TEST_TMP}/claude_log" ]

    save_pr_invocation_counts 5 12 "${MAX_PR_IDLE_INVOCATIONS}"
    rm -f "${TEST_TMP}/claude_log"
    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"idle budget exhausted while unchanged and BEHIND — blocking"* ]]
    [ ! -f "${TEST_TMP}/claude_log" ]
    [ "$(tool_stub_calls | grep -c '^checks stale-workflow ')" -eq 1 ]
    grep -q 'pr comment 5 --repo org/repo --body This PR.s branch is behind its base' "${GH_CALL_LOG}"
}

@test "main asks Dependabot to rebase a stale branch holding only its commits, once per head, and leaves it uncharged (#2313)" {
    tool_stub_answer 0 "33 16 0" checks stale-workflow
    setup_stale_pr_main abc dependabot/nuget/src/multi-1234
    fetch_pr_commit_authors_json() { printf '{"commits":[{"authors":[{"login":"dependabot[bot]","email":"x"}]}]}'; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"asked Dependabot to rebase it"* ]]
    [ "$(grep -c '^pr comment 5 --repo org/repo --body @dependabot rebase$' "${GH_CALL_LOG}")" -eq 1 ]
    [ ! -f "${TEST_TMP}/rebase_log" ]
    [ ! -f "${TEST_TMP}/claude_log" ]
    no_gh_call_matching 'Blocked'

    run main
    [ "${status}" -eq 0 ]
    [ "$(grep -c '@dependabot' "${GH_CALL_LOG}")" -eq 1 ]
    [ "$(tool_stub_calls | grep -c '^checks stale-workflow ')" -eq 1 ]
    [ ! -f "${TEST_TMP}/claude_log" ]
    load_pr_invocation_counts 5
    [ "${PR_INVOCATION_IDLE}" -eq "${MAX_PR_IDLE_INVOCATIONS}" ]
}

@test "main asks Dependabot to recreate a stale branch that carries another author's commit (#2313)" {
    tool_stub_answer 0 "33 16 0" checks stale-workflow
    setup_stale_pr_main abc dependabot/npm_and_yarn/x-1.2.3
    fetch_pr_commit_authors_json() {
        printf '{"commits":[{"authors":[{"login":"dependabot[bot]","email":"x"}]},{"authors":[{"login":"testuser","email":"y"}]}]}'
    }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"asked Dependabot to recreate it"* ]]
    grep -q '^pr comment 5 --repo org/repo --body @dependabot recreate$' "${GH_CALL_LOG}"
    [ ! -f "${TEST_TMP}/rebase_log" ]
}

@test "main leaves a PR whose missing required checks are on an up-to-date branch to its usual handling, reading it once an hour (#2313)" {
    tool_stub_answer 0 "33 16 0" checks stale-workflow
    setup_stale_pr_main
    pr_branch_behind_base() {
        printf 'compared\n' >> "${TEST_TMP}/compare_log"
        return 1
    }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"treating as BEHIND"* ]]
    [[ "${output}" == *"idle budget exhausted with no known blocking reason — blocking"* ]]
    [ ! -f "${TEST_TMP}/rebase_log" ]
    [ "$(cut -d' ' -f3 "$(pr_stale_workflow_file_path 5)")" = fresh ]

    run main
    [ "$(tool_stub_calls | grep -c '^checks stale-workflow ')" -eq 1 ]
    [ "$(wc -l < "${TEST_TMP}/compare_log")" -eq 1 ]
}

@test "main does not treat a branch as stale while a check run is still running or when nothing is missing (#2313)" {
    local answer
    for answer in "33 16 2" "0 49 0" "33 0 0"; do
        tool_stub_answer 0 "${answer}" checks stale-workflow
        setup_stale_pr_main
        rm -f "$(pr_stale_workflow_file_path 5)" "${TEST_TMP}/compare_log" "${TEST_TMP}/rebase_log"

        run main
        [ "${status}" -eq 0 ]
        [[ "${output}" != *"treating as BEHIND"* ]]
        [ ! -f "${TEST_TMP}/rebase_log" ]
        [ ! -f "${TEST_TMP}/compare_log" ]
    done
}

@test "main carries on as before when the stale-branch read fails, an older tool's usage error included (#2313)" {
    tool_stub_answer 2 "" checks stale-workflow
    setup_stale_pr_main

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to read the required checks of PR #5 in org/repo"* ]]
    [[ "${output}" == *"idle budget exhausted with no known blocking reason — blocking"* ]]
    [ ! -f "${TEST_TMP}/rebase_log" ]
    [ ! -f "$(pr_stale_workflow_file_path 5)" ]
}

@test "main says a fork PR with no required check run is waiting for a maintainer to approve its workflow runs (#2313)" {
    tool_stub_answer 0 "" predicate pr-has-pending-ci-checks
    tool_stub_answer 0 "33 0 0" checks stale-workflow
    setup_stale_pr_main abc feat/old BLOCKED '[]' true
    save_pr_head_oid 5 abc "$(($(date +%s) - 120))"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"CI checks pending (no required check has run on this pull request from a fork and none is running: its workflow runs may be waiting for a maintainer to approve them) — deferring"* ]]
    [ ! -f "${TEST_TMP}/rebase_log" ]
    [ ! -f "${TEST_TMP}/compare_log" ]

    save_pr_head_oid 5 abc "$(($(date +%s) - 7200))"
    CI_CHECK_TIMEOUT_MINUTES=60
    run main
    [ "${status}" -eq 0 ]
    grep -q 'pr comment 5 --repo org/repo --body CI checks have been pending for over 60 minutes: no required check has run on this pull request from a fork' "${GH_CALL_LOG}"
}

@test "main names the maintainer approval instead of no known blocking reason when a fork PR's idle budget runs out (#2313)" {
    tool_stub_answer 0 "33 0 0" checks stale-workflow
    setup_stale_pr_main abc feat/old BLOCKED '[]' true

    run main
    [ "${status}" -eq 0 ]
    grep -q "pr comment 5 --repo org/repo --body This PR's automation idle-invocation budget (${MAX_PR_IDLE_INVOCATIONS}) is exhausted: no required check has run on this pull request from a fork" "${GH_CALL_LOG}"
    no_gh_call_matching 'no known blocking reason'
}

@test "main rebases a stale PR only once: a later head still missing required checks gets the usual handling, the reason naming them (#2313)" {
    tool_stub_answer 0 "3 20 0" checks stale-workflow
    setup_stale_pr_main def
    : > "$(pr_stale_workflow_routed_file_path 5)"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"treating as BEHIND"* ]]
    [ ! -f "${TEST_TMP}/rebase_log" ]
    grep -q "pr comment 5 --repo org/repo --body This PR's automation idle-invocation budget (${MAX_PR_IDLE_INVOCATIONS}) is exhausted: 3 required check(s) have still not reported after the branch was brought up to date with its base once" "${GH_CALL_LOG}"
    [ "$(cut -d' ' -f3 "$(pr_stale_workflow_file_path 5)")" = unresolved ]
}

@test "main clears the rebased-once marker when every required check has reported (#2313)" {
    tool_stub_answer 0 "0 49 0" checks stale-workflow
    setup_stale_pr_main
    : > "$(pr_stale_workflow_routed_file_path 5)"

    run main
    [ "${status}" -eq 0 ]
    [ ! -f "$(pr_stale_workflow_routed_file_path 5)" ]
}

@test "main marks a PR it rebased or asked Dependabot about as routed (#2313)" {
    tool_stub_answer 0 "33 16 0" checks stale-workflow
    setup_stale_pr_main

    run main
    [ "${status}" -eq 0 ]
    [ -f "$(pr_stale_workflow_routed_file_path 5)" ]
}

# --- human gates are left alone ---------------------------------------------------------------------------------

@test "main leaves a Blocked stale PR alone: no read, no rebase, no Dependabot comment, and its label kept (#2313)" {
    tool_stub_answer 0 "33 16 0" checks stale-workflow
    setup_stale_pr_main abc dependabot/nuget/x BLOCKED '[{"name":"Blocked"}]'
    fetch_pr_commit_authors_json() { printf '{"commits":[{"authors":[{"login":"dependabot[bot]","email":"x"}]}]}'; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo is blocked"* ]]
    [ "$(tool_stub_calls | grep -c '^checks stale-workflow ')" -eq 0 ]
    [ ! -f "${TEST_TMP}/rebase_log" ]
    [ ! -f "${TEST_TMP}/claude_log" ]
    no_gh_call_matching '@dependabot'
    no_gh_call_matching 'remove-label'
}

@test "main leaves the Blocked stale PR of an Issue awaiting plan approval alone on the pivot path (#2313)" {
    tool_stub_answer 0 "33 16 0" checks stale-workflow
    setup_stale_pr_main abc feat/10-thing BLOCKED '[{"name":"Blocked"}]'
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '5\n'; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }

    run main
    [ "${status}" -eq 0 ]
    [ "$(tool_stub_calls | grep -c '^checks stale-workflow ')" -eq 0 ]
    [ ! -f "${TEST_TMP}/rebase_log" ]
    [ ! -f "${TEST_TMP}/claude_log" ]
    no_gh_call_matching '@dependabot'
    no_gh_call_matching 'remove-label'
}

@test "main rebases the stale un-blocked PR of an Issue on the pivot path (#2313)" {
    tool_stub_answer 0 "33 16 0" checks stale-workflow
    setup_stale_pr_main abc feat/10-thing
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '5\n'; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    load_issue_fingerprint() { printf 'issue-fp\n'; }
    fingerprint_issue_json() { printf 'issue-fp\n'; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo: required checks never reported on a branch behind its base"* ]]
    [ "$(cat "${TEST_TMP}/rebase_log")" = "rebased feat/10-thing" ]
    [ ! -f "${TEST_TMP}/claude_log" ]
}
