#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stand-in binary bodies are expanded when they run, not here

# The direct pull-request path through the tool's run (slices 119 to 124 of #252, lib/pinned-exec): the pull request
# read, its Blocked step, Blocked side and Discord blocked notice, the stand-off check and the rest of the path up to
# the Work block, each asked of the tool's run over the loop's pipes. Split from oneshot-dotnet-run.bats, whose
# header describes the stand-in tool; the shared helpers are in oneshot_dotnet_run_helper.bash.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper
load oneshot_dotnet_run_helper

# --- the pull request read (slice 119 of ~126) ------------------------------------------------------------------------

# The fields a tool prints for a pull request (pr-fields-for with the assignee answer last, 21; pr-fields without, 20):
# state $1, Blocked $2, a value with a space, a newline and a tab, and an empty one
_pr_fields() {
    printf '%s\0' "$1" draft MERGED-STATE 'a b'$'\n''c'$'\t' '' f5 f6 f7 f8 f9 "$2" m1 m2 m3 r1 r2 r3 r4 l1 $'l2\n'
    [ "${3:-21}" -ne 21 ] || printf '%s\0' assignee
}

# Runs main's read of pull request 5 of acme/r1, item 0 of a loop of one the tool's run drives (_in_the_loop), with the
# read handed over when $1 is on: fetch_pr_json prints $PR_JSON (with two newlines) and returns $PR_FETCH_RC, mktemp
# fails with PR_NO_MKTEMP set, the retry values are PR_ATTEMPTS and PR_DELAY when set (and the answer is waited for
# PR_SECS seconds when set), and the tool (ORCHESTRATOR_CMD) prints ${TEST_TMP}/pr-fields and exits $PR_TOOL_RC;
# _GH_ME is $PR_ME. Prints what the read said and left: its status, _PR_READ, pr_json and the fields globals; with
# PR_TWICE set it reads it again after.
_pr_read_in_the_loop() {
    local on="$1"
    printf '#!/usr/bin/env bash\ncat %q; exit "${PR_TOOL_RC:-0}"\n' "${TEST_TMP}/pr-fields" > "${STUB_BIN}/pr-tool"
    chmod +x "${STUB_BIN}/pr-tool"
    export PR_ON="${on}" PR_TOOL="${STUB_BIN}/pr-tool" PR_JSON='{"n":5}'
    _in_the_loop 'ONESHOT_RUN_LOOP=1; ONESHOT_RUN_PR_READ=0; [ "${PR_ON}" != on ] || ONESHOT_RUN_PR_READ=1
        ORCHESTRATOR_CMD="${PR_TOOL}" REPO_FULL=acme/r1 _GH_ME="${PR_ME-bot}"
        fetch_pr_json() { printf "%s\n\n" "${PR_JSON}"; return "${PR_FETCH_RC:-0}"; }
        [ -z "${PR_ATTEMPTS+set}" ] || GH_ITEM_FETCH_RETRY_ATTEMPTS="${PR_ATTEMPTS}"
        [ -z "${PR_DELAY+set}" ] || GH_ITEM_FETCH_RETRY_DELAY_SECS="${PR_DELAY}"
        [ -z "${PR_SECS:-}" ] || _RUN_PR_READ_ANSWER_SECS="${PR_SECS}"
        [ -z "${PR_NO_MKTEMP:-}" ] || mktemp() { return 1; }
        _PR_FIELDS=(old) _PR_FIELDS_ME=old _PR_FIELDS_BLOCKED=old _PR_FIELDS_MERGE=(old) _PR_FIELDS_ROUTING=(old)
        _PR_FIELDS_LABELS=(old) pr_json=old
        run_loop_next_item 0 1 || printf "no item\n"
        for n in 1 ${PR_TWICE:+2}; do
            rc=0
            pr_read_for_item 0 5 || rc=$?
            printf "rc=%s read=%s json=[%s] me=[%s] blocked=[%s] pr-read=%s\n" "${rc}" "${_PR_READ}" "${pr_json}" \
                "${_PR_FIELDS_ME}" "${_PR_FIELDS_BLOCKED}" "${ONESHOT_RUN_PR_READ}"
            printf "[%s]" "${_PR_FIELDS[@]}"; printf "\n"
            printf "[%s]" "${_PR_FIELDS_MERGE[@]}" "|" "${_PR_FIELDS_ROUTING[@]}" "|" "${_PR_FIELDS_LABELS[@]}"; printf "\n"
            [ "$(pr_field state)" = OPEN ] && printf "state open\n" || printf "state not open\n"
            [ -z "${PR_SHOW_BY_RUN:-}" ] || printf "by-run=[%s]\n" "${_PR_READ_BY_RUN}"
        done' 1
}

# Each read main can make, with the switch off (bash) and with the tool's run answering as read_pr_fields would: the
# same output, every global the same, the run asked once
@test "a pull request read the tool's run answers leaves main exactly what bash's own read leaves" {
    local name state blocked count me fetch_rc tool_rc no_mktemp reply off
    while IFS='|' read -r name state blocked count me fetch_rc tool_rc no_mktemp reply; do
        _pr_fields "${state//\\n/$'\n'}" "${blocked}" "${count}" > "${TEST_TMP}/pr-fields"
        export PR_ME="${me}" PR_FETCH_RC="${fetch_rc}" PR_TOOL_RC="${tool_rc}" PR_NO_MKTEMP="${no_mktemp}"
        rm -f "${TEST_TMP}/loop-requests" "${TEST_TMP}/pr-requests" "${TEST_TMP}/pr-replies" "${TEST_TMP}/pr-environ"

        run _pr_read_in_the_loop off
        [ "${status}" -eq 0 ]
        off="${output}"
        [ "$(cat "${TEST_TMP}/loop-requests")" = "next 0" ]

        # the run's answer: the pull request as $(fetch_pr_json) gave it, then (closed, open) the tool's fields
        rm -f "${TEST_TMP}/loop-requests"
        printf '%s\0' '{"n":5}' > "${TEST_TMP}/pr-content"
        case "${reply}" in read\ open\ * | read\ closed\ *) cat "${TEST_TMP}/pr-fields" >> "${TEST_TMP}/pr-content" ;; esac
        printf '%s pr-content\n' "${reply}" > "${TEST_TMP}/pr-replies"

        run _pr_read_in_the_loop on

        [ "${status}" -eq 0 ]
        echo "${name}"
        [ "${output}" = "${off//pr-read=0/pr-read=1}" ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\npr 0' ]
    done << 'CASES'
open|OPEN|false|21|bot|0|0||read open -
open without a login|OPEN|false|20||0|0||read open -
open and Blocked|OPEN|true|21|bot|0|0||read open -
OPEN and a newline|OPEN\n|false|21|bot|0|0||read open -
merged|MERGED|false|21|bot|0|0||read closed -
closed|CLOSED|false|20||0|0||read closed -
no state||false|21|bot|0|0||read closed -
the fetch failing|OPEN|false|21|bot|1|0||read fetch-failed -
the tool failing|OPEN|false|21|bot|0|3||read fields-failed exit:3
the tool failing without a login|OPEN|false|20||0|1||read fields-failed exit:1
too few fields|OPEN|false|20|bot|0|0||read fields-failed count:20
too many fields|OPEN|false|21||0|0||read fields-failed count:21
no word on Blocked|OPEN||21|bot|0|0||read fields-failed blocked
mktemp failing|OPEN|false|21|bot|0|0|1|read fields-failed mktemp
CASES
}

@test "a pull request read asks the tool's run with main's values and the environment a command of this shell gets" {
    _pr_fields OPEN false > "${TEST_TMP}/pr-fields"
    {
        printf '%s\0' '{"n":5}'
        cat "${TEST_TMP}/pr-fields"
    } > "${TEST_TMP}/pr-content"
    printf 'read open - pr-content\n' > "${TEST_TMP}/pr-replies"
    export GH_ITEM_FETCH_RETRY_ATTEMPTS=4 GH_ITEM_FETCH_RETRY_DELAY_SECS=0 ORCHESTRATOR_CFWF_MCP_URL="http://x/the mcp"

    run _pr_read_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "$(cat "${TEST_TMP}/pr-requests")" = "5|acme/r1|bot|4|0|${STUB_BIN}/pr-tool|http://x/the mcp|set|${PATH}|set|${HOME}|$(tr -cd '\0' < "${TEST_TMP}/pr-environ" | wc -c)" ]
    # what cat read from /proc/self/environ: the exported variables, "_" cat's path
    tr '\0' '\n' < "${TEST_TMP}/pr-environ" | grep -qx "ORCHESTRATOR_CFWF_MCP_URL=http://x/the mcp"
    tr '\0' '\n' < "${TEST_TMP}/pr-environ" | grep -qx "HOME=${HOME}"
    [[ "$(tr '\0' '\n' < "${TEST_TMP}/pr-environ" | tail -n 1)" == _=*/cat ]]
}

# An answer the shell could not have given itself: one warning, the read bash's, and every read after it bash's
@test "a pull request read answered in a way read_pr_fields could not, refused or not answered in time, warns once and bash reads every pull request" {
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): ${STUB_BIN}/pr-tool gave no usable answer for the read of PR #5; reading pull requests in bash"
    local reply content off
    export PR_TWICE=1 PR_SECS=2
    _pr_fields OPEN false > "${TEST_TMP}/pr-fields"
    run _pr_read_in_the_loop off
    off="${output}"
    [[ "${off}" == *"state open"* ]]
    while IFS='|' read -r reply content; do
        rm -f "${TEST_TMP}/loop-requests" "${TEST_TMP}/pr-requests"
        printf '%b' "${content}" > "${TEST_TMP}/pr-content"
        printf '%s\n' "${reply}" > "${TEST_TMP}/pr-replies"

        run _pr_read_in_the_loop on

        echo "${reply} ${content}"
        [ "${status}" -eq 0 ]
        [ "$(grep -c 'no usable answer' <<< "${output}")" -eq 1 ]
        [ "${output/$'\n'"${warning}"$'\n'/}" = "${off}" ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\npr 0' ]
    done << 'CASES'
read refused - pr-content|
read open - pr-content|{"n":5}\0OPEN\0
read open - pr-content|{"n":5}\0OPEN\0d\0m\0h\0t\0s\0c\0j\0b\0l\0false\0a\0b\0c\0d\0e\0f\0g\0h\0i\0x\0y\0
read closed - pr-content|{"n":5}\0OPEN\0d\0m\0h\0t\0s\0c\0j\0b\0l\0false\0a\0b\0c\0d\0e\0f\0g\0h\0i\0x\0
read open - pr-content|{"n":5}\0CLOSED\0d\0m\0h\0t\0s\0c\0j\0b\0l\0false\0a\0b\0c\0d\0e\0f\0g\0h\0i\0x\0
read open - pr-content|{"n":5}\0OPEN\0d\0m\0h\0t\0s\0c\0j\0b\0l\0maybe\0a\0b\0c\0d\0e\0f\0g\0h\0i\0x\0
read open x pr-content|{"n":5}\0OPEN\0d\0m\0h\0t\0s\0c\0j\0b\0l\0false\0a\0b\0c\0d\0e\0f\0g\0h\0i\0x\0
read Open - pr-content|{"n":5}\0OPEN\0d\0m\0h\0t\0s\0c\0j\0b\0l\0false\0a\0b\0c\0d\0e\0f\0g\0h\0i\0x\0
read fetch-failed - pr-content|{"n":5}\0x\0
read fetch-failed - pr-content|
read fetch-failed blocked pr-content|{"n":5}\0
read fields-failed - pr-content|{"n":5}\0
read fields-failed exit:0 pr-content|{"n":5}\0
read fields-failed exit:x pr-content|{"n":5}\0
read fields-failed exit: pr-content|{"n":5}\0
read fields-failed count:21 pr-content|{"n":5}\0
read fields-failed count:020 pr-content|{"n":5}\0
read fields-failed count: pr-content|{"n":5}\0
read fields-failed count:-1 pr-content|{"n":5}\0
read fields-failed mktemp pr-content|{"n":5}\0x\0
read fields-failed nothing pr-content|{"n":5}\0
read open - pr-content ../fd/|{"n":5}\0OPEN\0d\0m\0h\0t\0s\0c\0j\0b\0l\0false\0a\0b\0c\0d\0e\0f\0g\0h\0i\0x\0
read open - pr-content /../fd/|{"n":5}\0OPEN\0d\0m\0h\0t\0s\0c\0j\0b\0l\0false\0a\0b\0c\0d\0e\0f\0g\0h\0i\0x\0
raw read\0open\0\0\0|
raw read\0open\0\0\x30\0|
raw read\0open\0\0\x39\x39\x39\0|
raw read\0open\0\0\x78\0|
raw read\0open\0\0|
raw read\0|
none|
raw junk\0|
raw end\0|
close|
CASES
}

@test "the read is bash's own, without a word, when it is not handed over or its retry values are not plain numbers" {
    _pr_fields OPEN false > "${TEST_TMP}/pr-fields"
    run _pr_read_in_the_loop off
    local off="${output}" value
    [[ "${off}" == *"rc=0 read=open json=[{\"n\":5}] me=[bot] blocked=[false] pr-read=0"* ]]
    for value in "" x " 3" "3 " 03 -1 1234567890 $'\xd9\xa1'; do
        rm -f "${TEST_TMP}/loop-requests"
        export PR_ATTEMPTS="${value}"
        run _pr_read_in_the_loop on
        [ "${output}" = "${off//pr-read=0/pr-read=1}" ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = "next 0" ]
        rm -f "${TEST_TMP}/loop-requests"
        export PR_ATTEMPTS=3 PR_DELAY="${value}"
        run _pr_read_in_the_loop on
        [ "${output}" = "${off//pr-read=0/pr-read=1}" ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = "next 0" ]
        unset PR_ATTEMPTS PR_DELAY
    done
    # nor with the loop not the tool's run's
    rm -f "${TEST_TMP}/loop-requests"
    run _in_the_loop 'ONESHOT_RUN_LOOP=0 ONESHOT_RUN_PR_READ=1; fetch_pr_json() { return 1; }; pr_read_for_item 0 5; printf "%s\n" "$? ${_PR_READ}"'
    [ "${output}" = "1 fetch-failed" ]
    [ ! -e "${TEST_TMP}/loop-requests" ]
}

