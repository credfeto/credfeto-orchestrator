#!/usr/bin/env bats

# The ten workflow states that the Workflow board's built-in Status field carries (#1519) are
# written in lib/project-status (the definition create-project uses).

bats_require_minimum_version 1.5.0

load test_helper

setup() {
    setup_isolated_env
    # shellcheck source=/dev/null
    source "${REPO_ROOT}/lib/core"
    # shellcheck source=/dev/null
    source "${REPO_ROOT}/lib/project-status"
}

teardown() {
    cleanup_stubs
}

@test "there are ten workflow states" {
    [ "$(project_status_names | wc -l)" -eq 10 ]
}
