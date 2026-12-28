#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'

# The strangler switches that hand an area of oneshot to Credfeto.Orchestrator.Cmd (#252): when on, the
# shell function delegates to ORCHESTRATOR_CMD with the same inputs, output and failure contract. The
# fingerprints have no switch since slice 67 of ~70: they always delegate.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

PR_JSON='{"title":"T","body":"B","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}'
ISSUE_JSON='{"title":"T","body":"B","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}'

# A stand-in for the tool: records its arguments, its stdin and the content of every file it was
# given, then prints a fixed fingerprint (or fails, when ${TEST_TMP}/fail exists).
make_orchestrator_cmd_stub() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$@" > "${TEST_TMP}/cmd_args"' \
        'cat > "${TEST_TMP}/cmd_stdin"' \
        'while [ "$#" -gt 0 ]; do' \
        '    case "$1" in' \
        '        --trusted-file) cat "$2" > "${TEST_TMP}/cmd_trusted"; printf "%s\n" "$2" >> "${TEST_TMP}/cmd_files" ;;' \
        '        --review-comments-file) cat "$2" > "${TEST_TMP}/cmd_review_comments"; printf "%s\n" "$2" >> "${TEST_TMP}/cmd_files" ;;' \
        '    esac' \
        '    shift' \
        'done' \
        '[ -f "${TEST_TMP}/fail" ] && exit 1' \
        'printf "9:from-the-tool"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

@test "ORCHESTRATOR_CMD defaults to credfeto-orchestrator, and the fingerprint and self-install switches are gone (#252)" {
    run env -u ORCHESTRATOR_DOTNET_FINGERPRINTS -u ORCHESTRATOR_DOTNET_SELF_INSTALL -u ORCHESTRATOR_CMD bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s|%s|%s" "${ORCHESTRATOR_DOTNET_FINGERPRINTS-unset}" "${ORCHESTRATOR_DOTNET_SELF_INSTALL-unset}" "${ORCHESTRATOR_CMD}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unset|unset|credfeto-orchestrator" ]
}

@test "oneshot has no switch for the plan-approval predicates, nothing in lib/ reads one, and they run no jq (#252)" {
    local switch="ORCHESTRATOR_DOTNET_""PREDICATES"
    mkdir -p "${TEST_TMP}/toolbin"
    printf '#!/bin/sh\nexit 0\n' > "${TEST_TMP}/toolbin/credfeto-orchestrator"
    chmod +x "${TEST_TMP}/toolbin/credfeto-orchestrator"
    run env -u ORCHESTRATOR_CMD -u "${switch}" PATH="${TEST_TMP}/toolbin:${PATH}" \
        bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s" "${'"${switch}"'-unset}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unset" ]
    run env -u ORCHESTRATOR_CMD -u "${switch}" bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s" "${'"${switch}"'-unset}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unset" ]
    run grep -rnE "${switch}([^_]|\$)" "${REPO_ROOT}/oneshot" "${REPO_ROOT}/lib"
    [ "${status}" -eq 1 ]
    # No area is switched any more
    run grep -rn '_orchestrator_cmd_area_on' "${REPO_ROOT}/oneshot" "${REPO_ROOT}/lib"
    [ "${status}" -eq 1 ]
}

@test "oneshot has no ORCHESTRATOR_DOTNET_DISCOVERY switch, and nothing in lib/ or create-project reads one (#252)" {
    run env -u ORCHESTRATOR_CMD ORCHESTRATOR_DOTNET_DISCOVERY=0 bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s" "${ORCHESTRATOR_DOTNET_DISCOVERY}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "0" ]
    run env -u ORCHESTRATOR_DOTNET_DISCOVERY -u ORCHESTRATOR_CMD bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s" "${ORCHESTRATOR_DOTNET_DISCOVERY-unset}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unset" ]
    run grep -rn -e 'ORCHESTRATOR_DOTNET_DISCOVERY' -e '_discovery_read_with_orchestrator_cmd' "${REPO_ROOT}/oneshot" \
        "${REPO_ROOT}/lib" "${REPO_ROOT}/create-project"
    [ "${status}" -eq 1 ]
}

