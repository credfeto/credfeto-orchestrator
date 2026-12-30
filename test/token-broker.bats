#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2154  # stderr is set by run --separate-stderr

bats_require_minimum_version 1.5.0

load test_helper

MCP_DIR="${REPO_ROOT}/containers/base/development-full/claude-mcp"
BROKER="${REPO_ROOT}/containers/base/development-full/token-broker/token-broker"

setup() {
    setup_isolated_env
    # A Unix socket path is limited to 108 bytes, so the broker's directory sits directly in the
    # temporary directory rather than under the much longer bats test directory.
    BROKER_DIR="$(mktemp -d "${TMPDIR:-/tmp}/tb.XXXXXX")"
    export BROKER_DIR
    export TOKEN_BROKER_SOCKET="${BROKER_DIR}/run/socket"
    mkdir -p "${BROKER_DIR}/secrets"
    printf 'gh_secret_token\n' > "${BROKER_DIR}/secrets/gh-token"
    printf 'kb_secret_token' > "${BROKER_DIR}/secrets/kb-mcp-token"
}

teardown() {
    stop_broker
    rm -rf "${BROKER_DIR}"
    cleanup_stubs
}

# Starts the broker in the background with the test settings, then any NAME=value overrides, and
# waits for its socket.
start_broker() {
    env TOKEN_BROKER_SOCKET="${TOKEN_BROKER_SOCKET}" \
        TOKEN_BROKER_SECRETS_DIR="${BROKER_DIR}/secrets" \
        TOKEN_BROKER_CLAUDE_PID="$$" \
        TOKEN_BROKER_PEER_UID="$(id -u)" \
        TOKEN_BROKER_PEER_GID="$(id -g)" \
        TOKEN_BROKER_HELPER_DIR="${MCP_DIR}" \
        GH_HOST=github-api.example.com \
        "$@" "${BROKER}" serve </dev/null >"${BROKER_DIR}/broker.log" 2>&1 3>&- &
    BROKER_PID=$!
    local attempt
    for attempt in $(seq 50); do
        [ -S "${TOKEN_BROKER_SOCKET}" ] && return 0
        sleep 0.1
    done
    cat "${BROKER_DIR}/broker.log" >&2
    echo "broker never created its socket after ${attempt} attempts" >&2
    return 1
}

stop_broker() {
    [ -n "${BROKER_PID:-}" ] || return 0
    kill "${BROKER_PID}" 2>/dev/null || true
    wait "${BROKER_PID}" 2>/dev/null || true
    BROKER_PID=""
}

# Runs a headers helper as Claude Code would, with the broker socket and client from this test.
run_helper() {
    run --separate-stderr env -i "PATH=/usr/bin:/bin" "TOKEN_BROKER_SOCKET=${TOKEN_BROKER_SOCKET}" \
        "TOKEN_BROKER_BIN=${BROKER}" "$@"
}

@test "the cfwf helper gets the GitHub token from the broker's secret file" {
    start_broker GH_ENTERPRISE_TOKEN=gh_from_env
    run_helper "${MCP_DIR}/cfwf-mcp-headers"
    [ "${status}" -eq 0 ]
    [ "${output}" = '{"Authorization":"Bearer gh_secret_token"}' ]
}

@test "the kb helper gets the kb token from the broker's secret file" {
    start_broker KB_MCP_TOKEN=kb_from_env
    run_helper "${MCP_DIR}/kb-mcp-headers"
    [ "${status}" -eq 0 ]
    [ "${output}" = '{"Authorization":"Bearer kb_secret_token"}' ]
}

@test "with no secret files the broker falls back to the tokens it inherited" {
    rm "${BROKER_DIR}/secrets/gh-token" "${BROKER_DIR}/secrets/kb-mcp-token"
    start_broker GH_ENTERPRISE_TOKEN=gh_from_env KB_MCP_TOKEN=kb_from_env
    run_helper "${MCP_DIR}/cfwf-mcp-headers"
    [ "${output}" = '{"Authorization":"Bearer gh_from_env"}' ]
    run_helper "${MCP_DIR}/kb-mcp-headers"
    [ "${output}" = '{"Authorization":"Bearer kb_from_env"}' ]
}

