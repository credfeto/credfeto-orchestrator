#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here
# shellcheck disable=SC2329  # functions overridden in @test bodies are called by the functions under test

# The lib/state reads and the .NET tool (#252): every read-only lib/state query asks ORCHESTRATOR_CMD state, with no
# switch since slice 88 of ~108 deleted the area's (test/oneshot-dotnet-state-writes.bats covers the writes and the
# per-item directories, which also always ask the tool; test/oneshot-dotnet-project-cache.bats covers the project
# cache's read and write). The per-item counter and marker reads (load_pr_invocation_counts, load_issue_invocation_counts,
# load_env_unblock_attempts, runaway_blocked_marked,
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
    printf '5 3\n' > "${SESSION_BASE_DIR}/PullRequest_7.invocations"
    printf '6\n' > "${SESSION_BASE_DIR}/Issue_9.invocations"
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

# Runs each of the other reads that always ask the tool once (the pre-check result and the pull-duration baseline;
# the last diagnostic and the rate-limit check are the tool's own since slice 127), printing one line each: what it
# printed, then its status
run_other_tool_reads() {
    printf 'precheck [%s] %s\n' "$(load_precheck_result PullRequest_7 abc)" "$?"
    printf 'baseline [%s] %s\n' "$(pull_duration_baseline)" "$?"
}

# Runs each per-item read that always asks the tool once (the status of each runs with set -e off), printing one line
# each: what it set, then its status
run_item_state_reads() {
    local status
    status=0
    load_pr_invocation_counts 7 || status=$?
    printf 'pr %s/%s %s\n' "${PR_INVOCATION_TOTAL}" "${PR_INVOCATION_IDLE}" "${status}"
    status=0
    load_issue_invocation_counts 9 || status=$?
    printf 'issue %s/%s %s\n' "${ISSUE_INVOCATION_TOTAL}" "${ISSUE_INVOCATION_IDLE}" "${status}"
}