@test "take_run_start_up_mark hands the pull request read over only with the loop taken and run exec listing --pr-read" {
    ONESHOT_RUN_REEXEC=1 ORCHESTRATOR_CMD_CHECKED=1 ORCHESTRATOR_CMD_CAPABILITIES="${PR_EXEC_CAPABILITIES}"
    _ONESHOT_RUN_CGROUP_PARENT_GIVEN=1 _ONESHOT_RUN_CGROUP_PARENT=""
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/locks"
    exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock"
    _ONESHOT_RUN_LOCKED=1 _ONESHOT_RUN_GH_ME_GIVEN=1 _ONESHOT_RUN_GH_ME=tool-login
    _ONESHOT_RUN_WORK_QUEUE_GIVEN=1 _ONESHOT_RUN_WORK_QUEUE=(ok 0 '[]' 0)

    _ONESHOT_RUN_LOOP_READ=12 _ONESHOT_RUN_LOOP_WRITE=13 ONESHOT_RUN_PR_READ=x
    take_run_start_up_mark acme 2> "${TEST_TMP}/said"
    [ ! -s "${TEST_TMP}/said" ]
    [ "${ONESHOT_RUN_LOOP}" = 1 ]
    [ "${ONESHOT_RUN_PR_READ}" = 1 ]

    # slice 118's tool, which lists no --pr-read (or lists it for check alone): the loop, not the read, not a word
    local caps
    for caps in "${LOOP_EXEC_CAPABILITIES}" "${LOOP_EXEC_CAPABILITIES}run check --pr-read"$'\n'; do
        ORCHESTRATOR_CMD_CAPABILITIES="${caps}" ONESHOT_RUN_PR_READ=x
        take_run_start_up_mark acme 2> "${TEST_TMP}/said"
        [ ! -s "${TEST_TMP}/said" ]
        [ "${ONESHOT_RUN_LOOP}" = 1 ]
        [ "${ONESHOT_RUN_PR_READ}" = 0 ]
    done
    ORCHESTRATOR_CMD_CAPABILITIES="${PR_EXEC_CAPABILITIES}"

    # no loop taken: no read either
    _ONESHOT_RUN_LOOP_READ="" ONESHOT_RUN_PR_READ=x
    take_run_start_up_mark acme 2> /dev/null
    [ "${ONESHOT_RUN_LOOP}" = 0 ]
    [ "${ONESHOT_RUN_PR_READ}" = 0 ]
    _ONESHOT_RUN_LOOP_READ=12 ONESHOT_RUN_REEXEC=0 ONESHOT_RUN_PR_READ=x
    take_run_start_up_mark acme 2> /dev/null
    [ "${ONESHOT_RUN_PR_READ}" = 0 ]
}

@test "main reads a pull-request item's pull request through pr_read_for_item, with the index of the item it runs" {
    local body
    body=$(declare -f main)
    grep -q '^ *if ! pr_read_for_item "\$((item_index - 1))" "\${item_id}"; then$' <<< "${body}"
    # the direct path's read only: the open-PR pivot reads its pull request itself
    [ "$(grep -cE '(^|[ !])pr_json=\$\(fetch_pr_json "\$\{item_id\}"\)' <<< "${body}")" -eq 0 ]
    [ "$(grep -c 'pr_read_for_item ' <<< "${body}")" -eq 1 ]
}

# --- the Blocked step (slice 120 of ~127) -----------------------------------------------------------------------------

# Runs main's Blocked step for pull request 5 of acme/r1, item 0 of a loop of one the tool's run drives (_in_the_loop),
# asked of the run when $1 is on: the read is the run's (_PR_READ_BY_RUN 0, or PB_READ_BY when set), its fields say
# Blocked when PB_FIELDS is true (false by default), ORCHESTRATOR_CMD is /opt/the-tool and SESSION_BASE_DIR is
# PB_SESSION or /s/sessions; ORCHESTRATOR_CMD_UNLISTED_OPTIONS is PB_UNLISTED, and the loop is not the run's with
# PB_NO_LOOP set. reset_pr_invocation_counts_if_capped stands in for bash's own step, printing "bash step <id> <repo>"
# and returning PB_RESET_RC (with PB_DIE set it dies as save_pr_invocation_counts does), and _json_has_blocked_label
# prints "json read" and says not Blocked; the answer is waited for PB_SECS seconds when set. Prints the step's status,
# _PR_BLOCKED_REARMED and ONESHOT_RUN_PR_BLOCKED; with PB_TWICE set it takes the step again after.
_pr_blocked_in_the_loop() {
    export PB_ON="$1"
    _in_the_loop 'ONESHOT_RUN_LOOP=1 ONESHOT_RUN_PR_BLOCKED=0; [ "${PB_ON}" != on ] || ONESHOT_RUN_PR_BLOCKED=1
        [ -z "${PB_NO_LOOP:-}" ] || ONESHOT_RUN_LOOP=0
        _PR_READ_BY_RUN="${PB_READ_BY-0}" _PR_FIELDS_BLOCKED="${PB_FIELDS:-false}" ORCHESTRATOR_CMD=/opt/the-tool
        SESSION_BASE_DIR="${PB_SESSION:-/s/sessions}" ORCHESTRATOR_CMD_UNLISTED_OPTIONS="${PB_UNLISTED:-}"
        reset_pr_invocation_counts_if_capped() {
            printf "bash step %s %s\n" "$1" "$2"
            [ -z "${PB_DIE:-}" ] || die "Failed to write invocation guard file: $(pr_invocation_guard_file_path "$1")"
            return "${PB_RESET_RC:-0}"
        }
        _json_has_blocked_label() { printf "json read\n"; return 1; }
        [ -z "${PB_SECS:-}" ] || _RUN_PR_BLOCKED_ANSWER_SECS="${PB_SECS}"
        run_loop_next_item 0 1 || printf "no item\n"
        for n in 1 ${PB_TWICE:+2}; do
            rc=0
            pr_blocked_for_item 0 5 acme/r1 || rc=$?
            printf "rc=%s rearmed=%s pr-blocked=%s\n" "${rc}" "${_PR_BLOCKED_REARMED}" "${ONESHOT_RUN_PR_BLOCKED}"
            [ -z "${PB_SHOW_BY_RUN:-}" ] || printf "by-run=[%s]\n" "${_PR_BLOCKED_BY_RUN}"
            [ -z "${PB_SHOW_UNBLOCKED_BY:-}" ] || printf "unblocked-by=[%s]\n" "${_PR_UNBLOCKED_BY_RUN}"
        done' 1
}

# Each verdict the run can give for the read's fields, as main's own lines give the step, and the re-arm left to main
# unless the run did it
@test "a Blocked step the tool's run answers gives main the status its own lines give, and the re-arm when the run did it" {
    local fields reply expected
    while IFS='|' read -r fields reply expected; do
        rm -f "${TEST_TMP}/loop-requests" "${TEST_TMP}/blocked-requests" "${TEST_TMP}/blocked-environ"
        printf '%s\n' "${reply}" > "${TEST_TMP}/blocked-replies"
        export PB_FIELDS="${fields}"

        run _pr_blocked_in_the_loop on

        echo "${fields} ${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = "${expected}" ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked 0' ]
    done << 'CASES'
false|verdict unblocked|rc=0 rearmed=1 pr-blocked=1
false|verdict still-blocked|rc=1 rearmed=0 pr-blocked=1
true|verdict blocked|rc=1 rearmed=0 pr-blocked=1
false|verdict unknown|rc=2 rearmed=0 pr-blocked=1
CASES
    # bash's own lines give the same statuses, with the re-arm left to main
    for expected in "0|rc=0" "1|rc=1" "2|rc=2"; do
        export PB_FIELDS=false PB_RESET_RC="${expected%%|*}"
        run _pr_blocked_in_the_loop off
        [ "${output}" = "bash step 5 acme/r1"$'\n'"${expected#*|} rearmed=0 pr-blocked=0" ]
    done
    export PB_FIELDS=true
    run _pr_blocked_in_the_loop off
    [ "${output}" = "rc=1 rearmed=0 pr-blocked=0" ]
}

@test "a Blocked step the tool's run could not write the counters in dies as bash's own step dies" {
    export PB_SESSION="${TEST_TMP}/sessions" PB_DIE=1
    run _pr_blocked_in_the_loop off
    [ "${status}" -eq 1 ]
    local off="${output}"
    [[ "${off}" == *"✗ Failed to write invocation guard file: ${TEST_TMP}/sessions/PullRequest_5.invocations" ]]
    printf 'verdict died\n' > "${TEST_TMP}/blocked-replies"
    rm -f "${TEST_TMP}/loop-requests"

    run _pr_blocked_in_the_loop on

    [ "${status}" -eq 1 ]
    [ "${output}" = "${off#bash step 5 acme/r1$'\n'}" ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked 0' ]
}

# Nothing ran: bash takes the step itself, for this pull request and every later one
@test "a Blocked step the tool's run refuses warns once and is bash's, and so is every later one" {
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): /opt/the-tool refused the Blocked step of PR #5; taking it and every later one in bash"
    export PB_TWICE=1 PB_RESET_RC=2
    printf 'verdict refused\n' > "${TEST_TMP}/blocked-replies"

    run _pr_blocked_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "${output}" = $'\n'"${warning}"$'\nbash step 5 acme/r1\nrc=2 rearmed=0 pr-blocked=0\nbash step 5 acme/r1\nrc=2 rearmed=0 pr-blocked=0' ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked 0' ]

    # the refusal of a pull request whose fields say Blocked: bash's own lines take it for Blocked
    rm -f "${TEST_TMP}/loop-requests"
    export PB_FIELDS=true
    run _pr_blocked_in_the_loop on
    [ "${output}" = $'\n'"${warning}"$'\nrc=1 rearmed=0 pr-blocked=0\nrc=1 rearmed=0 pr-blocked=0' ]
}

# The run may have written state: the step is not taken again, the pull request skipped this tick (2)
@test "a Blocked step answered in a way main's step could not give, or not in time, warns once, skips the pull request and leaves every later one to bash" {
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): /opt/the-tool gave no usable answer for the Blocked step of PR #5; skipping it this tick and taking the step in bash for later pull requests"
    local fields reply second
    export PB_TWICE=1 PB_SECS=1
    while IFS='|' read -r fields reply; do
        rm -f "${TEST_TMP}/loop-requests"
        printf '%s\n' "${reply}" > "${TEST_TMP}/blocked-replies"
        export PB_FIELDS="${fields}"
        second="rc=1 rearmed=0 pr-blocked=0"
        [ "${fields}" = true ] || second="bash step 5 acme/r1"$'\n'"rc=0 rearmed=0 pr-blocked=0"

        run _pr_blocked_in_the_loop on

        echo "${fields} ${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = $'\n'"${warning}"$'\nrc=2 rearmed=0 pr-blocked=0\n'"${second}" ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked 0' ]
    done << 'CASES'
true|verdict unblocked
true|verdict still-blocked
true|verdict unknown
true|verdict died
false|verdict blocked
false|verdict Unblocked
false|verdict unblocked x
false|verdict
false|raw blocked\0un\0blocked\0
false|raw blocked\0unblocked
false|raw blocked\0refused
false|raw blocked\0
false|raw Blocked\0unblocked\0
false|raw junk\0
false|raw end\0
false|raw item\00\0
false|none
true|none
false|close
CASES
}

@test "the Blocked step asks the tool's run with main's values and the environment a command of this shell gets" {
    printf 'verdict unblocked\n' > "${TEST_TMP}/blocked-replies"
    # exported names of run_pr_blocked's own locals: what cat read was read before them
    export PB_SESSION="${TEST_TMP}/the sessions" secs=outer kind=outer

    run _pr_blocked_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "$(cat "${TEST_TMP}/blocked-requests")" = "5|acme/r1|${TEST_TMP}/the sessions|/opt/the-tool|set|${PATH}|set|${HOME}|$(tr -cd '\0' < "${TEST_TMP}/blocked-environ" | wc -c)" ]
    tr '\0' '\n' < "${TEST_TMP}/blocked-environ" | grep -qx "HOME=${HOME}"
    tr '\0' '\n' < "${TEST_TMP}/blocked-environ" | grep -qx "secs=outer"
    tr '\0' '\n' < "${TEST_TMP}/blocked-environ" | grep -qx "kind=outer"
    [[ "$(tr '\0' '\n' < "${TEST_TMP}/blocked-environ" | tail -n 1)" == _=*/cat ]]
}

# The run compares the child's standard files with its own as soon as the request is whole (kcmp): the request is
# written without redirecting this shell's own stdout or stderr meanwhile, or the run would see the loop's pipe or
# /dev/null there and refuse at random
@test "the Blocked step's request is written with this shell's stdout and stderr left as they are" {
    printf 'verdict unblocked\n' > "${TEST_TMP}/blocked-replies"
    # more environment than a pipe holds: the request's writer is still writing when the run has read the count
    PB_LARGE="$(head -c 100000 /dev/zero | tr '\0' x)"
    export PB_LARGE

    run _pr_blocked_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "${output}" = "rc=0 rearmed=1 pr-blocked=1" ]
    local child_out child_err own_out own_err
    read -r child_out child_err own_out own_err < "${TEST_TMP}/blocked-fds"
    echo "${child_out} ${child_err} ${own_out} ${own_err}"
    [ -n "${own_out}" ]
    [ "${child_out}" = "${own_out}" ]
    [ "${child_err}" = "${own_err}" ]
    tr '\0' '\n' < "${TEST_TMP}/blocked-environ" | grep -q '^PB_LARGE=x'
}

