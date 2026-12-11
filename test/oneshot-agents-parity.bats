#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them

# Golden parity cases for the read-only ssh-agent query in the .NET rewrite (#252). Two fixtures hold them:
# test/fixtures/agents-parity.json (agent kinds and plain keys) and test/fixtures/agents-certificate-parity.json
# (certificates, whose CA signatures ssh-add -l verifies). Each case gives what SSH_AUTH_SOCK names ("agent": a "reply"
# agent that answers every connection with the bytes in "reply", hex, length header included; nothing there
# ("missing"); a regular "file"; a "directory"; a "stale" socket nobody listens on; or a "long-path" longer than a
# socket address holds) and the status ssh_agent_key_state returned in bash, which is ssh-add -l's. This file checks
# the shell function against the fixtures, and Credfeto.Orchestrator.Agents.Tests (src/) serves the same replies to the
# tool and checks it against the same files. A case marked "refuses" is one the tool must refuse (a path it leaves to
# ssh-add, or a certificate whose sk or ML-DSA CA signature decides the answer), so bash answers it. The replies only
# ever answer a key listing: no case holds a private key; the certificates carry CA signatures made when the fixture
# was generated.
#
# Each fixture's "ssh_add_version" names the ssh-add that recorded its statuses (the part of ssh -V before the first
# comma). ssh-add's answers depend on its version (an older one skips key types it does not know, such as
# ssh-mldsa44-ed25519), so the tests that compare against the recorded statuses skip on a host whose ssh -V differs.
#
# The fake agent is a few lines of python3, which the preload_ssh_keys tests already use for their sockets.
# To regenerate the recorded statuses after a change to the cases, run the last test with AGENTS_PARITY_REGENERATE set
# to a directory; it writes each fixture there under its own name, keeping the cases, recording what the shell function
# returns for each and setting ssh_add_version to this host's.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

AGENTS_FIXTURES=(
    "${BATS_TEST_DIRNAME}/fixtures/agents-parity.json"
    "${BATS_TEST_DIRNAME}/fixtures/agents-certificate-parity.json"
)

# The shared teardown, after stopping any agent a failed test left running
teardown() {
    if [ -f "${BATS_TEST_TMPDIR}/real-agent.pid" ]; then
        kill -9 "$(cat "${BATS_TEST_TMPDIR}/real-agent.pid")" 2> /dev/null || true
    fi
    _agents_parity_stop "${BATS_TEST_TMPDIR}/root/case"
    cleanup_stubs
    cleanup_repo_fixtures
}

# Reads one 5-byte request a connection, logs it as hex to the file in argv[3], answers with the bytes in argv[2] (hex)
# and closes, for every connection until it is killed
AGENTS_FAKE_AGENT='
import socket
import sys

path, reply, log = sys.argv[1], bytes.fromhex(sys.argv[2]), sys.argv[3]
server = socket.socket(socket.AF_UNIX)
server.bind(path)
server.listen(8)
while True:
    connection, _ = server.accept()
    request = b""
    while len(request) < 5:
        chunk = connection.recv(5 - len(request))
        if not chunk:
            break
        request += chunk
    with open(log, "a", encoding="ascii") as requests:
        requests.write(request.hex() + "\n")
    try:
        connection.sendall(reply)
    except OSError:
        pass
    connection.close()
'

# Prints field $3 (a jq path) of case $2 in fixture $1
_agents_case() {
    jq -j --argjson i "$2" ".cases[\$i]$3" "$1"
}

# Prints the part of this host's ssh -V before the first comma (OpenSSH_10.6p2, say), or fails without ssh
_agents_ssh_version() {
    local version
    command -v ssh > /dev/null || return 1
    version=$(ssh -V 2>&1) || return 1
    printf '%s' "${version%%,*}"
}

# Skips the test unless this host's ssh -V matches the ssh_add_version every fixture was recorded with
_agents_skip_unless_recorded_version() {
    local host fixture recorded
    host=$(_agents_ssh_version) || skip "ssh is not installed, so its version cannot be matched to the fixtures"
    for fixture in "${AGENTS_FIXTURES[@]}"; do
        recorded=$(jq -r '.ssh_add_version' "${fixture}")
        if [ "${recorded}" != "${host}" ]; then
            skip "${fixture##*/} records ssh-add from ${recorded}, and this host has ${host}"
        fi
    done
}

