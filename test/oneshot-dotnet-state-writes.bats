#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2329  # stand-in functions are called by the lib/state functions under test
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# The lib/state writes and the .NET tool (#252). Since slice 86 of ~108 the counters (save_infra_failure_count,
# save_pr_invocation_counts, save_issue_invocation_counts, save_env_unblock_attempts), the rate limit (save_rate_limit,
# clear_owner_rate_limit), the item markers (every mark_* and clear_* below), the daily digest's marker and prune, since
# slice 87 the records (save_precheck_result, save_last_diagnostic, record_pull_duration, record_preflight_failure,
# append_session_denials_line) and since slice 88 the per-item directories (ensure_item_state_dir,
# link_pivot_pr_item_dir) always ask ORCHESTRATOR_CMD state (no switch, capability check or bash fallback): a write the
# tool does not make warns and is taken as not made, each caller failing closed. test/oneshot-state-writes-parity.bats
# checks what the tool and bash leave behind.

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

# The tool's argument lists, one a line, as the stand-ins logged them
recorded_state_changes() {
    awk '/^---$/ { print line; line = ""; next } { line = line == "" ? $0 : line " " $0 }' "${TEST_TMP}/cmd_args"
}

# A stand-in for orchestrator_cmd_supports that logs being asked and lists nothing, so a write that checked the
# capability would not reach the tool
_log_capability_checks() {
    orchestrator_cmd_supports() {
        printf '%s\n' "$*" >> "${TEST_TMP}/supports"
        return 1
    }
}

# The counter and rate-limit writes, which always ask the tool (slice 86 of ~108), with their arguments
COUNTER_WRITES=("save_infra_failure_count PullRequest 7 2" "save_pr_invocation_counts 7 5 3"
    "save_issue_invocation_counts 9 6 0" "save_env_unblock_attempts 7 1" "save_rate_limit 1764000000")

# Each argument list the counter writes hand the tool, one a line
expected_counter_writes() {
    local s="${SESSION_BASE_DIR}"
    printf '%s\n' \
        "state save-infra-failures --session-dir ${s} --type PullRequest --id 7 --count 2" \
        "state save-invocations --session-dir ${s} --type PullRequest --id 7 --total 5 --idle 3" \
        "state save-invocations --session-dir ${s} --type Issue --id 9 --total 6 --idle 0" \
        "state save-env-unblock-attempts --session-dir ${s} --id 7 --total 1" \
        "state save-rate-limit --state-dir ${ORCHESTRATOR_STATE_DIR} --owner owner --reset 1764000000"
}

# Runs the counter writes, each in its own subshell (they die when the tool does not write), printing each one's
# status a line
run_counter_writes() {
    local write
    for write in "${COUNTER_WRITES[@]}"; do
        # shellcheck disable=SC2086  # the words of the write
        (${write} < /dev/null)
        printf '%s\n' "$?"
    done
}

@test "the counter and rate-limit writes ask ORCHESTRATOR_CMD state with no capability check or bash write (#252)" {
    make_state_writes_stub
    make_write_state
    _log_capability_checks
    rm -rf "${ORCHESTRATOR_STATE_DIR}" "${TEST_TMP}/cmd_args"
    run --separate-stderr run_counter_writes
    [ "${status}" -eq 0 ]
    [ "${output}" = $'0\n0\n0\n0\n0' ]
    [ "${stderr}" = "" ]
    [ "$(recorded_state_changes)" = "$(expected_counter_writes)" ]
    # Nothing on stdin, and the stand-in writes nothing: bash wrote nothing either
    [ ! -s "${TEST_TMP}/cmd_stdin" ]
    [ ! -e "${ORCHESTRATOR_STATE_DIR}" ]
    [ ! -e "${TEST_TMP}/supports" ]
}

@test "a counter or rate-limit write the tool does not make warns and dies with its message, writing nothing in bash (#252)" {
    local tool_status
    make_write_state
    for tool_status in 1 2 3 125 127; do
        rm -rf "${ORCHESTRATOR_STATE_DIR}" "${TEST_TMP}/cmd_args"
        make_state_writes_stub
        printf '%s' "${tool_status}" > "${TEST_TMP}/status"
        [ "${tool_status}" != 127 ] || ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
        run --separate-stderr run_counter_writes
        [ "${status}" -eq 0 ]
        [ "${output}" = $'1\n1\n1\n1\n1' ]
        [ "$(grep -c "state save-[a-z-]* failed (exit ${tool_status}); taking the state change as not made" <<< "${stderr}")" -eq 5 ]
        [[ "${stderr}" == *"Failed to write infra-failure guard file: ${SESSION_BASE_DIR}/PullRequest_7.infra-failures"* ]]
        [[ "${stderr}" == *"Failed to write invocation guard file: ${SESSION_BASE_DIR}/PullRequest_7.invocations"* ]]
        [[ "${stderr}" == *"Failed to write invocation guard file: ${SESSION_BASE_DIR}/Issue_9.invocations"* ]]
        [[ "${stderr}" == *"Failed to write env-unblock-attempts guard file: ${SESSION_BASE_DIR}/PullRequest_7.env-unblocks"* ]]
        [[ "${stderr}" == *"Failed to write rate-limit file: ${ORCHESTRATOR_STATE_DIR}/owner/rate-limit"* ]]
        [[ "${stderr}" != *"in bash instead"* ]]
        [ ! -e "${ORCHESTRATOR_STATE_DIR}" ]
    done
}

