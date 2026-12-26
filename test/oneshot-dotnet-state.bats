#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here
# shellcheck disable=SC2329  # functions overridden in @test bodies are called by the functions under test

# The lib/state reads and the .NET tool (#252): every read-only lib/state query asks ORCHESTRATOR_CMD state, with no
# switch since slice 88 of ~108 deleted the area's (test/oneshot-dotnet-state-writes.bats covers the writes and the
# per-item directories, which also always ask the tool; test/oneshot-dotnet-project-cache.bats covers the project
# cache's read and write). The per-item counter and marker reads (load_infra_failure_count, load_pr_invocation_counts,
# load_issue_invocation_counts, load_env_unblock_attempts, runaway_blocked_marked, issue_plan_block_marked,
# issue_blocked_replan_marked and background_stall_marked) have done so since slice 82 of ~105 deleted their switch
# and bash, load_last_diagnostic, load_precheck_result, pull_duration_baseline and is_owner_rate_limited since slice
# 83 of ~106, and the daily digest's summarise_session_denials_day and daily_digest_first_due_day since slice 84 of
# ~107: a non-answer warns and returns 2 (unknown), and each caller fails closed, which the last tests here check.
# the shell parity tests (deleted) checked what the tool prints and returns.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# A stand-in for the tool: appends its arguments to ${TEST_TMP}/cmd_args (one a line, then ---), writes "tool stderr"
# to stderr only when it fails, prints ${TEST_TMP}/answer and exits with ${TEST_TMP}/status (0 when absent), or with
# ${TEST_TMP}/status-<command> for that state command. It changes no state file.
make_state_cmd_stub() {
    make_stub_multiline fake-orchestrator \
        '{ printf "%s\n" "$@"; printf -- "---\n"; } >> "${TEST_TMP}/cmd_args"' \
        'if [ -f "${TEST_TMP}/answer" ]; then cat "${TEST_TMP}/answer"; fi' \
        'status=0' \
        'if [ -f "${TEST_TMP}/status" ]; then status=$(cat "${TEST_TMP}/status"); fi' \
        'if [ -f "${TEST_TMP}/status-$2" ]; then status=$(cat "${TEST_TMP}/status-$2"); fi' \
        'case "${status}" in 0 | 1 | 4) ;; *) printf "tool stderr\n" >&2 ;; esac' \
        'exit "${status}"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

_tool_answers() {
    printf '%s' "$1" > "${TEST_TMP}/answer"
    printf '%s' "$2" > "${TEST_TMP}/status"
}

# State files every bash query answers from: SESSION_BASE_DIR and the owner's directory under ORCHESTRATOR_STATE_DIR
make_bash_state() {
    OWNER=owner
    REPO=repo
    REPO_FULL=owner/repo
    SESSION_BASE_DIR="${ORCHESTRATOR_STATE_DIR}/owner/repo"
    mkdir -p "${SESSION_BASE_DIR}"
    printf '2\n' > "${SESSION_BASE_DIR}/PullRequest_7.infra-failures"
    printf '5 3\n' > "${SESSION_BASE_DIR}/PullRequest_7.invocations"
    printf '6\n' > "${SESSION_BASE_DIR}/Issue_9.invocations"
    printf '1\n' > "${SESSION_BASE_DIR}/PullRequest_7.env-unblocks"
    : > "${SESSION_BASE_DIR}/Issue_9.plan-block"
    : > "${SESSION_BASE_DIR}/PullRequest_7.background-stall"
    printf 'bash diagnostic' > "${SESSION_BASE_DIR}/PullRequest_7.last-diagnostic"
    printf 'abc\npass\n' > "${SESSION_BASE_DIR}/PullRequest_7.precheck"
    printf '10\n20\n30\n40\n50\n' > "${ORCHESTRATOR_STATE_DIR}/owner/pull-durations"
    printf '99999999999\n' > "${ORCHESTRATOR_STATE_DIR}/owner/rate-limit"
    printf 'ts\towner/repo\tIssue\t9\t1\t0\t0\tcat\n' > "${ORCHESTRATOR_STATE_DIR}/owner/session-denials.2026-11-24"
    printf '2026-11-20\n' > "${ORCHESTRATOR_STATE_DIR}/owner/last-digest-sent"
}

# Runs the daily digest's two reads once each (the session-denials summary of 2026-11-24 and the first day due on
# 2026-11-28), printing one line each: what it printed (a newline as |), then its status
run_digest_reads() {
    local text status
    status=0
    text=$(summarise_session_denials_day "${ORCHESTRATOR_STATE_DIR}/owner/session-denials.2026-11-24") || status=$?
    printf 'summary [%s] %s\n' "${text//$'\n'/|}" "${status}"
    status=0
    text=$(daily_digest_first_due_day owner 2026-11-28) || status=$?
    printf 'due [%s] %s\n' "${text//$'\n'/|}" "${status}"
}

# Runs each of the other reads that always ask the tool once (the last diagnostic, the pre-check result, the
# pull-duration baseline and the rate-limit check), printing one line each: what it printed, then its status
run_other_tool_reads() {
    printf 'diagnostic [%s] %s\n' "$(load_last_diagnostic PullRequest 7)" "$?"
    printf 'precheck [%s] %s\n' "$(load_precheck_result PullRequest_7 abc)" "$?"
    printf 'baseline [%s] %s\n' "$(pull_duration_baseline)" "$?"
    local status=0
    is_owner_rate_limited || status=$?
    printf 'rate-limited %s\n' "${status}"
}

# Runs each per-item read that always asks the tool once (the status of each runs with set -e off), printing one line
# each: what it set, then its status
run_item_state_reads() {
    local status
    status=0
    load_infra_failure_count PullRequest 7 || status=$?
    printf 'infra %s %s\n' "${INFRA_FAILURE_COUNT}" "${status}"
    status=0
    load_pr_invocation_counts 7 || status=$?
    printf 'pr %s/%s %s\n' "${PR_INVOCATION_TOTAL}" "${PR_INVOCATION_IDLE}" "${status}"
    status=0
    load_issue_invocation_counts 9 || status=$?
    printf 'issue %s/%s %s\n' "${ISSUE_INVOCATION_TOTAL}" "${ISSUE_INVOCATION_IDLE}" "${status}"
    status=0
    load_env_unblock_attempts 7 || status=$?
    printf 'env %s %s\n' "${ENV_UNBLOCK_ATTEMPTS}" "${status}"
    status=0
    runaway_blocked_marked PullRequest 7 || status=$?
    printf 'runaway-blocked %s\n' "${status}"
    status=0
    issue_plan_block_marked 9 || status=$?
    printf 'plan-block %s\n' "${status}"
    status=0
    issue_blocked_replan_marked 9 || status=$?
    printf 'blocked-replan %s\n' "${status}"
    status=0
    background_stall_marked PullRequest 7 || status=$?
    printf 'background-stall %s\n' "${status}"
}

# The tool calls of the four counter reads, as the tool stub logs them, for the locale the caller set
_counter_read_calls() {
    load_infra_failure_count PullRequest 7
    load_pr_invocation_counts 7
    load_issue_invocation_counts 9
    load_env_unblock_attempts 7
    tool_stub_calls
}

@test "the session-denials summary and digest-due reads ask ORCHESTRATOR_CMD state with no capability check (#252)" {
    local o="${ORCHESTRATOR_STATE_DIR}"
    make_bash_state
    ORCHESTRATOR_CMD_CHECKED=1
    ORCHESTRATOR_CMD_CAPABILITIES=$'\n''state save-project-cache'$'\n'
    LC_ALL=C.UTF-8
    : > "${TOOL_STUB_DIR}/calls"
    run --separate-stderr run_digest_reads
    [ "${status}" -eq 0 ]
    [ "${stderr}" = "" ]
    # The stub's stand-ins read the files make_bash_state wrote
    [ "${output}" = 'summary [{"sessions":1,"denials":1,"stalled":0,"quits":0,"repos":[{"repo":"owner/repo","sessions":1,"denials":1,"stalled":0}],"top_commands":[{"name":"cat","count":1}]}] 0
due [2026-11-20] 0' ]
    [ "$(tool_stub_calls)" = "state session-denials-summary --file ${o}/owner/session-denials.2026-11-24
state digest-due --state-dir ${o} --owner owner --today 2026-11-28 --retention-days 30 --ctype C.UTF-8 --collate C.UTF-8" ]
}

@test "the digest-due read passes the shell's effective LC_CTYPE and LC_COLLATE as --ctype and --collate (#252)" {
    local d none=""
    make_bash_state
    d="digest-due --state-dir ${ORCHESTRATOR_STATE_DIR} --owner owner --today 2026-11-28 --retention-days 30"
    unset LC_ALL LC_CTYPE LC_COLLATE
    LC_CTYPE=C.UTF-8
    LANG=C
    daily_digest_first_due_day owner 2026-11-28 > /dev/null
    [ "$(tool_stub_calls)" = "state ${d} --ctype C.UTF-8 --collate C" ]
    : > "${TOOL_STUB_DIR}/calls"
    unset LC_CTYPE
    LC_COLLATE=POSIX
    LANG=C.UTF-8
    daily_digest_first_due_day owner 2026-11-28 > /dev/null
    [ "$(tool_stub_calls)" = "state ${d} --ctype C.UTF-8 --collate POSIX" ]
    : > "${TOOL_STUB_DIR}/calls"
    LC_ALL=C
    LC_CTYPE=C.UTF-8
    daily_digest_first_due_day owner 2026-11-28 > /dev/null
    [ "$(tool_stub_calls)" = "state ${d} --ctype C --collate C" ]
    : > "${TOOL_STUB_DIR}/calls"
    unset LC_ALL LC_CTYPE LC_COLLATE LANG
    daily_digest_first_due_day owner 2026-11-28 > /dev/null
    [ "$(tool_stub_calls)" = "state ${d} --ctype  --collate ${none}" ]
    # SESSION_DENIALS_RETENTION_DAYS goes as --retention-days
    : > "${TOOL_STUB_DIR}/calls"
    SESSION_DENIALS_RETENTION_DAYS=7
    daily_digest_first_due_day owner 2026-11-28 > /dev/null
    [[ "$(tool_stub_calls)" == "state digest-due "*" --retention-days 7 --ctype "* ]]
}

@test "each per-item read asks ORCHESTRATOR_CMD state with no capability check (#252)" {
    make_bash_state
    ORCHESTRATOR_CMD_CHECKED=1
    ORCHESTRATOR_CMD_CAPABILITIES=$'\n''state rate-limit'$'\n'
    LC_ALL=C.UTF-8
    : > "${TOOL_STUB_DIR}/calls"
    run --separate-stderr run_item_state_reads
    [ "${status}" -eq 0 ]
    [ "${stderr}" = "" ]
    # The stub's stand-ins read the files make_bash_state wrote
    [ "${output}" = "infra 2 0
pr 5/3 0
issue 6/0 0
env 1 0
runaway-blocked 1
plan-block 0
blocked-replan 1
background-stall 0" ]
    [ "$(tool_stub_calls)" = "state infra-failures --session-dir ${SESSION_BASE_DIR} --type PullRequest --id 7 --ctype C.UTF-8 --collate C.UTF-8
state invocations --session-dir ${SESSION_BASE_DIR} --type PullRequest --id 7 --ctype C.UTF-8 --collate C.UTF-8
state invocations --session-dir ${SESSION_BASE_DIR} --type Issue --id 9 --ctype C.UTF-8 --collate C.UTF-8
state env-unblock-attempts --session-dir ${SESSION_BASE_DIR} --id 7 --ctype C.UTF-8 --collate C.UTF-8
state marker --session-dir ${SESSION_BASE_DIR} --type PullRequest --id 7 --kind runaway-blocked
state marker --session-dir ${SESSION_BASE_DIR} --type Issue --id 9 --kind plan-block
state marker --session-dir ${SESSION_BASE_DIR} --type Issue --id 9 --kind blocked-replan
state marker --session-dir ${SESSION_BASE_DIR} --type PullRequest --id 7 --kind background-stall" ]
}

@test "the counter reads pass the shell's effective LC_CTYPE and LC_COLLATE as --ctype and --collate (#252)" {
    local s
    make_bash_state
    s="--session-dir ${SESSION_BASE_DIR}"
    unset LC_ALL LC_CTYPE LC_COLLATE
    LC_CTYPE=C.UTF-8
    LANG=C
    [ "$(_counter_read_calls)" = "state infra-failures ${s} --type PullRequest --id 7 --ctype C.UTF-8 --collate C
state invocations ${s} --type PullRequest --id 7 --ctype C.UTF-8 --collate C
state invocations ${s} --type Issue --id 9 --ctype C.UTF-8 --collate C
state env-unblock-attempts ${s} --id 7 --ctype C.UTF-8 --collate C" ]
    : > "${TOOL_STUB_DIR}/calls"
    unset LC_CTYPE
    LC_COLLATE=POSIX
    LANG=C.UTF-8
    [ "$(_counter_read_calls | head -n 1)" = "state infra-failures ${s} --type PullRequest --id 7 --ctype C.UTF-8 --collate POSIX" ]
    : > "${TOOL_STUB_DIR}/calls"
    LC_ALL=C
    LC_CTYPE=C.UTF-8
    [ "$(_counter_read_calls | head -n 1)" = "state infra-failures ${s} --type PullRequest --id 7 --ctype C --collate C" ]
    : > "${TOOL_STUB_DIR}/calls"
    unset LC_ALL LC_CTYPE LC_COLLATE LANG
    [ "$(_counter_read_calls | head -n 1)" = "state infra-failures ${s} --type PullRequest --id 7 --ctype  --collate " ]
}

@test "a per-item read warns and returns 2 with its globals at 0, reading nothing in bash, when ORCHESTRATOR_CMD gives no answer (#252)" {
    local exit_code
    make_bash_state
    : > "${SESSION_BASE_DIR}/PullRequest_7.runaway-blocked"
    for exit_code in 2 3 5 125 130 143; do
        tool_stub_answer "${exit_code}" "9 9" state
        run --separate-stderr run_item_state_reads
        [ "${status}" -eq 0 ]
        [ "${output}" = "infra 0 2
pr 0/0 2
issue 0/0 2
env 0 2
runaway-blocked 2
plan-block 2
blocked-replan 2
background-stall 2" ]
        [[ "${stderr}" == *"orchestrator-tool-stub state infra-failures failed (exit ${exit_code}); taking its answer as unknown"* ]]
        [[ "${stderr}" == *"orchestrator-tool-stub state env-unblock-attempts failed (exit ${exit_code}); taking its answer as unknown"* ]]
        [ "$(grep -c "state invocations failed (exit ${exit_code}); taking its answer as unknown" <<< "${stderr}")" -eq 2 ]
        [ "$(grep -c "state marker failed (exit ${exit_code}); taking its answer as unknown" <<< "${stderr}")" -eq 4 ]
        [ "$(grep -c '^! ' <<< "${stderr}")" -eq 8 ]
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr run_item_state_reads
    [ "${output}" = "infra 0 2
pr 0/0 2
issue 0/0 2
env 0 2
runaway-blocked 2
plan-block 2
blocked-replan 2
background-stall 2" ]
    [[ "${stderr}" == *"no-such-tool state marker failed (exit 127); taking its answer as unknown"* ]]
    [[ "${stderr}" != *"in bash instead"* ]]
}

@test "the queries take the tool's answer: its text byte for byte, trailing newlines kept, and its status (#252)" {
    make_state_cmd_stub
    make_bash_state
    local text
    _tool_answers "12" 0
    load_infra_failure_count PullRequest 7
    [ "${INFRA_FAILURE_COUNT}" = 12 ]
    load_env_unblock_attempts 7
    [ "${ENV_UNBLOCK_ATTEMPTS}" = 12 ]
    _tool_answers "8 4" 0
    load_pr_invocation_counts 7
    [ "${PR_INVOCATION_TOTAL}" = 8 ]
    [ "${PR_INVOCATION_IDLE}" = 4 ]
    load_issue_invocation_counts 9
    [ "${ISSUE_INVOCATION_TOTAL}" = 8 ]
    [ "${ISSUE_INVOCATION_IDLE}" = 4 ]
    _tool_answers $'tool diagnostic\n\n' 0
    text=$(
        load_last_diagnostic PullRequest 7
        printf x
    )
    [ "${text}" = $'tool diagnostic\n\nx' ]
    _tool_answers $'15\n' 0
    text=$(
        pull_duration_baseline
        printf x
    )
    [ "${text}" = $'15\nx' ]
    _tool_answers "" 1
    run --separate-stderr pull_duration_baseline
    [ "${status}" -eq 1 ]
    [ "${output}" = "" ]
    run --separate-stderr issue_blocked_replan_marked 9
    [ "${status}" -eq 1 ]
    run --separate-stderr load_precheck_result PullRequest_7 abc
    [ "${status}" -eq 1 ]
    [ "${output}" = "" ]
    _tool_answers "" 0
    issue_blocked_replan_marked 3
    _tool_answers "fail" 0
    [ "$(load_precheck_result main abc)" = fail ]
    _tool_answers "null" 0
    [ "$(summarise_session_denials_day "${ORCHESTRATOR_STATE_DIR}/owner/session-denials.2026-11-24")" = null ]
    _tool_answers $'{"sessions":0}\n\n' 0
    text=$(
        summarise_session_denials_day "${ORCHESTRATOR_STATE_DIR}/owner/session-denials.2026-11-24"
        printf x
    )
    [ "${text}" = $'{"sessions":0}\n\nx' ]
    _tool_answers "" 1
    run --separate-stderr summarise_session_denials_day "${ORCHESTRATOR_STATE_DIR}/owner/session-denials.2026-11-24"
    [ "${status}" -eq 1 ]
    [ "${output}" = "" ]
    [ "${stderr}" = "" ]
    _tool_answers $'2026-11-21\ncatch-up 2026-01-01\n' 0
    text=$(
        daily_digest_first_due_day owner 2026-11-28
        printf x
    )
    [ "${text}" = $'2026-11-21\ncatch-up 2026-01-01\nx' ]
    _tool_answers "" 0
    run --separate-stderr daily_digest_first_due_day owner 2026-11-28
    [ "${status}" -eq 0 ]
    [ "${output}" = "" ]
    _tool_answers "" 1
    run --separate-stderr daily_digest_first_due_day owner 2026-11-28
    [ "${status}" -eq 1 ]
    [ "${output}" = "" ]
    [ "${stderr}" = "" ]
}

@test "is_owner_rate_limited keeps the rate-limit file on the tool's 0 and 1 and has the tool remove it on its 4 (#252)" {
    make_state_cmd_stub
    make_bash_state
    _tool_answers "" 0
    run --separate-stderr is_owner_rate_limited
    [ "${status}" -eq 0 ]
    [ -f "${ORCHESTRATOR_STATE_DIR}/owner/rate-limit" ]
    _tool_answers "" 1
    run --separate-stderr is_owner_rate_limited
    [ "${status}" -eq 1 ]
    [ -f "${ORCHESTRATOR_STATE_DIR}/owner/rate-limit" ]
    _tool_answers "" 4
    printf '0' > "${TEST_TMP}/status-clear-rate-limit"
    run --separate-stderr is_owner_rate_limited
    [ "${status}" -eq 1 ]
    [ "${stderr}" = "" ]
    [ "$(tail -n 7 "${TEST_TMP}/cmd_args" | head -n 6)" = "state
clear-rate-limit
--state-dir
${ORCHESTRATOR_STATE_DIR}
--owner
owner" ]
    # The stand-in removes nothing, and nor does bash, whatever the tool's status (since slice 86 of ~108)
    [ -f "${ORCHESTRATOR_STATE_DIR}/owner/rate-limit" ]
    printf '3' > "${TEST_TMP}/status-clear-rate-limit"
    run --separate-stderr is_owner_rate_limited
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"state clear-rate-limit failed (exit 3); taking the state change as not made"* ]]
    [ -f "${ORCHESTRATOR_STATE_DIR}/owner/rate-limit" ]
}

@test "the session-denials summary and digest-due reads warn and return 2, printing nothing, when ORCHESTRATOR_CMD gives no answer (#252)" {
    local exit_code
    make_bash_state
    for exit_code in 2 3 4 5 125 126 127 130 143; do
        tool_stub_answer "${exit_code}" "wrong" state
        run --separate-stderr run_digest_reads
        [ "${status}" -eq 0 ]
        [ "${output}" = "summary [] 2
due [] 2" ]
        [[ "${stderr}" == *"orchestrator-tool-stub state session-denials-summary failed (exit ${exit_code}); taking its answer as unknown"* ]]
        [[ "${stderr}" == *"orchestrator-tool-stub state digest-due failed (exit ${exit_code}); taking its answer as unknown"* ]]
        [ "$(grep -c '^! ' <<< "${stderr}")" -eq 2 ]
    done
    # A tool killed by a signal
    tool_stub_answer_run 'kill -TERM $$' state
    run --separate-stderr run_digest_reads
    [ "${output}" = "summary [] 2
due [] 2" ]
    [[ "${stderr}" == *"state session-denials-summary failed (exit 143); taking its answer as unknown"* ]]
    [[ "${stderr}" == *"state digest-due failed (exit 143); taking its answer as unknown"* ]]
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr run_digest_reads
    [ "${output}" = "summary [] 2
due [] 2" ]
    [[ "${stderr}" == *"no-such-tool state session-denials-summary failed (exit 127); taking its answer as unknown"* ]]
    [[ "${stderr}" == *"no-such-tool state digest-due failed (exit 127); taking its answer as unknown"* ]]
    [[ "${stderr}" != *"in bash instead"* ]]
    : > "${TEST_TMP}/not-executable"
    ORCHESTRATOR_CMD="${TEST_TMP}/not-executable"
    run --separate-stderr run_digest_reads
    [ "${output}" = "summary [] 2
due [] 2" ]
    [[ "${stderr}" == *"not-executable state digest-due failed (exit 126); taking its answer as unknown"* ]]
}

@test "pull_duration_exceeds_baseline and mark_capped_block_for_forgiveness use the tool's answers (#252)" {
    make_state_cmd_stub
    make_bash_state
    LC_ALL=C.UTF-8
    PULL_DURATION_THRESHOLD_MULTIPLIER=3
    _tool_answers $'10\n' 0
    [ "$(pull_duration_exceeds_baseline 31)" = 10 ]
    run pull_duration_exceeds_baseline 30
    [ "${status}" -eq 1 ]
    MAX_PR_TOTAL_INVOCATIONS=50
    MAX_PR_IDLE_INVOCATIONS=5
    _tool_answers "1 5" 0
    mark_capped_block_for_forgiveness PullRequest 7 owner/repo
    # At the idle cap the marker is asked of the tool too, which the stand-in leaves unmade
    [ "$(tail -n 11 "${TEST_TMP}/cmd_args" | head -n 2)" = $'state\nmark' ]
    [ "$(tail -n 2 "${TEST_TMP}/cmd_args")" = $'runaway-blocked\n---' ]
    _tool_answers "1 4" 0
    mark_capped_block_for_forgiveness PullRequest 8 owner/repo
    [ "$(tail -n 6 "${TEST_TMP}/cmd_args")" = $'8\n--ctype\nC.UTF-8\n--collate\nC.UTF-8\n---' ]
    [ "$(grep -c '^runaway-blocked$' "${TEST_TMP}/cmd_args")" -eq 1 ]
    [ ! -e "${SESSION_BASE_DIR}/PullRequest_8.runaway-blocked" ]
}

@test "the last diagnostic, pre-check, pull-duration baseline and rate-limit reads ask ORCHESTRATOR_CMD state with no capability check (#252)" {
    make_bash_state
    ORCHESTRATOR_CMD_CHECKED=1
    ORCHESTRATOR_CMD_CAPABILITIES=$'\n''state save-project-cache'$'\n'
    PULL_DURATION_MIN_SAMPLES=4
    LC_ALL=C.UTF-8
    : > "${TOOL_STUB_DIR}/calls"
    run --separate-stderr run_other_tool_reads
    [ "${status}" -eq 0 ]
    [ "${stderr}" = "" ]
    # The stub's stand-ins read the files make_bash_state wrote
    [ "${output}" = "diagnostic [bash diagnostic] 0
precheck [pass] 0
baseline [30] 0
rate-limited 0" ]
    [ "$(tool_stub_calls)" = "state last-diagnostic --session-dir ${SESSION_BASE_DIR} --type PullRequest --id 7
state precheck-result --session-dir ${SESSION_BASE_DIR} --key PullRequest_7 --sha abc --ctype C.UTF-8 --collate C.UTF-8
state pull-duration-baseline --state-dir ${ORCHESTRATOR_STATE_DIR} --owner owner --min-samples 4
state rate-limit --state-dir ${ORCHESTRATOR_STATE_DIR} --owner owner --ctype C.UTF-8 --collate C.UTF-8" ]
}

@test "the rate-limit and pre-check reads pass the shell's effective LC_CTYPE and LC_COLLATE as --ctype and --collate (#252)" {
    local o p none=""
    make_bash_state
    o="--state-dir ${ORCHESTRATOR_STATE_DIR} --owner owner"
    p="--session-dir ${SESSION_BASE_DIR} --key PullRequest_7 --sha abc"
    unset LC_ALL LC_CTYPE LC_COLLATE
    LC_CTYPE=C.UTF-8
    LANG=C
    is_owner_rate_limited
    load_precheck_result PullRequest_7 abc > /dev/null
    [ "$(tool_stub_calls)" = "state rate-limit ${o} --ctype C.UTF-8 --collate C
state precheck-result ${p} --ctype C.UTF-8 --collate C" ]
    : > "${TOOL_STUB_DIR}/calls"
    unset LC_CTYPE
    LC_COLLATE=POSIX
    LANG=C.UTF-8
    is_owner_rate_limited
    load_precheck_result PullRequest_7 abc > /dev/null
    [ "$(tool_stub_calls)" = "state rate-limit ${o} --ctype C.UTF-8 --collate POSIX
state precheck-result ${p} --ctype C.UTF-8 --collate POSIX" ]
    : > "${TOOL_STUB_DIR}/calls"
    LC_ALL=C
    LC_CTYPE=C.UTF-8
    is_owner_rate_limited
    load_precheck_result PullRequest_7 abc > /dev/null
    [ "$(tool_stub_calls)" = "state rate-limit ${o} --ctype C --collate C
state precheck-result ${p} --ctype C --collate C" ]
    : > "${TOOL_STUB_DIR}/calls"
    unset LC_ALL LC_CTYPE LC_COLLATE LANG
    is_owner_rate_limited
    load_precheck_result PullRequest_7 abc > /dev/null
    [ "$(tool_stub_calls)" = "state rate-limit ${o} --ctype  --collate ${none}
state precheck-result ${p} --ctype  --collate " ]
}

@test "the last diagnostic, pre-check, pull-duration baseline and rate-limit reads warn and return 2, printing and removing nothing, when ORCHESTRATOR_CMD gives no answer (#252)" {
    local exit_code
    make_bash_state
    # A stale rate-limit file, which only the tool's 4 has removed
    printf '1\n' > "${ORCHESTRATOR_STATE_DIR}/owner/rate-limit"
    for exit_code in 2 3 5 125 130 143; do
        tool_stub_answer "${exit_code}" "wrong" state
        run --separate-stderr run_other_tool_reads
        [ "${status}" -eq 0 ]
        [ "${output}" = "diagnostic [] 2
precheck [] 2
baseline [] 2
rate-limited 2" ]
        [[ "${stderr}" == *"orchestrator-tool-stub state last-diagnostic failed (exit ${exit_code}); taking its answer as unknown"* ]]
        [[ "${stderr}" == *"orchestrator-tool-stub state precheck-result failed (exit ${exit_code}); taking its answer as unknown"* ]]
        [[ "${stderr}" == *"orchestrator-tool-stub state pull-duration-baseline failed (exit ${exit_code}); taking its answer as unknown"* ]]
        [[ "${stderr}" == *"orchestrator-tool-stub state rate-limit failed (exit ${exit_code}); taking its answer as unknown"* ]]
        [ "$(grep -c '^! ' <<< "${stderr}")" -eq 4 ]
        [ -f "${ORCHESTRATOR_STATE_DIR}/owner/rate-limit" ]
        [ "$(tool_stub_call_count state clear-rate-limit)" = 0 ]
    done
    # Only rate-limit's own 4 is an answer: a 4 from another read is none. The stale file is then removed through the
    # tool (its stand-in here removes nothing)
    tool_stub_answer 4 "wrong" state
    tool_stub_answer 0 "" state clear-rate-limit
    run --separate-stderr run_other_tool_reads
    [ "${output}" = "diagnostic [] 2
precheck [] 2
baseline [] 2
rate-limited 1" ]
    [ "$(grep -c '^! ' <<< "${stderr}")" -eq 3 ]
    [ "$(tool_stub_call_count state clear-rate-limit)" = 1 ]
    printf '1\n' > "${ORCHESTRATOR_STATE_DIR}/owner/rate-limit"
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr run_other_tool_reads
    [ "${output}" = "diagnostic [] 2
precheck [] 2
baseline [] 2
rate-limited 2" ]
    [[ "${stderr}" == *"no-such-tool state rate-limit failed (exit 127); taking its answer as unknown"* ]]
    [[ "${stderr}" != *"in bash instead"* ]]
    [ -f "${ORCHESTRATOR_STATE_DIR}/owner/rate-limit" ]
}

@test "the capped reset follows the tool's runaway-blocked answer, and resets nothing when it gives none (#252)" {
    make_state_cmd_stub
    make_bash_state
    : > "${SESSION_BASE_DIR}/PullRequest_7.runaway-blocked"
    _tool_answers "" 1
    run --separate-stderr runaway_blocked_marked PullRequest 7
    [ "${status}" -eq 1 ]
    [ "${stderr}" = "" ]
    [ "$(cat "${TEST_TMP}/cmd_args")" = "state
marker
--session-dir
${SESSION_BASE_DIR}
--type
PullRequest
--id
7
--kind
runaway-blocked
---" ]
    # The tool finds no marker, so the reset neither re-checks the label live nor resets anything
    item_confirmed_not_blocked_live() { printf 'live re-check\n'; }
    run --separate-stderr reset_pr_invocation_counts_if_capped 7 owner/repo
    [ "${status}" -eq 0 ]
    [ "${output}" = "" ]
    [ "$(cat "${SESSION_BASE_DIR}/PullRequest_7.invocations")" = "5 3" ]
    # No answer: unknown, so nothing is re-checked, reset or cleared, and the caller skips the item
    _tool_answers "" 3
    run --separate-stderr reset_pr_invocation_counts_if_capped 7 owner/repo
    [ "${status}" -eq 2 ]
    [ "${output}" = "" ]
    [[ "${stderr}" == *"fake-orchestrator state marker failed (exit 3); taking its answer as unknown"* ]]
    [ "$(cat "${SESSION_BASE_DIR}/PullRequest_7.invocations")" = "5 3" ]
    [ -f "${SESSION_BASE_DIR}/PullRequest_7.runaway-blocked" ]
    [ "$(grep -c '^clear$' "${TEST_TMP}/cmd_args")" -eq 0 ]
    run --separate-stderr reset_issue_invocation_counts_if_capped 9 owner/repo
    [ "${status}" -eq 2 ]
    [ "$(cat "${SESSION_BASE_DIR}/Issue_9.invocations")" = "6" ]
}

@test "the capped reset removes the runaway-blocked marker before resetting the counters, and resets nothing when the tool does not remove it (#252)" {
    make_bash_state
    : > "${SESSION_BASE_DIR}/PullRequest_7.runaway-blocked"
    : > "${SESSION_BASE_DIR}/Issue_9.runaway-blocked"
    item_confirmed_not_blocked_live() { return 0; }
    run --separate-stderr reset_pr_invocation_counts_if_capped 7 owner/repo
    [ "${status}" -eq 0 ]
    [ "${stderr}" = "" ]
    [ "$(tool_stub_calls | cut -d ' ' -f 1-2)" = "state marker
state clear
state save-invocations" ]
    [ "$(cat "${SESSION_BASE_DIR}/PullRequest_7.invocations")" = "0 0" ]
    [ ! -e "${SESSION_BASE_DIR}/PullRequest_7.runaway-blocked" ]
    # A marker the tool does not remove: no fresh budget, and the caller skips the item (2), so a clear that keeps
    # failing never hands out a new budget every tick
    : > "${TOOL_STUB_DIR}/calls"
    tool_stub_answer 1 "" state clear
    run --separate-stderr reset_issue_invocation_counts_if_capped 9 owner/repo
    [ "${status}" -eq 2 ]
    [[ "${stderr}" == *"orchestrator-tool-stub state clear failed (exit 1); taking the state change as not made"* ]]
    [[ "${stderr}" == *"Issue #9 in owner/repo: could not remove its runaway-blocked marker, so its invocation budget is not reset this tick"* ]]
    [ "$(tool_stub_calls | cut -d ' ' -f 1-2)" = "state marker
state clear" ]
    [ "$(cat "${SESSION_BASE_DIR}/Issue_9.invocations")" = "6" ]
    [ -f "${SESSION_BASE_DIR}/Issue_9.runaway-blocked" ]
}

@test "main skips an Issue whose runaway-blocked marker the tool cannot remove, resetting nothing (#252)" {
    _main_pr_then_issue_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    item_confirmed_not_blocked_live() { return 0; }
    tool_stub_answer_run '[[ " $* " == *" --kind runaway-blocked "* ]] && exit 0; exit 1' state marker
    tool_stub_answer 1 "" state clear

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #10 in org/repo: could not remove its runaway-blocked marker, so its invocation budget is not reset this tick"* ]]
    [[ "${output}" == *"Skipping Issue #10 in org/repo: could not read or remove its runaway-blocked marker - retrying next tick"* ]]
    [[ "${output}" == *"errors: 1"* ]]
    [ "$(tool_stub_call_count state save-invocations)" = 0 ]
    [ ! -e "${TEST_TMP}/claude_log" ]
}

@test "main skips a Blocked Issue with no plan whose blocked-replan marker the tool cannot write, without re-planning it (#252)" {
    _main_pr_then_issue_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    issue_json_has_blocked_label() { return 0; }
    issue_blocked_without_plan_needs_replan() { return 0; }
    notify_discord_blocked_issue_replanning() { printf 'notified replanning\n'; }
    tool_stub_answer 1 "" state mark

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"orchestrator-tool-stub state mark failed (exit 1); taking the state change as not made"* ]]
    [[ "${output}" == *"Failed to write blocked-replan marker for Issue #10: it is not re-invoked to plan this tick"* ]]
    [[ "${output}" == *"Issue #10 in org/repo is blocked - skipping"* ]]
    [[ "${output}" != *"re-invoking to plan"* ]]
    [[ "${output}" != *"notified replanning"* ]]
    [[ "${output}" == *"errors: 1"* ]]
    [ ! -e "${TEST_TMP}/claude_log" ]
}

# --- the callers of the per-item reads fail closed on an unknown answer (#252) ---

@test "pr_within_idle_budget, pr_should_advance_unchanged and issue_should_advance_unchanged return 2 for counters the tool cannot read (#252)" {
    tool_stub_answer 3 "" state invocations
    run --separate-stderr pr_within_idle_budget 5
    [ "${status}" -eq 2 ]
    [[ "${stderr}" == *"state invocations failed (exit 3); taking its answer as unknown"* ]]
    run --separate-stderr pr_should_advance_unchanged 5 '{"state":"OPEN","labels":[]}' false
    [ "${status}" -eq 2 ]
    run --separate-stderr issue_should_advance_unchanged 10 true true
    [ "${status}" -eq 2 ]
    run --separate-stderr issue_should_advance_unchanged 10 false false
    [ "${status}" -eq 2 ]
    # A posted plan awaiting approval reads nothing
    : > "${TOOL_STUB_DIR}/calls"
    run --separate-stderr issue_should_advance_unchanged 10 false true
    [ "${status}" -eq 1 ]
    [ -z "$(tool_stub_calls)" ]
}

@test "issue_blocked_without_plan_needs_replan does not re-plan when a marker or the counters cannot be read (#252)" {
    issue_json_has_plan_comment() { return 1; }
    board_substatus_for_item() { printf 'Not Started'; }
    run --separate-stderr issue_blocked_without_plan_needs_replan 10 '{}'
    [ "${status}" -eq 0 ]
    tool_stub_answer_run '[[ " $* " == *" --kind blocked-replan "* ]] && exit 3; exit 1' state marker
    run --separate-stderr issue_blocked_without_plan_needs_replan 10 '{}'
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"state marker failed (exit 3); taking its answer as unknown"* ]]
    tool_stub_answer_run '[[ " $* " == *" --kind runaway-blocked "* ]] && exit 3; exit 1' state marker
    run --separate-stderr issue_blocked_without_plan_needs_replan 10 '{}'
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"state marker failed (exit 3); taking its answer as unknown"* ]]
    tool_stub_answer 1 "" state marker
    tool_stub_answer 3 "" state invocations
    run --separate-stderr issue_blocked_without_plan_needs_replan 10 '{}'
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"state invocations failed (exit 3); taking its answer as unknown"* ]]
}

@test "mark_capped_block_for_forgiveness writes no marker for counters the tool cannot read (#252)" {
    make_bash_state
    MAX_PR_TOTAL_INVOCATIONS=1
    MAX_ISSUE_TOTAL_INVOCATIONS=1
    tool_stub_answer 3 "" state invocations
    run --separate-stderr mark_capped_block_for_forgiveness PullRequest 7 owner/repo
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"Could not read the invocation counters of PullRequest #7 in owner/repo: the runaway-blocked marker is not written this time"* ]]
    run --separate-stderr mark_capped_block_for_forgiveness Issue 9
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"Could not read the invocation counters of Issue #9: the runaway-blocked marker is not written this time"* ]]
    [ ! -e "${SESSION_BASE_DIR}/PullRequest_7.runaway-blocked" ]
    [ ! -e "${SESSION_BASE_DIR}/Issue_9.runaway-blocked" ]
    [ "$(tool_stub_call_count state mark)" = 0 ]
}

@test "try_auto_unblock_env_diagnosed_pr leaves the PR Blocked when the tool cannot read its unblock attempts (#252)" {
    make_bash_state
    pr_json_env_block_image_sha() { printf 'old-sha'; }
    current_agent_image_sha() { printf 'new-sha'; }
    export GH_CALL_LOG="${TEST_TMP}/gh_calls"
    make_stub gh 'printf "%s\n" "$*" >> "${GH_CALL_LOG}"; exit 0'
    MAX_PR_ENV_AUTO_UNBLOCKS=3
    tool_stub_answer 3 "" state env-unblock-attempts
    run --separate-stderr try_auto_unblock_env_diagnosed_pr 7 owner/repo '{}'
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"PR #7 in owner/repo: could not read how many times Blocked was auto-cleared - leaving it Blocked this tick"* ]]
    [ ! -e "${GH_CALL_LOG}" ]
    [ "$(cat "${SESSION_BASE_DIR}/PullRequest_7.env-unblocks")" = 1 ]
}

@test "pull_duration_exceeds_baseline gives no slow-pull answer when the tool cannot work out the baseline (#252)" {
    PULL_DURATION_THRESHOLD_MULTIPLIER=3
    tool_stub_answer 3 "" state pull-duration-baseline
    run --separate-stderr pull_duration_exceeds_baseline 600
    [ "${status}" -eq 1 ]
    [ "${output}" = "" ]
    [[ "${stderr}" == *"state pull-duration-baseline failed (exit 3); taking its answer as unknown"* ]]
}

@test "append_last_diagnostic_to_reason returns the reason unchanged when the tool cannot read the last diagnostic (#252)" {
    make_bash_state
    tool_stub_answer 3 "wrong" state last-diagnostic
    run --separate-stderr append_last_diagnostic_to_reason PullRequest 7 "Generic block reason."
    [ "${status}" -eq 0 ]
    [ "${output}" = "Generic block reason." ]
    [[ "${stderr}" == *"state last-diagnostic failed (exit 3); taking its answer as unknown"* ]]
}

@test "ensure_precheck_result runs the check again, as for no cached result, when the tool cannot read the cached one (#252)" {
    make_bash_state
    git() { return 0; }
    checkout_detached() { printf 'checkout %s\n' "$1" >> "${TEST_TMP}/precheck_log"; }
    run_precommit_precheck() {
        printf 'run\n' >> "${TEST_TMP}/precheck_log"
        printf 'log\n' > "$3"
        PRECHECK_STATUS=pass
    }
    restore_checkout() { printf 'restore %s\n' "$1" >> "${TEST_TMP}/precheck_log"; }
    PRECHECK_TIMEOUT_MINUTES=20
    tool_stub_answer 3 "pass" state precheck-result
    ensure_precheck_result PullRequest_7 def PullRequest 7 > "${TEST_TMP}/stdout" 2> "${TEST_TMP}/stderr"
    [ "${PRECHECK_STATUS}" = pass ]
    [ "$(sed -n '1p;2p' "${TEST_TMP}/precheck_log")" = $'checkout def\nrun' ]
    grep -q 'state precheck-result failed (exit 3); taking its answer as unknown' "${TEST_TMP}/stderr"
    [ "$(grep -c 'is cached' "${TEST_TMP}/stderr")" -eq 0 ]
    # The fresh result replaces the record
    [ "$(cat "${SESSION_BASE_DIR}/PullRequest_7.precheck")" = $'def\npass' ]
}

# A PR's JSON for the main tests: open, not Blocked, in merge state $1
_main_pr_json() {
    printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"feat/test","comments":[],"reviews":[],"statusCheckRollup":[],"mergeable":"MERGEABLE","mergeStateStatus":"%s"}\n' "$1"
}

# main mocks for PR 5 in org/repo, then Issue 10 in the same repository; invoke_claude logs the item it is given
_main_pr_then_issue_mocks() {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":10,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json() { _main_pr_json CLEAN; }
    pr_json_has_blocked_label() { return 1; }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    invoke_claude() { printf '%s #%s\n' "$2" "$3" >> "${TEST_TMP}/claude_log"; return 0; }
    export GH_CALL_LOG="${TEST_TMP}/gh_calls"
    make_stub gh 'printf "%s\n" "$*" >> "${GH_CALL_LOG}"; exit 0'
}

@test "main skips a PR whose runaway-blocked marker the tool cannot read, and the rest of its repository (#252)" {
    _main_pr_then_issue_mocks
    tool_stub_answer 3 "" state marker

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Skipping PR #5 in org/repo: could not read or remove its runaway-blocked marker - retrying next tick"* ]]
    [[ "${output}" != *"is blocked"* ]]
    [[ "${output}" == *"errors: 1"* ]]
    [ ! -e "${TEST_TMP}/claude_log" ]
    [ ! -e "${GH_CALL_LOG}" ]
}

@test "main skips an Issue whose runaway-blocked marker the tool cannot read, neither resetting nor taking it for blocked (#252)" {
    _main_pr_then_issue_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    notify_discord_blocked_item() { printf 'notified blocked\n'; }
    tool_stub_answer 3 "" state marker

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Skipping Issue #10 in org/repo: could not read or remove its runaway-blocked marker - retrying next tick"* ]]
    [[ "${output}" != *"is blocked"* ]]
    [[ "${output}" != *"notified blocked"* ]]
    [[ "${output}" == *"errors: 1"* ]]
    [ ! -e "${TEST_TMP}/claude_log" ]
}

@test "main skips a pivot whose Issue's or PR's runaway-blocked marker the tool cannot read (#252)" {
    local type
    for type in Issue PullRequest; do
        setup_main_pivot_mocks
        fetch_pr_json() { _main_pr_json CLEAN; }
        pr_json_has_blocked_label() { return 1; }
        invoke_claude() { printf '%s #%s\n' "$2" "$3" >> "${TEST_TMP}/claude_log"; return 0; }
        tool_stub_answer_run "[[ \" \$* \" == *\" --type ${type} \"*\" --kind runaway-blocked \"* ]] && exit 3; exit 1" \
            state marker

        run main
        [ "${status}" -eq 0 ]
        if [ "${type}" = Issue ]; then
            [[ "${output}" == *"Skipping Issue #10 in org/repo: could not read or remove its runaway-blocked marker - retrying next tick"* ]]
        else
            [[ "${output}" == *"Skipping PR #99 in org/repo: could not read or remove its runaway-blocked marker - retrying next tick"* ]]
        fi
        [[ "${output}" == *"errors: 1"* ]]
        [ ! -e "${TEST_TMP}/claude_log" ]
    done
}

@test "main skips an item whose invocation counters the tool cannot read, before notifying or launching anything (#252)" {
    _main_pr_then_issue_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    notify_discord_work_item() { printf 'notified %s\n' "$1"; }
    tool_stub_answer 3 "" state invocations

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Skipping Issue #10 in org/repo: could not read its invocation counters - retrying next tick"* ]]
    [[ "${output}" != *"notified start"* ]]
    [[ "${output}" != *"agent invocations without converging"* ]]
    [[ "${output}" == *"errors: 1"* ]]
    [ ! -e "${TEST_TMP}/claude_log" ]
    [ ! -e "${SESSION_BASE_DIR}/Issue_10.invocations" ]
}

# Prints the runaway backstop runaway_backstop_verdict decides for its arguments
_backstop_verdict() {
    runaway_backstop_verdict "$@"
    printf '%s\n' "${_RUNAWAY_BACKSTOP}"
}

@test "runaway_backstop_verdict takes the tool's runaway, first-touch or worked, passing the counters it was given (#252)" {
    local answer
    SESSION_BASE_DIR="${TEST_TMP}/session"
    for answer in runaway first-touch worked; do
        tool_stub_answer 0 "${answer}"$'\n' state runaway-backstop
        run --separate-stderr _backstop_verdict PullRequest 7 20 15
        [ "${status}" -eq 0 ]
        [ "${output}" = "${answer}" ]
        [ -z "${stderr}" ]
    done
    [ "$(tool_stub_calls | tail -n 1)" = "state runaway-backstop --session-dir ${SESSION_BASE_DIR} --type PullRequest --id 7 --total 20 --max 15" ]
}

@test "runaway_backstop_verdict reads any other answer, or none, as unknown with a warning (#252)" {
    local answer exit_code
    SESSION_BASE_DIR="${TEST_TMP}/session"
    for answer in "" runaway first-touch RUNAWAY$'\n' "runaway "$'\n' " worked"$'\n' runaway$'\r\n' runaway$'\n'worked$'\n' \
        worked$'\n\n' unknown$'\n' blocked$'\n' first-touch-x$'\n' 1$'\n'; do
        tool_stub_answer 0 "${answer}" state runaway-backstop
        run --separate-stderr _backstop_verdict Issue 9 1 2
        [ "${status}" -eq 0 ]
        [ "${output}" = unknown ]
        [[ "${stderr}" == *"state runaway-backstop printed an answer the shell cannot read - cannot tell whether Issue #9 has used up its invocations"* ]]
    done
    tool_stub_answer 1 worked$'\n' state runaway-backstop
    run --separate-stderr _backstop_verdict Issue 9 1 2
    [ "${output}" = unknown ]
    [[ "${stderr}" == *"printed an answer the shell cannot read"* ]]
    for exit_code in 2 3 4 125 137; do
        tool_stub_answer "${exit_code}" runaway$'\n' state runaway-backstop
        run --separate-stderr _backstop_verdict PullRequest 7 20 15
        [ "${status}" -eq 0 ]
        [ "${output}" = unknown ]
        [[ "${stderr}" == *"state runaway-backstop failed (exit ${exit_code}); taking its answer as unknown"* ]]
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr _backstop_verdict PullRequest 7 20 15
    [ "${output}" = unknown ]
    [[ "${stderr}" == *"no-such-tool state runaway-backstop failed (exit 127); taking its answer as unknown"* ]]
}

@test "main skips an item whose runaway backstop the tool cannot decide, before notifying, blocking or launching anything (#252)" {
    _main_pr_then_issue_mocks
    notify_discord_work_item() { printf 'notified %s\n' "$1"; }
    tool_stub_answer 0 RUNAWAY$'\n' state runaway-backstop

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Skipping PullRequest #5 in org/repo: could not tell whether it has used up its invocations - retrying next tick"* ]]
    [[ "${output}" != *"notified start"* ]]
    [[ "${output}" != *"agent invocations without converging"* ]]
    [[ "${output}" == *"errors: 1"* ]]
    [ ! -e "${TEST_TMP}/claude_log" ]
    [ ! -e "${GH_CALL_LOG}" ]

    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    tool_stub_answer 3 "" state runaway-backstop
    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Skipping Issue #10 in org/repo: could not tell whether it has used up its invocations - retrying next tick"* ]]
    [[ "${output}" != *"notified start"* ]]
    [[ "${output}" != *"agent invocations without converging"* ]]
    [[ "${output}" == *"errors: 1"* ]]
    [ ! -e "${TEST_TMP}/claude_log" ]
}

@test "main marks an item Blocked when the tool says runaway, whatever its counters, and works it when it says worked (#252)" {
    _main_pr_then_issue_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    tool_stub_answer 0 runaway$'\n' state runaway-backstop

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #10 in org/repo used 0 agent invocations without converging - marking Blocked"* ]]
    [ ! -e "${TEST_TMP}/claude_log" ]

    tool_stub_answer 0 worked$'\n' state runaway-backstop
    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"without converging"* ]]
    [ "$(cat "${TEST_TMP}/claude_log")" = "Issue #10" ]
}

@test "main neither re-runs nor blocks an unchanged PR whose idle budget the tool cannot read (#252)" {
    local merge_state
    for merge_state in DIRTY CLEAN; do
        _main_pr_then_issue_mocks
        priorities_feed_stub() {
            printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
        }
        eval "fetch_pr_json() { _main_pr_json ${merge_state}; }"
        fingerprint_pr_json() { printf 'fp-same\n'; }
        load_pr_fingerprint() { printf 'fp-same\n'; }
        try_nonagentic_rebase() { printf 'rebase\n' >> "${TEST_TMP}/rebase_log"; return 1; }
        tool_stub_answer 3 "" state invocations

        run main
        [ "${status}" -eq 0 ]
        [[ "${output}" == *"Skipping PR #5 in org/repo: could not read its invocation counters - retrying next tick"* ]]
        [[ "${output}" != *"idle budget exhausted"* ]]
        [[ "${output}" != *"re-running"* ]]
        [[ "${output}" != *"re-invoking"* ]]
        [[ "${output}" == *"errors: 1"* ]]
        [ ! -e "${TEST_TMP}/claude_log" ]
        [ ! -e "${TEST_TMP}/rebase_log" ]
        [ ! -e "${GH_CALL_LOG}" ]
    done
}

@test "main neither re-invokes nor blocks an unchanged Issue whose idle budget the tool cannot read (#252)" {
    _main_pr_then_issue_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fingerprint_issue_json() { printf 'same-fp\n'; }
    load_issue_fingerprint() { printf 'same-fp\n'; }
    block_issue_for_idle_exhausted_no_plan() { printf 'blocked no plan\n'; }
    tool_stub_answer 3 "" state invocations

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Skipping Issue #10 in org/repo: could not read its invocation counters - retrying next tick"* ]]
    [[ "${output}" != *"blocked no plan"* ]]
    [[ "${output}" != *"re-invoking"* ]]
    [[ "${output}" == *"errors: 1"* ]]
    [ ! -e "${TEST_TMP}/claude_log" ]
}

@test "main applies no plan self-heal Blocked when the tool cannot read the plan-block marker (#252)" {
    _main_pr_then_issue_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fingerprint_issue_json() { printf 'same-fp\n'; }
    load_issue_fingerprint() { printf 'same-fp\n'; }
    issue_json_has_plan_comment() { return 0; }
    issue_plan_awaiting_human_approval() { return 0; }
    block_issue_for_unapplied_plan_approval() { printf 'self-heal blocked\n'; }
    tool_stub_answer_run '[[ " $* " == *" --kind plan-block "* ]] && exit 3; exit 1' state marker

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"state marker failed (exit 3); taking its answer as unknown"* ]]
    [[ "${output}" != *"self-heal"* ]]
    [[ "${output}" == *"Issue #10 in org/repo unchanged - skipping"* ]]
}

@test "main keeps the invocation counters when the tool cannot read them after a non-agentic rebase (#252)" {
    _main_pr_then_issue_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json() { _main_pr_json BEHIND; }
    try_nonagentic_rebase() { return 0; }
    save_pr_invocation_counts 5 3 3
    tool_stub_answer 3 "" state invocations

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Could not read the invocation counters of PR #5 in org/repo - its idle budget is not reset this time"* ]]
    [[ "${output}" != *"idle budget reset"* ]]
    [[ "${output}" == *"errors: 1"* ]]
    [ "$(cat "${SESSION_BASE_DIR}/PullRequest_5.invocations")" = "3 3" ]
    [ ! -e "${TEST_TMP}/claude_log" ]
}

@test "main records nothing for a container failure whose infra-failure count the tool cannot read (#252)" {
    local kind
    for kind in name-conflict entrypoint; do
        _main_pr_then_issue_mocks
        priorities_feed_stub() {
            printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
        }
        eval "invoke_claude() { PREFLIGHT_FAILURE_KIND=${kind}; return 2; }"
        record_preflight_failure() { printf 'recorded pre-flight\n'; }
        apply_blocked_label() { printf 'BLOCKED %s #%s\n' "$1" "$2"; return 0; }
        save_infra_failure_count Issue 10 "$((MAX_CONSECUTIVE_INFRA_FAILURES - 1))"
        tool_stub_answer 3 "" state infra-failures

        run main
        [ "${status}" -eq 1 ]
        [[ "${output}" == *"Issue #10 in org/repo: agent container failed before Claude started, and its infra-failure count could not be read - nothing recorded, retrying next tick"* ]]
        [[ "${output}" != *"BLOCKED"* ]]
        [[ "${output}" != *"recorded pre-flight"* ]]
        [[ "${output}" == *"errors: 1"* ]]
        [ "$(cat "${SESSION_BASE_DIR}/Issue_10.infra-failures")" = "$((MAX_CONSECUTIVE_INFRA_FAILURES - 1))" ]
    done
}

@test "main still runs the session when the tool cannot read the background-stall marker, without the stall warning (#252)" {
    _main_pr_then_issue_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    build_issue_claude_md() {
        printf 'background_stall=%s\n' "$8" >> "${TEST_TMP}/prompt_log"
        printf 'mock-issue-claude-md\n'
    }
    tool_stub_answer_run '[[ " $* " == *" --kind background-stall "* ]] && exit 3; exit 1' state marker

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"state marker failed (exit 3); taking its answer as unknown"* ]]
    [ "$(cat "${TEST_TMP}/claude_log")" = "Issue #10" ]
    [ "$(cat "${TEST_TMP}/prompt_log")" = "background_stall=false" ]
}

@test "main skips an item whose owner's rate limit the tool cannot read, and carries on with other owners (#252)" {
    eval "$(declare -f is_owner_rate_limited | sed '1s/^is_owner_rate_limited/_tool_is_owner_rate_limited/')"
    _main_pr_then_issue_mocks
    is_owner_rate_limited() { _tool_is_owner_rate_limited; }
    set_repo_context() { OWNER="${1%%/*}"; REPO_FULL="$1"; REPO_WORK_DIR="/work/$1"; }
    priorities_feed_stub() {
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    notify_discord_work_item() { printf 'notified %s #%s\n' "$2" "$3"; }
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/org"
    printf '1\n' > "${ORCHESTRATOR_STATE_DIR}/org/rate-limit"
    tool_stub_answer_run '[[ " $* " == *" --owner org "* ]] && exit 3; exit 1' state rate-limit

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"state rate-limit failed (exit 3); taking its answer as unknown"* ]]
    [[ "${output}" == *"Skipping Issue #1 in org/repo: could not read whether owner org is rate-limited - retrying next tick"* ]]
    [[ "${output}" != *"is rate-limited - skipping all actionable items"* ]]
    [[ "${output}" != *"notified Issue #1"* ]]
    [[ "${output}" == *"errors: 1"* ]]
    [ ! -e "${TEST_TMP}/claude_log" ]
    [ -f "${ORCHESTRATOR_STATE_DIR}/org/rate-limit" ]

    # The next owner's item is still picked up
    priorities_feed_stub() {
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":2,"itemType":"Issue","repository":"other/repo","priority":2,"status":"Open","isOnHold":false}]'
    }
    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Skipping Issue #1 in org/repo: could not read whether owner org is rate-limited - retrying next tick"* ]]
    [[ "${output}" != *"notified Issue #1"* ]]
    [ "$(cat "${TEST_TMP}/claude_log")" = "Issue #2" ]
}

# Installs the tool stub as the self-installed binary (lib/globals' ORCHESTRATOR_CMD), behaving as the oldest published
# tool this checkout must still work with (tool_stub_as_published, #252): it lists no "state <query> --<option>" line
# and refuses with a usage error (exit 2) any option it does not accept, such as the --ctype and --collate the
# counters took in slice 82 and the rate-limit and pre-check reads in slice 83
_published_tool_self_installed() {
    local dir="${STUB_BIN}/install"
    mkdir -p "${dir}/0.0.10.4219-main"
    ln -s "${STUB_BIN}/orchestrator-tool-stub" "${dir}/0.0.10.4219-main/Credfeto.Orchestrator.Cmd"
    ln -sfn 0.0.10.4219-main "${dir}/current"
    tool_stub_as_published
    ORCHESTRATOR_CMD_INSTALL_DIR="${dir}"
    ORCHESTRATOR_CMD_FROM_ENVIRONMENT=0
    ORCHESTRATOR_CMD="${dir}/current/Credfeto.Orchestrator.Cmd"
}

# Every read that always asks the tool, once each
_every_tool_read() {
    run_item_state_reads
    run_other_tool_reads
}

@test "a self-installed binary built before the reads took --ctype and --collate is asked them without, and answers (#252)" {
    local expected
    make_bash_state
    expected=$(_every_tool_read)
    [[ "$(tool_stub_calls)" == *" --ctype "* ]]
    : > "${TOOL_STUB_DIR}/calls"
    _published_tool_self_installed
    check_orchestrator_cmd_capabilities
    [ "${ORCHESTRATOR_CMD_CHECKED}" = 1 ]
    [ "${ORCHESTRATOR_CMD_UNLISTED_OPTIONS}" = "$(grep -e ' --' "${REPO_ROOT}/src/Credfeto.Orchestrator.Install/capabilities.txt")"$'\n' ]

    run --separate-stderr _every_tool_read

    [ "${status}" -eq 0 ]
    [ "${output}" = "${expected}" ]
    [ -z "${stderr}" ]
    [ "$(tool_stub_call_count --capabilities)" -eq 1 ]
    [ "$(tool_stub_call_count state)" -eq 12 ]
    [[ "$(tool_stub_calls)" != *--ctype* ]]
    [[ "$(tool_stub_calls)" != *--collate* ]]
}

@test "the same binary refuses those reads as a usage error when the options it lacks are passed, so no answer comes (#252)" {
    make_bash_state
    _published_tool_self_installed

    # Not checked this run, so every option is passed, as the shell did before the check covered options
    run --separate-stderr _every_tool_read

    [ "${status}" -eq 0 ]
    [[ "${output}" == *"infra 0 2"* ]]
    [[ "${output}" == *"rate-limited 2"* ]]
    [[ "${output}" == *"precheck [] 2"* ]]
    [[ "${stderr}" == *"state invocations failed (exit 2); taking its answer as unknown"* ]]
    [[ "${stderr}" == *"Usage: credfeto-orchestrator state"* ]]
}

@test "main skips no item for a self-installed binary built before the reads took --ctype and --collate (#252)" {
    _main_pr_then_issue_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    _published_tool_self_installed

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"taking its answer as unknown"* ]]
    [[ "${output}" != *Skipping* ]]
    [[ "${output}" != *Usage* ]]
    [ "$(cat "${TEST_TMP}/claude_log")" = "Issue #10" ]
    [ "$(tool_stub_call_count state invocations)" -ge 1 ]
    [[ "$(tool_stub_calls)" != *--ctype* ]]

    # The same tick with that binary taken from the environment, so never checked, passes the options and skips it
    rm -f "${TEST_TMP}/claude_log"
    ORCHESTRATOR_CMD_FROM_ENVIRONMENT=1
    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"failed (exit 2); taking its answer as unknown"* ]]
    [[ "${output}" == *"Skipping Issue #10 in org/repo"* ]]
    [ ! -e "${TEST_TMP}/claude_log" ]
}