# Puts case $3 of fixture $2's agent in the empty directory $1 and prints the path SSH_AUTH_SOCK is to name. A reply
# agent runs in the background, its pid in $1/agent.pid, logging each request to $1/requests.
_agents_parity_agent() {
    local dir="$1" fixture="$2" index="$3" socket kind attempt
    socket="${dir}/agent.sock"
    kind=$(_agents_case "${fixture}" "${index}" '.agent')
    case "${kind}" in
        reply)
            python3 -c "${AGENTS_FAKE_AGENT}" "${socket}" "$(_agents_case "${fixture}" "${index}" '.reply')" \
                "${dir}/requests" \
                < /dev/null > /dev/null 2>&1 3>&- &
            printf '%s' "$!" > "${dir}/agent.pid"
            for ((attempt = 0; attempt < 200; attempt++)); do
                [ -S "${socket}" ] && break
                sleep 0.05
            done
            [ -S "${socket}" ] || return 1
            ;;
        missing) ;;
        file) : > "${socket}" ;;
        directory) mkdir "${socket}" ;;
        stale) python3 -c 'import socket, sys; socket.socket(socket.AF_UNIX).bind(sys.argv[1])' "${socket}" ;;
        long-path) socket="${dir}/$(printf 'x%.0s' {1..120})" ;;
        *) return 1 ;;
    esac
    printf '%s' "${socket}"
}

# Stops the reply agent in directory $1, if there is one
_agents_parity_stop() {
    if [ -f "$1/agent.pid" ]; then
        kill "$(cat "$1/agent.pid")" 2> /dev/null || true
        rm -f "$1/agent.pid"
    fi
}

# Runs ssh_agent_key_state against the agent of case $3 in fixture $2, set up in directory $1 (emptied first), and
# prints what it printed, then a dot and its status; its stderr goes to $4, and the agent's requests are left in
# $1/requests
_agents_parity_call() {
    local dir="$1" fixture="$2" index="$3" stderr_file="$4" socket
    rm -rf "${dir}"
    mkdir -p "${dir}"
    socket=$(_agents_parity_agent "${dir}" "${fixture}" "${index}") || return 1
    (
        export SSH_AUTH_SOCK="${socket}"
        ssh_agent_key_state
        printf '.%s' "$?"
    ) 2> "${stderr_file}"
    _agents_parity_stop "${dir}"
}

# Runs every case of every fixture, as the caller has set ORCHESTRATOR_DOTNET_AGENTS, and prints one line for each
# whose output or status differs from its fixture, or where the agent did not get exactly one identities request. Switched on, it
# also checks that the tool answered exactly the "answers" cases (lib/podman warns when bash answers instead) and
# that an answered case's stderr is empty, as bash's is; a refused case's agent is asked twice, by the tool, then by
# ssh-add.
_check_agents_parity_cases() {
    local root="$1" fixture failures=0
    for fixture in "${AGENTS_FIXTURES[@]}"; do
        _check_agents_parity_fixture "${root}" "${fixture}" || failures=$((failures + 1))
    done
    [ "${failures}" -eq 0 ]
}