# The writes of the third slice (#252): the markers, the removals, the pull-duration history, the session-denials line
# and the pre-flight record. A stand-in like make_state_writes_stub, except that ${TEST_TMP}/status-<command> overrides
# the status for that state command and ${TEST_TMP}/stdout-<command> is what it prints, whatever its status.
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

# The marks and clears, which always ask the tool (slice 86 of ~108), each with the status it returns
MARKER_CHANGES=("mark_issue_plan_block 9" "mark_issue_blocked_replan 9" "mark_background_stall PullRequest 7"
    "mark_env_unblock_cap_notified 7" "clear_infra_failure_count PullRequest 7" "clear_preflight_failure PullRequest 7"
    "clear_runaway_blocked_marker PullRequest 7" "reset_env_unblock_attempts 7" "clear_issue_plan_block_marker 9"
    "clear_issue_blocked_replan_marker 9" "clear_background_stall_marker Issue 9" "clear_last_diagnostic Issue 9"
    "clear_blocked_marker Issue 9" "rearm_closed_issue_markers 9" "clear_owner_rate_limit")

# Runs each mark and clear once, printing its status, one a line
run_every_marker_change() {
    local change status
    for change in "${MARKER_CHANGES[@]}"; do
        status=0
        # shellcheck disable=SC2086  # the words of the change
        ${change} < /dev/null || status=$?
        printf '%s\n' "${status}"
    done
}

# Each argument list the marks and clears hand the tool, one a line, "state" first
expected_marker_changes() {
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
        "state clear-rate-limit --state-dir ${d} --owner owner"
}

# Every state file under the owner's directory, each as its name then its content in printf %q form
print_changed_state() {
    local file
    while IFS= read -r file; do
        printf '%s %q\n' "${file#"${ORCHESTRATOR_STATE_DIR}/"}" "$(
            cat "${file}"
            printf x
        )"
    done < <(find "${ORCHESTRATOR_STATE_DIR}/owner" -type f | LC_ALL=C sort)
}

@test "the marks and clears ask ORCHESTRATOR_CMD state with no capability check or bash change (#252)" {
    local before
    make_state_changes_stub
    make_write_state
    make_state_change_files
    before=$(print_changed_state)
    _log_capability_checks
    rm -f "${TEST_TMP}/cmd_args"
    run --separate-stderr run_every_marker_change
    [ "${status}" -eq 0 ]
    [ "${output}" = "$(printf '0\n%.0s' {1..15})" ]
    [ "${stderr}" = "" ]
    [ "$(recorded_state_changes)" = "$(expected_marker_changes)" ]
    # The stand-in changes nothing, and nor does bash
    [ "$(print_changed_state)" = "${before}" ]
    [ ! -e "${TEST_TMP}/supports" ]
}