@test "a missing kb token refuses kb headers but still serves cfwf" {
    rm "${BROKER_DIR}/secrets/kb-mcp-token"
    start_broker
    run_helper "${MCP_DIR}/kb-mcp-headers"
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [[ "${stderr}" == *'no kb token'* ]]
    run_helper "${MCP_DIR}/cfwf-mcp-headers"
    [ "${status}" -eq 0 ]
}

@test "a header request that does not come from the helper is refused" {
    start_broker
    run --separate-stderr "${BROKER}" header cfwf
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [[ "${stderr}" == *'not the cfwf headersHelper'* ]]
    [ "$(grep -c 'gh_secret_token' "${BROKER_DIR}/broker.log")" -eq 0 ]
}

@test "a copy of the helper outside the helper directory is refused" {
    start_broker
    cp "${MCP_DIR}/cfwf-mcp-headers" "${TEST_TMP}/cfwf-mcp-headers"
    run_helper "${TEST_TMP}/cfwf-mcp-headers"
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
}

@test "a parent that is the kb helper cannot ask for the cfwf token" {
    start_broker
    sed 's/header kb/header cfwf/' "${MCP_DIR}/kb-mcp-headers" > "${TEST_TMP}/kb-asks-cfwf"
    run_helper /bin/bash -c "exec -a '${MCP_DIR}/kb-mcp-headers' /bin/bash '${TEST_TMP}/kb-asks-cfwf'"
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [[ "${stderr}" == *'not the cfwf headersHelper'* ]]
}

@test "the helper run in a session of its own (as a Bash tool command is) is refused" {
    start_broker
    run_helper setsid -w "${MCP_DIR}/cfwf-mcp-headers"
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [[ "${stderr}" == *"not in Claude Code's session"* ]]
}

@test "requests from a user other than the agent are refused" {
    start_broker TOKEN_BROKER_PEER_UID=99999
    run_helper "${MCP_DIR}/cfwf-mcp-headers"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *'only answered for the agent'* ]]
}

@test "an unknown MCP server is refused" {
    start_broker
    run --separate-stderr "${BROKER}" header other
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *'unknown MCP server'* ]]
}

@test "a token that is not a bearer token is refused" {
    printf 'bad token\n' > "${BROKER_DIR}/secrets/gh-token"
    start_broker
    run_helper "${MCP_DIR}/cfwf-mcp-headers"
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [[ "${stderr}" != *'bad token'* ]]
}

@test "serve without TOKEN_BROKER_CLAUDE_PID fails" {
    run --separate-stderr env -u TOKEN_BROKER_CLAUDE_PID "${BROKER}" serve
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *'TOKEN_BROKER_CLAUDE_PID'* ]]
}

@test "an unknown subcommand prints usage" {
    run --separate-stderr "${BROKER}" other
    [ "${status}" -eq 2 ]
    [[ "${stderr}" == *'usage:'* ]]
}

@test "a gh request is refused as an unknown request" {
    start_broker
    run --separate-stderr "${BROKER}" gh pr list
    [ "${status}" -eq 2 ]
    [[ "${stderr}" == *'usage: token-broker serve | header <server>'* ]]
}

@test "the broker's socket is open to every user and its directory is not writable by them" {
    start_broker
    [ "$(stat -c '%a' "${TOKEN_BROKER_SOCKET}")" = '666' ]
    [ "$(stat -c '%a' "${BROKER_DIR}/run")" = '755' ]
    [ ! -e "${BROKER_DIR}/run/gh-state" ]
    [ ! -e "${BROKER_DIR}/run/gh-cache" ]
}
