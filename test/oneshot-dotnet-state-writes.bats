#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2329  # stand-in functions are called by the lib/state functions under test
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# ORCHESTRATOR_DOTNET_STATE (#252) for the lib/state writes: off, bash writes every file; on, each write asks
# ORCHESTRATOR_CMD state save-..., and writes the file in bash, with a warning, unless the tool wrote it (exit 0).
# test/oneshot-state-writes-parity.bats checks what both sides leave behind.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# A stand-in for the tool: appends its arguments to ${TEST_TMP}/cmd_args (one a line, then ---) and its stdin to
# ${TEST_TMP}/cmd_stdin, writes "tool stderr" to stderr when it fails, and exits with ${TEST_TMP}/status (0 when
# absent). It writes no state file, so a file present afterwards was written by bash.
make_state_writes_stub() {
    make_stub_multiline fake-orchestrator \
        '{ printf "%s\n" "$@"; printf -- "---\n"; } >> "${TEST_TMP}/cmd_args"' \
        'cat >> "${TEST_TMP}/cmd_stdin"' \
        'status=0' \
        'if [ -f "${TEST_TMP}/status" ]; then status=$(cat "${TEST_TMP}/status"); fi' \
        '[ "${status}" = 0 ] || printf "tool stderr\n" >&2' \
        'exit "${status}"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

make_write_state() {
    OWNER=owner
    REPO=repo
    REPO_FULL=owner/repo
    SESSION_BASE_DIR="${ORCHESTRATOR_STATE_DIR}/owner/repo"
}

# Runs every write once
run_every_state_write() {
    save_infra_failure_count PullRequest 7 2
    save_pr_invocation_counts 7 5 3
    save_issue_invocation_counts 9 6 0
    save_env_unblock_attempts 7 1
    save_rate_limit 1764000000
    save_precheck_result PullRequest_7 abc pass
    save_last_diagnostic PullRequest 7 $'two\nlines\n'
}

# Prints every file the writes leave, each as its name then its content in printf %q form
print_written_state() {
    local file
    for file in owner/repo/PullRequest_7.infra-failures owner/repo/PullRequest_7.invocations \
        owner/repo/Issue_9.invocations owner/repo/PullRequest_7.env-unblocks owner/rate-limit \
        owner/repo/PullRequest_7.precheck owner/repo/PullRequest_7.last-diagnostic; do
        if [ -f "${ORCHESTRATOR_STATE_DIR}/${file}" ]; then
            printf '%s %q\n' "${file}" "$(
                cat "${ORCHESTRATOR_STATE_DIR}/${file}"
                printf x
            )"
        fi
    done
}

BASH_WRITES="owner/repo/PullRequest_7.infra-failures $'2\nx'
owner/repo/PullRequest_7.invocations $'5 3\nx'
owner/repo/Issue_9.invocations $'6 0\nx'
owner/repo/PullRequest_7.env-unblocks $'1\nx'
owner/rate-limit $'1764000000\nx'
owner/repo/PullRequest_7.precheck $'abc\npass\nx'
owner/repo/PullRequest_7.last-diagnostic $'two\nlines\nx'"