@test "a mark or clear the tool does not make warns and is taken as not made, nothing done in bash (#252)" {
    local tool_status before
    make_write_state
    for tool_status in 1 2 3 125 127; do
        rm -rf "${ORCHESTRATOR_STATE_DIR}" "${TEST_TMP}/cmd_args"
        make_state_changes_stub
        make_state_change_files
        before=$(print_changed_state)
        printf '%s' "${tool_status}" > "${TEST_TMP}/status"
        [ "${tool_status}" != 127 ] || ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
        run --separate-stderr run_every_marker_change
        [ "${status}" -eq 0 ]
        # The blocked-replan and cap-notice marks, the runaway-blocked clear and the rate-limit clear say so: their
        # callers act on it (fail closed); the rest return 0, as the bash did, their callers carrying on
        [ "${output}" = "0
1
0
1
0
0
1
0
0
0
0
0
0
0
1" ]
        [ "$(grep -c "state [a-z-]* failed (exit ${tool_status}); taking the state change as not made" <<< "${stderr}")" -eq 17 ]
        [[ "${stderr}" == *"Failed to write plan-block self-heal marker for Issue #9"* ]]
        [[ "${stderr}" == *"Failed to write blocked-replan marker for Issue #9: it is not re-invoked to plan this tick"* ]]
        [[ "${stderr}" == *"Failed to write background-stall marker for PullRequest #7"* ]]
        [[ "${stderr}" == *"Failed to write the env auto-unblock cap notice marker for PR #7: the cap comment is not posted this tick"* ]]
        [[ "${stderr}" != *"in bash instead"* ]]
        [ "$(print_changed_state)" = "${before}" ]
        [ ! -e "${SESSION_BASE_DIR}/PullRequest_7.background-stall" ]
    done
}

# The records, which always ask the tool (slice 87 of ~108): each run once, with the day, the time and the image SHA
# pinned, printing each one's status and the pre-flight record's output; record_pull_duration in a subshell, as it dies
# when the tool does not record the pull
run_every_record_write() {
    local status
    orchestrator_today() { printf '2026-11-28\n'; }
    date() { printf '2026-11-28T10:11:12+00:00\n'; }
    current_agent_image_sha() { printf 'sha-image\n'; }
    SESSION_DENIAL_COUNT=1
    SESSION_TOOL_DENIED_QUIT=0
    SESSION_DENIED_COMMANDS=curl
    status=0
    save_precheck_result PullRequest_7 abc pass || status=$?
    printf 'precheck %s\n' "${status}"
    status=0
    save_last_diagnostic PullRequest 7 $'two\nlines\n' || status=$?
    printf 'diagnostic %s\n' "${status}"
    status=0
    (record_pull_duration 30) || status=$?
    printf 'pull %s\n' "${status}"
    status=0
    append_session_denials_line PullRequest 7 1 || status=$?
    printf 'denials %s\n' "${status}"
    status=0
    printf '[%s]\n' "$(record_preflight_failure PullRequest 7 abc)"
    record_preflight_failure PullRequest 7 "" > /dev/null || status=$?
    printf 'preflight %s\n' "${status}"
}

# Each argument list the records hand the tool, one a line, "state" first
expected_record_writes() {
    local s="${SESSION_BASE_DIR}" d="${ORCHESTRATOR_STATE_DIR}"
    printf '%s\n' \
        "state save-precheck-result --session-dir ${s} --key PullRequest_7 --sha abc --status pass" \
        "state save-last-diagnostic --session-dir ${s} --type PullRequest --id 7" \
        "state record-pull-duration --state-dir ${d} --owner owner --duration 30 --history-size 10" \
        "state append-session-denials --state-dir ${d} --owner owner --day 2026-11-28 --time 2026-11-28T10:11:12+00:00 --repo owner/repo --type PullRequest --id 7 --denials 1 --stalled 1 --quit 0 --commands curl" \
        "state record-preflight-failure --session-dir ${s} --type PullRequest --id 7 --image sha-image --head abc" \
        "state record-preflight-failure --session-dir ${s} --type PullRequest --id 7 --image sha-image --head -"
}

@test "the records ask ORCHESTRATOR_CMD state with no capability check or bash write (#252)" {
    local before
    make_state_changes_stub
    make_write_state
    make_state_change_files
    printf '10\n20\n' > "${ORCHESTRATOR_STATE_DIR}/owner/pull-durations"
    before=$(print_changed_state)
    printf 'tool-image 9' > "${TEST_TMP}/stdout-record-preflight-failure"
    _log_capability_checks
    rm -f "${TEST_TMP}/cmd_args" "${TEST_TMP}/cmd_stdin"
    run --separate-stderr run_every_record_write
    [ "${status}" -eq 0 ]
    [ "${output}" = "precheck 0
diagnostic 0
pull 0
denials 0
[tool-image 9]
preflight 0" ]
    [ "${stderr}" = "" ]
    [ "$(recorded_state_changes)" = "$(expected_record_writes)" ]
    # The stand-in changes nothing, and nor does bash
    [ "$(print_changed_state)" = "${before}" ]
    [ ! -e "${TEST_TMP}/supports" ]
}

@test "only the last diagnostic gives the tool a stdin: the text and the newline its here-string adds (#252)" {
    make_stub_multiline fake-orchestrator \
        '{ printf "%s\n" "$@"; printf -- "---\n"; } >> "${TEST_TMP}/cmd_args"' \
        'cat > "${TEST_TMP}/stdin-$2"'
    export ORCHESTRATOR_CMD=fake-orchestrator
    make_write_state
    run --separate-stderr run_every_record_write
    [ "${status}" -eq 0 ]
    [ "$(
        cat "${TEST_TMP}/stdin-save-last-diagnostic"
        printf x
    )" = $'two\nlines\n\nx' ]
    local command
    for command in save-precheck-result record-pull-duration append-session-denials record-preflight-failure; do
        [ -f "${TEST_TMP}/stdin-${command}" ]
        [ ! -s "${TEST_TMP}/stdin-${command}" ]
    done
}

@test "a record the tool does not make warns, nothing is written in bash, and each caller is told as designed (#252)" {
    local tool_status before
    make_write_state
    for tool_status in 1 2 3 125 127; do
        rm -rf "${ORCHESTRATOR_STATE_DIR}" "${TEST_TMP}/cmd_args"
        make_state_changes_stub
        make_state_change_files
        printf '10\n20\n' > "${ORCHESTRATOR_STATE_DIR}/owner/pull-durations"
        before=$(print_changed_state)
        printf '%s' "${tool_status}" > "${TEST_TMP}/status"
        # The last diagnostic's clear works: the stale marker it removes is the only change
        printf '0' > "${TEST_TMP}/status-clear"
        # What a failing tool prints is never passed on as a record
        printf 'tool-image 9' > "${TEST_TMP}/stdout-record-preflight-failure"
        [ "${tool_status}" != 127 ] || ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
        run --separate-stderr run_every_record_write
        [ "${status}" -eq 0 ]
        # The pre-check record, the last diagnostic and the session-denials line are best effort (0, as the bash
        # returned); the pull duration dies; the pre-flight record returns 1 with nothing printed
        [ "${output}" = "precheck 0
diagnostic 0
pull 1
denials 0
[]
preflight 1" ]
        # A missing tool cannot clear the last diagnostic either, and says so too
        [ "$(grep -c "state [a-z-]* failed (exit ${tool_status}); taking the state change as not made" <<< "${stderr}")" \
            -eq "$([ "${tool_status}" = 127 ] && printf 7 || printf 6)" ]
        [[ "${stderr}" == *"Failed to cache the pre-check result for PullRequest_7 at abc; the next session on it runs the check again"* ]]
        [[ "${stderr}" == *"Failed to write last-diagnostic marker for PullRequest #7 — a later Blocked comment will not include it"* ]]
        [[ "${stderr}" == *"Failed to write pull-duration file: ${ORCHESTRATOR_STATE_DIR}/owner/pull-durations"* ]]
        [[ "${stderr}" == *"Failed to append the session outcome for PullRequest #7 to ${ORCHESTRATOR_STATE_DIR}/owner/session-denials.2026-11-28: the daily digest will not count it"* ]]
        [[ "${stderr}" != *"in bash instead"* ]]
        [ "$(print_changed_state)" = "${before}" ]
        if [ "${tool_status}" != 127 ]; then
            # The failed diagnostic has the item's stale marker removed (asked of the tool, which the stand-in only logs)
            [ "$(recorded_state_changes | grep -A 1 '^state save-last-diagnostic ')" = "state save-last-diagnostic --session-dir ${SESSION_BASE_DIR} --type PullRequest --id 7
state clear --session-dir ${SESSION_BASE_DIR} --type PullRequest --id 7 --kind last-diagnostic" ]
        fi
    done
}

@test "a last diagnostic the tool does not write removes the earlier session's marker, so it is not presented as the latest (#252)" {
    make_write_state
    mkdir -p "${SESSION_BASE_DIR}"
    printf 'earlier session' > "${SESSION_BASE_DIR}/Issue_9.last-diagnostic"
    # The tool refuses the diagnostic; the tool stub removes the marker as rm -f did
    tool_stub_answer 3 '' state save-last-diagnostic
    run --separate-stderr save_last_diagnostic Issue 9 'this session'
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"state save-last-diagnostic failed (exit 3); taking the state change as not made"* ]]
    [[ "${stderr}" == *"Failed to write last-diagnostic marker for Issue #9"* ]]
    [ ! -e "${SESSION_BASE_DIR}/Issue_9.last-diagnostic" ]
    [ "$(tool_stub_calls | tail -n 1)" = "state clear --session-dir ${SESSION_BASE_DIR} --type Issue --id 9 --kind last-diagnostic" ]
    # A clear that fails too is warned about and still returns 0: the session's work is done
    printf 'earlier session' > "${SESSION_BASE_DIR}/Issue_9.last-diagnostic"
    tool_stub_answer 1 '' state clear
    run --separate-stderr save_last_diagnostic Issue 9 'this session'
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"state clear failed (exit 1); taking the state change as not made"* ]]
}

