#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2016  # the scripts are expanded when they run, not here

# An Issue's path from its fingerprint on through the tool's run (slice 125 of 128 of #252, lib/pinned-exec
# run_issue_path, lib/github issue_path_for_item): the tool decides it (its C# tests cover the decisions and the plan
# gate); these cover the bash wiring only, against the stand-in loop in oneshot_dotnet_run_helper.bash.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper
load oneshot_dotnet_run_helper

# Runs issue_path_for_item for Issue 7 of acme/r1, item 0 of a loop of one, the path switched on when $1 is on, and
# prints its status, the counters, issue_fp, issue_idle_advance, the switch and the status log
_issue_path_in_the_loop() {
    export ISSUE_ON="$1"
    _in_the_loop 'ONESHOT_RUN_LOOP=1; ONESHOT_RUN_ISSUE_PATH=0; [ "${ISSUE_ON}" != on ] || ONESHOT_RUN_ISSUE_PATH=1
        ORCHESTRATOR_CMD=/opt/tool REPO_FULL=acme/r1 REPO_WORK_DIR=/w SESSION_BASE_DIR=/s _GH_ME=bot LC_ALL=C.UTF-8
        FINGERPRINT_SCHEMA_VERSION=3 MAX_ISSUE_IDLE_INVOCATIONS=4 _RUN_ISSUE_PATH_ANSWER_SECS=5
        record_item_status() { printf "%s|%s|%s|%s" "$@"; }
        count_error=0 count_unchanged=0 issue_fp=old issue_idle_advance=0 item_status_log=()
        run_loop_next_item 0 1 || printf "no item\n"
        rc=0
        issue_path_for_item 0 7 acme/r1 "{\"n\":7}" "[\"owner\"]" false true || rc=$?
        printf "rc=%s errors=%s unchanged=%s fp=%s advance=%s switch=%s\n" "${rc}" "${count_error}" \
            "${count_unchanged}" "${issue_fp}" "${issue_idle_advance}" "${ONESHOT_RUN_ISSUE_PATH}"
        printf "status=[%s]\n" "${item_status_log[@]}"' 1
}

@test "an Issue's path is asked of the run with bash's values, and a work answer sets the fingerprint and idle advance" {
    printf '%s\n' 'raw issue\0work\0fp1\0001\0Issue #7 in acme/r1: re-invoking\0\0' > "${TEST_TMP}/issue-replies"

    run _issue_path_in_the_loop on

    [ "$(cat "${TEST_TMP}/issue-requests")" = '7|acme/r1|/opt/tool|/w|/s|C.UTF-8|C.UTF-8|{"n":7}|3|4|bot|false|true|["owner"]|0' ]
    [[ "${output}" == *"Issue #7 in acme/r1: re-invoking"* ]]
    [[ "${output}" == *"rc=0 errors=0 unchanged=0 fp=fp1 advance=1 switch=1"* ]]
}

@test "a refused Issue's path leaves bash to take it, the run still asked for the next" {
    run _issue_path_in_the_loop on

    [ -s "${TEST_TMP}/issue-requests" ]
    [[ "${output}" == *"rc=2 errors=0 unchanged=0 fp=old advance=0 switch=1"* ]]
}

@test "an unchanged Issue is logged, counted and recorded, and one whose plan cannot be read is a warning and an error" {
    printf '%s\n' 'raw issue\0unchanged\0fp1\0000\0Issue #7 in acme/r1 unchanged - skipping\0unchanged - skipping\0' \
        > "${TEST_TMP}/issue-replies"

    run _issue_path_in_the_loop on

    [[ "${output}" == *"Issue #7 in acme/r1 unchanged - skipping"* ]]
    [[ "${output}" == *"rc=1 errors=0 unchanged=1 fp=old advance=0 switch=1"* ]]
    [[ "${output}" == *"status=[Issue|7|acme/r1|unchanged - skipping]"* ]]

    printf '%s\n' 'raw issue\0plan-unknown\0\0000\0Skipping Issue #7: no plan answer\0could not tell\0' \
        > "${TEST_TMP}/issue-replies"
    run _issue_path_in_the_loop on

    [[ "${output}" == *"Skipping Issue #7: no plan answer"* ]]
    [[ "${output}" == *"rc=1 errors=1 unchanged=0"* ]]
}

@test "an answer that is not one skips the Issue and switches the path off; with the switch off the run is not asked" {
    printf '%s\n' 'raw issue\0work\0fp1\0002\0\0\0' > "${TEST_TMP}/issue-replies"

    run _issue_path_in_the_loop on

    [[ "${output}" == *"gave no usable answer for the path of Issue #7"* ]]
    [[ "${output}" == *"rc=1 errors=1 unchanged=0 fp=old advance=0 switch=0"* ]]

    rm -f "${TEST_TMP}/issue-requests"
    run _issue_path_in_the_loop off

    [ ! -e "${TEST_TMP}/issue-requests" ]
    [[ "${output}" == *"rc=2 errors=0"* ]]
}

@test "main asks for the Issue path once, after the board read, and runs its own fingerprint lines only when the run does not" {
    local body asked board own
    body=$(declare -f main)
    [ "$(grep -c 'issue_path_for_item ' <<< "${body}")" -eq 1 ]
    asked=$(grep -n 'issue_path_for_item ' <<< "${body}" | cut -d: -f1)
    board=$(grep -n 'plan_approved_or_later=$(issue_plan_approved_or_later' <<< "${body}" | cut -d: -f1 \
        | awk -v a="${asked}" '$1 < a' | tail -1)
    own=$(grep -n 'issue_fp=$(fingerprint_issue_json' <<< "${body}" | cut -d: -f1 | awk -v a="${asked}" '$1 > a' | head -1)
    [[ "${board}" =~ ^[0-9]+$ && "${own}" =~ ^[0-9]+$ ]]
    [ "$((asked - board))" -lt 6 ] && [ "$((own - asked))" -lt 6 ]
    grep -q 'if \[ "\${issue_path_status}" -eq 2 \]; then' <<< "${body}"
}

@test "the tick asks for the Issue path only from a tool that lists --issue-path for run check and run exec" {
    _checked
    run exec_oneshot_through_tool acme --owner acme
    [[ "$(_run_calls | sed -n 1p)" == *" --pr-rest --issue-path -- "* ]]

    local lacks
    for lacks in "run check --issue-path" "run exec --issue-path"; do
        printf '%s\n' "${lacks}" > "${TEST_TMP}/lacks"
        _checked
        run exec_oneshot_through_tool acme --owner acme
        [[ "$(_run_calls | sed -n 1p)" == *" --pr-rest -- "* ]]
    done
}