@test "the lib/state writes never run ORCHESTRATOR_CMD while ORCHESTRATOR_DOTNET_STATE is off (#252)" {
    make_state_writes_stub
    make_write_state
    ORCHESTRATOR_DOTNET_STATE=0
    run --separate-stderr run_every_state_write
    [ "${status}" -eq 0 ]
    [ "${output}" = "" ]
    [ "${stderr}" = "" ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
    [ "$(print_written_state)" = "${BASH_WRITES}" ]
}

@test "each lib/state write hands its options to ORCHESTRATOR_CMD state and leaves the file to it when switched on (#252)" {
    make_state_writes_stub
    make_write_state
    ORCHESTRATOR_DOTNET_STATE=1
    run --separate-stderr run_every_state_write
    [ "${status}" -eq 0 ]
    [ "${output}" = "" ]
    [ "${stderr}" = "" ]
    local s="${SESSION_BASE_DIR}"
    [ "$(cat "${TEST_TMP}/cmd_args")" = "state
save-infra-failures
--session-dir
${s}
--type
PullRequest
--id
7
--count
2
---
state
save-invocations
--session-dir
${s}
--type
PullRequest
--id
7
--total
5
--idle
3
---
state
save-invocations
--session-dir
${s}
--type
Issue
--id
9
--total
6
--idle
0
---
state
save-env-unblock-attempts
--session-dir
${s}
--id
7
--total
1
---
state
save-rate-limit
--state-dir
${ORCHESTRATOR_STATE_DIR}
--owner
owner
--reset
1764000000
---
state
save-precheck-result
--session-dir
${s}
--key
PullRequest_7
--sha
abc
--status
pass
---
state
save-last-diagnostic
--session-dir
${s}
--type
PullRequest
--id
7
---" ]
    # Only save-last-diagnostic has a stdin: the text, and the newline the here-string adds
    [ "$(
        cat "${TEST_TMP}/cmd_stdin"
        printf x
    )" = $'two\nlines\n\nx' ]
    [ "$(print_written_state)" = "" ]
}

@test "each lib/state write warns and writes the file in bash when the tool does not write it (#252)" {
    local tool_status
    for tool_status in 1 2 3 125; do
        rm -rf "${ORCHESTRATOR_STATE_DIR}" "${TEST_TMP}/cmd_args"
        make_state_writes_stub
        make_write_state
        printf '%s' "${tool_status}" > "${TEST_TMP}/status"
        ORCHESTRATOR_DOTNET_STATE=1
        run --separate-stderr run_every_state_write
        [ "${status}" -eq 0 ]
        [ "${output}" = "" ]
        [ "$(grep -c "fake-orchestrator state save-[a-z-]* failed (exit ${tool_status}); writing it in bash instead" <<< "${stderr}")" -eq 7 ]
        [ "$(grep -c '^tool stderr$' <<< "${stderr}")" -eq 7 ]
        [ "$(print_written_state)" = "${BASH_WRITES}" ]
    done
}

@test "each lib/state write warns and writes the file in bash when ORCHESTRATOR_CMD is missing (#252)" {
    make_write_state
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    ORCHESTRATOR_DOTNET_STATE=1
    run --separate-stderr run_every_state_write
    [ "${status}" -eq 0 ]
    [ "${output}" = "" ]
    [ "$(grep -c "no-such-tool state save-[a-z-]* failed (exit 127); writing it in bash instead" <<< "${stderr}")" -eq 7 ]
    [ "$(print_written_state)" = "${BASH_WRITES}" ]
}

@test "a counter write the tool does not make still dies in bash when bash cannot write it either (#252)" {
    make_state_writes_stub
    make_write_state
    printf '3' > "${TEST_TMP}/status"
    mkdir -p "${SESSION_BASE_DIR}/PullRequest_7.infra-failures"
    ORCHESTRATOR_DOTNET_STATE=1
    run --separate-stderr save_infra_failure_count PullRequest 7 2
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"writing it in bash instead"* ]]
    [[ "${stderr}" == *"Failed to write infra-failure guard file: ${SESSION_BASE_DIR}/PullRequest_7.infra-failures"* ]]
}

# The writes of the third slice (#252): the markers, the removals, the pull-duration history, the session-denials line
# and the pre-flight record. A stand-in like make_state_writes_stub, except that ${TEST_TMP}/status-<command> overrides
# the status for that state command and ${TEST_TMP}/stdout-<command> is what it prints.
make_state_changes_stub() {
    make_stub_multiline fake-orchestrator \
        '{ printf "%s\n" "$@"; printf -- "---\n"; } >> "${TEST_TMP}/cmd_args"' \
        'status=0' \
        'if [ -f "${TEST_TMP}/status" ]; then status=$(cat "${TEST_TMP}/status"); fi' \
        'if [ -f "${TEST_TMP}/status-$2" ]; then status=$(cat "${TEST_TMP}/status-$2"); fi' \
        'if [ -f "${TEST_TMP}/stdout-$2" ]; then cat "${TEST_TMP}/stdout-$2"; fi' \
        '[ "${status}" = 0 ] || printf "tool stderr\n" >&2' \
        'exit "${status}"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

# The state files the removals below remove, each holding "x"
STATE_CHANGE_FILES=(PullRequest_7.infra-failures PullRequest_7.preflight-failure PullRequest_7.runaway-blocked
    PullRequest_7.env-unblocks PullRequest_7.env-unblock-cap-notified Issue_9.plan-block Issue_9.blocked-replan
    Issue_9.background-stall Issue_9.last-diagnostic Issue_9.blocked Issue_9.closed-takeover-checked
    Issue_9.closed-pr-tagged)

make_state_change_files() {
    local file
    mkdir -p "${SESSION_BASE_DIR}"
    for file in "${STATE_CHANGE_FILES[@]}"; do
        printf 'x' > "${SESSION_BASE_DIR}/${file}"
    done
    printf '5\n' > "${ORCHESTRATOR_STATE_DIR}/owner/rate-limit"
}

# Runs every third-slice write once, with the day and the time pinned
run_every_state_change() {
    orchestrator_today() { printf '2026-11-28\n'; }
    date() { printf '2026-11-28T10:11:12+00:00\n'; }
    current_agent_image_sha() { printf 'sha-image\n'; }
    mark_issue_plan_block 9
    mark_issue_blocked_replan 9
    mark_background_stall PullRequest 7
    mark_env_unblock_cap_notified 7
    clear_infra_failure_count PullRequest 7
    clear_preflight_failure PullRequest 7
    clear_runaway_blocked_marker PullRequest 7
    reset_env_unblock_attempts 7
    clear_issue_plan_block_marker 9
    clear_issue_blocked_replan_marker 9
    clear_background_stall_marker Issue 9
    clear_last_diagnostic Issue 9
    clear_blocked_marker Issue 9
    rearm_closed_issue_markers 9
    clear_owner_rate_limit
    PULL_DURATION_HISTORY_SIZE=2
    record_pull_duration 30
    SESSION_DENIAL_COUNT=1
    SESSION_TOOL_DENIED_QUIT=0
    SESSION_DENIED_COMMANDS=curl
    append_session_denials_line PullRequest 7 1
    printf '[%s]\n' "$(record_preflight_failure PullRequest 7 abc)"
}

# Every state file the third-slice writes leave, each as its name then its content in printf %q form
print_changed_state() {
    local file
    while IFS= read -r file; do
        printf '%s %q\n' "${file#"${ORCHESTRATOR_STATE_DIR}/"}" "$(
            cat "${file}"
            printf x
        )"
    done < <(find "${ORCHESTRATOR_STATE_DIR}/owner" -type f | LC_ALL=C sort)
}