# Bash's own read of the environment it would hand the run failing: one warning, bash takes the step, and every
# later one
@test "the Blocked step is bash's own, with one warning, when this shell's environment cannot be read" {
    printf 'verdict unblocked\n' > "${TEST_TMP}/blocked-replies"
    # shellcheck disable=SC2329 # replaces cat for run_pr_blocked's environment read
    cat() { [ "${1-}" != /proc/self/environ ] || return 1; command cat "$@"; }
    export -f cat

    run _pr_blocked_in_the_loop on

    unset -f cat
    echo "${output}"
    [ "${status}" -eq 0 ]
    [ "$(grep -c "this shell's environment could not be read for the Blocked step of PR #5; taking it and every later one in bash" <<< "${output}")" -eq 1 ]
    [ "$(grep -v "environment could not be read" <<< "${output}" | grep -v '^$')" = $'bash step 5 acme/r1\nrc=0 rearmed=0 pr-blocked=0' ]
    [ ! -e "${TEST_TMP}/blocked-requests" ]
}

# The re-arm a step the run took is that step's alone: a later step bash takes gets main's own re-arm again
@test "a Blocked step bash takes after one the tool's run re-armed is re-armed by main" {
    printf 'verdict unblocked\nverdict refused\n' > "${TEST_TMP}/blocked-replies"
    export PB_TWICE=1

    run _pr_blocked_in_the_loop on

    echo "${output}"
    [ "${status}" -eq 0 ]
    [ "$(grep -v "refused the Blocked step" <<< "${output}" | grep -v '^$')" = $'rc=0 rearmed=1 pr-blocked=1\nbash step 5 acme/r1\nrc=0 rearmed=0 pr-blocked=0' ]
}

@test "the Blocked step is bash's own, without a word, when it is not asked of the run" {
    local expected=$'bash step 5 acme/r1\nrc=0 rearmed=0 pr-blocked=0' variable value
    run _pr_blocked_in_the_loop off
    [ "${output}" = "${expected}" ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = "next 0" ]
    # the read not the run's, fields that say neither true nor false (bash reads the JSON), a state marker option an
    # older tool would not take, the loop not the run's
    for variable in PB_READ_BY=1 PB_READ_BY= PB_FIELDS=old "PB_UNLISTED=state marker --kind" PB_NO_LOOP=1; do
        rm -f "${TEST_TMP}/loop-requests"
        value="${expected/pr-blocked=0/pr-blocked=1}"
        [ "${variable}" != PB_FIELDS=old ] || value="json read"$'\n'"${value}"
        export "${variable?}"

        run _pr_blocked_in_the_loop on

        echo "${variable}: ${output}"
        [ "${output}" = "${value}" ]
        [ ! -e "${TEST_TMP}/blocked-requests" ]
        unset "${variable%%=*}"
    done
    # an option line for another state command does not count
    export PB_UNLISTED="state invocations --ctype"
    printf 'verdict unblocked\n' > "${TEST_TMP}/blocked-replies"
    run _pr_blocked_in_the_loop on
    [ "${output}" = "rc=0 rearmed=1 pr-blocked=1" ]
}

@test "run_pr_read records the item whose pull request the tool's run read, open, and nothing for any other read" {
    local reply
    export PR_SHOW_BY_RUN=1
    _pr_fields OPEN false > "${TEST_TMP}/pr-fields"
    run _pr_read_in_the_loop off
    [[ "${output}" == *$'\nby-run=[]' ]]
    for reply in "read open -" "read closed -" "read fetch-failed -" "read fields-failed exit:3" refused; do
        {
            printf '%s\0' '{"n":5}'
            case "${reply}" in "read open "*) cat "${TEST_TMP}/pr-fields" ;; "read closed "*) _pr_fields CLOSED false ;; esac
        } > "${TEST_TMP}/pr-content"
        if [ "${reply}" = refused ]; then rm -f "${TEST_TMP}/pr-replies"; else printf '%s pr-content\n' "${reply}" > "${TEST_TMP}/pr-replies"; fi

        run _pr_read_in_the_loop on

        echo "${reply}: ${output}"
        if [ "${reply}" = "read open -" ]; then
            [[ "${output}" == *$'\nby-run=[0]' ]]
        else
            [[ "${output}" == *$'\nby-run=[]' ]]
        fi
    done
}

@test "take_run_start_up_mark hands the Blocked step over only with the pull request read and run exec listing --pr-blocked" {
    ONESHOT_RUN_REEXEC=1 ORCHESTRATOR_CMD_CHECKED=1 ORCHESTRATOR_CMD_CAPABILITIES="${BLOCKED_EXEC_CAPABILITIES}"
    _ONESHOT_RUN_CGROUP_PARENT_GIVEN=1 _ONESHOT_RUN_CGROUP_PARENT=""
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/locks"
    exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock"
    _ONESHOT_RUN_LOCKED=1 _ONESHOT_RUN_GH_ME_GIVEN=1 _ONESHOT_RUN_GH_ME=tool-login
    _ONESHOT_RUN_WORK_QUEUE_GIVEN=1 _ONESHOT_RUN_WORK_QUEUE=(ok 0 '[]' 0)

    _ONESHOT_RUN_LOOP_READ=12 _ONESHOT_RUN_LOOP_WRITE=13 ONESHOT_RUN_PR_BLOCKED=x
    take_run_start_up_mark acme 2> "${TEST_TMP}/said"
    [ ! -s "${TEST_TMP}/said" ]
    [ "${ONESHOT_RUN_PR_READ}" = 1 ]
    [ "${ONESHOT_RUN_PR_BLOCKED}" = 1 ]

    # slice 119's tool (or one listing it for check alone, or without --pr-read): not a word, no Blocked step
    local caps
    for caps in "${PR_EXEC_CAPABILITIES}" "${PR_EXEC_CAPABILITIES}run check --pr-blocked"$'\n' \
        "${LOOP_EXEC_CAPABILITIES}run exec --pr-blocked"$'\n'; do
        ORCHESTRATOR_CMD_CAPABILITIES="${caps}" ONESHOT_RUN_PR_BLOCKED=x
        take_run_start_up_mark acme 2> "${TEST_TMP}/said"
        [ ! -s "${TEST_TMP}/said" ]
        [ "${ONESHOT_RUN_LOOP}" = 1 ]
        [ "${ONESHOT_RUN_PR_BLOCKED}" = 0 ]
    done
    [ "${ONESHOT_RUN_PR_READ}" = 0 ]
    ORCHESTRATOR_CMD_CAPABILITIES="${BLOCKED_EXEC_CAPABILITIES}"

    # no loop taken, or not the re-run: no Blocked step either
    _ONESHOT_RUN_LOOP_READ="" ONESHOT_RUN_PR_BLOCKED=x
    take_run_start_up_mark acme 2> /dev/null
    [ "${ONESHOT_RUN_PR_BLOCKED}" = 0 ]
    _ONESHOT_RUN_LOOP_READ=12 ONESHOT_RUN_REEXEC=0 ONESHOT_RUN_PR_BLOCKED=x
    take_run_start_up_mark acme 2> /dev/null
    [ "${ONESHOT_RUN_PR_BLOCKED}" = 0 ]
}

@test "a tool that lists run with --pr-read but not --pr-blocked (slice 119's) is never asked, and the tick runs in bash" {
    local lacks
    for lacks in "run check --pr-blocked" "run exec --pr-blocked" $'run check --pr-blocked\nrun exec --pr-blocked'; do
        printf '%s\n' "${lacks}" > "${TEST_TMP}/lacks"
        _checked

        run --separate-stderr exec_oneshot_through_tool acme --owner acme

        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: the installed tool does not list run with --pr-blocked" ]
        [ -z "$(_run_calls)" ]
    done
}

@test "main takes a pull-request item's Blocked step through pr_blocked_for_item, its re-arm left out when the run did it" {
    local body
    body=$(declare -f main)
    grep -q '^ *pr_blocked_for_item "\$((item_index - 1))" "\${item_id}" "\${item_repo}" || capped_reset_status=\$?;\?$' <<< "${body}"
    [ "$(grep -c 'pr_blocked_for_item ' <<< "${body}")" -eq 1 ]
    [ "$(grep -c '\[ "\${_PR_BLOCKED_REARMED}" = 1 \] || clear_blocked_marker "PullRequest" "\${item_id}"' <<< "${body}")" -eq 1 ]
    [ "$(grep -c '\[ "\${_PR_BLOCKED_REARMED}" = 1 \] || reset_env_unblock_attempts "\${item_id}"' <<< "${body}")" -eq 1 ]
    # the direct path's step only: the open-PR pivot takes its own
    [ "$(grep -c 'reset_pr_invocation_counts_if_capped "\${item_id}"' <<< "${body}")" -eq 0 ]
    [ "$(grep -c 'reset_pr_invocation_counts_if_capped "\${open_pr}"' <<< "${body}")" -eq 1 ]
}

# --- the Blocked side (slice 121 of ~128) ------------------------------------------------------------------------------

# Runs main's Blocked side for pull request 5 of acme/r1, item 0 of a loop of one the tool's run drives (_in_the_loop),
# asked of the run when $1 is on: the Blocked step was the run's (_PR_BLOCKED_BY_RUN 0, or PS_BLOCKED_BY when set),
# ORCHESTRATOR_CMD is /opt/the-tool, ORCHESTRATOR_IMAGE ghcr.io/x/agent, the caps 3, 10 and 5, SESSION_BASE_DIR
# PS_SESSION or /s/sessions and ORCHESTRATOR_CMD_UNLISTED_OPTIONS PS_UNLISTED; the loop is not the run's with
# PS_NO_LOOP set, and LC_COLLATE is set without being exported with PS_UNEXPORTED set. try_auto_unblock_env_diagnosed_pr
# stands in for bash's own auto-unblock, printing "bash try <id> <repo> <json>" and returning PS_TRY_RC (1 by default),
# and mark_capped_block_for_forgiveness for its forgiveness, printing "bash forgive <type> <id> <repo>"; the answer is
# waited for PS_SECS seconds when set. Prints the side's status and ONESHOT_RUN_PR_BLOCKED_SIDE; with PS_TWICE set it
# takes the side again after, its Blocked step the run's again.
_pr_side_in_the_loop() {
    export PS_ON="$1"
    _in_the_loop 'ONESHOT_RUN_LOOP=1 ONESHOT_RUN_PR_BLOCKED_SIDE=0; [ "${PS_ON}" != on ] || ONESHOT_RUN_PR_BLOCKED_SIDE=1
        [ -z "${PS_NO_LOOP:-}" ] || ONESHOT_RUN_LOOP=0
        [ -z "${PS_UNEXPORTED:-}" ] || { LC_COLLATE=C; export -n LC_COLLATE; }
        ORCHESTRATOR_CMD=/opt/the-tool ORCHESTRATOR_IMAGE=ghcr.io/x/agent SESSION_BASE_DIR="${PS_SESSION:-/s/sessions}"
        ORCHESTRATOR_CMD_UNLISTED_OPTIONS="${PS_UNLISTED:-}" pr_json="{\"n\":5}"
        MAX_PR_ENV_AUTO_UNBLOCKS=3 MAX_PR_TOTAL_INVOCATIONS=10 MAX_PR_IDLE_INVOCATIONS=5
        try_auto_unblock_env_diagnosed_pr() { printf "bash try %s %s %s\n" "$1" "$2" "$3"; return "${PS_TRY_RC:-1}"; }
        mark_capped_block_for_forgiveness() { printf "bash forgive %s %s %s\n" "$1" "$2" "$3"; }
        [ -z "${PS_SECS:-}" ] || _RUN_PR_BLOCKED_SIDE_ANSWER_SECS="${PS_SECS}"
        if [ -n "${PS_NOTICE:-}" ]; then
            ONESHOT_RUN_PR_BLOCKED_NOTICE=1 REPO_FULL=acme/r1 _WF_CACHED_REPO=acme/r1
            [ -z "${PN_SECS:-}" ] || _RUN_PR_BLOCKED_NOTICE_ANSWER_SECS="${PN_SECS}"
            notify_discord_blocked_item() { printf "bash notify %s %s\n" "$1" "$2"; }
        fi
        run_loop_next_item 0 1 || printf "no item\n"
        for n in 1 ${PS_TWICE:+2}; do
            rc=0
            _PR_BLOCKED_BY_RUN="${PS_BLOCKED_BY-0}"
            if [ -n "${PS_SHOW_SIDE_BY:-}" ]; then
                run_pr_blocked_side 0 5 acme/r1 || rc=$?
                printf "side-by=[%s]\n" "${_PR_SIDE_BY_RUN}"
                continue
            fi
            pr_blocked_side_for_item 0 5 acme/r1 || rc=$?
            printf "rc=%s side=%s by-run=[%s]\n" "${rc}" "${ONESHOT_RUN_PR_BLOCKED_SIDE}" "${_PR_BLOCKED_BY_RUN}"
        done' 1
}

# bash's own lines for the side: try_auto_unblock_env_diagnosed_pr, then the "is blocked" line and the forgiveness
_PS_BASH_BLOCKED=$'bash try 5 acme/r1 {"n":5}\n\n→ PR #5 in acme/r1 is blocked - skipping (not counting as active work)\nbash forgive PullRequest 5 acme/r1'