@test "the tool stub fails a state option the published tool lacks unless capabilities.txt lists it (#252)" {
    local s="--session-dir ${TEST_TMP}"
    # shellcheck disable=SC2086  # the options split into words
    run --separate-stderr "${ORCHESTRATOR_CMD}" state last-diagnostic ${s} --type Issue --id 1 --ctype C
    [ "${status}" -eq 2 ]
    [[ "${stderr}" == *'the published tool refuses state last-diagnostic --ctype, and capabilities.txt has no "state last-diagnostic --ctype" line'* ]]

    # shellcheck disable=SC2086
    run --separate-stderr "${ORCHESTRATOR_CMD}" state invocations ${s} --type Issue --id 1 --ctype C --collate C
    [ "${status}" -eq 0 ]

    tool_stub_as_published
    # shellcheck disable=SC2086
    run --separate-stderr "${ORCHESTRATOR_CMD}" state invocations ${s} --type Issue --id 1 --ctype C --collate C
    [ "${status}" -eq 2 ]
    [[ "${stderr}" == *"state invocations needs --session-dir --type --id, each once, and nothing else"* ]]
    # shellcheck disable=SC2086
    run --separate-stderr "${ORCHESTRATOR_CMD}" state invocations ${s} --type Issue --id 1
    [ "${status}" -eq 0 ]
}