@test "the pre-flight record is not asked for when the image SHA cannot be read, and prints only what the tool printed on success (#252)" {
    make_state_changes_stub
    make_write_state
    current_agent_image_sha() { return 1; }
    run --separate-stderr record_preflight_failure Issue 9 abc
    [ "${status}" -eq 1 ]
    [ "${output}" = "" ]
    [ ! -e "${TEST_TMP}/cmd_args" ]
    current_agent_image_sha() { printf 'sha-image\n'; }
    printf 'sha-image 3' > "${TEST_TMP}/stdout-record-preflight-failure"
    run --separate-stderr record_preflight_failure Issue 9 abc
    [ "${status}" -eq 0 ]
    [ "${output}" = "sha-image 3" ]
    [ "${stderr}" = "" ]
}

@test "the session-denials line is given the day and the time worked out once (#252)" {
    make_state_changes_stub
    make_write_state
    printf '0' > "${TEST_TMP}/date-calls"
    orchestrator_today() { printf '2026-11-28\n'; }
    # A different time each call: the tool must be given the first
    date() {
        local calls
        calls=$(($(cat "${TEST_TMP}/date-calls") + 1))
        printf '%s' "${calls}" > "${TEST_TMP}/date-calls"
        printf '2026-11-28T10:00:0%s+00:00\n' "${calls}"
    }
    SESSION_DENIAL_COUNT=0
    SESSION_TOOL_DENIED_QUIT=0
    SESSION_DENIED_COMMANDS=""
    printf '1' > "${TEST_TMP}/status"
    append_session_denials_line Issue 9 0 2> /dev/null
    [ "$(cat "${TEST_TMP}/date-calls")" = 1 ]
    [ "$(recorded_state_changes)" = "state append-session-denials --state-dir ${ORCHESTRATOR_STATE_DIR} --owner owner --day 2026-11-28 --time 2026-11-28T10:00:01+00:00 --repo owner/repo --type Issue --id 9 --denials 0 --stalled 0 --quit 0 --commands -" ]
    [ ! -e "${ORCHESTRATOR_STATE_DIR}/owner/session-denials.2026-11-28" ]
}

@test "the capped-block marker is only asked for at a cap, after the counts are read (#252)" {
    make_state_changes_stub
    make_write_state
    MAX_PR_TOTAL_INVOCATIONS=5
    MAX_PR_IDLE_INVOCATIONS=3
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
    # A marker the tool does not write is warned about, and nothing is written in bash
    printf '1' > "${TEST_TMP}/status-mark"
    run --separate-stderr mark_capped_block_for_forgiveness PullRequest 7 owner/repo
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"fake-orchestrator state mark failed (exit 1); taking the state change as not made"* ]]
    [[ "${stderr}" == *"Failed to write runaway-blocked marker for PullRequest #7 in owner/repo: invocation budget will not auto-reset once a human clears the Blocked label"* ]]
    [ ! -e "${SESSION_BASE_DIR}/PullRequest_7.runaway-blocked" ]
}