# Runs every case of fixture $2 for _check_agents_parity_cases, each failing line naming the fixture
_check_agents_parity_fixture() {
    local root="$1" fixture="$2" file count index name tool result expected_status failures=0 warned
    file=${fixture##*/}
    count=$(jq '.cases | length' "${fixture}")
    [ "${count}" -gt 0 ] || return 1
    for ((index = 0; index < count; index++)); do
        name="${file} $(_agents_case "${fixture}" "${index}" '.name')"
        tool=$(_agents_case "${fixture}" "${index}" '.tool')
        expected_status=$(_agents_case "${fixture}" "${index}" '.status')
        result=$(_agents_parity_call "${root}/case" "${fixture}" "${index}" "${root}/stderr")
        if [ "${result}" != ".${expected_status}" ]; then
            printf 'case %d (%s): printed and returned [%s], expected [.%s]\n' "${index}" "${name}" "${result}" \
                "${expected_status}"
            failures=$((failures + 1))
        fi
        warned=answers
        if [ "${ORCHESTRATOR_DOTNET_AGENTS}" = 1 ]; then
            if grep -q 'asking ssh-add in bash instead' "${root}/stderr"; then
                warned=refuses
            fi
            if [ "${warned}" != "${tool}" ]; then
                printf 'case %d (%s): the tool %s it, not %s\n' "${index}" "${name}" "${warned}" "${tool}"
                failures=$((failures + 1))
            fi
        fi
        if [ "${warned}" = answers ] && [ -s "${root}/stderr" ]; then
            printf 'case %d (%s): wrote to stderr: %s\n' "${index}" "${name}" "$(cat "${root}/stderr")"
            failures=$((failures + 1))
        fi
        if [ "$(_agents_case "${fixture}" "${index}" '.agent')" = reply ] && [ "${warned}" = answers ] \
            && [ "$(cat "${root}/case/requests")" != 000000010b ]; then
            printf 'case %d (%s): the agent was sent [%s]\n' "${index}" "${name}" "$(cat "${root}/case/requests")"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

# The locales the cases run in: C.UTF-8, and en_GB.UTF-8 as well where the host has it
_agents_parity_locales() {
    printf 'C.UTF-8\n'
    if locale -a 2> /dev/null | grep -qix 'en_GB.utf-\?8'; then
        printf 'en_GB.UTF-8\n'
    fi
}

# Starts a real ssh-agent at $1 and prints its pid
_agents_real_agent() {
    local env
    env=$(ssh-agent -a "$1" 3>&- 2> /dev/null) || return 1
    env=${env#*SSH_AGENT_PID=}
    printf '%s' "${env%%;*}"
}

@test "ssh_agent_key_state returns what the fixture records for every agents parity case (#252)" {
    command -v python3 > /dev/null || skip "python3 is not installed"
    command -v ssh-add > /dev/null || skip "ssh-add is not installed"
    _agents_skip_unless_recorded_version
    local root="${BATS_TEST_TMPDIR}/root" locale
    mkdir -p "${root}"
    ORCHESTRATOR_DOTNET_AGENTS=0
    while IFS= read -r locale; do
        LC_ALL="${locale}" run _check_agents_parity_cases "${root}"
        if [ "${status}" -ne 0 ]; then
            printf '%s: %s\n' "${locale}" "${output}"
        fi
        [ "${status}" -eq 0 ]
    done < <(_agents_parity_locales)
}

# The end-to-end check the plan asks for before each phase's PR: the same cases through the freshly built tool, given
# as ORCHESTRATOR_PARITY_CMD (a wrapper with an absolute path, since these tests replace HOME). Skipped when it is not
# set, as in CI, which has no tool on PATH, and where ssh -V differs from the fixtures' ssh_add_version (a refused case
# is answered by that host's ssh-add).
@test "every agents parity case returns the same through ORCHESTRATOR_CMD when switched on (#252)" {
    [ -n "${ORCHESTRATOR_PARITY_CMD:-}" ] || skip "ORCHESTRATOR_PARITY_CMD is not set"
    _agents_skip_unless_recorded_version
    local root="${BATS_TEST_TMPDIR}/root" locale
    mkdir -p "${root}"
    ORCHESTRATOR_DOTNET_AGENTS=1
    ORCHESTRATOR_CMD="${ORCHESTRATOR_PARITY_CMD}"
    while IFS= read -r locale; do
        LC_ALL="${locale}" run _check_agents_parity_cases "${root}"
        if [ "${status}" -ne 0 ]; then
            printf '%s: %s\n' "${locale}" "${output}"
        fi
        [ "${status}" -eq 0 ]
    done < <(_agents_parity_locales)
}

# A real ssh-agent, empty, then holding keys ssh-keygen made in the test directory, then a certificate (the ECDSA key
# signed by the ed25519 one), then killed: switched on, the tool answers every step as ssh-add does, without a warning
@test "a real ssh-agent gets the same answer through ORCHESTRATOR_CMD as from ssh-add (#252)" {
    [ -n "${ORCHESTRATOR_PARITY_CMD:-}" ] || skip "ORCHESTRATOR_PARITY_CMD is not set"
    command -v ssh-agent > /dev/null || skip "ssh-agent is not installed"
    local dir="${BATS_TEST_TMPDIR}/real" pid step off on
    mkdir -p "${dir}"
    export SSH_AUTH_SOCK="${dir}/agent.sock"
    pid=$(_agents_real_agent "${SSH_AUTH_SOCK}")
    printf '%s' "${pid}" > "${BATS_TEST_TMPDIR}/real-agent.pid"
    ssh-keygen -q -N '' -C parity -t ed25519 -f "${dir}/ed25519"
    ssh-keygen -q -N '' -C parity -t rsa -b 2048 -f "${dir}/rsa"
    ssh-keygen -q -N '' -C parity -t ecdsa -f "${dir}/ecdsa"
    ORCHESTRATOR_CMD="${ORCHESTRATOR_PARITY_CMD}"
    for step in empty ecdsa ed25519 rsa certificate killed; do
        case "${step}" in
            ecdsa) ssh-add -q "${dir}/ecdsa" 2> /dev/null ;;
            ed25519)
                ssh-add -q -D 2> /dev/null
                ssh-add -q "${dir}/ed25519" 2> /dev/null
                ;;
            rsa) ssh-add -q "${dir}/rsa" 2> /dev/null ;;
            certificate)
                ssh-keygen -q -s "${dir}/ed25519" -I parity -n parity "${dir}/ecdsa.pub" 2> /dev/null
                ssh-add -q "${dir}/ecdsa" 2> /dev/null
                ;;
            killed) kill -9 "${pid}" ;;
        esac
        off=0
        on=0
        ORCHESTRATOR_DOTNET_AGENTS=0 ssh_agent_key_state 2> "${dir}/off.err" || off=$?
        ORCHESTRATOR_DOTNET_AGENTS=1 ssh_agent_key_state 2> "${dir}/on.err" || on=$?
        printf '%s: off %s, on %s, stderr [%s]\n' "${step}" "${off}" "${on}" "$(cat "${dir}/on.err")"
        [ "${on}" -eq "${off}" ]
        [ ! -s "${dir}/on.err" ]
    done
    [ "${off}" -eq 2 ]
}

