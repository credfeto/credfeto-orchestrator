#!/usr/bin/env bats

# The ten workflow states that the Workflow board's built-in Status field carries (#1519) are
# written in lib/project-status (the definition create-project uses) and in WORKFLOW_STATES in
# cfwf, which is copied alone into a container image and cannot source lib/. These tests stop the
# two drifting apart, and cfwf's plan-approval patterns drifting from the tool's.

bats_require_minimum_version 1.5.0

load test_helper

CFWF="${REPO_ROOT}/containers/base/development-full/scripts/cfwf"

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

# cfwf's list, one per line, run in a subshell so sourcing cfwf cannot replace this shell's own
# functions.
cfwf_states() {
    (
        # shellcheck source=/dev/null
        source "${CFWF}"
        printf '%s\n' "${WORKFLOW_STATES[@]}"
    )
}

@test "there are ten workflow states" {
    [ "$(project_status_names | wc -l)" -eq 10 ]
}

@test "cfwf lists the same workflow states as lib/project-status, in the same order (#1519)" {
    [ "$(cfwf_states)" = "$(project_status_names)" ]
}

# cfwf's plan-approval patterns (issue plan-status --approval, #1772) are also the tool's
# (PlanApprovalRule), which PredicateParityTests checks against test/fixtures/predicates-parity.json.
@test "cfwf's plan-approval patterns are the tool's, as test/fixtures/predicates-parity.json records them (#1772)" {
    local name cfwf_value fixture_value
    for name in LOOSE_PLAN_HEADING_PATTERN APPROVAL_LINE_KEYWORD_PATTERN APPROVAL_NEGATION_PATTERN APPROVER_ASSOCIATIONS; do
        cfwf_value=$(
            # shellcheck source=/dev/null
            source "${CFWF}"
            printf '%s' "${!name}"
        )
        fixture_value=$(jq -r --arg name "${name}" '.patterns[$name]' "${REPO_ROOT}/test/fixtures/predicates-parity.json")
        [ -n "${cfwf_value}" ] && [ "${cfwf_value}" = "${fixture_value}" ] || { echo "${name} differs" >&2; return 1; }
    done
}