@test "a Blocked side the tool's run answers gives main the status bash's own lines give" {
    local reply expected
    while IFS='|' read -r reply expected; do
        rm -f "${TEST_TMP}/loop-requests" "${TEST_TMP}/side-requests" "${TEST_TMP}/side-environ"
        printf '%s\n' "${reply}" > "${TEST_TMP}/side-replies"

        run _pr_side_in_the_loop on

        echo "${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = "${expected//\\n/$'\n'}" ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked-side 0' ]
    done << 'CASES'
side auto-unblocked|rc=4 side=1 by-run=[]
side blocked|rc=1 side=1 by-run=[]
side blocked-unmarked|bash forgive PullRequest 5 acme/r1\nrc=1 side=1 by-run=[]
CASES
    # bash's own lines give the same statuses
    run _pr_side_in_the_loop off
    [ "${output}" = "${_PS_BASH_BLOCKED}"$'\nrc=1 side=0 by-run=[0]' ]
    export PS_TRY_RC=0
    run _pr_side_in_the_loop off
    [ "${output}" = $'bash try 5 acme/r1 {"n":5}\nrc=4 side=0 by-run=[0]' ]
}

@test "a Blocked side the tool's run could not write the attempts count in dies as bash's own side dies" {
    export PS_SESSION="${TEST_TMP}/sessions"
    printf 'side died\n' > "${TEST_TMP}/side-replies"

    run _pr_side_in_the_loop on

    [ "${status}" -eq 1 ]
    [ "${output}" = $'\n'"✗ Failed to write env-unblock-attempts guard file: ${TEST_TMP}/sessions/PullRequest_5.env-unblocks" ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked-side 0' ]
}

# Nothing that changes anything ran: bash takes the side itself, for this pull request and every later one
@test "a Blocked side the tool's run refuses warns once and is bash's, and so is every later one" {
    export PS_TWICE=1
    printf 'side refused\n' > "${TEST_TMP}/side-replies"

    run _pr_side_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "${output}" = $'\n'"! The tool's run (ORCHESTRATOR_DOTNET_RUN): /opt/the-tool refused the Blocked side of PR #5; taking it and every later one in bash"$'\n'"${_PS_BASH_BLOCKED}"$'\nrc=1 side=0 by-run=[]\n'"${_PS_BASH_BLOCKED}"$'\nrc=1 side=0 by-run=[0]' ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked-side 0' ]
}

# The run may have removed the label or commented: the side is not taken again, never counted as auto-unblocked, and
# the pull request is skipped this tick (2)
@test "a Blocked side answered in a way bash's side could not give, or not in time, warns once, skips the pull request and leaves every later one to bash" {
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): /opt/the-tool gave no usable answer for the Blocked side of PR #5; skipping it this tick and taking the side in bash for later pull requests"
    local reply
    export PS_TWICE=1 PS_SECS=1
    while IFS= read -r reply; do
        rm -f "${TEST_TMP}/loop-requests"
        printf '%s\n' "${reply}" > "${TEST_TMP}/side-replies"

        run _pr_side_in_the_loop on

        echo "${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = $'\n'"${warning}"$'\nrc=2 side=0 by-run=[]\n'"${_PS_BASH_BLOCKED}"$'\nrc=1 side=0 by-run=[0]' ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked-side 0' ]
    done << 'CASES'
side unblocked
side still-blocked
side unknown
side Blocked
side auto-unblocked x
side
raw blocked-side\0auto-\0unblocked\0
raw blocked-side\0auto-unblocked
raw blocked-side\0refused
raw blocked-side\0
raw blocked\0blocked\0
raw Blocked-side\0blocked\0
raw junk\0
raw end\0
raw item\00\0
none
close
CASES
}

@test "the Blocked side asks the tool's run with main's values and the environment a command of this shell gets" {
    printf 'side blocked\n' > "${TEST_TMP}/side-replies"
    # exported names of run_pr_blocked_side's own locals: what cat read was read before them
    export PS_SESSION="${TEST_TMP}/the sessions" secs=outer kind=outer

    run _pr_side_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "$(cat "${TEST_TMP}/side-requests")" = "5|acme/r1|${TEST_TMP}/the sessions|/opt/the-tool|ghcr.io/x/agent|3|10|5|set|${PATH}|set|${HOME}|$(tr -cd '\0' < "${TEST_TMP}/side-environ" | wc -c)" ]
    tr '\0' '\n' < "${TEST_TMP}/side-environ" | grep -qx "HOME=${HOME}"
    tr '\0' '\n' < "${TEST_TMP}/side-environ" | grep -qx "secs=outer"
    tr '\0' '\n' < "${TEST_TMP}/side-environ" | grep -qx "kind=outer"
    [[ "$(tr '\0' '\n' < "${TEST_TMP}/side-environ" | tail -n 1)" == _=*/cat ]]
}

@test "the Blocked side is bash's own, with one warning, when this shell's environment cannot be read" {
    printf 'side blocked\n' > "${TEST_TMP}/side-replies"
    # shellcheck disable=SC2329 # replaces cat for run_pr_blocked_side's environment read
    cat() { [ "${1-}" != /proc/self/environ ] || return 1; command cat "$@"; }
    export -f cat

    run _pr_side_in_the_loop on

    unset -f cat
    echo "${output}"
    [ "${status}" -eq 0 ]
    [ "$(grep -c "this shell's environment could not be read for the Blocked side of PR #5; taking it and every later one in bash" <<< "${output}")" -eq 1 ]
    [ "$(grep -v "environment could not be read" <<< "${output}")" = $'\n'"${_PS_BASH_BLOCKED}"$'\nrc=1 side=0 by-run=[]' ]
    [ ! -e "${TEST_TMP}/side-requests" ]
}

@test "the Blocked side is bash's own, without a word, when it is not asked of the run" {
    local expected="${_PS_BASH_BLOCKED}"$'\nrc=1 side=0 by-run=[0]' variable value
    run _pr_side_in_the_loop off
    [ "${output}" = "${expected}" ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = "next 0" ]
    # the Blocked step not the run's (another item's, or none), an attempts or counters option an older tool would not
    # take, the loop not the run's, a locale variable set without being exported
    for variable in PS_BLOCKED_BY=1 PS_BLOCKED_BY= "PS_UNLISTED=state env-unblock-attempts --ctype" \
        "PS_UNLISTED=state invocations --collate" PS_NO_LOOP=1 PS_UNEXPORTED=1; do
        rm -f "${TEST_TMP}/loop-requests"
        value="${expected/side=0/side=1}"
        case "${variable}" in
            PS_BLOCKED_BY=1) value="${value/by-run=\[0\]/by-run=[1]}" ;;
            PS_BLOCKED_BY=) value="${value/by-run=\[0\]/by-run=[]}" ;;
            PS_UNLISTED=* | PS_UNEXPORTED=1) value="${value/by-run=\[0\]/by-run=[]}" ;;
        esac
        export "${variable?}"

        run _pr_side_in_the_loop on

        echo "${variable}: ${output}"
        [ "${output}" = "${value}" ]
        run grep -qs '^blocked-side' "${TEST_TMP}/loop-requests"
        [ "${status}" -ne 0 ]
        [ ! -e "${TEST_TMP}/side-requests" ]
        unset "${variable%%=*}"
    done
    # an option line for another state command does not count
    export PS_UNLISTED="state marker --kind"
    printf 'side blocked\n' > "${TEST_TMP}/side-replies"
    run _pr_side_in_the_loop on
    [ "${output}" = "rc=1 side=1 by-run=[]" ]
}

@test "run_pr_blocked records the item whose Blocked step the tool's run answered blocked or still-blocked, and nothing for any other answer" {
    local fields reply expected
    export PB_SHOW_BY_RUN=1 PB_SECS=1
    while IFS='|' read -r fields reply expected; do
        printf '%s\n' "${reply}" > "${TEST_TMP}/blocked-replies"
        export PB_FIELDS="${fields}"

        run _pr_blocked_in_the_loop on

        echo "${fields} ${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output##*$'\n'}" = "by-run=[${expected}]" ]
    done << 'CASES'
true|verdict blocked|0
false|verdict still-blocked|0
false|verdict unblocked|
false|verdict unknown|
false|verdict refused|
false|none|
CASES
    # bash's own step: nothing
    export PB_FIELDS=true
    run _pr_blocked_in_the_loop off
    [ "${output##*$'\n'}" = "by-run=[]" ]
}

# The record is cleared at the start of each Blocked step, so a second step for the same item index that the run does
# not answer blocked or still-blocked leaves nothing from the first behind
@test "run_pr_blocked asked twice for one item index records only what the second answer gives" {
    local second expected
    export PB_SHOW_BY_RUN=1 PB_SECS=1 PB_TWICE=1 PB_FIELDS=false
    while IFS='|' read -r second expected; do
        printf 'verdict still-blocked\n%s\n' "${second}" > "${TEST_TMP}/blocked-replies"

        run _pr_blocked_in_the_loop on

        echo "${second}: ${output}"
        [ "${status}" -eq 0 ]
        [[ "${output}" == *$'by-run=[0]\n'* ]]
        [ "${output##*$'\n'}" = "by-run=[${expected}]" ]
    done << 'CASES'
verdict still-blocked|0
verdict unblocked|
verdict unknown|
verdict refused|
none|
CASES
}

@test "take_run_start_up_mark hands the Blocked side over only with the Blocked step and run exec listing --pr-blocked-side" {
    ONESHOT_RUN_REEXEC=1 ORCHESTRATOR_CMD_CHECKED=1 ORCHESTRATOR_CMD_CAPABILITIES="${SIDE_EXEC_CAPABILITIES}"
    _ONESHOT_RUN_CGROUP_PARENT_GIVEN=1 _ONESHOT_RUN_CGROUP_PARENT=""
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/locks"
    exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock"
    _ONESHOT_RUN_LOCKED=1 _ONESHOT_RUN_GH_ME_GIVEN=1 _ONESHOT_RUN_GH_ME=tool-login
    _ONESHOT_RUN_WORK_QUEUE_GIVEN=1 _ONESHOT_RUN_WORK_QUEUE=(ok 0 '[]' 0)

    _ONESHOT_RUN_LOOP_READ=12 _ONESHOT_RUN_LOOP_WRITE=13 ONESHOT_RUN_PR_BLOCKED_SIDE=x
    take_run_start_up_mark acme 2> "${TEST_TMP}/said"
    [ ! -s "${TEST_TMP}/said" ]
    [ "${ONESHOT_RUN_PR_BLOCKED}" = 1 ]
    [ "${ONESHOT_RUN_PR_BLOCKED_SIDE}" = 1 ]

    # slice 120's tool (or one listing it for check alone, or without --pr-blocked): not a word, no Blocked side
    local caps
    for caps in "${BLOCKED_EXEC_CAPABILITIES}" "${BLOCKED_EXEC_CAPABILITIES}run check --pr-blocked-side"$'\n' \
        "${PR_EXEC_CAPABILITIES}run exec --pr-blocked-side"$'\n'; do
        ORCHESTRATOR_CMD_CAPABILITIES="${caps}" ONESHOT_RUN_PR_BLOCKED_SIDE=x
        take_run_start_up_mark acme 2> "${TEST_TMP}/said"
        [ ! -s "${TEST_TMP}/said" ]
        [ "${ONESHOT_RUN_PR_READ}" = 1 ]
        [ "${ONESHOT_RUN_PR_BLOCKED_SIDE}" = 0 ]
    done
    [ "${ONESHOT_RUN_PR_BLOCKED}" = 0 ]

    # not the re-run: no Blocked side either
    ORCHESTRATOR_CMD_CAPABILITIES="${SIDE_EXEC_CAPABILITIES}" ONESHOT_RUN_REEXEC=0 ONESHOT_RUN_PR_BLOCKED_SIDE=x
    take_run_start_up_mark acme 2> /dev/null
    [ "${ONESHOT_RUN_PR_BLOCKED_SIDE}" = 0 ]
}

@test "a tool that lists run with --pr-blocked but not --pr-blocked-side (slice 120's) is never asked, and the tick runs in bash" {
    local lacks
    for lacks in "run check --pr-blocked-side" "run exec --pr-blocked-side" $'run check --pr-blocked-side\nrun exec --pr-blocked-side'; do
        printf '%s\n' "${lacks}" > "${TEST_TMP}/lacks"
        _checked

        run --separate-stderr exec_oneshot_through_tool acme --owner acme

        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: the installed tool does not list run with --pr-blocked-side" ]
        [ -z "$(_run_calls)" ]
    done
}

@test "main takes a blocked pull-request item's Blocked side and its Discord notice through pr_blocked_side_for_item" {
    local body
    body=$(declare -f main)
    grep -q '^ *\[ "\${capped_reset_status}" -ne 1 \] || pr_blocked_side_for_item "\$((item_index - 1))" "\${item_id}" "\${item_repo}" || capped_reset_status=\$?;\?$' <<< "${body}"
    [ "$(grep -c 'pr_blocked_side_for_item ' <<< "${body}")" -eq 1 ]
    [ "$(grep -c 'if \[ "\${capped_reset_status}" -eq 4 \]; then' <<< "${body}")" -eq 1 ]
    [ "$(grep -c 'notify_discord_blocked_item "PullRequest" "\${item_id}"' <<< "${body}")" -eq 0 ]
    # the direct path's side only: the open-PR pivot keeps its own
    [ "$(grep -c 'try_auto_unblock_env_diagnosed_pr "\${item_id}"' <<< "${body}")" -eq 0 ]
    [ "$(grep -c 'mark_capped_block_for_forgiveness "PullRequest" "\${item_id}"' <<< "${body}")" -eq 0 ]
    [ "$(grep -c 'try_auto_unblock_env_diagnosed_pr "\${open_pr}"' <<< "${body}")" -eq 1 ]
}

# --- the Discord blocked notice (slice 122 of ~128) -------------------------------------------------------------------

# Runs pr_blocked_notice_for_item for pull request 5 of acme/r1, item 0 of a one-item loop whose Blocked side the run
# answered (_PR_SIDE_BY_RUN 0, PN_SIDE_BY for another), the notice handed over when $1 is "on", board discovery done for
# acme/r1 with two options, and bash's notify_discord_blocked_item standing in as one line: prints what it printed,
# its status and the switch after it, twice with PN_TWICE
_pr_notice_in_the_loop() {
    export PN_ON="$1"
    _in_the_loop 'ONESHOT_RUN_LOOP=1 ONESHOT_RUN_PR_BLOCKED_NOTICE=0; [ "${PN_ON}" != on ] || ONESHOT_RUN_PR_BLOCKED_NOTICE=1
        [ -z "${PN_NO_LOOP:-}" ] || ONESHOT_RUN_LOOP=0
        ORCHESTRATOR_CMD=/opt/the-tool SESSION_BASE_DIR="${PN_SESSION:-/s/sessions}" REPO_FULL=acme/r1
        _WF_CACHED_REPO="${PN_CACHED-acme/r1}" _WF_PROJECT_ID=P1
        _WF_OPTION_IDS=([Todo]=o1 ["AI Review"]=o2)
        [ -z "${PN_BAD_OPTION:-}" ] || _WF_OPTION_IDS[$(printf "a\037b")]=o3
        _WF_ITEM_STATUS_FETCHED[acme/r1]=1 _WF_ITEM_STATUS_OPTION_ID[acme/r1/5]=o2 _WF_ITEM_BOARD_PRESENCE[acme/r1/5]=present
        DISCORD_WEBHOOK_URL_BLOCKED_PR="http://127.0.0.1:9/hook-a http://127.0.0.1:9/hook-b"
        notify_discord_blocked_item() { printf "bash notify %s %s\n" "$1" "$2"; }
        [ -z "${PN_SECS:-}" ] || _RUN_PR_BLOCKED_NOTICE_ANSWER_SECS="${PN_SECS}"
        run_loop_next_item 0 1 || printf "no item\n"
        [ -z "${PN_IFS:-}" ] || IFS=,
        [ -z "${PN_NOCLOBBER:-}" ] || set -C
        for n in 1 ${PN_TWICE:+2}; do
            rc=0
            _PR_SIDE_BY_RUN="${PN_SIDE_BY-0}"
            pr_blocked_notice_for_item 0 5 acme/r1 || rc=$?
            printf "rc=%s notice=%s side-by-run=[%s]\n" "${rc}" "${ONESHOT_RUN_PR_BLOCKED_NOTICE}" "${_PR_SIDE_BY_RUN}"
        done' 1
}