# What bash leaves: of the four markers made, only the pull request's background-stall one is not removed again with
# the other files, then the history, the line and the record
BASH_CHANGES="owner/pull-durations $'10\n30\nx'
owner/repo/PullRequest_7.background-stall x
owner/repo/PullRequest_7.preflight-failure $'sha-image abc 1\nx'
owner/session-denials.2026-11-28 $'2026-11-28T10:11:12+00:00\towner/repo\tPullRequest\t7\t1\t1\t0\tcurl\nx'"

# Each argument list the third-slice writes hand the tool, one a line, "state" first
expected_state_changes() {
    local s="${SESSION_BASE_DIR}" d="${ORCHESTRATOR_STATE_DIR}"
    printf '%s\n' \
        "state mark --session-dir ${s} --type Issue --id 9 --kind plan-block" \
        "state mark --session-dir ${s} --type Issue --id 9 --kind blocked-replan" \
        "state mark --session-dir ${s} --type PullRequest --id 7 --kind background-stall" \
        "state mark --session-dir ${s} --type PullRequest --id 7 --kind env-unblock-cap-notified" \
        "state clear --session-dir ${s} --type PullRequest --id 7 --kind infra-failures" \
        "state clear --session-dir ${s} --type PullRequest --id 7 --kind preflight-failure" \
        "state clear --session-dir ${s} --type PullRequest --id 7 --kind runaway-blocked" \
        "state clear --session-dir ${s} --type PullRequest --id 7 --kind env-unblocks" \
        "state clear --session-dir ${s} --type PullRequest --id 7 --kind env-unblock-cap-notified" \
        "state clear --session-dir ${s} --type Issue --id 9 --kind plan-block" \
        "state clear --session-dir ${s} --type Issue --id 9 --kind blocked-replan" \
        "state clear --session-dir ${s} --type Issue --id 9 --kind background-stall" \
        "state clear --session-dir ${s} --type Issue --id 9 --kind last-diagnostic" \
        "state clear --session-dir ${s} --type Issue --id 9 --kind blocked" \
        "state clear --session-dir ${s} --type Issue --id 9 --kind closed-takeover-checked" \
        "state clear --session-dir ${s} --type Issue --id 9 --kind closed-pr-tagged" \
        "state clear-rate-limit --state-dir ${d} --owner owner" \
        "state record-pull-duration --state-dir ${d} --owner owner --duration 30 --history-size 2" \
        "state append-session-denials --state-dir ${d} --owner owner --day 2026-11-28 --time 2026-11-28T10:11:12+00:00 --repo owner/repo --type PullRequest --id 7 --denials 1 --stalled 1 --quit 0 --commands curl" \
        "state record-preflight-failure --session-dir ${s} --type PullRequest --id 7 --image sha-image --head abc"
}

# The tool's argument lists as expected_state_changes prints them
recorded_state_changes() {
    awk '/^---$/ { print line; line = ""; next } { line = line == "" ? $0 : line " " $0 }' "${TEST_TMP}/cmd_args"
}

