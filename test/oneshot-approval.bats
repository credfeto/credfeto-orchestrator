#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# --- plan-awaiting-human-approval detection (#1286) -------------------------

@test "the plan-approval patterns in lib/globals are identical to cfwf's, which issue plan-status --approval applies (#1772)" {
    local name cfwf_line lib_line cfwf="${BATS_TEST_DIRNAME}/../containers/base/development-full/scripts/cfwf"
    for name in LOOSE_PLAN_HEADING_PATTERN APPROVAL_LINE_KEYWORD_PATTERN APPROVAL_NEGATION_PATTERN APPROVER_ASSOCIATIONS; do
        cfwf_line=$(grep -E "^readonly ${name}=" "${cfwf}")
        lib_line=$(grep -E "^${name}=" "${BATS_TEST_DIRNAME}/../lib/globals")
        [ -n "${cfwf_line}" ] && [ "${cfwf_line#readonly }" = "${lib_line}" ] || { echo "${name} differs" >&2; return 1; }
    done
}