@test "a Discord blocked notice the tool's run answers posted, skipped or unbuilt leaves the pull request Blocked, bash posting nothing" {
    local reply
    for reply in posted skipped unbuilt; do
        rm -f "${TEST_TMP}/loop-requests"
        printf 'notice %s\n' "${reply}" > "${TEST_TMP}/notice-replies"

        run _pr_notice_in_the_loop on

        echo "${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = "rc=1 notice=1 side-by-run=[]" ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked-notice 0' ]
    done
    # bash's own notice gives the same status
    run _pr_notice_in_the_loop off
    [ "${output}" = $'bash notify PullRequest 5\nrc=1 notice=0 side-by-run=[0]' ]
}

# Nothing was posted or written: bash posts the notice itself, for this pull request and every later one
@test "a Discord blocked notice the tool's run refuses warns once and is bash's, and so is every later one" {
    export PN_TWICE=1
    printf 'notice refused\n' > "${TEST_TMP}/notice-replies"

    run _pr_notice_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "${output}" = $'\n'"! The tool's run (ORCHESTRATOR_DOTNET_RUN): /opt/the-tool refused the Discord blocked notice of PR #5; posting it and every later one in bash"$'\nbash notify PullRequest 5\nrc=1 notice=0 side-by-run=[]\nbash notify PullRequest 5\nrc=1 notice=0 side-by-run=[0]' ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked-notice 0' ]
}

# The run may have posted it: it is not posted again, and the pull request is skipped this tick (2)
@test "a Discord blocked notice answered in a way bash could not give, or not in time, warns once, skips the pull request and leaves every later one to bash" {
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): /opt/the-tool gave no usable answer for the Discord blocked notice of PR #5; skipping it this tick and posting the notice in bash for later pull requests"
    local reply
    export PN_TWICE=1 PN_SECS=1
    while IFS= read -r reply; do
        rm -f "${TEST_TMP}/loop-requests"
        printf '%s\n' "${reply}" > "${TEST_TMP}/notice-replies"

        run _pr_notice_in_the_loop on

        echo "${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = $'\n'"${warning}"$'\nrc=2 notice=0 side-by-run=[]\nbash notify PullRequest 5\nrc=1 notice=0 side-by-run=[0]' ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked-notice 0' ]
    done << 'CASES'
notice failed
notice Posted
notice blocked
notice posted x
notice
raw blocked-notice\0pos\0ted\0
raw blocked-notice\0posted
raw blocked-notice\0refused
raw blocked-notice\0
raw blocked-side\0posted\0
raw Blocked-notice\0posted\0
raw junk\0
raw end\0
raw item\00\0
none
close
CASES
}

@test "the Discord blocked notice asks the tool's run with main's values, the webhook list and the environment a command of this shell gets" {
    printf 'notice posted\n' > "${TEST_TMP}/notice-replies"
    # exported names of run_pr_blocked_notice's own locals: what cat read was read before them
    export PN_SESSION="${TEST_TMP}/the sessions" secs=outer key=outer
    local -A options=([Todo]=o1 ["AI Review"]=o2)
    local name expected_options=""
    for name in "${!options[@]}"; do expected_options+="${name}"$'\x1f'"${options[${name}]}"$'\x1e'; done

    run _pr_notice_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "${output}" = "rc=1 notice=1 side-by-run=[]" ]
    [ "$(cat "${TEST_TMP}/notice-requests")" = "5|acme/r1|acme/r1|${TEST_TMP}/the sessions|/opt/the-tool|http://127.0.0.1:9/hook-a http://127.0.0.1:9/hook-b|P1|1|o2|present|2|${expected_options}|set|${PATH}|set|${HOME}|$(tr -cd '\0' < "${TEST_TMP}/notice-environ" | wc -c)" ]
    tr '\0' '\n' < "${TEST_TMP}/notice-environ" | grep -qx "HOME=${HOME}"
    tr '\0' '\n' < "${TEST_TMP}/notice-environ" | grep -qx "secs=outer"
    tr '\0' '\n' < "${TEST_TMP}/notice-environ" | grep -qx "key=outer"
    [[ "$(tr '\0' '\n' < "${TEST_TMP}/notice-environ" | tail -n 1)" == _=*/cat ]]
}

@test "the Discord blocked notice is bash's own, with one warning, when this shell's environment cannot be read" {
    printf 'notice posted\n' > "${TEST_TMP}/notice-replies"
    # shellcheck disable=SC2329 # replaces cat for run_pr_blocked_notice's environment read
    cat() {
        [ "${1-}" != /proc/self/environ ] || return 1
        command cat "$@"
    }
    export -f cat

    run _pr_notice_in_the_loop on

    unset -f cat
    echo "${output}"
    [ "${status}" -eq 0 ]
    [ "$(grep -c "this shell's environment could not be read for the Discord blocked notice of PR #5; posting it and every later one in bash" <<< "${output}")" -eq 1 ]
    [ "$(grep -v "environment could not be read" <<< "${output}")" = $'\nbash notify PullRequest 5\nrc=1 notice=0 side-by-run=[]' ]
    [ ! -e "${TEST_TMP}/notice-requests" ]
}

@test "the Discord blocked notice is bash's own, without a word, when it is not asked of the run" {
    local variable value
    printf 'notice posted\n' > "${TEST_TMP}/notice-replies"
    # the side not the run's (another item's, or none), the loop not the run's, board discovery not done for this
    # repository, an IFS that is not the default, noclobber on, a board option holding a separator
    for variable in PN_SIDE_BY=1 PN_SIDE_BY= PN_NO_LOOP=1 PN_CACHED=acme/other PN_CACHED= PN_IFS=1 PN_NOCLOBBER=1 \
        PN_BAD_OPTION=1; do
        rm -f "${TEST_TMP}/loop-requests"
        value=""
        case "${variable}" in
            PN_SIDE_BY=1) value=1 ;;
            PN_NO_LOOP=1) value=0 ;;
        esac
        export "${variable?}"

        run _pr_notice_in_the_loop on

        echo "${variable}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = $'bash notify PullRequest 5\nrc=1 notice=1 side-by-run=['"${value}"']' ]
        run grep -qs '^blocked-notice' "${TEST_TMP}/loop-requests"
        [ "${status}" -ne 0 ]
        [ ! -e "${TEST_TMP}/notice-requests" ]
        unset "${variable%%=*}"
    done
}

# Main's side through pr_blocked_side_for_item: the notice asked of the run only after the run's blocked or
# blocked-unmarked answer, bash's own side posting bash's own notice
@test "pr_blocked_side_for_item asks the run for the notice after the run's blocked or blocked-unmarked side, and bash posts it after bash's side" {
    local reply expected
    export PS_NOTICE=1
    while IFS='|' read -r reply expected; do
        rm -f "${TEST_TMP}/loop-requests" "${TEST_TMP}/notice-requests"
        printf '%s\n' "${reply}" > "${TEST_TMP}/side-replies"
        printf 'notice posted\n' > "${TEST_TMP}/notice-replies"

        run _pr_side_in_the_loop on

        echo "${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = "${expected//\\n/$'\n'}" ]
    done << 'CASES'
side auto-unblocked|rc=4 side=1 by-run=[]
side blocked|rc=1 side=1 by-run=[]
side blocked-unmarked|bash forgive PullRequest 5 acme/r1\nrc=1 side=1 by-run=[]
CASES
    [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked-side 0\nblocked-notice 0' ]
    # a notice the run gives no usable answer for skips the pull request
    printf 'side blocked\n' > "${TEST_TMP}/side-replies"
    printf 'junk\n' > "${TEST_TMP}/notice-replies"
    export PN_SECS=1
    run _pr_side_in_the_loop on
    [[ "${output}" == *"gave no usable answer for the Discord blocked notice of PR #5"*$'\nrc=2 side=1 by-run=[]' ]]
    # bash's own side: bash's own notice, the run not asked
    rm -f "${TEST_TMP}/loop-requests"
    run _pr_side_in_the_loop off
    [ "${output}" = "${_PS_BASH_BLOCKED}"$'\nbash notify PullRequest 5\nrc=1 side=0 by-run=[0]' ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = "next 0" ]
}

@test "run_pr_blocked_side records the item whose Blocked side the tool's run answered blocked or blocked-unmarked, and nothing for any other answer" {
    local reply expected
    export PS_SHOW_SIDE_BY=1 PS_SECS=1
    while IFS='|' read -r reply expected; do
        printf '%s\n' "${reply}" > "${TEST_TMP}/side-replies"

        run _pr_side_in_the_loop on

        echo "${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output##*$'\n'}" = "side-by=[${expected}]" ]
    done << 'CASES'
side blocked|0
side blocked-unmarked|0
side auto-unblocked|
side refused|
none|
CASES
    # bash's own side: nothing
    run _pr_side_in_the_loop off
    [ "${output##*$'\n'}" = "side-by=[]" ]
}

@test "the pull request read, the Blocked step and the Blocked side each clear the record of the run's side" {
    local step
    for step in run_pr_read run_pr_blocked run_pr_blocked_side; do
        _PR_SIDE_BY_RUN=0 ONESHOT_RUN_LOOP=0
        "${step}" 0 5 acme/r1 || true
        [ -z "${_PR_SIDE_BY_RUN}" ]
    done
}

@test "take_run_start_up_mark hands the Discord blocked notice over only with the Blocked side and run exec listing --pr-blocked-notice" {
    ONESHOT_RUN_REEXEC=1 ORCHESTRATOR_CMD_CHECKED=1 ORCHESTRATOR_CMD_CAPABILITIES="${NOTICE_EXEC_CAPABILITIES}"
    _ONESHOT_RUN_CGROUP_PARENT_GIVEN=1 _ONESHOT_RUN_CGROUP_PARENT=""
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/locks"
    exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock"
    _ONESHOT_RUN_LOCKED=1 _ONESHOT_RUN_GH_ME_GIVEN=1 _ONESHOT_RUN_GH_ME=tool-login
    _ONESHOT_RUN_WORK_QUEUE_GIVEN=1 _ONESHOT_RUN_WORK_QUEUE=(ok 0 '[]' 0)

    _ONESHOT_RUN_LOOP_READ=12 _ONESHOT_RUN_LOOP_WRITE=13 ONESHOT_RUN_PR_BLOCKED_NOTICE=x
    take_run_start_up_mark acme 2> "${TEST_TMP}/said"
    [ ! -s "${TEST_TMP}/said" ]
    [ "${ONESHOT_RUN_PR_BLOCKED_SIDE}" = 1 ]
    [ "${ONESHOT_RUN_PR_BLOCKED_NOTICE}" = 1 ]

    # slice 121's tool (or one listing it for check alone, or without --pr-blocked-side): not a word, no notice
    local caps
    for caps in "${SIDE_EXEC_CAPABILITIES}" "${SIDE_EXEC_CAPABILITIES}run check --pr-blocked-notice"$'\n' \
        "${BLOCKED_EXEC_CAPABILITIES}run exec --pr-blocked-notice"$'\n'; do
        ORCHESTRATOR_CMD_CAPABILITIES="${caps}" ONESHOT_RUN_PR_BLOCKED_NOTICE=x
        take_run_start_up_mark acme 2> "${TEST_TMP}/said"
        [ ! -s "${TEST_TMP}/said" ]
        [ "${ONESHOT_RUN_PR_BLOCKED}" = 1 ]
        [ "${ONESHOT_RUN_PR_BLOCKED_NOTICE}" = 0 ]
    done
    [ "${ONESHOT_RUN_PR_BLOCKED_SIDE}" = 0 ]

    # not the re-run: no notice either
    ORCHESTRATOR_CMD_CAPABILITIES="${NOTICE_EXEC_CAPABILITIES}" ONESHOT_RUN_REEXEC=0 ONESHOT_RUN_PR_BLOCKED_NOTICE=x
    take_run_start_up_mark acme 2> /dev/null
    [ "${ONESHOT_RUN_PR_BLOCKED_NOTICE}" = 0 ]
}

@test "a tool that lists run with --pr-blocked-side but not --pr-blocked-notice (slice 121's) is never asked, and the tick runs in bash" {
    local lacks
    for lacks in "run check --pr-blocked-notice" "run exec --pr-blocked-notice" $'run check --pr-blocked-notice\nrun exec --pr-blocked-notice'; do
        printf '%s\n' "${lacks}" > "${TEST_TMP}/lacks"
        _checked

        run --separate-stderr exec_oneshot_through_tool acme --owner acme

        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: the installed tool does not list run with --pr-blocked-notice" ]
        [ -z "$(_run_calls)" ]
    done
}

@test "pr_blocked_side_for_item posts the notice through pr_blocked_notice_for_item after each Blocked answer, and that posts bash's own" {
    local body
    body=$(declare -f pr_blocked_side_for_item)
    [ "$(grep -c 'pr_blocked_notice_for_item "\$1" "\$2" "\$3"' <<< "${body}")" -eq 3 ]
    body=$(declare -f pr_blocked_notice_for_item)
    [ "$(grep -c 'notify_discord_blocked_item "PullRequest" "\$2"' <<< "${body}")" -eq 1 ]
}

# --- the stand-off check (slice 123 of ~132) --------------------------------------------------------------------------

# Runs pr_standoff_for_item for pull request 5 of acme/r1, item 0 of a one-item loop whose Blocked step the run
# answered unblocked (_PR_UNBLOCKED_BY_RUN 0, PO_UNBLOCKED_BY for another), the check handed over when $1 is "on", and
# bash's require_trusted_logins and pr_standoff_verdict standing in as one line each: prints what they printed, then
# the status, _PR_STANDOFF, main's trusted_logins and count_error, the switch and the record after it, twice with
# PO_TWICE
_pr_standoff_in_the_loop() {
    export PO_ON="$1"
    _in_the_loop 'ONESHOT_RUN_LOOP=1 ONESHOT_RUN_PR_STANDOFF=0; [ "${PO_ON}" != on ] || ONESHOT_RUN_PR_STANDOFF=1
        [ -z "${PO_NO_LOOP:-}" ] || ONESHOT_RUN_LOOP=0
        ORCHESTRATOR_CMD=/opt/the-tool REPO_FULL=acme/r1 OWNER=acme WHITELISTED_USERS="w1, w2" TRUSTED_APPS="x[bot]"
        _GH_ME="${PO_ME-bot}" GIT_USER_EMAIL=bot@example.com _TRUSTED_LOGINS_JSON="${PO_CACHED:-}"
        [ -z "${PO_ATTEMPTS:-}" ] || GH_COLLABORATORS_RETRY_ATTEMPTS="${PO_ATTEMPTS}"
        require_trusted_logins() { printf "bash trusted logins\n"; trusted_logins="[\"bash\"]"; }
        pr_standoff_verdict() { printf "bash verdict %s %s\n" "$1" "$2"; _PR_STANDOFF=none; }
        [ -z "${PO_SECS:-}" ] || _RUN_PR_STANDOFF_ANSWER_SECS="${PO_SECS}"
        run_loop_next_item 0 1 || printf "no item\n"
        [ -z "${PO_IFS:-}" ] || IFS=,
        [ -z "${PO_PIPEFAIL:-}" ] || set -o pipefail
        pr_json="{\"n\":5}" count_error=0
        for n in 1 ${PO_TWICE:+2}; do
            rc=0 trusted_logins="" _PR_STANDOFF=""
            _PR_UNBLOCKED_BY_RUN="${PO_UNBLOCKED_BY-0}"
            pr_standoff_for_item 0 5 acme/r1 || rc=$?
            printf "rc=%s standoff=%s logins=%s errors=%s switch=%s by-run=[%s]\n" "${rc}" "${_PR_STANDOFF}" \
                "${trusted_logins}" "${count_error}" "${ONESHOT_RUN_PR_STANDOFF}" "${_PR_UNBLOCKED_BY_RUN}"
        done' 1
}

_PO_BASH=$'bash trusted logins\nbash verdict {"n":5} ["bash"]'

@test "a stand-off check the tool's run answers gives main the verdict and the trusted logins, bash running nothing" {
    local verdict
    for verdict in human-driven assigned none authorship-unknown; do
        rm -f "${TEST_TMP}/loop-requests"
        printf 'standoff %s ["a","b"]\n' "${verdict}" > "${TEST_TMP}/standoff-replies"

        run _pr_standoff_in_the_loop on

        echo "${verdict}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = "rc=0 standoff=${verdict} logins=[\"a\",\"b\"] errors=0 switch=1 by-run=[]" ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nstandoff 0' ]
    done
    # bash's own check
    rm -f "${TEST_TMP}/loop-requests"
    run _pr_standoff_in_the_loop off
    [ "${output}" = "${_PO_BASH}"$'\nrc=0 standoff=none logins=["bash"] errors=0 switch=0 by-run=[0]' ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = "next 0" ]
}

# The run printed require_trusted_logins' warning: main counts the error, as require_trusted_logins does, and moves on
@test "trusted logins the tool's run could not read count an error and give main the status require_trusted_logins gives" {
    printf 'standoff no-trusted-logins\n' > "${TEST_TMP}/standoff-replies"

    run _pr_standoff_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "${output}" = "rc=1 standoff= logins= errors=1 switch=1 by-run=[]" ]
}

# Nothing that changed anything has run: bash runs the check itself, for this pull request and every later one
@test "a stand-off check the tool's run refuses warns once and is bash's, and so is every later one" {
    export PO_TWICE=1
    printf 'standoff refused\n' > "${TEST_TMP}/standoff-replies"

    run _pr_standoff_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "${output}" = $'\n'"! The tool's run (ORCHESTRATOR_DOTNET_RUN): /opt/the-tool refused the stand-off check of PR #5; taking it and every later one in bash"$'\n'"${_PO_BASH}"$'\nrc=0 standoff=none logins=["bash"] errors=0 switch=0 by-run=[]\n'"${_PO_BASH}"$'\nrc=0 standoff=none logins=["bash"] errors=0 switch=0 by-run=[0]' ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nstandoff 0' ]
}

# Not taken: the pull request is skipped this tick as one whose authorship cannot be told, never checked again in bash
@test "a stand-off check answered in a way bash could not give, or not in time, warns once, skips the pull request and leaves every later one to bash" {
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): /opt/the-tool gave no usable answer for the stand-off check of PR #5; skipping it this tick and taking the check in bash for later pull requests"
    local reply
    export PO_TWICE=1 PO_SECS=1
    while IFS= read -r reply; do
        rm -f "${TEST_TMP}/loop-requests"
        printf '%s\n' "${reply}" > "${TEST_TMP}/standoff-replies"

        run _pr_standoff_in_the_loop on

        echo "${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = $'\n'"${warning}"$'\nrc=0 standoff=authorship-unknown logins= errors=0 switch=0 by-run=[]\n'"${_PO_BASH}"$'\nrc=0 standoff=none logins=["bash"] errors=0 switch=0 by-run=[0]' ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nstandoff 0' ]
    done << 'CASES'
standoff none
standoff refused ["a"]
standoff no-trusted-logins ["a"]
standoff Assigned ["a"]
standoff blocked ["a"]
standoff unknown ["a"]
raw standoff\0none\0["a"]
raw standoff\0none\0
raw standoff\0no\0ne\0["a"]\0
raw standoff\0
raw blocked\0none\0["a"]\0
raw Standoff\0none\0["a"]\0
raw junk\0
raw end\0
raw item\00\0
none
close
CASES
}

