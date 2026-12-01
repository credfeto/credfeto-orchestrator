#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them

# Tests the registry gate (#1965): while GitHub Packages has a serious incident, oneshot skips pull
# requests in container repositories of the GITHUB_REGISTRY_OWNERS owners. GITHUB_STATUS_URL points
# at a fixture file (file://), so curl never reaches githubstatus.com.

load test_helper
load oneshot_helper

# Writes a githubstatus.com status-summary body to a fixture file and points GITHUB_STATUS_URL
# at it.
use_status_fixture() {
    printf '%s' "$1" > "${TEST_TMP}/github-status.json"
    GITHUB_STATUS_URL="file://${TEST_TMP}/github-status.json"
}

# A status summary with one unresolved incident named $1 on the single component $2, with impact
# $3 (default major) and the component's live status $4 (default major_outage).
incident_json() {
    printf '{"components":[{"name":"%s","status":"%s"},{"name":"Git Operations","status":"operational"}],"incidents":[{"name":"%s","status":"investigating","impact":"%s","created_at":"2026-12-01T10:00:00Z","components":[{"name":"%s"}]}]}' \
        "$2" "${4:-major_outage}" "$1" "${3:-major}" "$2"
}

# Makes a git repository at $1 and stages each further argument as an empty file in it.
make_clone() {
    local clone="$1" file
    shift
    mkdir -p "${clone}"
    git -C "${clone}" init -q
    for file in "$@"; do
        mkdir -p "$(dirname "${clone}/${file}")"
        : > "${clone}/${file}"
        git -C "${clone}" add -- "${file}"
    done
}

# main() with one open item of type $1 (id 5) in org/repo, whose work clone is REPO_WORK_DIR.
# The agent launch is logged to ${TEST_TMP}/calls.
setup_registry_main() {
    local item_type="$1"
    setup_main_mocks
    GITHUB_REGISTRY_OWNERS=("org")
    CALLS="${TEST_TMP}/calls"
    : > "${CALLS}"
    _GH_ME="testuser"
    if [ "${item_type}" = "PullRequest" ]; then
        fetch_all_priorities() {
            printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
        }
    else
        fetch_all_priorities() {
            printf '%s\n' '[{"id":5,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
        }
    fi
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"feat/5-thing","comments":[],"reviews":[],"statusCheckRollup":[],"files":[{"path":"a.cs"}],"isCrossRepository":false,"assignees":[]}\n'; }
    fingerprint_pr_json() { printf 'fp-new\n'; }
    load_pr_fingerprint() { printf 'fp-old\n'; }
    pr_json_has_blocked_label() { return 1; }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    invoke_claude() {
        printf 'invoke_claude %s %s\n' "$2" "$3" >> "${CALLS}"
        return 0
    }
}

# --- repo_is_container_repository --------------------------------------------

@test "repo_is_container_repository finds a Dockerfile or Containerfile at the root or at any depth" {
    local file
    for file in Dockerfile Dockerfile.dev Containerfile src/app/Dockerfile containers/base/x/Containerfile.arm64; do
        CONTAINER_REPOSITORY_CACHE=()
        rm -rf "${TEST_TMP}/clone"
        make_clone "${TEST_TMP}/clone" README.md "${file}"
        if ! repo_is_container_repository org/repo "${TEST_TMP}/clone"; then
            printf '%s was not detected\n' "${file}" >&2
            return 1
        fi
    done
}

@test "repo_is_container_repository is false for a clone that tracks no Dockerfile or Containerfile" {
    make_clone "${TEST_TMP}/clone" README.md src/docker-compose.yml docs/building-a-Dockerfile.md
    : > "${TEST_TMP}/clone/Dockerfile"
    run repo_is_container_repository org/repo "${TEST_TMP}/clone"
    [ "${status}" -eq 1 ]
}

@test "repo_is_container_repository is false when the repository has no clone yet" {
    run repo_is_container_repository org/repo "${TEST_TMP}/missing/repo"
    [ "${status}" -eq 1 ]
    mkdir -p "${TEST_TMP}/empty/repo"
    run repo_is_container_repository org/other "${TEST_TMP}/empty/repo"
    [ "${status}" -eq 1 ]
}

@test "repo_is_container_repository caches its answer per repository for the tick" {
    make_clone "${TEST_TMP}/clone" Dockerfile
    repo_is_container_repository org/repo "${TEST_TMP}/clone"
    rm -rf "${TEST_TMP}/clone"
    repo_is_container_repository org/repo "${TEST_TMP}/clone"
    run repo_is_container_repository org/other "${TEST_TMP}/clone"
    [ "${status}" -eq 1 ]
}

# --- github_packages_incident_open -------------------------------------------

@test "github_packages_incident_open reports a serious Packages incident and its name" {
    use_status_fixture "$(incident_json "Packages unavailable" Packages)"
    github_packages_incident_open
    [ "${GITHUB_PACKAGES_INCIDENT_NAME}" = "Packages unavailable" ]
}

