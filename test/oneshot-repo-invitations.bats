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

# A gh stand-in: the invitations listing prints invitations.json (a missing file fails it), and an
# accept is logged to gh_calls and fails when accept_fails exists.
_invitations_gh_stub() {
    make_stub_multiline gh \
        'printf "%s\n" "$*" >> "${TEST_TMP}/gh_calls"' \
        'case "$*" in' \
        '    "api --paginate user/repository_invitations?per_page=100") [ -f "${TEST_TMP}/invitations.json" ] || exit 1; cat "${TEST_TMP}/invitations.json" ;;' \
        '    "api -X PATCH user/repository_invitations/"*) [ ! -f "${TEST_TMP}/accept_fails" ] || exit 1 ;;' \
        '    *) exit 1 ;;' \
        'esac'
}

# Prints one invitation as GitHub lists it: id, repository (owner/name) and expired flag.
_invitation() {
    printf '{"id":%s,"repository":{"full_name":"%s","owner":{"login":"%s"}},"inviter":{"login":"owner"},"permissions":"write","created_at":"2026-12-01T17:40:22Z","expired":%s}' \
        "$1" "$2" "${2%%/*}" "$3"
}

_accepts() {
    if [ -f "${TEST_TMP}/gh_calls" ]; then
        grep -c '^api -X PATCH' "${TEST_TMP}/gh_calls" || true
    else
        printf '0'
    fi
}

setup_invitations() {
    unset ORCHESTRATOR_DOTNET_GITHUB
    ORCHESTRATOR_STATE_DIR="${TEST_TMP}/state"
    _invitations_gh_stub
}

@test "fetch_owner_repo_invitations prints the owner's invitations sorted by repository, every page read (#2185)" {
    setup_invitations
    printf '[%s,%s]\n[%s]\n' "$(_invitation 2 credfeto/zeta false)" "$(_invitation 9 other/x false)" \
        "$(_invitation 1 credfeto/alpha true)" > "${TEST_TMP}/invitations.json"
    run fetch_owner_repo_invitations credfeto
    [ "${status}" -eq 0 ]
    [ "${output}" = "$(printf '1\tcredfeto/alpha\ttrue\n2\tcredfeto/zeta\tfalse')" ]
}

@test "fetch_owner_repo_invitations compares the owner without regard to case (#2185)" {
    setup_invitations
    printf '[%s]\n' "$(_invitation 5 CredFeto/x false)" > "${TEST_TMP}/invitations.json"
    run fetch_owner_repo_invitations credfeto
    [ "${status}" -eq 0 ]
    [ "${output}" = "$(printf '5\tCredFeto/x\tfalse')" ]
}

@test "fetch_owner_repo_invitations fails when the invitations cannot be read (#2185)" {
    setup_invitations
    run fetch_owner_repo_invitations credfeto
    [ "${status}" -ne 0 ]
}

@test "accept_owner_repo_invitations accepts each pending invitation of the owner and logs it (#2185)" {
    setup_invitations
    printf '[%s,%s]\n' "$(_invitation 7 credfeto/a false)" "$(_invitation 8 credfeto/b false)" > "${TEST_TMP}/invitations.json"
    run accept_owner_repo_invitations credfeto
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Accepted the invitation to credfeto/a"* ]]
    [[ "${output}" == *"Accepted the invitation to credfeto/b"* ]]
    grep -qx 'api -X PATCH user/repository_invitations/7' "${TEST_TMP}/gh_calls"
    grep -qx 'api -X PATCH user/repository_invitations/8' "${TEST_TMP}/gh_calls"
}

@test "accept_owner_repo_invitations leaves another owner's invitations alone (#2185)" {
    setup_invitations
    printf '[%s]\n' "$(_invitation 9 funfair-tech/x false)" > "${TEST_TMP}/invitations.json"
    run accept_owner_repo_invitations credfeto
    [ "${status}" -eq 0 ]
    [ "$(_accepts)" -eq 0 ]
}

@test "accept_owner_repo_invitations warns once about an expired invitation and never accepts or declines it (#2185)" {
    setup_invitations
    printf '[%s]\n' "$(_invitation 3 credfeto/old true)" > "${TEST_TMP}/invitations.json"
    run accept_owner_repo_invitations credfeto
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"The invitation to credfeto/old has expired"* ]]
    run accept_owner_repo_invitations credfeto
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"has expired"* ]]
    [ "$(_accepts)" -eq 0 ]
    [[ "$(cat "${TEST_TMP}/gh_calls")" != *DELETE* ]]
}

@test "accept_owner_repo_invitations warns and carries on when the invitations cannot be read (#2185)" {
    setup_invitations
    run accept_owner_repo_invitations credfeto
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Could not read the repository invitations for credfeto"* ]]
    [ "$(_accepts)" -eq 0 ]
}

@test "accept_owner_repo_invitations warns and carries on when an accept fails (#2185)" {
    setup_invitations
    printf '[%s]\n' "$(_invitation 7 credfeto/a false)" > "${TEST_TMP}/invitations.json"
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
}

@test "fetch_owner_repo_invitations asks ORCHESTRATOR_CMD github repo-invitations when switched on (#2185)" {
    setup_invitations
    ORCHESTRATOR_DOTNET_GITHUB=1
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        'printf "4\tcredfeto/c\tfalse\n"'
    ORCHESTRATOR_CMD=fake-orchestrator
    run fetch_owner_repo_invitations credfeto
    [ "${status}" -eq 0 ]
    [ "${output}" = "$(printf '4\tcredfeto/c\tfalse')" ]
    [ "$(cat "${TEST_TMP}/cmd_calls")" = "github repo-invitations --owner credfeto" ]
    [ ! -f "${TEST_TMP}/gh_calls" ]
}

@test "fetch_owner_repo_invitations reads them with gh when the tool fails (#2185)" {
    setup_invitations
    ORCHESTRATOR_DOTNET_GITHUB=1
    make_stub fake-orchestrator 'exit 1'
    ORCHESTRATOR_CMD=fake-orchestrator
    printf '[%s]\n' "$(_invitation 6 credfeto/d false)" > "${TEST_TMP}/invitations.json"
    run fetch_owner_repo_invitations credfeto
    [ "${status}" -eq 0 ]
    [ "${output}" = "$(printf '6\tcredfeto/d\tfalse')" ]
}

@test "main accepts the owner's invitations after the GitHub health gate and before the priorities fetch (#2185)" {
    local body
    body=$(declare -f main)
    [[ "${body}" == *"github_incident_open"*"accept_owner_repo_invitations \"\${owner_filter}\""*"fetch_all_priorities"* ]]
}