@test "the third-slice lib/state writes never run ORCHESTRATOR_CMD while ORCHESTRATOR_DOTNET_STATE is off (#252)" {
    make_state_changes_stub
    make_write_state
    make_state_change_files
    printf '10\n20\n' > "${ORCHESTRATOR_STATE_DIR}/owner/pull-durations"
    ORCHESTRATOR_DOTNET_STATE=0
    run --separate-stderr run_every_state_change
    [ "${status}" -eq 0 ]
    [ "${output}" = "[sha-image 1]" ]
    [ "${stderr}" = "" ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
    [ "$(print_changed_state)" = "$(printf '%s\n' "${BASH_CHANGES}" | sed '1s/10/20/')" ]
}

@test "each third-slice lib/state write hands its options to ORCHESTRATOR_CMD state and leaves the file to it (#252)" {
    make_state_changes_stub
    make_write_state
    make_state_change_files
    local before
    before=$(print_changed_state)
    printf 'tool-image 9' > "${TEST_TMP}/stdout-record-preflight-failure"
    ORCHESTRATOR_DOTNET_STATE=1
    run --separate-stderr run_every_state_change
    [ "${status}" -eq 0 ]
    [ "${output}" = "[tool-image 9]" ]
    [ "${stderr}" = "" ]
    [ "$(recorded_state_changes)" = "$(expected_state_changes)" ]
    [ "$(print_changed_state)" = "${before}" ]
}

@test "each third-slice lib/state write warns and does it in bash when the tool does not (#252)" {
    local tool_status
    for tool_status in 1 2 3 125; do
        rm -rf "${ORCHESTRATOR_STATE_DIR}" "${TEST_TMP}/cmd_args"
        make_state_changes_stub
        make_write_state
        make_state_change_files
        printf '10\n' > "${ORCHESTRATOR_STATE_DIR}/owner/pull-durations"
        printf '%s' "${tool_status}" > "${TEST_TMP}/status"
        ORCHESTRATOR_DOTNET_STATE=1
        run --separate-stderr run_every_state_change
        [ "${status}" -eq 0 ]
        [ "${output}" = "[sha-image 1]" ]
        [ "$(grep -c "fake-orchestrator state [a-z-]* failed (exit ${tool_status}); writing it in bash instead" <<< "${stderr}")" -eq 7 ]
        [ "$(grep -c "fake-orchestrator state [a-z-]* failed (exit ${tool_status}); removing it in bash instead" <<< "${stderr}")" -eq 13 ]
        [ "$(grep -c '^tool stderr$' <<< "${stderr}")" -eq 20 ]
        [ "$(print_changed_state)" = "${BASH_CHANGES}" ]
    done
}

@test "each third-slice lib/state write does it in bash, with a warning, when ORCHESTRATOR_CMD is missing (#252)" {
    make_write_state
    make_state_change_files
    printf '10\n' > "${ORCHESTRATOR_STATE_DIR}/owner/pull-durations"
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    ORCHESTRATOR_DOTNET_STATE=1
    run --separate-stderr run_every_state_change
    [ "${status}" -eq 0 ]
    [ "${output}" = "[sha-image 1]" ]
    [ "$(grep -c "no-such-tool state [a-z-]* failed (exit 127); [a-z]* it in bash instead" <<< "${stderr}")" -eq 20 ]
    [ "$(print_changed_state)" = "${BASH_CHANGES}" ]
}

@test "the capped-block marker is only asked for at a cap, after the counts are read (#252)" {
    make_state_changes_stub
    make_write_state
    MAX_PR_TOTAL_INVOCATIONS=5
    MAX_PR_IDLE_INVOCATIONS=3
    ORCHESTRATOR_DOTNET_STATE=1
    LC_ALL=C.UTF-8
    printf '4 2' > "${TEST_TMP}/stdout-invocations"
    run --separate-stderr mark_capped_block_for_forgiveness PullRequest 7 owner/repo
    [ "${status}" -eq 0 ]
    [ "$(recorded_state_changes)" = "state invocations --session-dir ${SESSION_BASE_DIR} --type PullRequest --id 7 --ctype C.UTF-8 --collate C.UTF-8" ]
    rm "${TEST_TMP}/cmd_args"
    printf '5 0' > "${TEST_TMP}/stdout-invocations"
    run --separate-stderr mark_capped_block_for_forgiveness PullRequest 7 owner/repo
    [ "${status}" -eq 0 ]
    [ "${stderr}" = "" ]
    [ "$(recorded_state_changes)" = "state invocations --session-dir ${SESSION_BASE_DIR} --type PullRequest --id 7 --ctype C.UTF-8 --collate C.UTF-8
state mark --session-dir ${SESSION_BASE_DIR} --type PullRequest --id 7 --kind runaway-blocked" ]
    [ ! -e "${SESSION_BASE_DIR}/PullRequest_7.runaway-blocked" ]
}

@test "a stale rate-limit file the tool reports is removed through the tool, or in bash when it refuses (#252)" {
    make_state_changes_stub
    make_write_state
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/owner"
    printf '5\n' > "${ORCHESTRATOR_STATE_DIR}/owner/rate-limit"
    printf '4' > "${TEST_TMP}/status-rate-limit"
    ORCHESTRATOR_DOTNET_STATE=1
    LC_ALL=C.UTF-8
    run --separate-stderr is_owner_rate_limited
    [ "${status}" -eq 1 ]
    [ "$(recorded_state_changes)" = "state rate-limit --state-dir ${ORCHESTRATOR_STATE_DIR} --owner owner --ctype C.UTF-8 --collate C.UTF-8
state clear-rate-limit --state-dir ${ORCHESTRATOR_STATE_DIR} --owner owner" ]
    [ -f "${ORCHESTRATOR_STATE_DIR}/owner/rate-limit" ]
    printf '3' > "${TEST_TMP}/status-clear-rate-limit"
    run --separate-stderr is_owner_rate_limited
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"state clear-rate-limit failed (exit 3); removing it in bash instead"* ]]
    [ ! -e "${ORCHESTRATOR_STATE_DIR}/owner/rate-limit" ]
}

@test "the session-denials line the tool refuses is written in bash with the day and time it was given (#252)" {
    make_state_changes_stub
    make_write_state
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/owner"
    printf '3' > "${TEST_TMP}/status"
    printf '0' > "${TEST_TMP}/date-calls"
    orchestrator_today() { printf '2026-11-28\n'; }
    # A different time each call: the tool and the bash fallback must both see the first
    date() {
        local calls
        calls=$(($(cat "${TEST_TMP}/date-calls") + 1))
        printf '%s' "${calls}" > "${TEST_TMP}/date-calls"
        printf '2026-11-28T10:00:0%s+00:00\n' "${calls}"
    }
    SESSION_DENIAL_COUNT=0
    SESSION_TOOL_DENIED_QUIT=0
    SESSION_DENIED_COMMANDS=""
    ORCHESTRATOR_DOTNET_STATE=1
    append_session_denials_line Issue 9 0 2> /dev/null
    [ "$(cat "${TEST_TMP}/date-calls")" = 1 ]
    grep -qx -- '--time' "${TEST_TMP}/cmd_args"
    grep -qx -- '2026-11-28T10:00:01+00:00' "${TEST_TMP}/cmd_args"
    [ "$(cat "${ORCHESTRATOR_STATE_DIR}/owner/session-denials.2026-11-28")" = $'2026-11-28T10:00:01+00:00\towner/repo\tIssue\t9\t0\t0\t0\t-' ]
}

# The daily digest's state (#252): the first day due from the digest marker (which always asks the tool since slice
# 84 of ~107), the marker write and the prune of the old session-denials files, through make_state_changes_stub
make_digest_state_files() {
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/owner"
    printf '2026-11-20\n' > "${ORCHESTRATOR_STATE_DIR}/owner/last-digest-sent"
    : > "${ORCHESTRATOR_STATE_DIR}/owner/session-denials.2020-01-01"
    : > "${ORCHESTRATOR_STATE_DIR}/owner/session-denials.2026-11-27"
}

# Asks for the first day due, writes the marker and prunes, once each
run_every_digest_state_change() {
    SESSION_DENIALS_RETENTION_DAYS=30
    printf '[%s]\n' "$(daily_digest_first_due_day owner 2026-11-28)"
    save_daily_digest_marker owner 2026-11-29
    prune_session_denials_files owner 2026-11-28
}

# What bash leaves: the new marker and the newer session-denials file
BASH_DIGEST_CHANGES="owner/last-digest-sent $'2026-11-29\nx'
owner/session-denials.2026-11-27 x"

@test "the digest writes never run ORCHESTRATOR_CMD while ORCHESTRATOR_DOTNET_STATE is off, though the first day due is asked of it (#252)" {
    make_state_changes_stub
    make_write_state
    make_digest_state_files
    printf '2026-11-20\n' > "${TEST_TMP}/stdout-digest-due"
    LC_ALL=C.UTF-8
    ORCHESTRATOR_DOTNET_STATE=0
    run --separate-stderr run_every_digest_state_change
    [ "${status}" -eq 0 ]
    [ "${output}" = "[2026-11-20]" ]
    [ "${stderr}" = "" ]
    [ "$(recorded_state_changes)" = "state digest-due --state-dir ${ORCHESTRATOR_STATE_DIR} --owner owner --today 2026-11-28 --retention-days 30 --ctype C.UTF-8 --collate C.UTF-8" ]
    [ "$(print_changed_state)" = "${BASH_DIGEST_CHANGES}" ]
}

@test "the digest state hands its options to ORCHESTRATOR_CMD state and leaves the files to it when switched on (#252)" {
    make_state_changes_stub
    make_write_state
    make_digest_state_files
    local before d="${ORCHESTRATOR_STATE_DIR}"
    before=$(print_changed_state)
    printf '2026-11-21\ncatch-up 2026-01-01\n' > "${TEST_TMP}/stdout-digest-due"
    LC_ALL=C.UTF-8
    ORCHESTRATOR_DOTNET_STATE=1
    run --separate-stderr run_every_digest_state_change
    [ "${status}" -eq 0 ]
    [ "${output}" = "[2026-11-21"$'\n'"catch-up 2026-01-01]" ]
    [ "${stderr}" = "" ]
    [ "$(recorded_state_changes)" = "state digest-due --state-dir ${d} --owner owner --today 2026-11-28 --retention-days 30 --ctype C.UTF-8 --collate C.UTF-8
state save-digest-marker --state-dir ${d} --owner owner --day 2026-11-29
state prune-session-denials --state-dir ${d} --owner owner --today 2026-11-28 --retention-days 30" ]
    [ "$(print_changed_state)" = "${before}" ]
}

@test "the digest writes warn and are done in bash, and the first day due is unknown, when the tool does not answer or change them (#252)" {
    local tool_status
    for tool_status in 2 3 125; do
        rm -rf "${ORCHESTRATOR_STATE_DIR}" "${TEST_TMP}/cmd_args"
        make_state_changes_stub
        make_write_state
        make_digest_state_files
        printf '%s' "${tool_status}" > "${TEST_TMP}/status"
        ORCHESTRATOR_DOTNET_STATE=1
        run --separate-stderr run_every_digest_state_change
        [ "${status}" -eq 0 ]
        [ "${output}" = "[]" ]
        [ "$(grep -c "fake-orchestrator state digest-due failed (exit ${tool_status}); taking its answer as unknown" <<< "${stderr}")" -eq 1 ]
        [ "$(grep -c "fake-orchestrator state save-digest-marker failed (exit ${tool_status}); writing it in bash instead" <<< "${stderr}")" -eq 1 ]
        [ "$(grep -c "fake-orchestrator state prune-session-denials failed (exit ${tool_status}); removing it in bash instead" <<< "${stderr}")" -eq 1 ]
        [ "$(print_changed_state)" = "${BASH_DIGEST_CHANGES}" ]
    done
}

@test "the digest writes are done in bash, with a warning, and the first day due is unknown, when ORCHESTRATOR_CMD is missing (#252)" {
    make_write_state
    make_digest_state_files
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    ORCHESTRATOR_DOTNET_STATE=1
    run --separate-stderr run_every_digest_state_change
    [ "${status}" -eq 0 ]
    [ "${output}" = "[]" ]
    [ "$(grep -c "no-such-tool state digest-due failed (exit 127); taking its answer as unknown" <<< "${stderr}")" -eq 1 ]
    [ "$(grep -c "no-such-tool state [a-z-]* failed (exit 127); [a-z ]* in bash instead" <<< "${stderr}")" -eq 2 ]
    [ "$(print_changed_state)" = "${BASH_DIGEST_CHANGES}" ]
}

@test "the rollover takes its first day and catch-up line from the tool, and stops when it cannot work out yesterday (#252)" {
    make_state_changes_stub
    make_write_state
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/owner"
    orchestrator_today() { printf '2026-11-28\n'; }
    send_daily_digest_for_day() { printf 'day %s\n' "$3"; }
    SESSION_DENIALS_RETENTION_DAYS=2
    ORCHESTRATOR_DOTNET_STATE=1
    LC_ALL=C.UTF-8
    printf '2026-11-26\ncatch-up 2026-11-01\n' > "${TEST_TMP}/stdout-digest-due"
    run --separate-stderr send_daily_digest_under_lock owner
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Daily digest for owner: the last digest went out on 2026-11-01, catching up from 2026-11-26 only"* ]]
    [ "$(grep '^day ' <<< "${output}")" = $'day 2026-11-26\nday 2026-11-27' ]
    printf '2026-11-26\ncatch-up \n' > "${TEST_TMP}/stdout-digest-due"
    run --separate-stderr send_daily_digest_under_lock owner
    [[ "${output}" == *"the last digest went out on , catching up from 2026-11-26 only"* ]]
    : > "${TEST_TMP}/stdout-digest-due"
    rm "${TEST_TMP}/cmd_args"
    run --separate-stderr send_daily_digest_under_lock owner
    [ "${status}" -eq 0 ]
    [ "${output}" = "" ]
    [ "$(recorded_state_changes)" = "state digest-due --state-dir ${ORCHESTRATOR_STATE_DIR} --owner owner --today 2026-11-28 --retention-days 2 --ctype C.UTF-8 --collate C.UTF-8" ]
    printf '1' > "${TEST_TMP}/status-digest-due"
    run --separate-stderr send_daily_digest_under_lock owner
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"Daily digest for owner: could not work out the day before 2026-11-28, skipping the digest"* ]]
    [ "$(recorded_state_changes | tail -n 1)" = "state prune-session-denials --state-dir ${ORCHESTRATOR_STATE_DIR} --owner owner --today 2026-11-28 --retention-days 2" ]
    # No answer (unknown): no day is sent, the marker is not written, and the old files are still pruned
    printf '3' > "${TEST_TMP}/status-digest-due"
    rm "${TEST_TMP}/cmd_args"
    run --separate-stderr send_daily_digest_under_lock owner
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"fake-orchestrator state digest-due failed (exit 3); taking its answer as unknown"* ]]
    [[ "${stderr}" == *"Daily digest for owner: could not read the digest state for owner, skipping the digest this tick"* ]]
    [ "$(grep -c '^day ' <<< "${output}")" -eq 0 ]
    [ "$(recorded_state_changes | cut -d ' ' -f 1-2)" = "state digest-due
state prune-session-denials" ]
}

