#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them

# Tests ORCHESTRATOR_SKIP_REPOS (#2137): every issue and pull request in a listed repository is
# skipped before any per-item work, and other repositories carry on as before.

load test_helper
load oneshot_helper

# main() with one open item of type $1 (id 5) in repository $2 (default org/repo). The agent
# launch and every per-item GitHub read are logged to ${TEST_TMP}/calls.
setup_skip_main() {
    local item_type="$1" repo="${2:-org/repo}"
    setup_main_mocks
    CALLS="${TEST_TMP}/calls"
    : > "${CALLS}"
    _GH_ME="testuser"
    ITEM_JSON="[{\"id\":5,\"itemType\":\"${item_type}\",\"repository\":\"${repo}\",\"priority\":1,\"status\":\"Open\",\"isOnHold\":false}]"
    fetch_all_priorities() { printf '%s\n' "${ITEM_JSON}"; }
    fetch_pr_json() {
        printf 'fetch_pr_json\n' >> "${CALLS}"
        printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"feat/5-thing","comments":[],"reviews":[],"statusCheckRollup":[],"files":[{"path":"a.cs"}],"isCrossRepository":false,"assignees":[]}\n'
    }
    fingerprint_pr_json() { printf 'fp-new\n'; }
    load_pr_fingerprint() { printf 'fp-old\n'; }
    pr_json_has_blocked_label() { return 1; }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() {
        printf 'fetch_issue_json\n' >> "${CALLS}"
        printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'
    }
    issue_json_has_blocked_label() { return 1; }
    invoke_claude() {
        printf 'invoke_claude %s %s\n' "$2" "$3" >> "${CALLS}"
        return 0
    }
}

@test "ORCHESTRATOR_SKIP_REPOS defaults to empty" {
    [ -z "${ORCHESTRATOR_SKIP_REPOS}" ]
}

@test "main skips an issue in a listed repository before any per-item work" {
    setup_skip_main Issue
    ORCHESTRATOR_SKIP_REPOS="org/repo"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Skipping Issue #5 in org/repo — repository listed in ORCHESTRATOR_SKIP_REPOS"* ]]
    [[ "${output}" != *"Checking Issue #5"* ]]
    [ ! -s "${CALLS}" ]
}

@test "main skips a pull request in a listed repository before any per-item work" {
    setup_skip_main PullRequest
    ORCHESTRATOR_SKIP_REPOS="other/thing, org/repo"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Skipping PullRequest #5 in org/repo — repository listed in ORCHESTRATOR_SKIP_REPOS"* ]]
    [[ "${output}" != *"Checking PullRequest #5"* ]]
    [ ! -s "${CALLS}" ]
}

@test "main still works an item in a repository that is not listed" {
    setup_skip_main Issue
    ORCHESTRATOR_SKIP_REPOS="org/other"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"listed in ORCHESTRATOR_SKIP_REPOS"* ]]
    [[ "${output}" == *"Found actionable Issue #5"* ]]
    grep -qx 'invoke_claude Issue 5' "${CALLS}"
}

@test "main works items as before when ORCHESTRATOR_SKIP_REPOS is unset" {
    setup_skip_main PullRequest
    unset ORCHESTRATOR_SKIP_REPOS
    ORCHESTRATOR_SKIP_REPOS=""

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"listed in ORCHESTRATOR_SKIP_REPOS"* ]]
    [[ "${output}" == *"Found actionable PullRequest #5"* ]]
    grep -qx 'invoke_claude PullRequest 5' "${CALLS}"
}

@test "load_env_config reads ORCHESTRATOR_SKIP_REPOS from .env" {
    mkdir -p "${XDG_CONFIG_HOME}/orchestrator"
    printf 'ORCHESTRATOR_SKIP_REPOS="org/repo, org/other"\n' > "${XDG_CONFIG_HOME}/orchestrator/.env"
    load_env_config
    [ "${ORCHESTRATOR_SKIP_REPOS}" = "org/repo, org/other" ]
}