# The tool calls of the three counter reads, as the tool stub logs them, for the locale the caller set
_counter_read_calls() {
    load_pr_invocation_counts 7
    load_issue_invocation_counts 9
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
    [ "${output}" = "pr 5/3 0
issue 6/0 0" ]
    [ "$(tool_stub_calls)" = "state invocations --session-dir ${SESSION_BASE_DIR} --type PullRequest --id 7 --ctype C.UTF-8 --collate C.UTF-8
state invocations --session-dir ${SESSION_BASE_DIR} --type Issue --id 9 --ctype C.UTF-8 --collate C.UTF-8" ]
}

@test "the counter reads pass the shell's effective LC_CTYPE and LC_COLLATE as --ctype and --collate (#252)" {
    local s
    make_bash_state
    s="--session-dir ${SESSION_BASE_DIR}"
    unset LC_ALL LC_CTYPE LC_COLLATE
    LC_CTYPE=C.UTF-8
    LANG=C
    [ "$(_counter_read_calls)" = "state invocations ${s} --type PullRequest --id 7 --ctype C.UTF-8 --collate C
state invocations ${s} --type Issue --id 9 --ctype C.UTF-8 --collate C" ]
    : > "${TOOL_STUB_DIR}/calls"
    unset LC_CTYPE
    LC_COLLATE=POSIX
    LANG=C.UTF-8
    [ "$(_counter_read_calls | head -n 1)" = "state invocations ${s} --type PullRequest --id 7 --ctype C.UTF-8 --collate POSIX" ]
    : > "${TOOL_STUB_DIR}/calls"
    LC_ALL=C
    LC_CTYPE=C.UTF-8
    [ "$(_counter_read_calls | head -n 1)" = "state invocations ${s} --type PullRequest --id 7 --ctype C --collate C" ]
    : > "${TOOL_STUB_DIR}/calls"
    unset LC_ALL LC_CTYPE LC_COLLATE LANG
    [ "$(_counter_read_calls | head -n 1)" = "state invocations ${s} --type PullRequest --id 7 --ctype  --collate " ]
}

@test "a per-item read warns and returns 2 with its globals at 0, reading nothing in bash, when ORCHESTRATOR_CMD gives no answer (#252)" {
    local exit_code
    make_bash_state
    for exit_code in 2 3 5 125 130 143; do
        tool_stub_answer "${exit_code}" "9 9" state
        run --separate-stderr run_item_state_reads
        [ "${status}" -eq 0 ]
        [ "${output}" = "pr 0/0 2
issue 0/0 2" ]
        [ "$(grep -c "state invocations failed (exit ${exit_code}); taking its answer as unknown" <<< "${stderr}")" -eq 2 ]
        [ "$(grep -c '^! ' <<< "${stderr}")" -eq 2 ]
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr run_item_state_reads
    [ "${output}" = "pr 0/0 2
issue 0/0 2" ]
    [[ "${stderr}" == *"no-such-tool state invocations failed (exit 127); taking its answer as unknown"* ]]
    [[ "${stderr}" != *"in bash instead"* ]]
}

@test "the queries take the tool's answer: its text byte for byte, trailing newlines kept, and its status (#252)" {
    make_state_cmd_stub
    make_bash_state
    local text
    _tool_answers "12" 0
    _tool_answers "8 4" 0
    load_pr_invocation_counts 7
    [ "${PR_INVOCATION_TOTAL}" = 8 ]
    [ "${PR_INVOCATION_IDLE}" = 4 ]
    load_issue_invocation_counts 9
    [ "${ISSUE_INVOCATION_TOTAL}" = 8 ]
    [ "${ISSUE_INVOCATION_IDLE}" = 4 ]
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
    run --separate-stderr load_precheck_result PullRequest_7 abc
    [ "${status}" -eq 1 ]
    [ "${output}" = "" ]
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

@test "the last diagnostic, pre-check and pull-duration baseline reads ask ORCHESTRATOR_CMD state with no capability check (#252)" {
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
    [ "${output}" = "precheck [pass] 0
baseline [30] 0" ]
    [ "$(tool_stub_calls)" = "state precheck-result --session-dir ${SESSION_BASE_DIR} --key PullRequest_7 --sha abc --ctype C.UTF-8 --collate C.UTF-8
state pull-duration-baseline --state-dir ${ORCHESTRATOR_STATE_DIR} --owner owner --min-samples 4" ]
}

@test "the last diagnostic, pre-check and pull-duration baseline reads warn and return 2, printing nothing, when ORCHESTRATOR_CMD gives no answer (#252)" {
    local exit_code
    make_bash_state
    # A 4 is no answer for any of them
    for exit_code in 2 3 4 5 125 130 143; do
        tool_stub_answer "${exit_code}" "wrong" state
        run --separate-stderr run_other_tool_reads
        [ "${status}" -eq 0 ]
        [ "${output}" = "precheck [] 2
baseline [] 2" ]
        [[ "${stderr}" == *"orchestrator-tool-stub state precheck-result failed (exit ${exit_code}); taking its answer as unknown"* ]]
        [[ "${stderr}" == *"orchestrator-tool-stub state pull-duration-baseline failed (exit ${exit_code}); taking its answer as unknown"* ]]
        [ "$(grep -c '^! ' <<< "${stderr}")" -eq 2 ]
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr run_other_tool_reads
    [ "${output}" = "precheck [] 2
baseline [] 2" ]
    [[ "${stderr}" == *"no-such-tool state precheck-result failed (exit 127); taking its answer as unknown"* ]]
    [[ "${stderr}" != *"in bash instead"* ]]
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

@test "pull_duration_exceeds_baseline gives no slow-pull answer when the tool cannot work out the baseline (#252)" {
    PULL_DURATION_THRESHOLD_MULTIPLIER=3
    tool_stub_answer 3 "" state pull-duration-baseline
    run --separate-stderr pull_duration_exceeds_baseline 600
    [ "${status}" -eq 1 ]
    [ "${output}" = "" ]
    [[ "${stderr}" == *"state pull-duration-baseline failed (exit 3); taking its answer as unknown"* ]]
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

# main mocks for PR 5 in org/repo, then Issue 10 in the same repository; the session logs the item it is given
_main_pr_then_issue_mocks() {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":10,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]'
    }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    tool_stub_session_log "${TEST_TMP}/claude_log" '%s #%s\n' ITEM_TYPE ITEM_ID
    export GH_CALL_LOG="${TEST_TMP}/gh_calls"
    make_stub gh 'printf "%s\n" "$*" >> "${GH_CALL_LOG}"; exit 0'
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
    [ "$(tool_stub_call_count state)" -eq 4 ]
    [[ "$(tool_stub_calls)" != *--ctype* ]]
    [[ "$(tool_stub_calls)" != *--collate* ]]
}

@test "the same binary refuses those reads as a usage error when the options it lacks are passed, so no answer comes (#252)" {
    make_bash_state
    _published_tool_self_installed

    # Not checked this run, so every option is passed, as the shell did before the check covered options
    run --separate-stderr _every_tool_read

    [ "${status}" -eq 0 ]
    [[ "${output}" == *"pr 0/0 2"* ]]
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