@test "each state option line in the capability list is an option the published tool's read lacks (#252)" {
    local line query option count=0
    while IFS= read -r line; do
        query=${line#state }
        query=${query%% *}
        option=${line##* }
        grep -q "^state ${query} " "${REPO_ROOT}/test/fixtures/published-tool-state-options.txt"
        ! grep -q "^state ${query} .*${option}\( \|$\)" "${REPO_ROOT}/test/fixtures/published-tool-state-options.txt"
        count=$((count + 1))
    done < <(grep -e '^state .* --' "${REPO_ROOT}/src/Credfeto.Orchestrator.Install/capabilities.txt")
    [ "${count}" -ge 10 ]
}

# The daily digest for owner on 2026-11-28, with the Discord send logged to ${TEST_TMP}/sent instead
_digest_on_2026_11_28() {
    orchestrator_today() { printf '2026-11-28\n'; }
    notify_discord_daily_digest() { printf '%s %s\n' "$1" "$2" >> "${TEST_TMP}/sent"; }
    send_daily_digest_if_due owner
}

@test "the daily digest skips this tick, leaving the marker, when the tool cannot read the first day due, and still prunes (#252)" {
    local exit_code dir="${ORCHESTRATOR_STATE_DIR}/owner"
    make_bash_state
    for exit_code in 2 3 125 127; do
        touch "${dir}/session-denials.2020-01-01"
        tool_stub_answer "${exit_code}" "2026-11-20" state digest-due
        run --separate-stderr _digest_on_2026_11_28
        [ "${status}" -eq 0 ]
        [[ "${stderr}" == *"state digest-due failed (exit ${exit_code}); taking its answer as unknown"* ]]
        [[ "${stderr}" == *"Daily digest for owner: could not read the digest state for owner, skipping the digest this tick"* ]]
        [[ "${stderr}" != *"could not work out the day before"* ]]
        [ ! -e "${TEST_TMP}/sent" ]
        [ "$(cat "${dir}/last-digest-sent")" = 2026-11-20 ]
        [ "$(tool_stub_call_count state session-denials-summary)" = 0 ]
        # The prune goes by today's date, not by the marker
        [ ! -e "${dir}/session-denials.2020-01-01" ]
        [ -f "${dir}/session-denials.2026-11-24" ]
    done
    # The tool's own 1 (the day before today cannot be worked out) keeps its own warning
    tool_stub_answer 1 "" state digest-due
    run --separate-stderr _digest_on_2026_11_28
    [[ "${stderr}" == *"Daily digest for owner: could not work out the day before 2026-11-28, skipping the digest"* ]]
    [[ "${stderr}" != *"could not read the digest state"* ]]
    [ ! -e "${TEST_TMP}/sent" ]
    [ "$(cat "${dir}/last-digest-sent")" = 2026-11-20 ]
}

@test "the daily digest sends nothing for a day whose summary the tool cannot give, and keeps the marker on that day (#252)" {
    local exit_code dir="${ORCHESTRATOR_STATE_DIR}/owner"
    make_bash_state
    printf '2026-11-24\n' > "${dir}/last-digest-sent"
    for exit_code in 1 2 3 125; do
        tool_stub_answer "${exit_code}" "" state session-denials-summary
        run --separate-stderr _digest_on_2026_11_28
        [ "${status}" -eq 0 ]
        [[ "${stderr}" == *"Daily digest for owner: failed to summarise ${dir}/session-denials.2026-11-24, will retry on the next tick"* ]]
        [ ! -e "${TEST_TMP}/sent" ]
        [ "$(cat "${dir}/last-digest-sent")" = 2026-11-24 ]
        [ "$(tool_stub_call_count state session-denials-summary)" -gt 0 ]
    done
    # Only the day before's summary unknown: still nothing sent
    tool_stub_answer 0 "null" state session-denials-summary
    tool_stub_answer 3 "" state session-denials-summary --file "${dir}/session-denials.2026-11-23"
    run --separate-stderr _digest_on_2026_11_28
    [[ "${stderr}" == *"Daily digest for owner: failed to summarise ${dir}/session-denials.2026-11-23, will retry on the next tick"* ]]
    [ ! -e "${TEST_TMP}/sent" ]
    [ "$(cat "${dir}/last-digest-sent")" = 2026-11-24 ]
}

# The digest's two reads, then the digest for 2026-11-28 itself from a marker on 2026-11-20, printing what each gave,
# what was sent and where the marker was left
_digest_reads_and_send() {
    local dir="${ORCHESTRATOR_STATE_DIR}/owner"
    printf '2026-11-20\n' > "${dir}/last-digest-sent"
    printf 'first-due [%s] %s\n' "$(daily_digest_first_due_day owner 2026-11-28)" "$?"
    printf 'summary [%s] %s\n' "$(summarise_session_denials_day "${dir}/session-denials.2026-11-24")" "$?"
    rm -f "${TEST_TMP}/sent"
    _digest_on_2026_11_28
    printf 'sent:\n'
    cat "${TEST_TMP}/sent"
    printf 'marker %s\n' "$(cat "${dir}/last-digest-sent")"
}

@test "the daily digest asks a self-installed binary built before digest-due took --ctype and --collate without them, and sends (#252)" {
    local expected
    make_bash_state
    expected=$(_digest_reads_and_send)
    [[ "$(tool_stub_calls)" == *"state digest-due "*" --ctype "* ]]
    [[ "${expected}" == *"sent:"$'\n'"owner 2026-11-24"* ]]
    : > "${TOOL_STUB_DIR}/calls"
    _published_tool_self_installed
    check_orchestrator_cmd_capabilities
    [[ $'\n'"${ORCHESTRATOR_CMD_UNLISTED_OPTIONS}" == *$'\n'"state digest-due --ctype"$'\n'* ]]
    [[ $'\n'"${ORCHESTRATOR_CMD_UNLISTED_OPTIONS}" == *$'\n'"state digest-due --collate"$'\n'* ]]
    make_bash_state

    run --separate-stderr _digest_reads_and_send

    [ "${status}" -eq 0 ]
    [ "${output}" = "${expected}" ]
    [ -z "${stderr}" ]
    [ "$(tool_stub_call_count state digest-due)" -ge 2 ]
    [[ "$(tool_stub_calls)" != *--ctype* ]]
    [[ "$(tool_stub_calls)" != *--collate* ]]
}