@test "the stand-off check asks the tool's run with main's values and the environment a command of this shell gets" {
    printf 'standoff none ["a"]\n' > "${TEST_TMP}/standoff-replies"
    # exported names of run_pr_standoff's own locals: what cat read was read before them
    export secs=outer logins=outer

    run _pr_standoff_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "${output}" = 'rc=0 standoff=none logins=["a"] errors=0 switch=1 by-run=[]' ]
    [ "$(cat "${TEST_TMP}/standoff-requests")" = "5|acme/r1|acme/r1|acme|/opt/the-tool|${ORCHESTRATOR_CFWF_MCP_URL}|w1, w2|x[bot]|${PR_CREATOR_LOGIN}|${GH_COLLABORATORS_RETRY_ATTEMPTS}|${GH_COLLABORATORS_RETRY_DELAY_SECS}|bot|bot@example.com|set|${PATH}|set|${HOME}|$(tr -cd '\0' < "${TEST_TMP}/standoff-environ" | wc -c)" ]
    tr '\0' '\n' < "${TEST_TMP}/standoff-environ" | grep -qx "HOME=${HOME}"
    tr '\0' '\n' < "${TEST_TMP}/standoff-environ" | grep -qx "secs=outer"
    tr '\0' '\n' < "${TEST_TMP}/standoff-environ" | grep -qx "logins=outer"
    [[ "$(tr '\0' '\n' < "${TEST_TMP}/standoff-environ" | tail -n 1)" == _=*/cat ]]
}

@test "the stand-off check is bash's own, with one warning, when this shell's environment cannot be read" {
    printf 'standoff none ["a"]\n' > "${TEST_TMP}/standoff-replies"
    # shellcheck disable=SC2329 # replaces cat for run_pr_standoff's environment read
    cat() {
        [ "${1-}" != /proc/self/environ ] || return 1
        command cat "$@"
    }
    export -f cat

    run _pr_standoff_in_the_loop on

    unset -f cat
    echo "${output}"
    [ "${status}" -eq 0 ]
    [ "$(grep -c "this shell's environment could not be read for the stand-off check of PR #5; taking it and every later one in bash" <<< "${output}")" -eq 1 ]
    [ "$(grep -v "environment could not be read" <<< "${output}")" = $'\n'"${_PO_BASH}"$'\nrc=0 standoff=none logins=["bash"] errors=0 switch=0 by-run=[]' ]
    [ ! -e "${TEST_TMP}/standoff-requests" ]
}

@test "the stand-off check is bash's own, without a word, when it is not asked of the run" {
    local variable value
    printf 'standoff none ["a"]\n' > "${TEST_TMP}/standoff-replies"
    # the Blocked step not the run's unblocked answer (another item's, or none), the loop not the run's, no login
    # resolved (resolve_gh_me would retry), trusted logins cached, retries that are not plain numbers, an IFS that is
    # not the default, pipefail on
    for variable in PO_UNBLOCKED_BY=1 PO_UNBLOCKED_BY= PO_NO_LOOP=1 PO_ME= PO_CACHED='["c"]' PO_ATTEMPTS=x \
        PO_ATTEMPTS=01 PO_IFS=1 PO_PIPEFAIL=1; do
        rm -f "${TEST_TMP}/loop-requests"
        value=""
        case "${variable}" in
            PO_UNBLOCKED_BY=1) value=1 ;;
            PO_NO_LOOP=1) value=0 ;;
        esac
        export "${variable?}"

        run _pr_standoff_in_the_loop on

        echo "${variable}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = "${_PO_BASH}"$'\nrc=0 standoff=none logins=["bash"] errors=0 switch=1 by-run=['"${value}"']' ]
        run grep -qs '^standoff' "${TEST_TMP}/loop-requests"
        [ "${status}" -ne 0 ]
        [ ! -e "${TEST_TMP}/standoff-requests" ]
        unset "${variable%%=*}"
    done
}

@test "run_pr_blocked records the item whose Blocked step the tool's run answered unblocked, and nothing for any other answer" {
    local reply expected
    export PB_SHOW_UNBLOCKED_BY=1 PB_SECS=1
    while IFS='|' read -r reply expected; do
        printf '%s\n' "${reply}" > "${TEST_TMP}/blocked-replies"

        run _pr_blocked_in_the_loop on

        echo "${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output##*$'\n'}" = "unblocked-by=[${expected}]" ]
    done << 'CASES'
verdict unblocked|0
verdict still-blocked|
verdict unknown|
verdict refused|
none|
CASES
    run _pr_blocked_in_the_loop off
    [ "${output##*$'\n'}" = "unblocked-by=[]" ]
}

@test "the pull request read and the Blocked step each clear the record of the run's unblocked answer" {
    local step
    for step in run_pr_read run_pr_blocked; do
        _PR_UNBLOCKED_BY_RUN=0 ONESHOT_RUN_LOOP=0
        "${step}" 0 5 acme/r1 || true
        [ -z "${_PR_UNBLOCKED_BY_RUN}" ]
    done
}

@test "take_run_start_up_mark hands the stand-off check over only with the Blocked step and run exec listing --pr-standoff" {
    ONESHOT_RUN_REEXEC=1 ORCHESTRATOR_CMD_CHECKED=1 ORCHESTRATOR_CMD_CAPABILITIES="${STANDOFF_EXEC_CAPABILITIES}"
    _ONESHOT_RUN_CGROUP_PARENT_GIVEN=1 _ONESHOT_RUN_CGROUP_PARENT=""
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/locks"
    exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock"
    _ONESHOT_RUN_LOCKED=1 _ONESHOT_RUN_GH_ME_GIVEN=1 _ONESHOT_RUN_GH_ME=tool-login
    _ONESHOT_RUN_WORK_QUEUE_GIVEN=1 _ONESHOT_RUN_WORK_QUEUE=(ok 0 '[]' 0)

    _ONESHOT_RUN_LOOP_READ=12 _ONESHOT_RUN_LOOP_WRITE=13 ONESHOT_RUN_PR_STANDOFF=x
    take_run_start_up_mark acme 2> "${TEST_TMP}/said"
    [ ! -s "${TEST_TMP}/said" ]
    [ "${ONESHOT_RUN_PR_BLOCKED_NOTICE}" = 1 ]
    [ "${ONESHOT_RUN_PR_STANDOFF}" = 1 ]

    # with the Blocked step alone it is still taken: it needs only the step's unblocked answer
    ORCHESTRATOR_CMD_CAPABILITIES="${BLOCKED_EXEC_CAPABILITIES}run exec --pr-standoff"$'\n' ONESHOT_RUN_PR_STANDOFF=x
    take_run_start_up_mark acme 2> "${TEST_TMP}/said"
    [ ! -s "${TEST_TMP}/said" ]
    [ "${ONESHOT_RUN_PR_BLOCKED_SIDE}" = 0 ]
    [ "${ONESHOT_RUN_PR_STANDOFF}" = 1 ]

    # slice 122's tool (or one listing it for check alone, or without --pr-blocked): not a word, no check
    local caps
    for caps in "${NOTICE_EXEC_CAPABILITIES}" "${NOTICE_EXEC_CAPABILITIES}run check --pr-standoff"$'\n' \
        "${PR_EXEC_CAPABILITIES}run exec --pr-standoff"$'\n'; do
        ORCHESTRATOR_CMD_CAPABILITIES="${caps}" ONESHOT_RUN_PR_STANDOFF=x
        take_run_start_up_mark acme 2> "${TEST_TMP}/said"
        [ ! -s "${TEST_TMP}/said" ]
        [ "${ONESHOT_RUN_PR_READ}" = 1 ]
        [ "${ONESHOT_RUN_PR_STANDOFF}" = 0 ]
    done
    [ "${ONESHOT_RUN_PR_BLOCKED}" = 0 ]

    # not the re-run: no check either
    ORCHESTRATOR_CMD_CAPABILITIES="${STANDOFF_EXEC_CAPABILITIES}" ONESHOT_RUN_REEXEC=0 ONESHOT_RUN_PR_STANDOFF=x
    take_run_start_up_mark acme 2> /dev/null
    [ "${ONESHOT_RUN_PR_STANDOFF}" = 0 ]
}

@test "a tool that lists run with --pr-blocked-notice but not --pr-standoff (slice 122's) is never asked, and the tick runs in bash" {
    local lacks
    for lacks in "run check --pr-standoff" "run exec --pr-standoff" $'run check --pr-standoff\nrun exec --pr-standoff'; do
        printf '%s\n' "${lacks}" > "${TEST_TMP}/lacks"
        _checked

        run --separate-stderr exec_oneshot_through_tool acme --owner acme

        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: the installed tool does not list run with --pr-standoff" ]
        [ -z "$(_run_calls)" ]
    done
}