# The per-item state directories (#252): a transcript and a CodeGraph index directory made, then the pivot's links,
# through make_state_changes_stub
run_every_state_directory_change() {
    umask 022
    ensure_item_state_dir "${SESSION_BASE_DIR}/transcripts/Issue_3"
    ensure_item_state_dir "${SESSION_BASE_DIR}/codegraph/Issue_3" quiet
    link_pivot_pr_transcripts 5 12
    link_pivot_pr_codegraph_index 5 12
}

# Every path under SESSION_BASE_DIR, sorted: type, mode, path, and a link's target after the colon
print_state_directories() {
    (cd "${SESSION_BASE_DIR}" && find . -mindepth 1 -printf '%y %m %p:%l\n' | LC_ALL=C sort)
}

# What bash leaves: both roots and directories the owner's only, the transcript pivot's activity file and both links
BASH_STATE_DIRECTORIES="d 700 ./codegraph:
d 700 ./codegraph/Issue_3:
d 700 ./codegraph/Issue_5:
d 700 ./transcripts:
d 700 ./transcripts/Issue_3:
d 700 ./transcripts/Issue_5:
f 644 ./transcripts/Issue_5/.orchestrator-last-pivot:
l 777 ./codegraph/PullRequest_12:Issue_5
l 777 ./transcripts/PullRequest_12:Issue_5"

