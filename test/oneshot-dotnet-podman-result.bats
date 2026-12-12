#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2329  # functions overridden in @test bodies are called by the functions under test

# The Claude result reads of lib/podman (#252): claude_result_read's seven reads, the two checks built on two of them,
# and the two reads of the permission denials always ask ORCHESTRATOR_CMD podman <read> --result <file> (since slice 81
# of ~101, when their switch and jq fallback went). The tool answers exactly as jq -r would: its stdout, exit 0 where
# jq exits 0 and 1 where jq fails. Any other status is no answer: the read warns and returns 2 (unknown), printing
# nothing, and each caller fails closed. What each read prints is tested in C# (test/fixtures/podman-result-parity.json);
# these tests answer with the tool stub (test/tool_stub.bash) and test only the bash around the call.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# The reads claude_result_read knows, as the tool names them
RESULT_READS=(result-text result-error-text result-terminal-reason result-api-error-status result-is-error
    result-type-check result-object-check)

# Writes a Claude JSON result to ${TEST_TMP}/result.json
_write_result() {
    printf '%s' '{"type":"result","result":"Done.","permission_denials":[{"tool_name":"Bash","tool_input":{"command":"git status"}}]}' \
        > "${TEST_TMP}/result.json"
}

@test "each Claude result read asks ORCHESTRATOR_CMD podman <read> --result <file>, with no capability check (#252)" {
    local read
    _write_result
    ORCHESTRATOR_CMD_CHECKED=1
    ORCHESTRATOR_CMD_CAPABILITIES=$'\n''podman pull-image'$'\n'
    for read in "${RESULT_READS[@]}"; do
        claude_result_read "${read}" "a file" > /dev/null || true
    done
    claude_result_is_result_type "${TEST_TMP}/result.json"
    claude_result_has_result_object "${TEST_TMP}/result.json"
    claude_result_permission_denials_summary "${TEST_TMP}/result.json" > /dev/null
    claude_result_denied_command_names "${TEST_TMP}/result.json" > /dev/null
    [ "$(tool_stub_calls)" = "podman result-text --result a file
podman result-error-text --result a file
podman result-terminal-reason --result a file
podman result-api-error-status --result a file
podman result-is-error --result a file
podman result-type-check --result a file
podman result-object-check --result a file
podman result-type-check --result ${TEST_TMP}/result.json
podman result-object-check --result ${TEST_TMP}/result.json
podman denials-summary --result ${TEST_TMP}/result.json
podman denied-command-names --result ${TEST_TMP}/result.json" ]
    [ "$(tool_stub_stdin 1)" = "" ]
}

@test "claude_result_read returns 2 for a read it does not know, asking nothing (#252)" {
    run --separate-stderr claude_result_read result-session-id "${TEST_TMP}/result.json"
    [ "${status}" -eq 2 ]
    [ "${output}" = "" ]
    [ "$(tool_stub_call_count podman)" = 0 ]
}

@test "a Claude result read prints the tool's answer byte for byte, trailing newlines kept, and returns its 0 or 1 (#252)" {
    local text read
    for read in result-text denials-summary denied-command-names; do
        tool_stub_answer 0 $'one\n\n' podman "${read}"
    done
    text=$(
        claude_result_read result-text "${TEST_TMP}/result.json"
        printf '.%s' "$?"
    )
    [ "${text}" = $'one\n\n.0' ]
    text=$(
        claude_result_permission_denials_summary "${TEST_TMP}/result.json"
        printf '.%s' "$?"
    )
    [ "${text}" = $'one\n\n.0' ]
    text=$(
        claude_result_denied_command_names "${TEST_TMP}/result.json"
        printf '.%s' "$?"
    )
    [ "${text}" = $'one\n\n.0' ]
    for read in result-text denials-summary denied-command-names; do
        tool_stub_answer 1 $'partial\n' podman "${read}"
    done
    text=$(
        claude_result_read result-text "${TEST_TMP}/result.json"
        printf '.%s' "$?"
    )
    [ "${text}" = $'partial\n.1' ]
    text=$(
        claude_result_permission_denials_summary "${TEST_TMP}/result.json"
        printf '.%s' "$?"
    )
    [ "${text}" = $'partial\n.1' ]
    run --separate-stderr claude_result_denied_command_names "${TEST_TMP}/result.json"
    [ "${status}" -eq 1 ]
    [ "${output}" = partial ]
    [ "${stderr}" = "" ]
}

@test "a Claude result read the tool gives no answer to warns and returns 2, printing nothing (#252)" {
    local exit_code read
    for exit_code in 2 3 125 127 130; do
        for read in "${RESULT_READS[@]}" denials-summary denied-command-names; do
            tool_stub_answer "${exit_code}" "wrong" podman "${read}"
        done
        for read in "${RESULT_READS[@]}"; do
            run --separate-stderr claude_result_read "${read}" "${TEST_TMP}/result.json"
            [ "${status}" -eq 2 ]
            [ "${output}" = "" ]
            [[ "${stderr}" == *"orchestrator-tool-stub podman ${read} failed (exit ${exit_code}); taking its answer as unknown"* ]]
        done
        run --separate-stderr claude_result_is_result_type "${TEST_TMP}/result.json"
        [ "${status}" -eq 2 ]
        run --separate-stderr claude_result_has_result_object "${TEST_TMP}/result.json"
        [ "${status}" -eq 2 ]
        run --separate-stderr claude_result_permission_denials_summary "${TEST_TMP}/result.json"
        [ "${status}" -eq 2 ]
        [ "${output}" = "" ]
        [[ "${stderr}" == *"podman denials-summary failed (exit ${exit_code}); taking its answer as unknown"* ]]
        run --separate-stderr claude_result_denied_command_names "${TEST_TMP}/result.json"
        [ "${status}" -eq 2 ]
        [ "${output}" = "" ]
        [[ "${stderr}" == *"podman denied-command-names failed (exit ${exit_code}); taking its answer as unknown"* ]]
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr claude_result_read result-text "${TEST_TMP}/result.json"
    [ "${status}" -eq 2 ]
    [ "${output}" = "" ]
    [[ "${stderr}" == *"no-such-tool podman result-text failed (exit 127); taking its answer as unknown"* ]]
}

@test "a result check is true only for exit 0 with a last line of exactly true, as jq -e judges (#252)" {
    local tool_status answer expected printed
    # Each case: the tool's status, what it printed (with \n for a newline), and the check's answer
    while IFS='|' read -r -u 3 tool_status answer expected; do
        printf -v printed '%b' "${answer}"
        tool_stub_answer "${tool_status}" "${printed}" podman result-type-check
        tool_stub_answer "${tool_status}" "${printed}" podman result-object-check
        run claude_result_is_result_type "${TEST_TMP}/result.json"
        [ "${status}" -eq "${expected}" ] || { printf 'type check of %s|%s: %s\n' "${tool_status}" "${answer}" "${status}"; return 1; }
        run claude_result_has_result_object "${TEST_TMP}/result.json"
        [ "${status}" -eq "${expected}" ] || { printf 'object check of %s|%s: %s\n' "${tool_status}" "${answer}" "${status}"; return 1; }
    done 3<< 'CASES'
0|true\n|0
0|true|0
0|false\ntrue\n|0
0|true\nfalse\n|1
0|false\n|1
0|null\n|1
0| true\n|1
0|true \n|1
0||1
1|true\n|1
1||1
CASES
}

# Stands in for the agent session in run_claude_fresh: the container writes $1 as Claude's output and exits 1
_container_writes() {
    printf '%s' "$1" > "${TEST_TMP}/container-output"
    run_container_with_timeout() {
        cat "${TEST_TMP}/container-output" > "$2"
        return 1
    }
    validate_bind_mounts() { return 0; }
    CLAUDE_PROMPT="prompt"
}

@test "run_claude_fresh hands a result the tool cannot type-check to invoke_claude, never taking it for a pre-flight failure (#252)" {
    _container_writes '{"type":"result","result":"Done."}'
    tool_stub_answer 3 "" podman result-type-check
    run --separate-stderr run_claude_fresh "${TEST_TMP}/out.json" Issue 7
    [ "${status}" -eq 0 ]
    [ -f "${TEST_TMP}/out.json" ]
    [[ "${stderr}" == *"podman result-type-check failed (exit 3); taking its answer as unknown"* ]]
}

@test "run_claude_fresh takes a result message as a session and anything else as a pre-flight failure (#252)" {
    _container_writes '{"type":"result","result":"Done."}'
    run --separate-stderr run_claude_fresh "${TEST_TMP}/out.json" Issue 7
    [ "${status}" -eq 0 ]
    _container_writes 'not json'
    run --separate-stderr run_claude_fresh "${TEST_TMP}/out.json" Issue 7
    [ "${status}" -eq 2 ]
    [ ! -f "${TEST_TMP}/out.json" ]
    _container_writes '{"type":"assistant"}'
    tool_stub_answer 3 "" podman result-text
    run --separate-stderr run_claude_fresh "${TEST_TMP}/out.json" Issue 7
    [ "${status}" -eq 2 ]
}

@test "handle_claude_permission_denials prints nothing, notifies no one and returns 2 when the tool gives no answer (#252)" {
    _write_result
    notify_discord_permission_denials() { printf '%s\n' "$*" >> "${TEST_TMP}/notified"; }
    tool_stub_answer 3 "" podman denials-summary
    run --separate-stderr handle_claude_permission_denials "${TEST_TMP}/result.json" Issue 7
    [ "${status}" -eq 2 ]
    [ "${output}" = "" ]
    [ ! -f "${TEST_TMP}/notified" ]
    tool_stub_answer 1 "" podman denials-summary
    run --separate-stderr handle_claude_permission_denials "${TEST_TMP}/result.json" Issue 7
    [ "${status}" -eq 0 ]
    [ "${output}" = "" ]
    [ ! -f "${TEST_TMP}/notified" ]
    tool_stub_answer 0 $'- Tool: one\n- Tool: two\n' podman denials-summary
    run --separate-stderr handle_claude_permission_denials "${TEST_TMP}/result.json" Issue 7
    [ "${status}" -eq 0 ]
    [ "${output}" = $'- Tool: one\n- Tool: two' ]
    [[ "${stderr}" == *"Claude reported 2 permission denial(s)"* ]]
    [ "$(cat "${TEST_TMP}/notified")" = $'Issue 7 - Tool: one\n- Tool: two 2' ]
}

@test "capture_session_outcome leaves the denied command names empty when the tool gives no answer (#252)" {
    _write_result
    tool_stub_answer 3 "git" podman denied-command-names
    capture_session_outcome "${TEST_TMP}/result.json" "- Bash: git status" "Done." 2> "${TEST_TMP}/stderr"
    [ "${SESSION_DENIAL_COUNT}" = 1 ]
    [ "${SESSION_DENIED_COMMANDS}" = "" ]
    grep -q 'podman denied-command-names failed (exit 3); taking its answer as unknown' "${TEST_TMP}/stderr"
    tool_stub_answer 0 "git" podman denied-command-names
    capture_session_outcome "${TEST_TMP}/result.json" "- Bash: git status" "Done." 2> /dev/null
    [ "${SESSION_DENIED_COMMANDS}" = git ]
}

# Sets invoke_claude up to run a session whose container writes $1, logging record_session_outcome,
# handle_claude_is_error and every Discord notice to ${TEST_TMP}/log
_invoke_claude_writes() {
    mkdir -p "${REPO_WORK_DIR}" "${RULES_DIR}"
    printf '%s' "$1" > "${TEST_TMP}/container-output"
    cat > "${STUB_BIN}/podman" << STUBEOF
#!/usr/bin/env bash
[ "\$1" = "pull" ] && exit 0
[ "\$1" = "inspect" ] && exit 1
[ "\$1" = "run" ] && cat "${TEST_TMP}/container-output"
exit 0
STUBEOF
    chmod +x "${STUB_BIN}/podman"
    record_session_outcome() { printf 'record %s\n' "$*" >> "${TEST_TMP}/log"; }
    record_last_session_diagnostic() { printf 'diagnostic\n' >> "${TEST_TMP}/log"; }
    notify_discord_claude_error() { printf 'notify %s\n' "$*" >> "${TEST_TMP}/log"; }
    notify_discord_permission_denials() { printf 'notify denials\n' >> "${TEST_TMP}/log"; }
}

@test "invoke_claude takes a finished session's result from the tool's answers (#252)" {
    _invoke_claude_writes '{"type":"result","is_error":false,"result":"All done."}'
    run --separate-stderr invoke_claude "prompt" Issue 7 "# CLAUDE.md"
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"All done."* ]]
    [ "$(cat "${TEST_TMP}/log")" = diagnostic ]
    [ "$(tool_stub_call_count podman result-is-error)" = 1 ]
    [ "$(tool_stub_call_count podman result-object-check)" = 1 ]
}