@test "github_packages_incident_open applies the pause rule: a minor incident with Packages in partial outage counts" {
    use_status_fixture "$(incident_json "Registry errors" Packages minor partial_outage)"
    github_packages_incident_open
    [ "${GITHUB_PACKAGES_INCIDENT_NAME}" = "Registry errors" ]
}

@test "github_packages_incident_open ignores a minor degraded Packages incident, other components and an unreadable status" {
    use_status_fixture "$(incident_json "Registry slow" Packages minor degraded_performance)"
    run github_packages_incident_open
    [ "${status}" -eq 1 ]
    use_status_fixture "$(incident_json "Git down" "Git Operations")"
    run github_packages_incident_open
    [ "${status}" -eq 1 ]
    GITHUB_STATUS_URL="file://${TEST_TMP}/no-such-file.json"
    run github_packages_incident_open
    [ "${status}" -eq 1 ]
}

@test "github_packages_incident_open reads the status once a tick and leaves the health gate's components alone" {
    use_status_fixture "$(incident_json "Packages unavailable" Packages)"
    github_packages_incident_open
    use_status_fixture '{"incidents":[]}'
    github_packages_incident_open
    [ "${GITHUB_HEALTH_COMPONENTS[0]}" = "Git Operations" ]
}

# --- main: the registry gate -------------------------------------------------

@test "main skips a PR in a container repository of a registry owner while a Packages incident is open" {
    setup_registry_main PullRequest
    make_clone "${REPO_WORK_DIR}" Dockerfile
    use_status_fixture "$(incident_json "Packages unavailable" Packages)"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"! GitHub Packages incident open (Packages unavailable) - skipping PR #5 in org/repo (container repository)"* ]]
    [ "$(grep -c 'GitHub Packages incident open' <<< "${output}")" -eq 1 ]
    [[ "${output}" != *"skipping work this tick"* ]]
    [[ "${output}" != *"Found actionable PullRequest #5"* ]]
    [ ! -s "${CALLS}" ]
}

@test "main does not skip an issue in a container repository while a Packages incident is open" {
    setup_registry_main Issue
    make_clone "${REPO_WORK_DIR}" Dockerfile
    use_status_fixture "$(incident_json "Packages unavailable" Packages)"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"GitHub Packages incident open"* ]]
    [[ "${output}" == *"Found actionable Issue #5"* ]]
    grep -qx 'invoke_claude Issue 5' "${CALLS}"
}

@test "main does not skip a PR in a repository with no Dockerfile, or with no clone, while a Packages incident is open" {
    setup_registry_main PullRequest
    make_clone "${REPO_WORK_DIR}" README.md
    use_status_fixture "$(incident_json "Packages unavailable" Packages)"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"GitHub Packages incident open"* ]]
    [[ "${output}" == *"Found actionable PullRequest #5"* ]]
    grep -qx 'invoke_claude PullRequest 5' "${CALLS}"

    rm -rf "${REPO_WORK_DIR}"
    : > "${CALLS}"
    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"GitHub Packages incident open"* ]]
    grep -qx 'invoke_claude PullRequest 5' "${CALLS}"
}

@test "main does not skip a PR for an owner outside GITHUB_REGISTRY_OWNERS while a Packages incident is open" {
    setup_registry_main PullRequest
    GITHUB_REGISTRY_OWNERS=("someone-else")
    make_clone "${REPO_WORK_DIR}" Dockerfile
    use_status_fixture "$(incident_json "Packages unavailable" Packages)"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"GitHub Packages incident open"* ]]
    grep -qx 'invoke_claude PullRequest 5' "${CALLS}"
}

@test "main skips nothing during a minor degraded_performance Packages incident" {
    setup_registry_main PullRequest
    make_clone "${REPO_WORK_DIR}" Dockerfile
    use_status_fixture "$(incident_json "Registry slow" Packages minor degraded_performance)"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"GitHub Packages incident open"* ]]
    grep -qx 'invoke_claude PullRequest 5' "${CALLS}"
}

@test "GITHUB_REGISTRY_OWNERS and GITHUB_REGISTRY_COMPONENTS default to credfeto and Packages" {
    [ "${GITHUB_REGISTRY_OWNERS[*]}" = "credfeto" ]
    [ "${GITHUB_REGISTRY_COMPONENTS[*]}" = "Packages" ]
}

@test "github_packages_incident_open asks the .NET tool about the registry components alone when discovery is switched on" {
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    orchestrator_cmd_supports() { return 0; }
    _discovery_with_orchestrator_cmd() {
        printf '%s\n' "$@" > "${TEST_TMP}/tool-args"
        printf 'Packages down\t2026-12-01T10:00:00Z\n'
    }
    github_packages_incident_open
    [ "${GITHUB_PACKAGES_INCIDENT_NAME}" = "Packages down" ]
    [ "$(grep -c -- '--component' "${TEST_TMP}/tool-args")" -eq 1 ]
    grep -qx -- Packages "${TEST_TMP}/tool-args"
}
