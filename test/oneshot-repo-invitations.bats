#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# The owner's repository invitations (#2185): the first step of each tick accepts every pending
# invitation the account holds for a repository of its owner, leaves other owners' alone, warns once
# about an expired one and never stops the tick.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# A gh stand-in for the accept: each call is logged to gh_calls, and an accept fails when accept_fails exists.
# The invitations are read by the tool (github repo-invitations, #252): which ones it lists, filtered to the owner
# and sorted, is tested in src/ (GitHubParityTests, repositoryInvitations).
_invitations_gh_stub() {
    make_stub_multiline gh \
        'printf "%s\n" "$*" >> "${TEST_TMP}/gh_calls"' \
        'case "$*" in' \
        '    "api -X PATCH user/repository_invitations/"*) [ ! -f "${TEST_TMP}/accept_fails" ] || exit 1 ;;' \
        '    *) exit 1 ;;' \
        'esac'
}

# _invitations <line>...: the tool lists the owner's invitations as these <id>TAB<owner/name>TAB<expired> lines.
_invitations() {
    local lines
    printf -v lines '%s\n' "$@"
    tool_stub_answer 0 "${lines}" github repo-invitations --owner credfeto
}

_accepts() {
    if [ -f "${TEST_TMP}/gh_calls" ]; then
        grep -c '^api -X PATCH' "${TEST_TMP}/gh_calls" || true
    else
        printf '0'
    fi
}

setup_invitations() {
    ORCHESTRATOR_STATE_DIR="${TEST_TMP}/state"
    _invitations_gh_stub
}

@test "fetch_owner_repo_invitations asks ORCHESTRATOR_CMD github repo-invitations for the owner and prints its lines (#2185)" {
    setup_invitations
    _invitations $'4\tcredfeto/c\tfalse' $'5\tcredfeto/d\ttrue'
    run fetch_owner_repo_invitations credfeto
    [ "${status}" -eq 0 ]
    [ "${output}" = "$(printf '4\tcredfeto/c\tfalse\n5\tcredfeto/d\ttrue')" ]
    [ "$(tool_stub_calls)" = "github repo-invitations --owner credfeto" ]
    [ ! -f "${TEST_TMP}/gh_calls" ]
}

@test "fetch_owner_repo_invitations fails, with no gh fallback, when the tool cannot read the invitations (#2185)" {
    setup_invitations
    tool_stub_answer 1 "" github repo-invitations
    run fetch_owner_repo_invitations credfeto
    [ "${status}" -ne 0 ]
    [ ! -f "${TEST_TMP}/gh_calls" ]
}

@test "accept_owner_repo_invitations accepts each pending invitation of the owner and logs it (#2185)" {
    setup_invitations
    _invitations $'7\tcredfeto/a\tfalse' $'8\tcredfeto/b\tfalse'
    run accept_owner_repo_invitations credfeto
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Accepted the invitation to credfeto/a"* ]]
    [[ "${output}" == *"Accepted the invitation to credfeto/b"* ]]
    grep -qx 'api -X PATCH user/repository_invitations/7' "${TEST_TMP}/gh_calls"
    grep -qx 'api -X PATCH user/repository_invitations/8' "${TEST_TMP}/gh_calls"
}

@test "accept_owner_repo_invitations warns once about an expired invitation and never accepts or declines it (#2185)" {
    setup_invitations
    _invitations $'3\tcredfeto/old\ttrue'
    run accept_owner_repo_invitations credfeto
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"The invitation to credfeto/old has expired"* ]]
    run accept_owner_repo_invitations credfeto
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"has expired"* ]]
    [ "$(_accepts)" -eq 0 ]
    [ ! -f "${TEST_TMP}/gh_calls" ]
}

@test "accept_owner_repo_invitations warns and carries on when the invitations cannot be read (#2185)" {
    setup_invitations
    tool_stub_answer 1 "" github repo-invitations
    run accept_owner_repo_invitations credfeto
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Could not read the repository invitations for credfeto"* ]]
    [ "$(_accepts)" -eq 0 ]
}

@test "accept_owner_repo_invitations warns and carries on when an accept fails (#2185)" {
    setup_invitations
    _invitations $'7\tcredfeto/a\tfalse'
    touch "${TEST_TMP}/accept_fails"
    run accept_owner_repo_invitations credfeto
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Could not accept the invitation to credfeto/a"* ]]
}

@test "accept_owner_repo_invitations skips a line that is not an id and an owner/name repository (#2185)" {
    setup_invitations
    fetch_owner_repo_invitations() { printf 'x\tcredfeto/a\tfalse\n7\tcredfeto/a;rm\tfalse\n'; }
    run accept_owner_repo_invitations credfeto
    [ "${status}" -eq 0 ]
    [ "$(_accepts)" -eq 0 ]
}

@test "accept_owner_repo_invitations does nothing without an owner (#2185)" {
    setup_invitations
    run accept_owner_repo_invitations ""
    [ "${status}" -eq 0 ]
    [ ! -f "${TEST_TMP}/gh_calls" ]
    [ -z "$(tool_stub_calls)" ]
}

@test "main accepts the owner's invitations after the GitHub health gate and before the priorities fetch (#2185)" {
    local body
    body=$(declare -f main)
    [[ "${body}" == *"github_incident_open"*"accept_owner_repo_invitations \"\${owner_filter}\""*"fetch_all_priorities"* ]]
}