@test "a stale rate-limit file the tool reports is removed through the tool, and kept, with a warning, when the tool does not remove it (#252)" {
    make_state_changes_stub
    make_write_state
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/owner"
    printf '5\n' > "${ORCHESTRATOR_STATE_DIR}/owner/rate-limit"
    printf '4' > "${TEST_TMP}/status-rate-limit"
    LC_ALL=C.UTF-8
    run --separate-stderr is_owner_rate_limited
    [ "${status}" -eq 1 ]
    [[ "${stderr}" != *"failed (exit"* ]]
    [ "$(recorded_state_changes)" = "state rate-limit --state-dir ${ORCHESTRATOR_STATE_DIR} --owner owner --ctype C.UTF-8 --collate C.UTF-8
state clear-rate-limit --state-dir ${ORCHESTRATOR_STATE_DIR} --owner owner" ]
    [ -f "${ORCHESTRATOR_STATE_DIR}/owner/rate-limit" ]
    # Not removed, it is still stale: not rate-limited, and found stale again on the next tick
    printf '1' > "${TEST_TMP}/status-clear-rate-limit"
    run --separate-stderr is_owner_rate_limited
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"state clear-rate-limit failed (exit 1); taking the state change as not made"* ]]
    [[ "${stderr}" != *"in bash instead"* ]]
    [ -f "${ORCHESTRATOR_STATE_DIR}/owner/rate-limit" ]
}

# The daily digest's state (#252): the first day due from the digest marker (which always asks the tool since slice
# 84 of ~107), the marker write and the prune of the old session-denials files (which always ask it since slice 86 of
# ~108), through make_state_changes_stub
make_digest_state_files() {
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/owner"
    printf '2026-11-20\n' > "${ORCHESTRATOR_STATE_DIR}/owner/last-digest-sent"
    : > "${ORCHESTRATOR_STATE_DIR}/owner/session-denials.2020-01-01"
    : > "${ORCHESTRATOR_STATE_DIR}/owner/session-denials.2026-11-27"
}

# Asks for the first day due, writes the marker and prunes, once each, printing what the first printed and each one's
# status
run_every_digest_state_change() {
    local status=0
    SESSION_DENIALS_RETENTION_DAYS=30
    printf '[%s]\n' "$(daily_digest_first_due_day owner 2026-11-28)"
    save_daily_digest_marker owner 2026-11-29 || status=$?
    printf 'marker %s\n' "${status}"
    status=0
    prune_session_denials_files owner 2026-11-28 || status=$?
    printf 'prune %s\n' "${status}"
}

@test "the digest marker and the prune ask ORCHESTRATOR_CMD state with no capability check or bash change (#252)" {
    local before d="${ORCHESTRATOR_STATE_DIR}"
    make_state_changes_stub
    make_write_state
    make_digest_state_files
    before=$(print_changed_state)
    _log_capability_checks
    printf '2026-11-21\ncatch-up 2026-01-01\n' > "${TEST_TMP}/stdout-digest-due"
    LC_ALL=C.UTF-8
    rm -f "${TEST_TMP}/cmd_args"
    run --separate-stderr run_every_digest_state_change
    [ "${status}" -eq 0 ]
    [ "${output}" = "[2026-11-21"$'\n'"catch-up 2026-01-01]"$'\n'"marker 0"$'\n'"prune 0" ]
    [ "${stderr}" = "" ]
    [ "$(recorded_state_changes)" = "state digest-due --state-dir ${d} --owner owner --today 2026-11-28 --retention-days 30 --ctype C.UTF-8 --collate C.UTF-8
state save-digest-marker --state-dir ${d} --owner owner --day 2026-11-29
state prune-session-denials --state-dir ${d} --owner owner --today 2026-11-28 --retention-days 30" ]
    [ "$(print_changed_state)" = "${before}" ]
    [ ! -e "${TEST_TMP}/supports" ]
}

@test "a digest marker or prune the tool does not make warns, nothing done in bash, and the marker write returns 1 (#252)" {
    local tool_status before
    make_write_state
    for tool_status in 1 2 3 125 127; do
        rm -rf "${ORCHESTRATOR_STATE_DIR}" "${TEST_TMP}/cmd_args"
        make_state_changes_stub
        make_digest_state_files
        before=$(print_changed_state)
        printf '2026-11-21\n' > "${TEST_TMP}/stdout-digest-due"
        printf '%s' "${tool_status}" > "${TEST_TMP}/status-save-digest-marker"
        printf '%s' "${tool_status}" > "${TEST_TMP}/status-prune-session-denials"
        [ "${tool_status}" != 127 ] || ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
        run --separate-stderr run_every_digest_state_change
        [ "${status}" -eq 0 ]
        if [ "${tool_status}" = 127 ]; then
            [ "${output}" = $'[]\nmarker 1\nprune 0' ]
        else
            [ "${output}" = $'[2026-11-21]\nmarker 1\nprune 0' ]
        fi
        [ "$(grep -c "state save-digest-marker failed (exit ${tool_status}); taking the state change as not made" <<< "${stderr}")" -eq 1 ]
        [ "$(grep -c "state prune-session-denials failed (exit ${tool_status}); taking the state change as not made" <<< "${stderr}")" -eq 1 ]
        [[ "${stderr}" != *"in bash instead"* ]]
        [ "$(print_changed_state)" = "${before}" ]
    done
}

@test "the rollover stops at the first day whose marker the tool does not save, and still prunes (#252)" {
    make_state_changes_stub
    make_write_state
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/owner"
    orchestrator_today() { printf '2026-11-28\n'; }
    SESSION_DENIALS_RETENTION_DAYS=30
    LC_ALL=C.UTF-8
    # No session-denials file: each day has nothing to send, and only moves the marker
    printf '2026-11-25\n' > "${TEST_TMP}/stdout-digest-due"
    run --separate-stderr send_daily_digest_under_lock owner
    [ "${status}" -eq 0 ]
    [ "$(recorded_state_changes | grep -c '^state save-digest-marker ')" -eq 3 ]
    rm "${TEST_TMP}/cmd_args"
    printf '1' > "${TEST_TMP}/status-save-digest-marker"
    run --separate-stderr send_daily_digest_under_lock owner
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"fake-orchestrator state save-digest-marker failed (exit 1); taking the state change as not made"* ]]
    [[ "${stderr}" == *"Failed to write the daily digest marker ${ORCHESTRATOR_STATE_DIR}/owner/last-digest-sent: the digest may be sent again, stopping here until the next tick"* ]]
    [ "$(recorded_state_changes)" = "state digest-due --state-dir ${ORCHESTRATOR_STATE_DIR} --owner owner --today 2026-11-28 --retention-days 30 --ctype C.UTF-8 --collate C.UTF-8
state save-digest-marker --state-dir ${ORCHESTRATOR_STATE_DIR} --owner owner --day 2026-11-26
state prune-session-denials --state-dir ${ORCHESTRATOR_STATE_DIR} --owner owner --today 2026-11-28 --retention-days 30" ]
    [[ "${output}" == *"no session record for 2026-11-25 or 2026-11-24, nothing to send"* ]]
    [[ "${output}" != *"2026-11-26 or"* ]]
}