@test "main takes an un-blocked pull-request item's stand-off check through pr_standoff_for_item, which runs bash's own when the run does not" {
    local body
    body=$(declare -f main)
    grep -q '^ *if ! pr_standoff_for_item "\$((item_index - 1))" "\${item_id}" "\${item_repo}"; then$' <<< "${body}"
    [ "$(grep -c 'pr_standoff_for_item ' <<< "${body}")" -eq 1 ]
    [ "$(grep -c 'pr_standoff_verdict "\${pr_json}"' <<< "${body}")" -eq 0 ]
    [ "$(grep -c 'case "\${_PR_STANDOFF}" in' <<< "${body}")" -eq 1 ]
    body=$(declare -f pr_standoff_for_item)
    [ "$(grep -c 'require_trusted_logins || return 1' <<< "${body}")" -eq 1 ]
    [ "$(grep -c 'pr_standoff_verdict "\${pr_json}" "\${trusted_logins}"' <<< "${body}")" -eq 1 ]
}

# --- the rest of the pull-request path (slice 124 of ~128) ------------------------------------------------------------

# Writes the nineteen records the tool's run hands back for the rest of the path to $TEST_TMP/$1, each ended by a NUL:
# the defaults below, then any "<index>=<value>" given after it changing one, then any key and option id pairs given
# after a "--"
_rest_records() {
    local file="${TEST_TMP}/$1" change at
    local -a records=('{"n":7}' '[review]' '[issue]' '["build"]' true false fp-new fp-old false BEHIND true '' 1 \
        Review '' '' '' '' '')
    shift
    while [ "$#" -gt 0 ] && [ "$1" != -- ]; do
        change="$1"
        at="${change%%=*}"
        records[at]="${change#*=}"
        shift
    done
    [ "$#" -eq 0 ] || shift
    printf '%s\0' "${records[@]}" "$@" > "${file}"
}

# Runs pr_rest_for_item for pull request 5 of acme/r1 with priority 2, item 0 of a one-item loop whose stand-off check
# the run answered none (_PR_NONE_BY_RUN 0, PR_NONE_BY for another), the path handed over when $1 is "on", with
# record_item_status and the UNKNOWN-merge-state read standing in as one line each: prints the status, the counts, the
# switch, the record of the run's none answer and the status log after it, then (PR_SHOW) main's values, twice with
# PR_TWICE
_pr_rest_in_the_loop() {
    export PR_ON="$1"
    _in_the_loop 'ONESHOT_RUN_LOOP=1 ONESHOT_RUN_PR_REST=0; [ "${PR_ON}" != on ] || ONESHOT_RUN_PR_REST=1
        [ -z "${PR_NO_LOOP:-}" ] || ONESHOT_RUN_LOOP=0
        ORCHESTRATOR_CMD=/opt/the-tool REPO_FULL=acme/r1 _GH_ME=bot SESSION_BASE_DIR=/s/sessions REPO_WORK_DIR=/w/repo
        [ -z "${PR_TOTAL_CAP:-}" ] || MAX_PR_TOTAL_INVOCATIONS="${PR_TOTAL_CAP}"
        _WF_CACHED_REPO="${PR_CACHED_REPO-acme/r1}" _WF_CONVERSION_FAILED="${PR_CONVERSION_FAILED:-}" _WF_PROJECT_ID=PVT_1
        DISCORD_WEBHOOK_URL=hook-a DISCORD_WEBHOOK_URL_BLOCKED_PR=hook-b DISCORD_WEBHOOK_URL_AWAITING_APPROVAL=""
        [ -z "${PR_ATTEMPTS:-}" ] || GH_ITEM_FETCH_RETRY_ATTEMPTS="${PR_ATTEMPTS}"
        [ -z "${PR_IDLE_CAP:-}" ] || MAX_PR_IDLE_INVOCATIONS="${PR_IDLE_CAP}"
        [ -z "${PR_UNLISTED:-}" ] || ORCHESTRATOR_CMD_UNLISTED_OPTIONS="${PR_UNLISTED}"
        [ -z "${PR_OPTION:-}" ] || _WF_OPTION_IDS["${PR_OPTION}"]=PVTSSF_1
        _WF_ITEM_STATUS_FETCHED=() _WF_ITEM_STATUS_OPTION_ID=() _REPO_AUTO_MERGE_ALLOWED=()
        if [ -n "${PR_CACHES:-}" ]; then
            _WF_ITEM_STATUS_FETCHED[acme/r1]=1 _WF_ITEM_STATUS_OPTION_ID[acme/r1/5]=o2
            _WF_ITEM_BOARD_PRESENCE[acme/r1/5]=present _REPO_AUTO_MERGE_ALLOWED[acme/r1]=true
        fi
        record_item_status() { printf "%s %s %s: %s" "$@"; }
        pr_unknown_merge_state_recheck_due() { printf "bash recheck %s %s\n" "$1" "$2"; }
        [ -z "${PR_DEDUP:-}" ] || _discord_dedup_allowed() { printf "bash dedup %s\n" "$1"; }
        [ -z "${PR_SECS:-}" ] || _RUN_PR_REST_ANSWER_SECS="${PR_SECS}"
        run_loop_next_item 0 1 || printf "no item\n"
        [ -z "${PR_IFS:-}" ] || IFS=,
        [ -z "${PR_PIPEFAIL:-}" ] || set -o pipefail
        [ -z "${PR_NOCLOBBER:-}" ] || set -C
        [ -z "${PR_ERREXIT:-}" ] || set -e
        count_error=0 count_unchanged=0 item_status_log=()
        [ -z "${PR_HOOK:-}" ] || DISCORD_RESOLVED_WEBHOOK_URL="${PR_HOOK}"
        for n in 1 ${PR_TWICE:+2}; do
            rc=0 pr_json=old pr_review_comments=old pr_issue_comments=old pr_required_checks=old
            pr_base_requires_checks=old pr_required_checks_lookup_failed=old pr_fp=old saved_fp=old pr_is_draft=old
            pr_merge_state=old pr_has_unaddressed_comment=old review_pipeline_finished=old pr_idle_advance=old
            pr_next_phase=old PR_INVOCATION_TOTAL=old PR_INVOCATION_IDLE=old
            _PR_NONE_BY_RUN="${PR_NONE_BY-0}"
            pr_rest_for_item 0 5 acme/r1 2 || rc=$?
            printf "rc=%s errors=%s unchanged=%s switch=%s none-by=[%s] log=[%s]\n" "${rc}" "${count_error}" \
                "${count_unchanged}" "${ONESHOT_RUN_PR_REST}" "${_PR_NONE_BY_RUN}" "${item_status_log[*]}"
            [ -z "${PR_SHOW:-}" ] || printf "%s|" "${pr_json}" "${pr_review_comments}" "${pr_issue_comments}" \
                "${pr_required_checks}" "${pr_base_requires_checks}" "${pr_required_checks_lookup_failed}" "${pr_fp}" \
                "${saved_fp}" "${pr_is_draft}" "${pr_merge_state}" "${pr_has_unaddressed_comment}" \
                "${review_pipeline_finished}" "${pr_idle_advance}" "${pr_next_phase}" "${PR_INVOCATION_TOTAL}" \
                "${PR_INVOCATION_IDLE}" "${_REPO_AUTO_MERGE_ALLOWED[acme/r1]:-}" \
                "${_WF_ITEM_STATUS_FETCHED[acme/r1]:-}" "${_WF_ITEM_STATUS_OPTION_ID[acme/r1/5]:-}" \
                "${_WF_ITEM_STATUS_OPTION_ID[acme/r1/6]:-}"
            [ -z "${PR_SHOW:-}" ] || printf "\n"
            [ -z "${PR_HOOK:-}" ] || printf "hook=[%s]\n" "${DISCORD_RESOLVED_WEBHOOK_URL}"
        done' 1
}

_PR_REST_UNUSABLE="! The tool's run (ORCHESTRATOR_DOTNET_RUN): /opt/the-tool gave no usable answer for the rest of the pull-request path of PR #5; skipping it this tick and taking the path in bash for later pull requests"

@test "a rest of the path the tool's run takes to the Work block gives main every value bash's own lines would leave" {
    _rest_records handed
    printf 'rest work - handed\n' > "${TEST_TMP}/rest-replies"
    export PR_SHOW=1

    run _pr_rest_in_the_loop on

    echo "${output}"
    [ "${status}" -eq 0 ]
    # review_pipeline_finished is left as it was (the settled block did not run), the counters too ("set" not given)
    [ "${output}" = $'rc=0 errors=0 unchanged=0 switch=1 none-by=[] log=[]\n{"n":7}|[review]|[issue]|["build"]|true|false|fp-new|fp-old|false|BEHIND|true|old|1|Review|old|old|||||' ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nrest 0' ]

    # the counters a load set, the auto-merge cache, and the board listing a fetch outside $(...) kept
    _rest_records handed 11=true 14=set 15=3 16=1 17=true 18=1 -- acme/r1/5 PVTSSF_a acme/r1/6 PVTSSF_b
    run _pr_rest_in_the_loop on
    [ "${output}" = $'rc=0 errors=0 unchanged=0 switch=1 none-by=[] log=[]\n{"n":7}|[review]|[issue]|["build"]|true|false|fp-new|fp-old|false|BEHIND|true|true|1|Review|3|1|true|1|PVTSSF_a|PVTSSF_b|' ]
}

@test "each verdict that ends the item counts it and logs its status as main's own lines do, after the run printed main's lines" {
    local verdict detail expected
    _rest_records handed
    while IFS='|' read -r verdict detail expected; do
        printf 'rest %s %s handed\n' "${verdict}" "${detail}" > "${TEST_TMP}/rest-replies"

        run _pr_rest_in_the_loop on

        echo "${verdict}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = "rc=1 ${expected}" ]
    done << 'CASES'
review-comments-failed|-|errors=1 unchanged=0 switch=1 none-by=[] log=[PullRequest 5 acme/r1: failed to fetch review comments - skipping this item for now]
issue-comments-failed|-|errors=1 unchanged=0 switch=1 none-by=[] log=[PullRequest 5 acme/r1: failed to fetch issue comments - skipping this item for now]
ci-pending|-|errors=0 unchanged=1 switch=1 none-by=[] log=[PullRequest 5 acme/r1: CI checks pending]
ci-unknown|-|errors=1 unchanged=0 switch=1 none-by=[] log=[PullRequest 5 acme/r1: failed to determine whether CI checks are pending - skipping this item for now]
auto-merge-armed|-|errors=0 unchanged=1 switch=1 none-by=[] log=[PullRequest 5 acme/r1: auto-merge armed after missing auto-merge]
settled|-|errors=0 unchanged=1 switch=1 none-by=[] log=[PullRequest 5 acme/r1: settled (ready to merge, nothing failed/pending) - no agent needed]
counters-unknown|-|errors=1 unchanged=0 switch=1 none-by=[] log=[PullRequest 5 acme/r1: could not read the invocation counters - skipping this item for now]
idle-exhausted-merge-state|DIRTY|errors=0 unchanged=1 switch=1 none-by=[] log=[PullRequest 5 acme/r1: idle budget exhausted while unchanged and DIRTY - blocking]
idle-exhausted-failure|-|errors=0 unchanged=1 switch=1 none-by=[] log=[PullRequest 5 acme/r1: idle budget exhausted with a failed required check - blocking]
idle-exhausted-review|-|errors=0 unchanged=1 switch=1 none-by=[] log=[PullRequest 5 acme/r1: idle budget exhausted with an unaddressed review request - blocking]
idle-exhausted-comment|-|errors=0 unchanged=1 switch=1 none-by=[] log=[PullRequest 5 acme/r1: idle budget exhausted with an unaddressed trusted comment - blocking]
idle-exhausted|-|errors=0 unchanged=1 switch=1 none-by=[] log=[PullRequest 5 acme/r1: idle budget exhausted with no known blocking reason - blocking]
CASES
}

@test "a death the tool's run met is this shell's, with main's message" {
    local reason expected
    _rest_records handed
    while IFS='|' read -r reason expected; do
        printf 'rest died %s handed\n' "${reason}" > "${TEST_TMP}/rest-replies"

        run _pr_rest_in_the_loop on

        echo "${reason}: ${output}"
        [ "${status}" -eq 1 ]
        [ "${output}" = $'\n'"✗ ${expected}" ]
    done << 'CASES'
fingerprint|Failed to compute fingerprint for PR #5 in acme/r1
session-dir|Failed to create session directory: /s/sessions
merge-state-file|Failed to write merge state file: /s/sessions/PullRequest_5.unknown_merge_state
ci-state-file|Failed to write CI state file: /s/sessions/PullRequest_5.pending_ci
CASES
}

# bash's own read of the record meets the arithmetic error again and ends main; the stand-in here does not, so the
# answer is then an unusable one
@test "an arithmetic error the tool's run met on a saved record is met again by bash's own read" {
    local skipped=$'\n'"${_PR_REST_UNUSABLE}"$'\nrc=1 errors=1 unchanged=0 switch=0 none-by=[] log=[PullRequest 5 acme/r1: the tool\'s run gave no usable answer - skipping this item for now]'
    _rest_records handed
    printf 'rest died merge-state-arithmetic handed\n' > "${TEST_TMP}/rest-replies"

    run _pr_rest_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "${output}" = $'bash recheck 5 UNKNOWN\n'"${skipped}" ]

    # the needs-approval notice's recorded time: bash's own dedup read, of the same record
    printf 'rest died notice-dedup handed\n' > "${TEST_TMP}/rest-replies"
    export PR_DEDUP=1

    run _pr_rest_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "${output}" = $'bash dedup '"${ORCHESTRATOR_STATE_DIR}"$'/.pr_needs_approval_acme_r1_5.state\n'"${skipped}" ]
}

# Nothing that changed anything has run: bash runs the path itself, for this pull request and every later one
@test "a rest of the path the tool's run refuses warns once and is bash's, and so is every later one" {
    export PR_TWICE=1

    run _pr_rest_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "${output}" = $'\n'"! The tool's run (ORCHESTRATOR_DOTNET_RUN): /opt/the-tool refused the rest of the pull-request path of PR #5; taking it and every later one in bash"$'\nrc=2 errors=0 unchanged=0 switch=0 none-by=[] log=[]\nrc=2 errors=0 unchanged=0 switch=0 none-by=[0] log=[]' ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nrest 0' ]
}

