#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here
# shellcheck disable=SC2329  # functions overridden in @test bodies are called by the functions under test

# The resume time of a Claude 429 message (#252, slice 107 of ~110): handle_claude_is_error asks ORCHESTRATOR_CMD podman
# rate-limit-resume (rate_limit_resume_verdict) for the reset time parse_reset_time read from the message plus
# RATE_LIMIT_RESUME_BUFFER_SECS, takes only an allow-listed answer and keeps the rest of the branch in bash, in its
# order: the save, or the tracking-issue report, then the Discord notice and the die. The reading itself is tested in
# C# (test/fixtures/podman-rate-limit-parity.json).

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# A stand-in for the tool's podman rate-limit-resume: logs its NUL-ended arguments to ${TEST_TMP}/args and its stdin to
# ${TEST_TMP}/stdin, writes "tool stderr" to stderr, prints ${TEST_TMP}/answer and exits with ${TEST_TMP}/status (0 when
# absent). Every other call (the Claude result reads handle_claude_is_error makes) goes to the tool stub.
make_rate_limit_cmd_stub() {
    make_stub_multiline fake-orchestrator \
        "[ \"\$1 \$2\" = 'podman rate-limit-resume' ] || exec $(printf '%q' "${STUB_BIN}/orchestrator-tool-stub") \"\$@\"" \
        'for a in "$@"; do printf "%s\0" "${a}"; done > "${TEST_TMP}/args"' \
        'cat > "${TEST_TMP}/stdin"' \
        'printf "tool stderr\n" >&2' \
        'if [ -f "${TEST_TMP}/answer" ]; then cat "${TEST_TMP}/answer"; fi' \
        'if [ -f "${TEST_TMP}/status" ]; then exit "$(cat "${TEST_TMP}/status")"; fi' \
        'exit 0'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

_answers() {
    printf '%s' "$1" > "${TEST_TMP}/answer"
    printf '%s' "$2" > "${TEST_TMP}/status"
}

# The tool's arguments, one a line
_call_args() {
    tr '\0' '\n' < "${TEST_TMP}/args"
}

# A 429 result file for handle_claude_is_error
_rate_limited_result() {
    jq -cn --arg r "$1" '{is_error: true, api_error_status: "429", result: $r}' > "${TEST_TMP}/result.json"
}

# The rest of the 429 branch logs what it is given instead of acting
_log_rate_limit_steps() {
    save_rate_limit() { printf 'save %s\n' "$*" >> "${TEST_TMP}/steps"; }
    report_unparseable_rate_limit() { printf 'report %s\n' "$*" >> "${TEST_TMP}/steps"; }
    notify_discord_rate_limited() { printf 'notify %s|%s|%s|%s\n' "$@" >> "${TEST_TMP}/steps"; }
}

@test "rate_limit_resume_verdict hands the message, the locale, date +%s and the buffer to ORCHESTRATOR_CMD podman rate-limit-resume (#252)" {
    make_rate_limit_cmd_stub
    make_stub date 'printf "1774745400\n"'
    _answers $'1774800000\n' 0
    LC_ALL=C.UTF-8
    RATE_LIMIT_RESUME_BUFFER_SECS=3600
    rate_limit_resume_verdict $'You\'ve hit your limit \xc2\xb7 resets 3pm (UTC)\n' 2> /dev/null
    [ "$(_call_args)" = "podman
rate-limit-resume
--ctype
C.UTF-8
--collate
C.UTF-8
--now
1774745400
--buffer
3600" ]
    [ "$(od -An -tx1 "${TEST_TMP}/stdin" | tr -d ' \n')" = "$(printf '%s\n\n' $'You\'ve hit your limit \xc2\xb7 resets 3pm (UTC)' | od -An -tx1 | tr -d ' \n')" ]
}

@test "rate_limit_resume_verdict passes the shell's effective LC_CTYPE and LC_COLLATE, exported or not (#252)" {
    make_rate_limit_cmd_stub
    _answers "" 1
    (
        unset LC_ALL LC_CTYPE LC_COLLATE
        LANG=C.UTF-8
        LC_CTYPE=C
        LC_COLLATE=POSIX
        rate_limit_resume_verdict "x"
    ) 2> /dev/null
    [ "$(_call_args | sed -n '4p;6p' | tr '\n' ' ')" = "C POSIX " ]
}

@test "rate_limit_resume_verdict takes exit 0 with one whole number and a newline as the resume time, and hides the tool's stderr (#252)" {
    make_rate_limit_cmd_stub
    local answer
    for answer in 1774800000 0 -5 9223372036854775807; do
        _answers "${answer}"$'\n' 0
        _RATE_LIMIT_RESUME=""
        rate_limit_resume_verdict "resets 3pm (UTC)" 2> "${TEST_TMP}/err"
        [ "${_RATE_LIMIT_RESUME}" = resume ]
        [ "${_RATE_LIMIT_RESUME_AT}" = "${answer}" ]
        [ ! -s "${TEST_TMP}/err" ]
    done
}

@test "rate_limit_resume_verdict takes exit 1 with nothing printed as a message with no reset time (#252)" {
    make_rate_limit_cmd_stub
    _answers "" 1
    rate_limit_resume_verdict "Claude AI usage limit reached" 2> "${TEST_TMP}/err"
    [ "${_RATE_LIMIT_RESUME}" = unparseable ]
    [ "${_RATE_LIMIT_RESUME_AT}" = "" ]
    [ ! -s "${TEST_TMP}/err" ]
}

@test "rate_limit_resume_verdict is unknown, with a warning, for any other exit status or a tool that is missing (#252)" {
    make_rate_limit_cmd_stub
    local exit_code
    for exit_code in 2 3 125 126 130 143; do
        _answers $'1774800000\n' "${exit_code}"
        run --separate-stderr rate_limit_resume_verdict "resets 3pm (UTC)"
        [ "${status}" -eq 0 ]
        [[ "${stderr}" == *"fake-orchestrator podman rate-limit-resume gave no answer (exit ${exit_code}); not saving a resume time for this rate limit"* ]]
        rate_limit_resume_verdict "resets 3pm (UTC)" 2> /dev/null
        [ "${_RATE_LIMIT_RESUME}" = unknown ]
        [ "${_RATE_LIMIT_RESUME_AT}" = "" ]
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr rate_limit_resume_verdict "resets 3pm (UTC)"
    [[ "${stderr}" == *"no-such-tool podman rate-limit-resume gave no answer (exit 127)"* ]]
}

@test "rate_limit_resume_verdict is unknown for any answer that is not one whole number and a newline, or exit 1 with output (#252)" {
    make_rate_limit_cmd_stub
    local answer
    LC_ALL=en_GB.UTF-8
    for answer in "" "1774800000" $'1774800000\n\n' $' 1774800000\n' $'+1774800000\n' $'01774800000\n' $'-0\n' \
        $'17 74\n' $'1774800000a\n' $'\xd9\xa1\xd9\xa2\n' $'resume 1774800000\n' $'1\n2\n' $'1774800000\r\n' $'-\n'; do
        _answers "${answer}" 0
        rate_limit_resume_verdict "resets 3pm (UTC)" 2> "${TEST_TMP}/err"
        [ "${_RATE_LIMIT_RESUME}" = unknown ] || { printf 'took %q\n' "${answer}"; false; }
        grep -q 'podman rate-limit-resume gave no answer (exit 0)' "${TEST_TMP}/err"
    done
    _answers $'\n' 1
    rate_limit_resume_verdict "resets 3pm (UTC)" 2> /dev/null
    [ "${_RATE_LIMIT_RESUME}" = unknown ]
}

@test "handle_claude_is_error saves the tool's resume time, notifies with it and dies, reporting nothing (#252)" {
    make_rate_limit_cmd_stub
    _log_rate_limit_steps
    _answers $'1774800000\n' 0
    _rate_limited_result "You've hit your limit · resets 3pm (UTC)"
    run --separate-stderr handle_claude_is_error "${TEST_TMP}/result.json" Issue 42
    [ "${status}" -ne 0 ]
    [[ "${stderr}" == *"Claude rate limited: You've hit your limit · resets 3pm (UTC)"* ]]
    [ "$(cat "${TEST_TMP}/steps")" = "save 1774800000
notify Issue|42|You've hit your limit · resets 3pm (UTC)|1774800000" ]
    [ ! -e "${TEST_TMP}/result.json" ]
}

@test "handle_claude_is_error reports a message with no reset time, notifies with no resume time and dies, saving nothing (#252)" {
    make_rate_limit_cmd_stub
    _log_rate_limit_steps
    _answers "" 1
    _rate_limited_result "Claude AI usage limit reached"
    run --separate-stderr handle_claude_is_error "${TEST_TMP}/result.json" PullRequest 7
    [ "${status}" -ne 0 ]
    [ "$(cat "${TEST_TMP}/steps")" = "report PullRequest 7 Claude AI usage limit reached
notify PullRequest|7|Claude AI usage limit reached|" ]
}

@test "handle_claude_is_error neither saves nor reports when the tool gives no answer, and still notifies and dies (#252)" {
    make_rate_limit_cmd_stub
    _log_rate_limit_steps
    _answers "" 3
    _rate_limited_result "You've hit your limit · resets 3pm (UTC)"
    run --separate-stderr handle_claude_is_error "${TEST_TMP}/result.json" Issue 42
    [ "${status}" -ne 0 ]
    [[ "${stderr}" == *"podman rate-limit-resume gave no answer (exit 3); not saving a resume time for this rate limit"* ]]
    [[ "${stderr}" == *"Claude rate limited: You've hit your limit · resets 3pm (UTC)"* ]]
    [ "$(cat "${TEST_TMP}/steps")" = "notify Issue|42|You've hit your limit · resets 3pm (UTC)|" ]
    [ ! -e "${TEST_TMP}/result.json" ]
}

@test "handle_claude_is_error does not ask for a resume time for an error that is not a 429 (#252)" {
    make_rate_limit_cmd_stub
    _log_rate_limit_steps
    notify_discord_claude_error() { printf 'error %s\n' "$*" >> "${TEST_TMP}/steps"; }
    jq -cn '{is_error: true, api_error_status: "500", result: "internal error"}' > "${TEST_TMP}/result.json"
    run --separate-stderr handle_claude_is_error "${TEST_TMP}/result.json" Issue 42
    [ "${status}" -ne 0 ]
    [ ! -e "${TEST_TMP}/args" ]
    [ "$(cat "${TEST_TMP}/steps")" = "error Issue 42 internal error" ]
}

@test "the shell no longer reads the reset time itself (#252)" {
    run declare -F parse_reset_time
    [ "${status}" -ne 0 ]
    run grep -n -e 'resets (' -e 'date -d "\${day_month}' -e 'RATE_LIMIT_RESUME_BUFFER_SECS))' \
        "${REPO_ROOT}/lib/podman" "${REPO_ROOT}/lib/state"
    [ "${status}" -eq 1 ]
}
