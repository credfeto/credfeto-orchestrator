#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them

# Tests the GitHub health gate at the start of a oneshot tick (#1846). GITHUB_STATUS_URL points at a
# fixture file (file://), which the tool stub (test/tool_stub.bash) reads as the tool would, so nothing
# reaches githubstatus.com. The reading and judging itself is the tool's, tested in C#
# (test/fixtures/discovery-parity.json, githubHealth).

load test_helper
load oneshot_helper

# Writes a githubstatus.com status-summary body to a fixture file and points GITHUB_STATUS_URL
# at it.
use_status_fixture() {
    printf '%s' "$1" >"${TEST_TMP}/github-status.json"
    GITHUB_STATUS_URL="file://${TEST_TMP}/github-status.json"
}

# A status summary with one unresolved incident named $1, created at $3, on the single component
# $2, with impact $4 (default major, so the incident is serious) and the component's live status $5
# in the summary's components list (default major_outage when the impact is major or critical,
# degraded_performance otherwise).
incident_json() {
    local impact="${4:-major}" state="${5:-}"
    if [ -z "${state}" ]; then
        state=degraded_performance
        if [ "${impact}" = major ] || [ "${impact}" = critical ]; then
            state=major_outage
        fi
    fi
    printf '{"components":[{"name":"%s","status":"%s"},{"name":"Copilot","status":"operational"}],"incidents":[{"name":"%s","status":"investigating","impact":"%s","created_at":"%s","components":[{"name":"%s"}]}]}' \
        "$2" "${state}" "$1" "${impact}" "$3" "$2"
}

# main() with one open Issue in the feed. Each call that matters to the gate logs to
# ${TEST_TMP}/calls: the priorities fetch, the agent launch and the idle-budget writes.
setup_gate_main() {
    setup_main_mocks
    CALLS="${TEST_TMP}/calls"
    : >"${CALLS}"
    resolve_gh_me() {
        printf 'resolve_gh_me\n' >>"${CALLS}"
        _GH_ME=testuser
        return 0
    }
    priorities_feed_stub() {
        printf 'priorities_feed_stub\n' >>"${CALLS}"
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    invoke_claude() {
        printf 'invoke_claude\n' >>"${CALLS}"
        return 0
    }
    save_pr_invocation_counts() { printf 'save_pr_invocation_counts\n' >>"${CALLS}"; }
    save_issue_invocation_counts() { printf 'save_issue_invocation_counts\n' >>"${CALLS}"; }
    block_pr_for_idle_exhausted_no_progress() { printf 'block_pr_for_idle_exhausted_no_progress\n' >>"${CALLS}"; }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 0; }
}

@test "GITHUB_STATUS_URL defaults to the githubstatus.com status summary" {
    # shellcheck disable=SC2016  # expands in the child shell
    run env -u GITHUB_STATUS_URL BASEDIR="${REPO_ROOT}" bash -c 'source "${BASEDIR}/lib/globals"; printf "%s\n" "${GITHUB_STATUS_URL}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "https://www.githubstatus.com/api/v2/summary.json" ]
}

@test "the test environment points GITHUB_STATUS_URL at a healthy fixture, never the network" {
    [[ "${GITHUB_STATUS_URL}" == file://* ]]
    run github_incident_open
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
}

# --- main: the GitHub health gate ---------------------------------------------

@test "main skips all work and exits 0 while a Git Operations incident is open" {
    setup_gate_main
    use_status_fixture "$(incident_json "Incident with Git Operations" "Git Operations" "2026-11-04T10:15:00Z")"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"GitHub incident open (Incident with Git Operations, since 2026-11-04T10:15:00Z) - skipping work this tick"* ]]
    [ "$(grep -c 'skipping work this tick' <<<"${output}")" -eq 1 ]
    # No priorities fetch, no gh call, no session, and so no idle budget charged.
    [ ! -s "${CALLS}" ]
}

@test "main skips all work while an Issues incident is open" {
    setup_gate_main
    use_status_fixture "$(incident_json "Issues degraded" "Issues" "2026-11-04T10:15:00Z")"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"GitHub incident open (Issues degraded"* ]]
    [ ! -s "${CALLS}" ]
}

@test "main carries on with one warning while a minor incident leaves a used component only degraded" {
    setup_gate_main
    use_status_fixture "$(incident_json "Incident with Pull Requests" "Pull Requests" "2026-11-16T11:59:40Z" minor degraded_performance)"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"skipping work this tick"* ]]
    [[ "${output}" == *"GitHub incident open (Incident with Pull Requests, since 2026-11-16T11:59:40Z, Pull Requests: degraded_performance) - minor, continuing"* ]]
    [ "$(grep -c 'minor, continuing' <<<"${output}")" -eq 1 ]
    grep -qx 'priorities_feed_stub' "${CALLS}"
}

@test "main skips all work while a minor incident has a used component in partial outage" {
    setup_gate_main
    use_status_fixture "$(incident_json "Git slow" "Git Operations" "2026-11-16T11:59:40Z" minor partial_outage)"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"GitHub incident open (Git slow, since 2026-11-16T11:59:40Z) - skipping work this tick"* ]]
    [[ "${output}" != *"minor, continuing"* ]]
    [ ! -s "${CALLS}" ]
}

@test "main carries on when the only open incident is on an unrelated component" {
    setup_gate_main
    use_status_fixture "$(incident_json "Copilot is slow" "Copilot" "2026-11-04T10:15:00Z")"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"skipping work this tick"* ]]
    grep -qx 'priorities_feed_stub' "${CALLS}"
}

@test "main carries on (fails open) when the status endpoint cannot be reached" {
    setup_gate_main
    GITHUB_STATUS_URL="file://${TEST_TMP}/does-not-exist.json"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"skipping work this tick"* ]]
    [[ "${output}" == *"Could not read GitHub status"* ]]
    grep -qx 'priorities_feed_stub' "${CALLS}"
}

@test "main carries on (fails open) when the status endpoint returns invalid JSON" {
    setup_gate_main
    use_status_fixture 'not json'

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"skipping work this tick"* ]]
    grep -qx 'priorities_feed_stub' "${CALLS}"
}

@test "main asks the tool for the gate's decision once a tick (#252, slice 100 of ~110)" {
    setup_gate_main
    use_status_fixture "$(incident_json "Incident with Git Operations" "Git Operations" "2026-11-04T10:15:00Z")"

    run main
    [ "${status}" -eq 0 ]
    [ "$(tool_stub_call_count discovery github-gate)" -eq 1 ]
    [ "$(tool_stub_call_count discovery github-incident)" -eq 0 ]
}

@test "main stops the run when the tool gives the gate no answer (#252, slice 100 of ~110)" {
    setup_gate_main
    tool_stub_answer 1 '' discovery github-gate

    run main
    [ "${status}" -ne 0 ]
    [[ "${output}" == *"Could not check GitHub's status: "*"discovery github-gate gave no answer"* ]]
    [ ! -s "${CALLS}" ]
}

@test "main checks GitHub's status before resolving the login or fetching priorities" {
    setup_gate_main
    github_health_gate() {
        printf 'github_health_gate\n' >>"${CALLS}"
        return 0
    }

    run main
    [ "${status}" -eq 0 ]
    [ "$(head -n 1 "${CALLS}")" = "github_health_gate" ]
    grep -qx 'priorities_feed_stub' "${CALLS}"
}