@test "oneshot has no switch for the state files, nothing in lib/ reads one, and setting it changes nothing (#252)" {
    local switch="ORCHESTRATOR_DOTNET_""STATE"
    mkdir -p "${TEST_TMP}/toolbin"
    printf '#!/bin/sh\nexit 0\n' > "${TEST_TMP}/toolbin/credfeto-orchestrator"
    chmod +x "${TEST_TMP}/toolbin/credfeto-orchestrator"
    run env -u ORCHESTRATOR_CMD -u "${switch}" PATH="${TEST_TMP}/toolbin:${PATH}" \
        bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s" "${'"${switch}"'-unset}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unset" ]
    run grep -rnE "${switch}([^_]|\$)" "${REPO_ROOT}/oneshot" "${REPO_ROOT}/lib"
    [ "${status}" -eq 1 ]
    # The per-item directories' bash and its capability check are gone
    run grep -rn -e '_state_tool_wrote' -e '_state_tool_changed' "${REPO_ROOT}/oneshot" "${REPO_ROOT}/lib"
    [ "${status}" -eq 1 ]
    # Set to 0 in the environment, it is never read: the per-item directories still ask the tool
    export "${switch}=0"
    SESSION_BASE_DIR="${TEST_TMP}/state/owner/repo"
    ensure_item_state_dir "${SESSION_BASE_DIR}/transcripts/Issue_3"
    link_pivot_pr_transcripts 3 12
    [ "$(tool_stub_calls)" = "state ensure-item-dir --dir ${SESSION_BASE_DIR}/transcripts/Issue_3
state link-pivot-dir --issue-dir ${SESSION_BASE_DIR}/transcripts/Issue_3 --pr-dir ${SESSION_BASE_DIR}/transcripts/PullRequest_12 --activity ${SESSION_BASE_DIR}/transcripts/Issue_3/.orchestrator-last-pivot" ]
    [ -L "${SESSION_BASE_DIR}/transcripts/PullRequest_12" ]
}

@test "oneshot has no switch for the podman reads, and nothing in lib/ reads one (#252)" {
    local switch="ORCHESTRATOR_DOTNET_""PODMAN"
    run env -u ORCHESTRATOR_CMD -u "${switch}" bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s" "${'"${switch}"'-unset}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unset" ]
    run grep -rnE "${switch}([^_]|\$)" "${REPO_ROOT}/oneshot" "${REPO_ROOT}/lib"
    [ "${status}" -eq 1 ]
}

@test "oneshot has no switch for the podman writes, and nothing in lib/ reads one or runs podman for them (#252)" {
    local switch="ORCHESTRATOR_DOTNET_""PODMAN_WRITES"
    mkdir -p "${TEST_TMP}/toolbin"
    printf '#!/bin/sh\nexit 0\n' > "${TEST_TMP}/toolbin/credfeto-orchestrator"
    chmod +x "${TEST_TMP}/toolbin/credfeto-orchestrator"
    run env -u ORCHESTRATOR_CMD -u "${switch}" -u "${switch}_DRY_RUN" PATH="${TEST_TMP}/toolbin:${PATH}" \
        bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s%s" "${'"${switch}"'-unset}" "${'"${switch}"'_DRY_RUN-unset}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unsetunset" ]
    run env -u ORCHESTRATOR_CMD -u "${switch}" -u "${switch}_DRY_RUN" \
        bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s%s" "${'"${switch}"'-unset}" "${'"${switch}"'_DRY_RUN-unset}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unsetunset" ]
    run grep -rnE "${switch}([^_]|\$)|${switch}_DRY_RUN" "${REPO_ROOT}/oneshot" "${REPO_ROOT}/lib"
    [ "${status}" -eq 1 ]
    # The removal, the prune, the secret removal and the run start no podman or timeout of their own, and their bash
    # helper is gone
    [ "$(declare -f remove_container cleanup_dangling_images remove_podman_secrets run_container_with_timeout \
        | grep -cwE 'podman|timeout')" = 0 ]
    run grep -rn '_podman_tool_wrote' "${REPO_ROOT}/oneshot" "${REPO_ROOT}/lib"
    [ "${status}" -eq 1 ]
}

# A stand-in for the tool's github reads: records its arguments and the cfwf MCP URL it was given,
# then prints ${TEST_TMP}/github_output (or fails, when ${TEST_TMP}/fail exists).
make_orchestrator_github_stub() {
    make_stub_multiline fake-orchestrator \
        "case \"\$1\" in discovery) exec $(printf '%q' "${STUB_BIN}/orchestrator-tool-stub") \"\$@\" ;; esac" \
        'printf "%s\n" "$@" > "${TEST_TMP}/cmd_args"' \
        'printf "%s" "${ORCHESTRATOR_CFWF_MCP_URL}" > "${TEST_TMP}/cmd_url"' \
        '[ -f "${TEST_TMP}/fail" ] && exit 1' \
        'cat "${TEST_TMP}/github_output"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

@test "oneshot has no ORCHESTRATOR_DOTNET_GITHUB switch, and ORCHESTRATOR_CFWF_MCP_URL defaults to the cfwf MCP server (#252)" {
    run env -u ORCHESTRATOR_DOTNET_GITHUB -u ORCHESTRATOR_CFWF_MCP_URL -u ORCHESTRATOR_CMD bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s|%s" "${ORCHESTRATOR_DOTNET_GITHUB-unset}" "${ORCHESTRATOR_CFWF_MCP_URL}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unset|https://workflow-mcp.markridgwell.com/mcp" ]
    run grep -rn 'ORCHESTRATOR_DOTNET_GITHUB' "${REPO_ROOT}/oneshot" "${REPO_ROOT}/lib"
    [ "${status}" -eq 1 ]
}

@test "the GitHub reads ask the tool with no ORCHESTRATOR_DOTNET_GITHUB, and a leftover =0 in the environment changes nothing (#252)" {
    make_stub gh 'printf "called\n" >> "${TEST_TMP}/gh_called"; exit 1'
    unset ORCHESTRATOR_DOTNET_GITHUB
    tool_stub_answer 0 bot-user github whoami
    run fetch_current_login
    [ "${status}" -eq 0 ]
    [ "${output}" = "bot-user" ]
    ORCHESTRATOR_DOTNET_GITHUB=0
    run fetch_current_login
    [ "${status}" -eq 0 ]
    [ "$(tool_stub_calls)" = "$(printf '%s\n' 'github whoami' 'github whoami')" ]
    [ ! -f "${TEST_TMP}/gh_called" ]
}

# A stand-in for the tool that answers each github read differently: records its arguments (one
# line per call, joined with spaces) and prints ${TEST_TMP}/github_<read>, or fails when that file
# is missing. A predicate or checks call goes to the tool stub (test/tool_stub.bash) instead.
make_orchestrator_github_reads_stub() {
    make_stub_multiline fake-orchestrator \
        "case \"\$1\" in predicate | checks | discovery) exec $(printf '%q' "${STUB_BIN}/orchestrator-tool-stub") \"\$@\" ;; esac" \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        '[ -f "${TEST_TMP}/github_$2" ] || exit 1' \
        'cat "${TEST_TMP}/github_$2"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

@test "the stand-off reads hand their arguments to ORCHESTRATOR_CMD github (#252)" {
    make_orchestrator_github_reads_stub
    make_stub gh 'exit 1'
    printf 'bot-user\n' > "${TEST_TMP}/github_whoami"

    run fetch_current_login
    [ "${status}" -eq 0 ]
    [ "${output}" = "bot-user" ]
    [ "$(cat "${TEST_TMP}/cmd_calls")" = 'github whoami' ]
}

# A stand-in for the tool's discovery commands: records its arguments, prints
# ${TEST_TMP}/discovery_output when there is one, and exits with ${TEST_TMP}/discovery_rc (0 when it
# is missing).
make_orchestrator_discovery_stub() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$@" > "${TEST_TMP}/cmd_args"' \
        'printf "%s" "${ORCHESTRATOR_CFWF_MCP_URL}" > "${TEST_TMP}/cmd_url"' \
        '[ -f "${TEST_TMP}/discovery_output" ] && cat "${TEST_TMP}/discovery_output"' \
        'exit "$(cat "${TEST_TMP}/discovery_rc" 2> /dev/null || echo 0)"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

# A stand-in for `discovery work-queue`: records its arguments and stdin, prints ${TEST_TMP}/work_queue_output
# (NUL-separated fields) and exits with ${TEST_TMP}/discovery_rc.
make_orchestrator_work_queue_stub() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$@" > "${TEST_TMP}/cmd_args"' \
        'cat > "${TEST_TMP}/cmd_stdin"' \
        '[ -f "${TEST_TMP}/work_queue_output" ] && cat "${TEST_TMP}/work_queue_output"' \
        'exit "$(cat "${TEST_TMP}/discovery_rc" 2> /dev/null || echo 0)"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

# work_queue_answer <fields>: the work-queue stand-in prints <fields>, each | there a NUL.
work_queue_answer() {
    printf '%s' "$1" | tr '|' '\0' > "${TEST_TMP}/work_queue_output"
}

@test "read_work_queue hands the feed URL, login, owner, ORCHESTRATOR_SKIP_REPOS and retry settings to ORCHESTRATOR_CMD discovery work-queue (#252)" {
    make_orchestrator_work_queue_stub
    _GH_ME='a b'
    ORCHESTRATOR_SKIP_REPOS='o/r, bad'
    PRIORITIES_FETCH_RETRY_ATTEMPTS=4
    PRIORITIES_FETCH_RETRY_DELAY_SECS=0
    work_queue_answer $'ok|2|[{"id":1},{"id":2}]|2|bad||1|Issue|o/r|High|2|null|two\nlines|null|ok|bad-type|'
    read_work_queue o
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|work-queue|--url|${PRIORITIES_URL}|--user|a b|--owner|o|--skip-repos|o/r, bad|--attempts|4|--delay-secs|0|" ]
    [ ! -s "${TEST_TMP}/cmd_stdin" ]
    [ "${_WORK_LIST_COUNT}" = 2 ]
    [ "${_WORK_LIST_JSON}" = '[{"id":1},{"id":2}]' ]
    [ "${#_ITEM_GATES_IGNORED[@]}" -eq 2 ]
    [ "${_ITEM_GATES_IGNORED[0]}" = bad ]
    [ -z "${_ITEM_GATES_IGNORED[1]}" ]
    [ "${#_WORK_ITEM_FIELDS[@]}" -eq 8 ]
    [ "${_WORK_ITEM_FIELDS[0]}" = 1 ]
    [ "${_WORK_ITEM_FIELDS[4]}" = 2 ]
    [ "${_WORK_ITEM_FIELDS[6]}" = $'two\nlines' ]
    [ "${_WORK_ITEM_FIELDS[7]}" = null ]
    [ "${_ITEM_GATES[*]}" = "ok bad-type" ]
    [ "${_ITEM_GATES_WARNED}" = 0 ]

    unset _GH_ME
    GH_USER_RETRY_ATTEMPTS=1
    GH_USER_RETRY_DELAY_SECS=0
    ORCHESTRATOR_SKIP_REPOS=''
    # The login read goes to the tool too; this stand-in only answers work-queue, so the login is made to fail
    fetch_current_login() { return 1; }
    work_queue_answer 'ok|0||0|'
    read_work_queue "" 2> /dev/null
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|work-queue|--url|${PRIORITIES_URL}|--skip-repos||--attempts|4|--delay-secs|0|" ]
    [ "${_WORK_LIST_COUNT}" = 0 ]
    [ -z "${_WORK_LIST_JSON}" ]
    [ "${#_WORK_ITEM_FIELDS[@]}" -eq 0 ]
    [ "${#_ITEM_GATES[@]}" -eq 0 ]
    [ "${#_ITEM_GATES_IGNORED[@]}" -eq 0 ]
}

@test "read_work_queue returns 1 for an unreachable feed and 2 for an unparseable one, each with the fetch's warning (#252)" {
    make_orchestrator_work_queue_stub
    _GH_ME=testuser
    PRIORITIES_FETCH_RETRY_ATTEMPTS=2

    work_queue_answer 'unreachable|https://feed.example/p?user=testuser|'
    run --separate-stderr read_work_queue ""
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [[ "${stderr}" == *"Failed to fetch priorities from https://feed.example/p?user=testuser after 2 attempt(s)"* ]]

    work_queue_answer 'unparseable|https://feed.example/p?user=testuser|'
    run --separate-stderr read_work_queue ""
    [ "${status}" -eq 2 ]
    [ -z "${output}" ]
    [[ "${stderr}" == *"Failed to parse priorities JSON from https://feed.example/p?user=testuser"* ]]
}

@test "read_work_queue returns 3, every global empty, when ORCHESTRATOR_CMD discovery work-queue fails or answers badly (#252)" {
    make_orchestrator_work_queue_stub
    _GH_ME=testuser
    local answer rc=0
    local good='ok|1|[{"id":1}]|0|1|Issue|o/r|High|ok|'

    for rc in 3 1 2; do
        printf '%s' "${rc}" > "${TEST_TMP}/discovery_rc"
        work_queue_answer "${good}"
        run --separate-stderr read_work_queue ""
        [ "${status}" -eq 3 ]
        [[ "${stderr}" == *"discovery work-queue failed (exit ${rc}) - cannot read the work list"* ]]
    done

    printf '0' > "${TEST_TMP}/discovery_rc"
    for answer in '' 'unreachable|' 'unreachable|a|b|' 'unparseable|' 'maybe|a|' 'ok|' 'ok|x|[]|0|' 'ok|0|[]|' \
        'ok|0|[]|1|bad|' 'ok|0|[]|0|ok|' 'ok|1|[{"id":1}]|0|1|Issue|o/r|High|' \
        'ok|1|[{"id":1}]|0|1|Issue|o/r|High|maybe|' 'ok|1|[{"id":1}]|0|1|Issue|o/r|High|ok|ok|' \
        'ok|1|[{"id":1}]|x|1|Issue|o/r|High|ok|' 'OK|1|[{"id":1}]|0|1|Issue|o/r|High|ok|' \
        'ok|-1|[]|0|' 'ok|1|[{"id":1}]|-0|1|Issue|o/r|High|ok|'; do
        work_queue_answer "${answer}"
        run --separate-stderr read_work_queue ""
        [ "${status}" -eq 3 ]
        [[ "${stderr}" == *"discovery work-queue printed an answer the shell cannot read - cannot read the work list"* ]]
    done

    work_queue_answer "${good}"
    read_work_queue ""
    [ "${_ITEM_GATES[*]}" = ok ]
    rc=0
    work_queue_answer 'ok|1|[{"id":1}]|0|1|Issue|o/r|High|maybe|'
    read_work_queue "" 2> /dev/null || rc=$?
    [ "${rc}" -eq 3 ]
    [ -z "${_WORK_LIST_JSON}" ]
    [ -z "${_WORK_LIST_COUNT}" ]
    [ "${#_WORK_ITEM_FIELDS[@]}" -eq 0 ]
    [ "${#_ITEM_GATES[@]}" -eq 0 ]
    [ "${#_ITEM_GATES_IGNORED[@]}" -eq 0 ]

    ORCHESTRATOR_CMD=no-such-orchestrator-command
    run --separate-stderr read_work_queue ""
    [ "${status}" -eq 3 ]
    [ -z "${output}" ]
}

@test "_work_queue_parse reads an answer as read_work_queue does, silently, emptying every global first (#252)" {
    local answer
    _WORK_LIST_JSON=stale _WORK_LIST_COUNT=stale _WORK_ITEM_FIELDS=(stale) _ITEM_GATES=(stale)
    _ITEM_GATES_IGNORED=(stale) _ITEM_GATES_WARNED=1
    run --separate-stderr _work_queue_parse ok 1 '[{"id":1}]' 1 bad 1 Issue o/r High skip-setting
    [ "${status}" -eq 0 ]
    [ -z "${output}${stderr}" ]
    _work_queue_parse ok 1 '[{"id":1}]' 1 bad 1 Issue o/r High skip-setting
    [ "${_WORK_LIST_JSON}" = '[{"id":1}]' ]
    [ "${_WORK_LIST_COUNT}" = 1 ]
    [ "${_WORK_ITEM_FIELDS[*]}" = "1 Issue o/r High" ]
    [ "${_ITEM_GATES[*]}" = skip-setting ]
    [ "${_ITEM_GATES_IGNORED[*]}" = bad ]
    [ "${_ITEM_GATES_WARNED}" = 0 ]

    run --separate-stderr _work_queue_parse unreachable https://feed.example/p
    [ "${status}" -eq 1 ]
    [ -z "${output}${stderr}" ]
    run --separate-stderr _work_queue_parse unparseable https://feed.example/p
    [ "${status}" -eq 2 ]
    [ -z "${output}${stderr}" ]

    for answer in '' 'unreachable' 'unreachable|a|b' 'ok|0|[]' 'ok|0|[]|1|bad' 'ok|1|[{"id":1}]|0|1|Issue|o/r|High|approved' \
        'ok|1|[{"id":1}]|0|1|Issue|o/r|High|ok|ok' 'ok|1|[{"id":1}]|0|1|Issue|o/r|High'; do
        local -a fields=()
        [ -z "${answer}" ] || IFS='|' read -r -a fields <<< "${answer}"
        _WORK_LIST_JSON=stale _WORK_LIST_COUNT=stale _WORK_ITEM_FIELDS=(stale) _ITEM_GATES=(stale)
        _ITEM_GATES_IGNORED=(stale) _ITEM_GATES_WARNED=1
        run --separate-stderr _work_queue_parse "${fields[@]+"${fields[@]}"}"
        [ "${status}" -eq 3 ]
        [ -z "${output}${stderr}" ]
        _work_queue_parse "${fields[@]+"${fields[@]}"}" || true
        [ -z "${_WORK_LIST_JSON}${_WORK_LIST_COUNT}" ]
        [ "${#_WORK_ITEM_FIELDS[@]}" -eq 0 ]
        [ "${#_ITEM_GATES[@]}" -eq 0 ]
        [ "${#_ITEM_GATES_IGNORED[@]}" -eq 0 ]
        [ "${_ITEM_GATES_WARNED}" = 0 ]
    done
}

@test "item_gate takes the tool's gate and warns about ignored ORCHESTRATOR_SKIP_REPOS entries once, at the first item that reaches the setting (#252)" {
    _ITEM_GATES=(bad-id skip-setting ok)
    _ITEM_GATES_IGNORED=(bad '')
    _ITEM_GATES_WARNED=0
    run --separate-stderr item_gate 0
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]

    item_gate 0 2> "${TEST_TMP}/warned"
    # shellcheck disable=SC2153  # _ITEM_GATE is set by item_gate (lib/github), not a misspelling of _ITEM_GATES
    [ "${_ITEM_GATE}" = bad-id ]
    [ ! -s "${TEST_TMP}/warned" ]
    item_gate 1 2> "${TEST_TMP}/warned"
    [ "${_ITEM_GATE}" = skip-setting ]
    grep -q "ORCHESTRATOR_SKIP_REPOS entry 'bad' is not owner/name" "${TEST_TMP}/warned"
    grep -q "ORCHESTRATOR_SKIP_REPOS entry '' is not owner/name" "${TEST_TMP}/warned"
    item_gate 2 2> "${TEST_TMP}/warned"
    [ "${_ITEM_GATE}" = ok ]
    [ ! -s "${TEST_TMP}/warned" ]
}

@test "item_gate leaves _ITEM_GATE empty, which the loop skips, when the tool gave no gate for the item (#252)" {
    _ITEM_GATES=(ok)
    _ITEM_GATE=stale
    item_gate 0
    [ "${_ITEM_GATE}" = ok ]
    item_gate 1
    [ -z "${_ITEM_GATE}" ]
    _ITEM_GATES=()
    _ITEM_GATE=stale
    item_gate 0
    [ -z "${_ITEM_GATE}" ]
}

# A stand-in for `discovery queued-items`: records its arguments and stdin, prints
# ${TEST_TMP}/queued_output and exits with ${TEST_TMP}/discovery_rc.
make_orchestrator_queued_stub() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$@" > "${TEST_TMP}/cmd_args"' \
        'cat > "${TEST_TMP}/cmd_stdin"' \
        '[ -f "${TEST_TMP}/queued_output" ] && cat "${TEST_TMP}/queued_output"' \
        'exit "$(cat "${TEST_TMP}/discovery_rc" 2> /dev/null || echo 0)"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

_QUEUED_ITEMS='[{"repository":"o/r","itemType":"Issue","id":3},{"repository":"o/x","itemType":"Issue","id":4},{"repository":"o/r","itemType":"PullRequest","id":5,"isOnHold":true}]'

# Answers `discovery <read>` (the remaining words up to --) with the NUL-ended fields after --, exit 0.
_answer_fields() {
    local -a words=()
    while [ "$1" != -- ]; do
        words+=("$1")
        shift
    done
    shift
    local body="printf '%s\\0'" field
    for field in "$@"; do
        body+=" $(printf '%q' "${field}")"
    done
    tool_stub_answer_run "${body}" discovery "${words[@]}"
}

_PR_FIELDS_JSON='{"state":"OPEN","isDraft":true,"mergeStateStatus":"BEHIND","headRefName":"feat/12-a","title":"A title","headRefOid":"abc123","isCrossRepository":true,"comments":[{"body":"hi","n":1.50}]}'
_ISSUE_FIELDS_JSON='{"state":"OPEN","title":"feat: x","assignees":[{"login":"human"}]}'

@test "the pull request read's consumers take their answers from the field read, whatever the JSON says (#252)" {
    local sha=0123456789abcdef0123456789abcdef01234567
    local decoy='{"headRefOid":"fromjson","isCrossRepository":true,"baseRefName":"other","headRefName":"decoy","autoMergeRequest":{},"reviewDecision":"APPROVED","mergeStateStatus":"CLEAN","statusCheckRollup":[]}'
    _PR_FIELDS=(OPEN false UNKNOWN feat/12-thing T "${sha}" false '[]' true false)
    _PR_FIELDS_MERGE=(true false release/2.x)
    _PR_FIELDS_ROUTING=(false false true false)

    pr_json_dirty_or_behind
    _PR_FIELDS_ROUTING[2]=false
    run pr_json_dirty_or_behind
    [ "${status}" -eq 1 ]

    pr_json_has_failed_required_check() { return 1; }
    pr_json_has_failed_check_of_unknown_requiredness() { return 1; }
    pr_should_use_dependency_prompt "${decoy}" false
    _PR_FIELDS_ROUTING=(true false false false)
    run pr_should_use_dependency_prompt "${decoy}" false
    [ "${status}" -eq 1 ]
    _PR_FIELDS_ROUTING=(false false false true)
    run pr_should_use_dependency_prompt "${decoy}" false
    [ "${status}" -eq 1 ]
}

@test "the pull request read's consumers fail closed when no read filled the fields (#252)" {
    local pr='{"headRefOid":"0123456789abcdef0123456789abcdef01234567","baseRefName":"main","headRefName":"depends/x","autoMergeRequest":null,"reviewDecision":"APPROVED","mergeStateStatus":"DIRTY","statusCheckRollup":[]}'
    _PR_FIELDS=()
    _PR_FIELDS_MERGE=()
    _PR_FIELDS_ROUTING=()

    run pr_json_dirty_or_behind
    [ "${status}" -eq 2 ]

    pr_json_has_failed_required_check() { return 1; }
    pr_json_has_failed_check_of_unknown_requiredness() { return 1; }
    run pr_should_use_dependency_prompt "${pr}" false
    [ "${status}" -eq 1 ]
}

@test "get_trusted_logins hands the repository, owner, whitelist, PR bot and retry settings to ORCHESTRATOR_CMD discovery (#252)" {
    make_orchestrator_discovery_stub
    make_stub gh 'exit 1'
    ORCHESTRATOR_CFWF_MCP_URL=https://mcp.example.test/mcp
    set_repo_context org/repo
    WHITELISTED_USERS=" friend, other"
    PR_CREATOR_LOGIN=prpixie
    GH_COLLABORATORS_RETRY_ATTEMPTS=5
    GH_COLLABORATORS_RETRY_DELAY_SECS=0
    printf '[\n  "org"\n]\n' > "${TEST_TMP}/discovery_output"
    run get_trusted_logins
    [ "${status}" -eq 0 ]
    [ "${output}" = $'[\n  "org"\n]' ]
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|trusted-logins|--repo|org/repo|--owner|org|--whitelist| friend, other|--creator|prpixie|--attempts|5|--delay-secs|0|" ]
    [ "$(cat "${TEST_TMP}/cmd_url")" = "https://mcp.example.test/mcp" ]

    # The list is cached for the repository context, as the shell version caches it
    get_trusted_logins > /dev/null
    rm "${TEST_TMP}/cmd_args"
    run get_trusted_logins
    [ "${output}" = $'[\n  "org"\n]' ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
}

@test "get_trusted_logins hands TRUSTED_APPS to ORCHESTRATOR_CMD discovery as --apps only when it is set (#2181)" {
    make_orchestrator_discovery_stub
    make_stub gh 'exit 1'
    set_repo_context org/repo
    WHITELISTED_USERS=""
    TRUSTED_APPS=" review-app[bot], other-app"
    PR_CREATOR_LOGIN=prpixie
    GH_COLLABORATORS_RETRY_ATTEMPTS=3
    GH_COLLABORATORS_RETRY_DELAY_SECS=0
    printf '[\n  "org"\n]\n' > "${TEST_TMP}/discovery_output"
    run get_trusted_logins
    [ "${status}" -eq 0 ]
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|trusted-logins|--repo|org/repo|--owner|org|--whitelist||--creator|prpixie|--apps| review-app[bot], other-app|--attempts|3|--delay-secs|0|" ]
}

@test "get_trusted_logins fails closed and caches nothing when ORCHESTRATOR_CMD discovery fails, prints nothing or is missing (#252)" {
    make_orchestrator_discovery_stub
    set_repo_context org/repo

    printf '1' > "${TEST_TMP}/discovery_rc"
    get_trusted_logins > /dev/null 2>&1 || true
    [ -z "${_TRUSTED_LOGINS_JSON}" ]
    run --separate-stderr get_trusted_logins
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]

    printf '0' > "${TEST_TMP}/discovery_rc"
    run --separate-stderr get_trusted_logins
    [ "${status}" -eq 1 ]

    ORCHESTRATOR_CMD=no-such-orchestrator-command
    run -1 --separate-stderr get_trusted_logins
    [ -z "${output}" ]
}

@test "github_health_gate hands the status URL and lib/globals' lists to ORCHESTRATOR_CMD discovery github-gate (#252)" {
    make_orchestrator_discovery_stub
    GITHUB_STATUS_URL=https://status.example.test/summary.json
    GITHUB_HEALTH_COMPONENTS=("Git Operations" "Issues")
    GITHUB_HEALTH_SERIOUS_IMPACTS=(major)
    GITHUB_HEALTH_OUTAGE_STATUSES=(major_outage)
    : > "${TEST_TMP}/discovery_output"
    run github_health_gate
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|github-gate|--url|https://status.example.test/summary.json|--component|Git Operations|--component|Issues|--serious-impact|major|--outage-status|major_outage|" ]
}

@test "github_health_gate logs the tool's message and skips the tick on skip, carries on on warn (#252)" {
    make_orchestrator_discovery_stub

    printf 'skip GitHub incident open (Git is down, since t) - skipping work this tick\n' > "${TEST_TMP}/discovery_output"
    run --separate-stderr github_health_gate
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [ "${stderr}" = '! GitHub incident open (Git is down, since t) - skipping work this tick' ]

    printf 'warn Could not read GitHub status from u - carrying on as if GitHub is healthy\n' > "${TEST_TMP}/discovery_output"
    run --separate-stderr github_health_gate
    [ "${status}" -eq 0 ]
    [ "${stderr}" = '! Could not read GitHub status from u - carrying on as if GitHub is healthy' ]
}

@test "github_health_gate stops the run when the tool gives no answer or one it does not apply (#252)" {
    make_orchestrator_discovery_stub
    local rc answer

    for rc in 1 2 3 4 130; do
        printf 'skip x\n' > "${TEST_TMP}/discovery_output"
        printf '%s' "${rc}" > "${TEST_TMP}/discovery_rc"
        run github_health_gate
        if [ "${status}" -ne 1 ] || [[ "${output}" != *"discovery github-gate gave no answer"* ]]; then
            printf 'tool exit %s gave rc %s, output %s\n' "${rc}" "${status}" "${output}" >&2
            return 1
        fi
    done

    printf '0' > "${TEST_TMP}/discovery_rc"
    for answer in 'skip' 'warn' 'continue' 'Skip x' ' skip x' $'skip x\nwarn y' $'warn y\n\nskip x' 'GitHub incident open'; do
        printf '%s\n' "${answer}" > "${TEST_TMP}/discovery_output"
        run github_health_gate
        if [ "${status}" -ne 1 ] || [[ "${output}" != *"discovery github-gate printed a line oneshot does not apply"* ]]; then
            printf 'answer %q gave rc %s, output %s\n' "${answer}" "${status}" "${output}" >&2
            return 1
        fi
    done

    ORCHESTRATOR_CMD=no-such-orchestrator-command
    run github_health_gate
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"discovery github-gate gave no answer"* ]]
}