@test "invoke_claude stops the run, recording the session, when the tool cannot read the denials or the final message (#252)" {
    local read
    for read in denials-summary result-text; do
        rm -f "${TEST_TMP}/log"
        _invoke_claude_writes '{"type":"result","is_error":false,"result":"All done."}'
        tool_stub_answer 3 "" podman "${read}"
        run --separate-stderr invoke_claude "prompt" Issue 7 "# CLAUDE.md"
        [ "${status}" -ne 0 ]
        [[ "${stderr}" == *"Claude's result could not be read"* ]]
        [ "$(cat "${TEST_TMP}/log")" = "record Issue 7 0" ]
        [ "$(tool_stub_call_count podman result-is-error)" = 0 ]
        tool_stub_answer 0 "" podman denials-summary
        tool_stub_answer 0 "" podman result-text
    done
}

@test "invoke_claude takes an is_error the tool cannot read for an error: it records the session and handles the error (#252)" {
    _invoke_claude_writes '{"type":"result","is_error":false,"result":"All done."}'
    tool_stub_answer 3 "" podman result-is-error
    handle_claude_is_error() {
        printf 'is_error %s\n' "$*" >> "${TEST_TMP}/log"
        exit 1
    }
    run --separate-stderr invoke_claude "prompt" Issue 7 "# CLAUDE.md"
    [ "${status}" -ne 0 ]
    [ "$(sed -n 2p "${TEST_TMP}/log")" = "record Issue 7 0" ]
    [[ "$(sed -n 3p "${TEST_TMP}/log")" == "is_error "*" Issue 7" ]]
}