@test "the per-item state directories never run ORCHESTRATOR_CMD while ORCHESTRATOR_DOTNET_STATE is off (#252)" {
    make_state_changes_stub
    make_write_state
    mkdir -p "${SESSION_BASE_DIR}"
    ORCHESTRATOR_DOTNET_STATE=0
    run --separate-stderr run_every_state_directory_change
    [ "${status}" -eq 0 ]
    [ "${output}" = "" ]
    [ "${stderr}" = "" ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
    [ "$(print_state_directories | LC_ALL=C sort -k3)" = "$(LC_ALL=C sort -k3 <<< "${BASH_STATE_DIRECTORIES}")" ]
}

@test "the per-item state directories hand their paths to ORCHESTRATOR_CMD state and leave them to it when switched on (#252)" {
    make_state_changes_stub
    make_write_state
    mkdir -p "${SESSION_BASE_DIR}"
    local s="${SESSION_BASE_DIR}"
    ORCHESTRATOR_DOTNET_STATE=1
    run --separate-stderr run_every_state_directory_change
    [ "${status}" -eq 0 ]
    [ "${output}" = "" ]
    [ "${stderr}" = "" ]
    [ "$(recorded_state_changes)" = "state ensure-item-dir --dir ${s}/transcripts/Issue_3
state ensure-item-dir --dir ${s}/codegraph/Issue_3
state link-pivot-dir --issue-dir ${s}/transcripts/Issue_5 --pr-dir ${s}/transcripts/PullRequest_12 --activity ${s}/transcripts/Issue_5/.orchestrator-last-pivot
state link-pivot-dir --issue-dir ${s}/codegraph/Issue_5 --pr-dir ${s}/codegraph/PullRequest_12 --activity ${s}/codegraph/Issue_5" ]
    [ "$(print_state_directories)" = "" ]
}

@test "the pivot shows the kept line when the tool prints kept, and nothing else it prints (#252)" {
    make_state_changes_stub
    make_write_state
    mkdir -p "${SESSION_BASE_DIR}"
    local s="${SESSION_BASE_DIR}"
    ORCHESTRATOR_DOTNET_STATE=1
    printf 'kept\n' > "${TEST_TMP}/stdout-link-pivot-dir"
    run --separate-stderr link_pivot_pr_transcripts 5 12
    [ "${status}" -eq 0 ]
    [ "${output}" = $'\n'"→ PR #12 already has transcripts of its own at ${s}/transcripts/PullRequest_12, so they are kept and not linked to Issue #5" ]
    run --separate-stderr link_pivot_pr_codegraph_index 5 12
    [ "${output}" = $'\n'"→ PR #12 already has CodeGraph index files of its own at ${s}/codegraph/PullRequest_12, so they are kept and not linked to Issue #5" ]
    printf 'linked\n' > "${TEST_TMP}/stdout-link-pivot-dir"
    run --separate-stderr link_pivot_pr_transcripts 5 12
    [ "${status}" -eq 0 ]
    [ "${output}" = "" ]
    [ "${stderr}" = "" ]
}

@test "the per-item state directories warn and are made in bash when the tool does not make them (#252)" {
    local tool_status
    for tool_status in 1 2 3 125; do
        rm -rf "${ORCHESTRATOR_STATE_DIR}" "${TEST_TMP}/cmd_args"
        make_state_changes_stub
        make_write_state
        mkdir -p "${SESSION_BASE_DIR}"
        printf '%s' "${tool_status}" > "${TEST_TMP}/status"
        ORCHESTRATOR_DOTNET_STATE=1
        run --separate-stderr run_every_state_directory_change
        [ "${status}" -eq 0 ]
        [ "${output}" = "" ]
        [ "$(grep -c "fake-orchestrator state ensure-item-dir failed (exit ${tool_status}); writing it in bash instead" <<< "${stderr}")" -eq 2 ]
        [ "$(grep -c "fake-orchestrator state link-pivot-dir failed (exit ${tool_status}); writing it in bash instead" <<< "${stderr}")" -eq 2 ]
        # The pivot's fallback makes the Issue's directory in bash without asking the tool again
        [ "$(recorded_state_changes | wc -l)" -eq 4 ]
        [ "$(print_state_directories | LC_ALL=C sort -k3)" = "$(LC_ALL=C sort -k3 <<< "${BASH_STATE_DIRECTORIES}")" ]
    done
}

@test "the per-item state directories are made in bash, with a warning, when ORCHESTRATOR_CMD is missing (#252)" {
    make_write_state
    mkdir -p "${SESSION_BASE_DIR}"
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    ORCHESTRATOR_DOTNET_STATE=1
    run --separate-stderr run_every_state_directory_change
    [ "${status}" -eq 0 ]
    [ "$(grep -c "no-such-tool state [a-z-]* failed (exit 127); writing it in bash instead" <<< "${stderr}")" -eq 4 ]
    [ "$(print_state_directories | LC_ALL=C sort -k3)" = "$(LC_ALL=C sort -k3 <<< "${BASH_STATE_DIRECTORIES}")" ]
}

@test "the CodeGraph mount shows the tool's fallback warning but not the messages of mkdir and chmod (#252)" {
    make_state_changes_stub
    make_write_state
    mkdir -p "${SESSION_BASE_DIR}"
    checkout_tracks_codegraph() { return 1; }
    printf '3' > "${TEST_TMP}/status"
    ORCHESTRATOR_DOTNET_STATE=1
    run --separate-stderr add_codegraph_index_podman_args PullRequest 7
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"fake-orchestrator state ensure-item-dir failed (exit 3); writing it in bash instead"* ]]
    [ -d "${SESSION_BASE_DIR}/codegraph/PullRequest_7" ]
    rm -rf "${SESSION_BASE_DIR}/codegraph"
    : > "${SESSION_BASE_DIR}/codegraph"
    run --separate-stderr add_codegraph_index_podman_args PullRequest 7
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"fake-orchestrator state ensure-item-dir failed (exit 3); writing it in bash instead"* ]]
    [[ "${stderr}" == *"Failed to create CodeGraph index directory: ${SESSION_BASE_DIR}/codegraph/PullRequest_7"* ]]
    [[ "${stderr}" != *"mkdir:"* ]]
}