@test "the rollover takes its first day and catch-up line from the tool, and stops when it cannot work out yesterday (#252)" {
    make_state_changes_stub
    make_write_state
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/owner"
    orchestrator_today() { printf '2026-11-28\n'; }
    send_daily_digest_for_day() { printf 'day %s\n' "$3"; }
    SESSION_DENIALS_RETENTION_DAYS=2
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

# The per-item state directories (#252): a transcript and a CodeGraph index directory made, then the pivot's links
run_every_state_directory_change() {
    umask 022
    ensure_item_state_dir "${SESSION_BASE_DIR}/transcripts/Issue_3"
    ensure_item_state_dir "${SESSION_BASE_DIR}/codegraph/Issue_3" quiet
    link_pivot_pr_transcripts 5 12
    link_pivot_pr_codegraph_index 5 12
}

# Each argument list run_every_state_directory_change hands the tool, one a line
expected_state_directory_changes() {
    local s="${SESSION_BASE_DIR}"
    printf '%s\n' \
        "state ensure-item-dir --dir ${s}/transcripts/Issue_3" \
        "state ensure-item-dir --dir ${s}/codegraph/Issue_3" \
        "state link-pivot-dir --issue-dir ${s}/transcripts/Issue_5 --pr-dir ${s}/transcripts/PullRequest_12 --activity ${s}/transcripts/Issue_5/.orchestrator-last-pivot" \
        "state link-pivot-dir --issue-dir ${s}/codegraph/Issue_5 --pr-dir ${s}/codegraph/PullRequest_12 --activity ${s}/codegraph/Issue_5"
}

# Every path under SESSION_BASE_DIR, sorted: type, mode, path, and a link's target after the colon
print_state_directories() {
    (cd "${SESSION_BASE_DIR}" && find . -mindepth 1 -printf '%y %m %p:%l\n' | LC_ALL=C sort)
}

# What bash left, and the tool stub's stand-ins leave: both roots and directories the owner's only, the transcript
# pivot's activity file and both links
BASH_STATE_DIRECTORIES="d 700 ./codegraph:
d 700 ./codegraph/Issue_3:
d 700 ./codegraph/Issue_5:
d 700 ./transcripts:
d 700 ./transcripts/Issue_3:
d 700 ./transcripts/Issue_5:
f 644 ./transcripts/Issue_5/.orchestrator-last-pivot:
l 777 ./codegraph/PullRequest_12:Issue_5
l 777 ./transcripts/PullRequest_12:Issue_5"

@test "the per-item state directories ask ORCHESTRATOR_CMD state with their paths, with no capability check or bash step (#252)" {
    make_state_changes_stub
    make_write_state
    mkdir -p "${SESSION_BASE_DIR}"
    _log_capability_checks
    run --separate-stderr run_every_state_directory_change
    [ "${status}" -eq 0 ]
    [ "${output}" = "" ]
    [ "${stderr}" = "" ]
    [ "$(recorded_state_changes)" = "$(expected_state_directory_changes)" ]
    # The stand-in makes nothing, and nor does bash
    [ "$(print_state_directories)" = "" ]
    [ ! -e "${TEST_TMP}/supports" ]
}

@test "the tool stub's stand-ins for the per-item state directories leave what bash left (#252)" {
    make_write_state
    mkdir -p "${SESSION_BASE_DIR}"
    run --separate-stderr run_every_state_directory_change
    [ "${status}" -eq 0 ]
    [ "${output}" = "" ]
    [ "${stderr}" = "" ]
    [ "$(tool_stub_calls)" = "$(expected_state_directory_changes)" ]
    [ "$(print_state_directories | LC_ALL=C sort -k3)" = "$(LC_ALL=C sort -k3 <<< "${BASH_STATE_DIRECTORIES}")" ]
}

@test "ensure_item_state_dir returns 1 on any exit but 0, shows the tool's stderr and warns, making nothing in bash (#252)" {
    local tool_status dir
    make_write_state
    dir="${SESSION_BASE_DIR}/transcripts/Issue_3"
    for tool_status in 1 2 3 125 126 127 130; do
        rm -rf "${ORCHESTRATOR_STATE_DIR}" "${TEST_TMP}/cmd_args"
        make_state_changes_stub
        printf '%s' "${tool_status}" > "${TEST_TMP}/status"
        [ "${tool_status}" != 127 ] || ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
        run --separate-stderr ensure_item_state_dir "${dir}"
        [ "${status}" -eq 1 ]
        [ "${output}" = "" ]
        [[ "${stderr}" == *"state ensure-item-dir failed (exit ${tool_status}); taking the state change as not made" ]]
        [ "${tool_status}" = 127 ] || [[ "${stderr}" == "tool stderr"$'\n'* ]]
        [ "${tool_status}" = 127 ] || [ "$(recorded_state_changes)" = "state ensure-item-dir --dir ${dir}" ]
        [ ! -e "${ORCHESTRATOR_STATE_DIR}" ]
    done
}

@test "ensure_item_state_dir quiet hides the tool's stderr, and warns only when the tool itself failed (#252)" {
    local tool_status dir
    make_write_state
    dir="${SESSION_BASE_DIR}/codegraph/Issue_3"
    for tool_status in 1 2 3 125 126 127 130; do
        rm -rf "${ORCHESTRATOR_STATE_DIR}" "${TEST_TMP}/cmd_args"
        make_state_changes_stub
        printf '%s' "${tool_status}" > "${TEST_TMP}/status"
        [ "${tool_status}" != 127 ] || ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
        run --separate-stderr ensure_item_state_dir "${dir}" quiet
        [ "${status}" -eq 1 ]
        [ "${output}" = "" ]
        if [ "${tool_status}" = 1 ]; then
            # A step failed, as mkdir or chmod would have: the caller warns
            [ "${stderr}" = "" ]
        else
            [[ "${stderr}" == "! "*"state ensure-item-dir failed (exit ${tool_status}); taking the state change as not made" ]]
            [[ "${stderr}" != *"tool stderr"* ]]
        fi
        [ ! -e "${ORCHESTRATOR_STATE_DIR}" ]
    done
    # Exit 0: made, silently
    rm -f "${TEST_TMP}/status"
    make_state_changes_stub
    run --separate-stderr ensure_item_state_dir "${dir}" quiet
    [ "${status}" -eq 0 ]
    [ "${output}" = "" ]
    [ "${stderr}" = "" ]
}

@test "the pivot shows the line bash showed for each word the tool prints, in order (#252)" {
    local s
    make_state_changes_stub
    make_write_state
    s="${SESSION_BASE_DIR}"
    printf 'kept\n' > "${TEST_TMP}/stdout-link-pivot-dir"
    run --separate-stderr link_pivot_pr_transcripts 5 12
    [ "${status}" -eq 0 ]
    [ "${output}" = $'\n'"→ PR #12 already has transcripts of its own at ${s}/transcripts/PullRequest_12, so they are kept and not linked to Issue #5" ]
    [ "${stderr}" = "" ]
    run --separate-stderr link_pivot_pr_codegraph_index 5 12
    [ "${output}" = $'\n'"→ PR #12 already has CodeGraph index files of its own at ${s}/codegraph/PullRequest_12, so they are kept and not linked to Issue #5" ]
    printf 'issue-dir-failed\n' > "${TEST_TMP}/stdout-link-pivot-dir"
    run --separate-stderr link_pivot_pr_transcripts 5 12
    [ "${status}" -eq 0 ]
    [ "${output}" = "" ]
    [ "${stderr}" = "! Failed to create transcript directory ${s}/transcripts/Issue_5, so PR #12 transcripts will not be linked to Issue #5" ]
    printf 'remove-failed\n' > "${TEST_TMP}/stdout-link-pivot-dir"
    run --separate-stderr link_pivot_pr_codegraph_index 5 12
    [ "${stderr}" = "! Failed to remove empty CodeGraph index directory ${s}/codegraph/PullRequest_12, so PR #12 CodeGraph index files will not be linked to Issue #5" ]
    printf 'link-failed\n' > "${TEST_TMP}/stdout-link-pivot-dir"
    run --separate-stderr link_pivot_pr_transcripts 5 12
    [ "${stderr}" = "! Failed to link PR #12 transcripts to Issue #5, so they will be kept in a directory of their own" ]
    # Several words: each line, in the tool's order
    printf 'activity-failed\nkept\n' > "${TEST_TMP}/stdout-link-pivot-dir"
    run --separate-stderr link_pivot_pr_transcripts 5 12
    [ "${status}" -eq 0 ]
    [ "${stderr}" = "! Failed to record pivot activity in ${s}/transcripts/Issue_5, so Issue #5 transcripts may be purged as idle" ]
    [ "${output}" = $'\n'"→ PR #12 already has transcripts of its own at ${s}/transcripts/PullRequest_12, so they are kept and not linked to Issue #5" ]
    printf 'activity-failed\nlink-failed\n' > "${TEST_TMP}/stdout-link-pivot-dir"
    run --separate-stderr link_pivot_pr_codegraph_index 5 12
    [ "$(grep '^! ' <<< "${stderr}")" = "! Failed to record pivot activity in ${s}/codegraph/Issue_5, so Issue #5 CodeGraph index files may be purged as idle
! Failed to link PR #12 CodeGraph index files to Issue #5, so they will be kept in a directory of their own" ]
    # Nothing printed: every step worked, or it stopped quietly
    rm "${TEST_TMP}/stdout-link-pivot-dir"
    run --separate-stderr link_pivot_pr_transcripts 5 12
    [ "${status}" -eq 0 ]
    [ "${output}" = "" ]
    [ "${stderr}" = "" ]
    # Each pivot asked the tool once, and nothing else
    [ "$(recorded_state_changes | cut -d ' ' -f 1-2 | sort -u)" = "state link-pivot-dir" ]
    [ "$(recorded_state_changes | wc -l)" -eq 8 ]
    [ ! -e "${SESSION_BASE_DIR}" ]
}

@test "the pivot warns once for each word it does not know, and still shows the ones it does (#252)" {
    make_state_changes_stub
    make_write_state
    printf 'linked\nkept\n' > "${TEST_TMP}/stdout-link-pivot-dir"
    run --separate-stderr link_pivot_pr_transcripts 5 12
    [ "${status}" -eq 0 ]
    [ "${stderr}" = "! fake-orchestrator state link-pivot-dir printed 'linked', which this checkout does not know, linking PR #12 transcripts to Issue #5" ]
    [[ "${output}" == *"→ PR #12 already has transcripts of its own at "* ]]
}

@test "a pivot the tool does not take warns naming the exit status and returns 0, nothing done in bash (#252)" {
    local tool_status
    make_write_state
    for tool_status in 1 2 3 125 126 127 130; do
        rm -rf "${ORCHESTRATOR_STATE_DIR}" "${TEST_TMP}/cmd_args"
        make_state_changes_stub
        printf '%s' "${tool_status}" > "${TEST_TMP}/status"
        # Words printed with a failure are not read
        printf 'kept\n' > "${TEST_TMP}/stdout-link-pivot-dir"
        [ "${tool_status}" != 127 ] || ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
        run --separate-stderr link_pivot_pr_transcripts 5 12
        [ "${status}" -eq 0 ]
        [ "${output}" = "" ]
        [[ "${stderr}" == *"state link-pivot-dir failed (exit ${tool_status}), so PR #12 transcripts may not be linked to Issue #5 and may be kept in a directory of their own" ]]
        [ "$(grep -c '^! ' <<< "${stderr}")" -eq 1 ]
        # Asked once; the Issue's directory is not made by another call or in bash
        [ "${tool_status}" = 127 ] || [ "$(recorded_state_changes | wc -l)" -eq 1 ]
        [ ! -e "${ORCHESTRATOR_STATE_DIR}" ]
    done
}

@test "the CodeGraph mount fails closed: no mount when the tool does not make the index directory, the tool's stderr hidden (#252)" {
    local tool_status index_dir
    make_write_state
    mkdir -p "${SESSION_BASE_DIR}"
    checkout_tracks_codegraph() { return 1; }
    index_dir="${SESSION_BASE_DIR}/codegraph/PullRequest_7"
    for tool_status in 1 3 125; do
        make_state_changes_stub
        printf '%s' "${tool_status}" > "${TEST_TMP}/status"
        PODMAN_RUN_ARGS=()
        add_codegraph_index_podman_args PullRequest 7 2> "${TEST_TMP}/stderr"
        [ "${#PODMAN_RUN_ARGS[@]}" -eq 0 ]
        [ "$(grep -c "Failed to create CodeGraph index directory: ${index_dir} - this session's index will not be kept" "${TEST_TMP}/stderr")" -eq 1 ]
        ! grep -q 'tool stderr' "${TEST_TMP}/stderr"
        if [ "${tool_status}" = 1 ]; then
            [ "$(grep -c '^! ' "${TEST_TMP}/stderr")" -eq 1 ]
        else
            grep -q "fake-orchestrator state ensure-item-dir failed (exit ${tool_status}); taking the state change as not made" "${TEST_TMP}/stderr"
        fi
        [ ! -e "${index_dir}" ]
    done
    # Made: mounted
    rm -f "${TEST_TMP}/status"
    mkdir -p "${index_dir}"
    PODMAN_RUN_ARGS=()
    add_codegraph_index_podman_args PullRequest 7
    [ "${PODMAN_RUN_ARGS[*]}" = "--volume ${index_dir}:${CONTAINER_REPO_PATH}/.codegraph:rw" ]
}