@test "invoke_claude reads an is_error the tool says jq fails on as false, and the result-object check stops the run (#252)" {
    _invoke_claude_writes '{"type":"result","is_error":false,"result":"All done."}'
    tool_stub_answer 1 "" podman result-is-error
    tool_stub_answer 1 "" podman result-object-check
    run --separate-stderr invoke_claude "prompt" Issue 7 "# CLAUDE.md"
    [ "${status}" -ne 0 ]
    [[ "${stderr}" == *"Claude did not return a result object"* ]]
    [ "$(cat "${TEST_TMP}/log")" = $'diagnostic\nrecord Issue 7 0' ]
}

@test "invoke_claude stops the run when the tool cannot say whether there is a result object (#252)" {
    _invoke_claude_writes '{"type":"result","is_error":false,"result":"All done."}'
    tool_stub_answer 3 "" podman result-object-check
    run --separate-stderr invoke_claude "prompt" Issue 7 "# CLAUDE.md"
    [ "${status}" -ne 0 ]
    [[ "${stderr}" == *"Claude did not return a result object"* ]]
    [ "$(cat "${TEST_TMP}/log")" = $'diagnostic\nrecord Issue 7 0' ]
}

@test "handle_claude_is_error reads an unknown field as empty and an unknown message as Unknown error (#252)" {
    _write_result
    tool_stub_answer 3 "" podman result-terminal-reason
    tool_stub_answer 3 "" podman result-api-error-status
    tool_stub_answer 3 "" podman result-error-text
    notify_discord_claude_error() { printf 'notify %s\n' "$*" >> "${TEST_TMP}/log"; }
    notify_discord_rate_limited() { printf 'rate limited\n' >> "${TEST_TMP}/log"; }
    run --separate-stderr handle_claude_is_error "${TEST_TMP}/result.json" Issue 7
    [ "${status}" -ne 0 ]
    [[ "${stderr}" == *"Claude invocation failed: Unknown error"* ]]
    [ "$(cat "${TEST_TMP}/log")" = "notify Issue 7 Unknown error" ]
}