@test "the agents parity fixtures cover every agent kind, answered and refused, each with a status (#252)" {
    local fixture kind main="${AGENTS_FIXTURES[0]}" certificates="${AGENTS_FIXTURES[1]}"
    for fixture in "${AGENTS_FIXTURES[@]}"; do
        [ "$(jq '.cases | length' "${fixture}")" -gt 0 ]
        [ "$(jq -r '.ssh_add_version | type' "${fixture}")" = string ]
        [ "$(jq '[.cases[] | select(.tool != "answers" and .tool != "refuses")] | length' "${fixture}")" -eq 0 ]
        [ "$(jq '[.cases[] | select((.status | type) != "number" or .status < 0 or .status > 2)] | length' \
            "${fixture}")" -eq 0 ]
    done
    for kind in reply missing file directory stale long-path; do
        [ "$(jq --arg k "${kind}" '[.cases[] | select(.agent == $k)] | length' "${main}")" -gt 0 ]
    done
    [ "$(jq '[.cases[] | select(.tool == "answers")] | length' "${main}")" -gt 0 ]
    [ "$(jq '[.cases[] | select(.tool == "refuses")] | length' "${main}")" -gt 0 ]
    [ "$(jq '[.cases[] | .status] | unique' -c "${main}")" = '[0,1,2]' ]
    [ "$(jq '[.cases[] | select(.agent != "reply")] | length' "${certificates}")" -eq 0 ]
    [ "$(jq '[.cases[] | select(.tool == "answers" and .status == 0)] | length' "${certificates}")" -gt 0 ]
    [ "$(jq '[.cases[] | select(.tool == "answers" and .status == 1)] | length' "${certificates}")" -gt 0 ]
    [ "$(jq '[.cases[] | select(.tool == "refuses")] | length' "${certificates}")" -gt 0 ]
}

# Rewrites the fixtures' recorded statuses from the shell function: AGENTS_PARITY_REGENERATE names the directory to
# write them to, each under its own name, with this host's ssh -V as ssh_add_version.
@test "regenerate the agents parity fixtures when AGENTS_PARITY_REGENERATE is set (#252)" {
    [ -n "${AGENTS_PARITY_REGENERATE:-}" ] || skip "AGENTS_PARITY_REGENERATE is not set"
    [ -d "${AGENTS_PARITY_REGENERATE}" ]
    local root="${BATS_TEST_TMPDIR}/root" fixture count index result results="${BATS_TEST_TMPDIR}/results" version
    version=$(_agents_ssh_version)
    mkdir -p "${root}"
    ORCHESTRATOR_DOTNET_AGENTS=0
    for fixture in "${AGENTS_FIXTURES[@]}"; do
        count=$(jq '.cases | length' "${fixture}")
        : > "${results}"
        for ((index = 0; index < count; index++)); do
            result=$(LC_ALL=C.UTF-8 _agents_parity_call "${root}/case" "${fixture}" "${index}" /dev/null)
            [ "${result%.*}" = "" ]
            jq -n -c --argjson status "${result##*.}" '{status: $status}' >> "${results}"
        done
        jq -a --indent 2 --arg version "${version}" --slurpfile r "${results}" \
            '.ssh_add_version = $version | .cases |= [to_entries[] | .value + $r[.key]]' "${fixture}" \
            > "${AGENTS_PARITY_REGENERATE}/${fixture##*/}"
    done
}