# The webhook lookups run_pr_rest makes for the request leave main's resolved webhook as it was: bash's own path
# (after a refusal) starts from the value it would have had without the run
@test "a rest of the path the tool's run refuses leaves main's resolved webhook as it was" {
    export PR_HOOK=outer

    run _pr_rest_in_the_loop on

    echo "${output}"
    [ "${status}" -eq 0 ]
    [ "${output}" = $'\n'"! The tool's run (ORCHESTRATOR_DOTNET_RUN): /opt/the-tool refused the rest of the pull-request path of PR #5; taking it and every later one in bash"$'\nrc=2 errors=0 unchanged=0 switch=0 none-by=[] log=[]\nhook=[outer]' ]
}

# Not taken: the run may have written state, posted or blocked, so the path is not run again in bash for this pull
# request, which is skipped this tick; every later one is bash's
@test "a rest of the path answered in a way bash could not give, or not in time, warns once, skips the pull request and leaves every later one to bash" {
    local reply skipped="rc=1 errors=1 unchanged=0 switch=0 none-by=[] log=[PullRequest 5 acme/r1: the tool's run gave no usable answer - skipping this item for now]"
    export PR_TWICE=1 PR_SECS=1
    _rest_records handed
    _rest_records short 18=1
    printf '%s\0' a b c d e f g h i j k l m n o p q r > "${TEST_TMP}/short"
    _rest_records odd -- acme/r1/5
    _rest_records counted 14=yes
    _rest_records fetched 18=yes
    _rest_records advance 12=2
    while IFS= read -r reply; do
        rm -f "${TEST_TMP}/loop-requests"
        printf '%s\n' "${reply}" > "${TEST_TMP}/rest-replies"

        run _pr_rest_in_the_loop on

        echo "${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = $'\n'"${_PR_REST_UNUSABLE}"$'\n'"${skipped}"$'\nrc=2 errors=1 unchanged=0 switch=0 none-by=[0] log=[PullRequest 5 acme/r1: the tool\'s run gave no usable answer - skipping this item for now]' ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nrest 0' ]
    done << 'CASES'
rest settled - -
rest work - -
rest refused - handed
rest blocked - handed
rest Work - handed
rest work x handed
rest died - handed
rest died bogus handed
rest idle-exhausted-merge-state - handed
rest work - short
rest work - odd
rest work - counted
rest work - fetched
rest work - advance
raw rest\0work\0\0
raw rest\0work\0\0012\0
raw rest\0work\0\0x\0
raw rest\0work\0\0-1\0
raw rest\0
raw read\0work\0\00\0
raw junk\0
raw end\0
raw item\00\0
none
close
CASES
}

@test "the rest of the path asks the tool's run with main's values and the environment a command of this shell gets" {
    _rest_records handed
    printf 'rest work - handed\n' > "${TEST_TMP}/rest-replies"
    # exported names of run_pr_rest's own locals: what cat read was read before them
    export secs=outer kind=outer
    export PR_OPTION=Done

    run _pr_rest_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "${output}" = 'rc=0 errors=0 unchanged=0 switch=1 none-by=[] log=[]' ]
    [ "$(cat "${TEST_TMP}/rest-requests")" = "5|acme/r1|acme/r1|/s/sessions|${ORCHESTRATOR_STATE_DIR}|/opt/the-tool|${ORCHESTRATOR_CFWF_MCP_URL}|bot|2|${GH_ITEM_FETCH_RETRY_ATTEMPTS}|${GH_ITEM_FETCH_RETRY_DELAY_SECS}|${FINGERPRINT_SCHEMA_VERSION}|${CI_CHECK_TIMEOUT_MINUTES}|${UNKNOWN_MERGE_STATE_TIMEOUT_MINUTES}|${MAX_PR_IDLE_INVOCATIONS}|hook-a|hook-b|hook-a|${LC_ALL:-${LC_CTYPE:-${LANG:-}}}|${LC_ALL:-${LC_COLLATE:-${LANG:-}}}|PVT_1||||1|Done"$'\x1f'"PVTSSF_1"$'\x1e'"||${MAX_PR_TOTAL_INVOCATIONS}|${MAX_SIMPLIFY_ITERATIONS}|${MAX_CODE_REVIEW_ITERATIONS}|${MAX_SECURITY_REVIEW_ITERATIONS}|${MAX_COVERAGE_ITERATIONS}|/w/repo|set|${PATH}|set|${HOME}|$(tr -cd '\0' < "${TEST_TMP}/rest-environ" | wc -c)" ]
    tr '\0' '\n' < "${TEST_TMP}/rest-environ" | grep -qx "HOME=${HOME}"
    tr '\0' '\n' < "${TEST_TMP}/rest-environ" | grep -qx "secs=outer"
    tr '\0' '\n' < "${TEST_TMP}/rest-environ" | grep -qx "kind=outer"
    [[ "$(tr '\0' '\n' < "${TEST_TMP}/rest-environ" | tail -n 1)" == _=*/cat ]]

    # the board and auto-merge caches main holds for the repository and the pull request go with it
    rm -f "${TEST_TMP}/rest-requests"
    export PR_CACHES=1

    run _pr_rest_in_the_loop on

    [ "${status}" -eq 0 ]
    [[ "$(cat "${TEST_TMP}/rest-requests")" == *"|PVT_1|1|o2|present|1|Done"$'\x1f'"PVTSSF_1"$'\x1e'"|true|${MAX_PR_TOTAL_INVOCATIONS}|"* ]]
}

@test "the rest of the path is bash's own, with one warning, when this shell's environment cannot be read" {
    printf 'rest work - handed\n' > "${TEST_TMP}/rest-replies"
    # shellcheck disable=SC2329 # replaces cat for run_pr_rest's environment read
    cat() {
        [ "${1-}" != /proc/self/environ ] || return 1
        command cat "$@"
    }
    export -f cat

    run _pr_rest_in_the_loop on

    unset -f cat
    echo "${output}"
    [ "${status}" -eq 0 ]
    [ "${output}" = $'\n'"! The tool's run (ORCHESTRATOR_DOTNET_RUN): this shell's environment could not be read for the rest of the pull-request path of PR #5; taking it and every later one in bash"$'\nrc=2 errors=0 unchanged=0 switch=0 none-by=[] log=[]' ]
    [ ! -e "${TEST_TMP}/rest-requests" ]
}

@test "the rest of the path is bash's own, without a word, when it is not asked of the run" {
    local variable value
    printf 'rest work - handed\n' > "${TEST_TMP}/rest-replies"
    # the stand-off check not the run's none answer (another item's, or none), the loop not the run's, the project not
    # discovered for this repository (or its conversion failed), settings or caps that are not plain numbers, an IFS that is
    # not the default, pipefail, noclobber or errexit on, a state option left out for an older tool, a board option
    # holding a separator
    for variable in PR_NONE_BY=1 PR_NONE_BY= PR_NO_LOOP=1 PR_CACHED_REPO=acme/r2 PR_CACHED_REPO= \
        PR_CONVERSION_FAILED=1 PR_ATTEMPTS=x PR_ATTEMPTS=01 PR_IDLE_CAP=-1 PR_TOTAL_CAP=1x PR_IFS=1 PR_PIPEFAIL=1 PR_NOCLOBBER=1 \
        PR_ERREXIT=1 "PR_UNLISTED=state invocations --ctype" PR_OPTION=$'Do\x1fne'; do
        rm -f "${TEST_TMP}/loop-requests"
        value=""
        case "${variable}" in
            PR_NONE_BY=1) value=1 ;;
            PR_NO_LOOP=1) value=0 ;;
        esac
        export "${variable?}"

        run _pr_rest_in_the_loop on

        echo "${variable}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = "rc=2 errors=0 unchanged=0 switch=1 none-by=[${value}] log=[]" ]
        run grep -qs '^rest' "${TEST_TMP}/loop-requests"
        [ "${status}" -ne 0 ]
        [ ! -e "${TEST_TMP}/rest-requests" ]
        unset "${variable%%=*}"
    done
}

@test "run_pr_standoff records the item whose stand-off check the tool's run answered none, and nothing for any other answer" {
    local reply expected
    while IFS='|' read -r reply expected; do
        printf '%s\n' "${reply}" > "${TEST_TMP}/standoff-replies"

        run _pr_standoff_in_the_loop on

        echo "${reply}: ${output}"
        [ "${status}" -eq 0 ]
        run _in_the_loop 'ONESHOT_RUN_LOOP=1 ONESHOT_RUN_PR_STANDOFF=1 _GH_ME=bot _TRUSTED_LOGINS_JSON=""
            run_loop_next_item 0 1 >/dev/null; _PR_UNBLOCKED_BY_RUN=0 _PR_NONE_BY_RUN=x _RUN_PR_STANDOFF_ANSWER_SECS=1
            run_pr_standoff 0 5 acme/r1 2>/dev/null || true
            printf "none-by=[%s]\n" "${_PR_NONE_BY_RUN}"' 1
        [ "${output##*$'\n'}" = "none-by=[${expected}]" ]
    done << 'CASES'
standoff none ["a"]|0
standoff assigned ["a"]|
standoff human-driven ["a"]|
standoff authorship-unknown ["a"]|
standoff no-trusted-logins|
standoff refused|
none|
CASES
}

@test "the pull request read, the Blocked step and the stand-off check each clear the record of the run's none answer" {
    local step
    for step in run_pr_read run_pr_blocked run_pr_standoff; do
        _PR_NONE_BY_RUN=0 ONESHOT_RUN_LOOP=0
        "${step}" 0 5 acme/r1 || true
        [ -z "${_PR_NONE_BY_RUN}" ]
    done
}

@test "take_run_start_up_mark hands the rest of the path over only with the stand-off check and run exec listing --pr-rest" {
    ONESHOT_RUN_REEXEC=1 ORCHESTRATOR_CMD_CHECKED=1 ORCHESTRATOR_CMD_CAPABILITIES="${REST_EXEC_CAPABILITIES}"
    _ONESHOT_RUN_CGROUP_PARENT_GIVEN=1 _ONESHOT_RUN_CGROUP_PARENT=""
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/locks"
    exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock"
    _ONESHOT_RUN_LOCKED=1 _ONESHOT_RUN_GH_ME_GIVEN=1 _ONESHOT_RUN_GH_ME=tool-login
    _ONESHOT_RUN_WORK_QUEUE_GIVEN=1 _ONESHOT_RUN_WORK_QUEUE=(ok 0 '[]' 0)

    _ONESHOT_RUN_LOOP_READ=12 _ONESHOT_RUN_LOOP_WRITE=13 ONESHOT_RUN_PR_REST=x
    take_run_start_up_mark acme 2> "${TEST_TMP}/said"
    [ ! -s "${TEST_TMP}/said" ]
    [ "${ONESHOT_RUN_PR_STANDOFF}" = 1 ]
    [ "${ONESHOT_RUN_PR_REST}" = 1 ]

    # slice 123's tool (or one listing it for check alone, or without --pr-standoff): not a word, no rest
    local caps
    for caps in "${STANDOFF_EXEC_CAPABILITIES}" "${STANDOFF_EXEC_CAPABILITIES}run check --pr-rest"$'\n' \
        "${NOTICE_EXEC_CAPABILITIES}run exec --pr-rest"$'\n'; do
        ORCHESTRATOR_CMD_CAPABILITIES="${caps}" ONESHOT_RUN_PR_REST=x
        take_run_start_up_mark acme 2> "${TEST_TMP}/said"
        [ ! -s "${TEST_TMP}/said" ]
        [ "${ONESHOT_RUN_PR_BLOCKED}" = 1 ]
        [ "${ONESHOT_RUN_PR_REST}" = 0 ]
    done

    # not the re-run: no rest either
    ORCHESTRATOR_CMD_CAPABILITIES="${REST_EXEC_CAPABILITIES}" ONESHOT_RUN_REEXEC=0 ONESHOT_RUN_PR_REST=x
    take_run_start_up_mark acme 2> /dev/null
    [ "${ONESHOT_RUN_PR_REST}" = 0 ]
}

@test "a tool that lists run with --pr-standoff but not --pr-rest (slice 123's) is never asked, and the tick runs in bash" {
    local lacks
    for lacks in "run check --pr-rest" "run exec --pr-rest" $'run check --pr-rest\nrun exec --pr-rest'; do
        printf '%s\n' "${lacks}" > "${TEST_TMP}/lacks"
        _checked

        run --separate-stderr exec_oneshot_through_tool acme --owner acme

        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: the installed tool does not list run with --pr-rest" ]
        [ -z "$(_run_calls)" ]
    done
}

@test "main takes the rest of a worked pull request's path through pr_rest_for_item, running its own lines only when the run does not" {
    local body
    body=$(declare -f main)
    grep -q '^ *pr_rest_for_item "\$((item_index - 1))" "\${item_id}" "\${item_repo}" "\${item_priority}" || pr_rest_status=\$?;\?$' <<< "${body}"
    [ "$(grep -c 'pr_rest_for_item ' <<< "${body}")" -eq 1 ]
    grep -q '^ *if \[ "\${pr_rest_status}" -eq 1 \]; then$' <<< "${body}" \
        || grep -q 'if \[ "\${pr_rest_status}" -eq 1 \]; then' <<< "${body}"
    # bash's own region, once, after the branch for the run not taking the path
    local branch fetch gate
    branch=$(grep -n 'if \[ "\${pr_rest_status}" -eq 2 \]; then' <<< "${body}" | cut -d: -f1)
    fetch=$(grep -n 'pr_review_comments=$(fetch_pr_review_comments "\${item_id}")' <<< "${body}" | cut -d: -f1)
    gate=$(grep -n 'pr_ci_gate "\${item_id}" "\${pr_json}"' <<< "${body}" | cut -d: -f1)
    [[ "${branch}" =~ ^[0-9]+$ && "${fetch}" =~ ^[0-9]+$ && "${gate}" =~ ^[0-9]+$ ]]
    [ "${branch}" -lt "${fetch}" ] && [ "${fetch}" -lt "${gate}" ]
    body=$(declare -f pr_rest_for_item)
    [ "$(grep -c 'run_pr_rest "\$1" "\$2" "\$3" "\$4"' <<< "${body}")" -eq 1 ]
}
