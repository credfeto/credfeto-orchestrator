#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# The lib/discord payload builders always ask ORCHESTRATOR_CMD discord payload <kind> for the payload (#252; the
# ORCHESTRATOR_DOTNET_DISCORD switch and the jq path are gone since slice 68 of ~70): they print it when the tool
# gives one (exit 0) and warn and fail, printing nothing, when it does not, so the notifier sends nothing. Posting the
# payload stays in bash, and the webhook URL never reaches the tool. The text functions record_item_status,
# serialize_item_status_log, _build_no_work_item_breakdown, _no_work_title, truncate_for_display, discord_text_slice
# and discord_item_field likewise ask ORCHESTRATOR_CMD discord
# item-status|item-status-log|no-work-breakdown|no-work-title|truncate|slice|item-field, handing long input over on
# stdin. What the
# tool prints is tested in src/ (Credfeto.Orchestrator.Discord.Tests) against test/fixtures/discord-*.json; this file
# tests only the bash around each call.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

DISCORD_FIXTURES=(
    "${BATS_TEST_DIRNAME}/fixtures/discord-parity.json"
    "${BATS_TEST_DIRNAME}/fixtures/discord-stalled-digest-parity.json"
)

# A stand-in for the tool: appends its arguments to ${TEST_TMP}/cmd_args (one a line, then ---), writes "tool stderr"
# to stderr, prints ${TEST_TMP}/answer and exits with ${TEST_TMP}/status (0 when absent)
_make_discord_cmd_stub() {
    make_stub_multiline fake-orchestrator \
        '{ printf "%s\n" "$@"; printf -- "---\n"; } >> "${TEST_TMP}/cmd_args"' \
        'printf "tool stderr\n" >&2' \
        'if [ -f "${TEST_TMP}/answer" ]; then cat "${TEST_TMP}/answer"; fi' \
        'if [ -f "${TEST_TMP}/status" ]; then exit "$(cat "${TEST_TMP}/status")"; fi' \
        'exit 0'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

_tool_answers() {
    printf '%s' "$1" > "${TEST_TMP}/answer"
    printf '%s' "$2" > "${TEST_TMP}/status"
}

# Every builder's kind and options, from the fixtures (the shell parity tests (deleted) checked they list every one in
# lib/discord)
_discord_functions() {
    jq -s 'map(.functions) | add' "${DISCORD_FIXTURES[@]}"
}

_discord_builders() {
    _discord_functions | jq -r 'keys[]'
}

# The argument builder $1 is given for each option: the Nth is N, a valid number and text alike, or null for an
# option whose value is JSON
_builder_arguments() {
    _discord_functions | jq -r --arg f "$1" \
        '.[$f] | (.json // []) as $json | .options | to_entries[] | if (.value | IN($json[])) then "null" else .key + 1 end'
}

# Runs builder $1 with _builder_arguments
_call_builder() {
    local args=()
    mapfile -t args < <(_builder_arguments "$1")
    "$1" "${args[@]}"
}

@test "oneshot has no ORCHESTRATOR_DOTNET_DISCORD switch and lib/discord no jq (#252)" {
    run env -u ORCHESTRATOR_DOTNET_DISCORD bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s" "${ORCHESTRATOR_DOTNET_DISCORD-unset}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unset" ]
    run grep -n 'ORCHESTRATOR_DOTNET_DISCORD' "${REPO_ROOT}/oneshot" "${REPO_ROOT}"/lib/*
    [ "${status}" -eq 1 ]
    run grep -nE '^[^#]*\bjq\b' "${REPO_ROOT}/lib/discord"
    [ "${status}" -eq 1 ]
}

@test "each lib/discord payload builder hands its kind and options to ORCHESTRATOR_CMD and prints its answer as it is (#252)" {
    local function expected count arg
    _make_discord_cmd_stub
    _tool_answers $'{"tool": "payload"}\n\n' 0
    for function in $(_discord_builders); do
        rm -f "${TEST_TMP}/cmd_args"
        run --separate-stderr _call_builder "${function}"
        [ "${status}" -eq 0 ]
        [ "${output}" = '{"tool": "payload"}' ]
        [ "$(_call_builder "${function}" 2> /dev/null | od -An -tx1 | tr -d ' \n')" = "7b22746f6f6c223a20227061796c6f6164227d0a0a" ]
        expected=$(
            printf 'discord\npayload\n'
            _discord_functions | jq -r --arg f "${function}" '.[$f].kind'
            paste -d '\n' <(_discord_functions | jq -r --arg f "${function}" '.[$f].options[] | "--" + .') \
                <(_builder_arguments "${function}")
            printf -- '---'
        )
        [ "$(sed -n '1,/^---$/p' "${TEST_TMP}/cmd_args")" = "${expected}" ]
        [ "${stderr}" = "tool stderr" ]
    done
}

@test "a lib/discord payload builder warns and fails, printing nothing, when the tool refuses, fails or is missing (#252)" {
    local function exit_status
    _make_discord_cmd_stub
    for exit_status in 1 2 3 125; do
        _tool_answers 'partial output' "${exit_status}"
        for function in $(_discord_builders); do
            run --separate-stderr _call_builder "${function}"
            [ "${status}" -eq 1 ]
            [ -z "${output}" ]
            [[ "${stderr}" == *"fake-orchestrator discord payload "*" failed (exit ${exit_status})"* ]]
            [[ "${stderr}" != *"in bash instead"* ]]
        done
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr build_discord_host_health_payload "Host Health: x" "message"
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [[ "${stderr}" == *"discord payload host-health failed (exit 127)"* ]]
}

@test "a notifier whose payload the tool will not build warns and posts nothing (#252)" {
    local args_log="${TEST_TMP}/curl_args"
    _make_discord_cmd_stub
    _tool_answers 'partial output' 3
    make_stub curl "printf '%s\n' \"\$@\" >> '${args_log}'"
    set_repo_context "org/repo"
    DISCORD_WEBHOOK_URL="https://discord.example.com/api/webhooks/1/secret-token"
    run --separate-stderr notify_discord_host_health "gpg_agent_down" "gpg-agent is not running"
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"Discord: failed to build host health payload"* ]]
    [ ! -f "${args_log}" ]
}

@test "the notifiers post the tool's payload and never hand it a webhook URL (#252)" {
    local args_log="${TEST_TMP}/curl_args"
    _make_discord_cmd_stub
    _tool_answers '{"from": "the tool"}' 0
    make_stub curl "printf '%s\n' \"\$@\" >> '${args_log}'"
    set_repo_context "org/repo"
    DISCORD_WEBHOOK_URL="https://discord.example.com/api/webhooks/1/secret-token"
    DISCORD_WEBHOOK_URL_PERMISSIONS="https://discord.example.com/api/webhooks/2/other-token"
    run notify_discord_host_health "gpg_agent_down" "gpg-agent is not running"
    [ "${status}" -eq 0 ]
    run notify_discord_claude_error "Issue" "42" "Prompt is too long"
    [ "${status}" -eq 0 ]
    run notify_discord_permission_denials "PullRequest" "7" "- Bash: git push --force" 1
    [ "${status}" -eq 0 ]
    run notify_discord_rate_limited "Issue" "42" "429 Too Many Requests" 1764100800
    [ "${status}" -eq 0 ]
    [ "$(grep -c '^{"from": "the tool"}$' "${args_log}")" -eq 4 ]
    [ "$(grep -c '^https://discord.example.com/api/webhooks/1/secret-token$' "${args_log}")" -eq 3 ]
    [ "$(grep -c '^https://discord.example.com/api/webhooks/2/other-token$' "${args_log}")" -eq 1 ]
    # Four payloads, and the permission-denials summary truncate_for_display and title discord_text_slice hand the
    # tool before its payload
    [ "$(grep -c '^---$' "${TEST_TMP}/cmd_args")" -eq 6 ]
    grep -qx 'truncate' "${TEST_TMP}/cmd_args"
    grep -qx 'slice' "${TEST_TMP}/cmd_args"
    [ "$(grep -c 'token' "${TEST_TMP}/cmd_args")" -eq 0 ]
    grep -qx 'Rate Limited: org/repo' "${TEST_TMP}/cmd_args"
    grep -qx '<t:1764100800:t> (<t:1764100800:R>)' "${TEST_TMP}/cmd_args"
}

@test "the session-stalled and daily digest notifiers post the tool's payload (#252)" {
    local args_log="${TEST_TMP}/curl_args"
    _make_discord_cmd_stub
    _tool_answers '{"from": "the tool"}' 0
    make_stub curl "printf '%s\n' \"\$@\" >> '${args_log}'"
    set_repo_context "org/repo"
    DISCORD_WEBHOOK_URL="https://discord.example.com/api/webhooks/1/secret-token"
    DISCORD_WEBHOOK_URL_PERMISSIONS="https://discord.example.com/api/webhooks/2/other-token"
    run notify_discord_session_stalled "PullRequest" "7" "3" "gh,git" "stopped at /home/someone/notes.txt"
    [ "${status}" -eq 0 ]
    run notify_discord_daily_digest "org" "2026-10-04" '{"sessions":1}' ""
    [ "${status}" -eq 0 ]
    [ "$(grep -c '^{"from": "the tool"}$' "${args_log}")" -eq 2 ]
    [ "$(grep -c '^https://discord.example.com/api/webhooks/2/other-token$' "${args_log}")" -eq 2 ]
    [ "$(grep -c 'token' "${TEST_TMP}/cmd_args")" -eq 0 ]
    [ "$(sed -n '1,/^---$/p' "${TEST_TMP}/cmd_args")" = "$(printf '%s\n' discord payload session-stalled \
        --repository org/repo --item 'PullRequest #7' --url https://github.com/org/repo/pull/7 --count 3 \
        --commands gh,git --message 'stopped at /home/someone/notes.txt' ---)" ]
    [ "$(sed -n '/^---$/,$p' "${TEST_TMP}/cmd_args" | sed 1d)" = "$(printf '%s\n' discord payload daily-digest \
        --owner org --day 2026-10-04 --summary '{"sessions":1}' --previous null ---)" ]
}

@test "a daily digest the tool refuses is not posted, and the notifier fails so the digest is tried again (#252)" {
    local payload_file="${TEST_TMP}/payload.json"
    _make_discord_cmd_stub
    _tool_answers '' 3
    make_stub curl "while [ \"\$#\" -gt 0 ]; do if [ \"\$1\" = -d ]; then printf '%s' \"\$2\" > '${payload_file}'; fi; shift; done"
    DISCORD_WEBHOOK_URL="https://discord.example.com/hook"
    run --separate-stderr notify_discord_daily_digest "org" "2026-10-04" '{"sessions": 1.5, "repos": [], "top_commands": []}' "null"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"discord payload daily-digest failed (exit 3)"* ]]
    [[ "${stderr}" == *"Discord: failed to build daily digest payload"* ]]
    [ ! -f "${payload_file}" ]
}

# A stand-in for the tool for the text commands: appends its arguments to ${TEST_TMP}/cmd_args (one a line, then ---),
# saves its stdin as ${TEST_TMP}/stdin-<command>, writes "tool stderr" to stderr, prints ${TEST_TMP}/answer-<command>
# and exits with ${TEST_TMP}/status-<command> (0 when absent)
_make_discord_text_cmd_stub() {
    make_stub_multiline fake-orchestrator \
        '{ printf "%s\n" "$@"; printf -- "---\n"; } >> "${TEST_TMP}/cmd_args"' \
        'cat > "${TEST_TMP}/stdin-$2"' \
        'printf "tool stderr\n" >&2' \
        'if [ -f "${TEST_TMP}/answer-$2" ]; then cat "${TEST_TMP}/answer-$2"; fi' \
        'if [ -f "${TEST_TMP}/status-$2" ]; then exit "$(cat "${TEST_TMP}/status-$2")"; fi' \
        'exit 0'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

# Each text function with a typical argument list, one call a line, for eval
_discord_text_calls() {
    printf '%s\n' \
        'record_item_status Issue 42 org/repo "blocked - skipping"' \
        'serialize_item_status_log "{\"type\":\"Issue\"}" "{\"id\":\"1\"}"' \
        '_build_no_work_item_breakdown "[{\"type\":\"Issue\",\"id\":\"1\",\"repo\":\"o/r\",\"reason\":\"x\"}]"' \
        'truncate_for_display "some text" 4' \
        'discord_text_slice 4 "some text"' \
        'discord_item_field title "{\"title\":\"T\",\"comments\":[{\"body\":\"why\"}]}"' \
        'discord_item_field last-comment-body "{\"title\":\"T\",\"comments\":[{\"body\":\"why\"}]}"'
}

@test "each lib/discord text function hands its command, options and stdin to ORCHESTRATOR_CMD and prints its answer as it is (#252)" {
    local command
    _make_discord_text_cmd_stub
    for command in item-status item-status-log no-work-breakdown truncate slice item-field; do
        printf 'tool %s\n\n' "${command}" > "${TEST_TMP}/answer-${command}"
    done
    set_repo_context "fallback/repo"

    [ "$(record_item_status Issue 42 org/repo "blocked - skipping" 2> /dev/null | od -An -tx1 | tr -d ' \n')" = \
        "$(printf 'tool item-status\n\n' | od -An -tx1 | tr -d ' \n')" ]
    [ "$(sed -n '1,/^---$/p' "${TEST_TMP}/cmd_args")" = "$(printf '%s\n' discord item-status --type Issue --id 42 \
        --repo org/repo --reason 'blocked - skipping' ---)" ]
    [ ! -s "${TEST_TMP}/stdin-item-status" ]

    rm -f "${TEST_TMP}/cmd_args"
    run --separate-stderr serialize_item_status_log '{"type":"Issue"}' '' '{"id":"1"}'
    [ "${status}" -eq 0 ]
    [ "${output}" = "tool item-status-log" ]
    [ "${stderr}" = "tool stderr" ]
    [ "$(cat "${TEST_TMP}/cmd_args")" = "$(printf '%s\n' discord item-status-log ---)" ]
    cmp "${TEST_TMP}/stdin-item-status-log" <(printf '{"type":"Issue"}\n\n{"id":"1"}\n\n')

    rm -f "${TEST_TMP}/cmd_args"
    LC_ALL=C.UTF-8
    run --separate-stderr _build_no_work_item_breakdown '[{"type":"Issue"}]'
    [ "${status}" -eq 0 ]
    [ "${output}" = "tool no-work-breakdown" ]
    [ "$(cat "${TEST_TMP}/cmd_args")" = "$(printf '%s\n' discord no-work-breakdown --default-repo fallback/repo \
        --length-unit characters ---)" ]
    cmp "${TEST_TMP}/stdin-no-work-breakdown" <(printf '[{"type":"Issue"}]\n')
    rm -f "${TEST_TMP}/cmd_args"
    LC_ALL=C
    run --separate-stderr _build_no_work_item_breakdown '[]'
    [ "${status}" -eq 0 ]
    [ "$(cat "${TEST_TMP}/cmd_args")" = "$(printf '%s\n' discord no-work-breakdown --default-repo fallback/repo \
        --length-unit bytes ---)" ]

    rm -f "${TEST_TMP}/cmd_args"
    run --separate-stderr truncate_for_display $'line one\n\n'
    [ "${status}" -eq 0 ]
    [ "${output}" = "tool truncate" ]
    [ "$(cat "${TEST_TMP}/cmd_args")" = "$(printf '%s\n' discord truncate --max-length 900 ---)" ]
    cmp "${TEST_TMP}/stdin-truncate" <(printf 'line one\n\n\n')
}

@test "discord_text_slice and discord_item_field hand their command, option and stdin to ORCHESTRATOR_CMD (#252)" {
    _make_discord_text_cmd_stub
    printf 'tool slice\n' > "${TEST_TMP}/answer-slice"
    printf 'tool field\n' > "${TEST_TMP}/answer-item-field"

    run --separate-stderr discord_text_slice 240 $'a title\n'
    [ "${status}" -eq 0 ]
    [ "${output}" = "tool slice" ]
    [ "$(cat "${TEST_TMP}/cmd_args")" = "$(printf '%s\n' discord slice --max-length 240 ---)" ]
    cmp "${TEST_TMP}/stdin-slice" <(printf 'a title\n\n')

    rm -f "${TEST_TMP}/cmd_args"
    run --separate-stderr discord_item_field waiting-fields '{"title":"T","headRefName":"b"}'
    [ "${status}" -eq 0 ]
    [ "${output}" = "tool field" ]
    [ "$(cat "${TEST_TMP}/cmd_args")" = "$(printf '%s\n' discord item-field --field waiting-fields ---)" ]
    cmp "${TEST_TMP}/stdin-item-field" <(printf '{"title":"T","headRefName":"b"}\n')
}

@test "notify_discord_pr_needs_approval hands the tool the title it read and cut, and posts its payload (#252)" {
    local payload_file="${TEST_TMP}/payload.json"
    _make_discord_text_cmd_stub
    printf 'Tool title\n' > "${TEST_TMP}/answer-item-field"
    printf 'Tool cut\n' > "${TEST_TMP}/answer-slice"
    printf 'the tool payload' > "${TEST_TMP}/answer-payload"
    make_stub curl "while [ \"\$#\" -gt 0 ]; do if [ \"\$1\" = -d ]; then printf '%s' \"\$2\" > '${payload_file}'; fi; shift; done"
    set_repo_context "org/repo"
    DISCORD_WEBHOOK_URL="https://discord.example.com/hook"
    run --separate-stderr notify_discord_pr_needs_approval 7 '{"title":"Bash title"}'
    [ "${status}" -eq 0 ]
    [ "$(cat "${payload_file}")" = "the tool payload" ]
    [ "$(sed -n '/^payload$/,/^---$/p' "${TEST_TMP}/cmd_args")" = "$(printf '%s\n' payload pr-needs-approval \
        --title 'Needs Approval: Tool cut' --url https://github.com/org/repo/pull/7 --repository org/repo ---)" ]
    cmp "${TEST_TMP}/stdin-item-field" <(printf '{"title":"Bash title"}\n')
    cmp "${TEST_TMP}/stdin-slice" <(printf 'Tool title\n')
}

@test "serialize_item_status_log with no entries prints [] without asking ORCHESTRATOR_CMD (#252)" {
    _make_discord_text_cmd_stub
    run --separate-stderr serialize_item_status_log
    [ "${status}" -eq 0 ]
    [ "${output}" = "[]" ]
    [ -z "${stderr}" ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
}

@test "a lib/discord text function warns and returns the tool's status, printing nothing, when the tool refuses, fails or is missing (#252)" {
    local call command exit_status
    _make_discord_text_cmd_stub
    set_repo_context "fallback/repo"
    for exit_status in 1 2 3 125; do
        for command in item-status item-status-log no-work-breakdown truncate slice item-field; do
            printf 'partial output' > "${TEST_TMP}/answer-${command}"
            printf '%s' "${exit_status}" > "${TEST_TMP}/status-${command}"
        done
        while IFS= read -r call; do
            run --separate-stderr eval "${call}"
            [ "${status}" -eq "${exit_status}" ]
            [ -z "${output}" ]
            [[ "${stderr}" == *"fake-orchestrator discord "*" failed (exit ${exit_status})"* ]]
            [[ "${stderr}" != *"in bash instead"* ]]
        done < <(_discord_text_calls)
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr truncate_for_display "abcdef" 3
    [ "${status}" -eq 127 ]
    [ -z "${output}" ]
    [[ "${stderr}" == *"discord truncate failed (exit 127)"* ]]
}

@test "notify_discord_no_work hands the tool the breakdown the tool builds, and posts its payload (#252)" {
    local payload_file="${TEST_TMP}/payload.json"
    _make_discord_text_cmd_stub
    printf -- '- the tool breakdown' > "${TEST_TMP}/answer-no-work-breakdown"
    printf '[org] No actionable work items found. (blocked: 1)\n' > "${TEST_TMP}/answer-no-work-title"
    printf 'the tool payload' > "${TEST_TMP}/answer-payload"
    make_stub curl "while [ \"\$#\" -gt 0 ]; do if [ \"\$1\" = -d ]; then printf '%s' \"\$2\" > '${payload_file}'; fi; shift; done"
    DISCORD_WEBHOOK_URL="https://discord.example.com/hook"
    run --separate-stderr notify_discord_no_work "org" 1 0 0 0 0 0 '[{"type":"Issue","id":"1","repo":"o/r","reason":"x"}]'
    [ "${status}" -eq 0 ]
    [ "$(cat "${payload_file}")" = "the tool payload" ]
    [ "$(sed -n '/^payload$/,/^---$/p' "${TEST_TMP}/cmd_args")" = "$(printf '%s\n' payload no-work \
        --title '[org] No actionable work items found. (blocked: 1)' --description '- the tool breakdown' ---)" ]
    cmp "${TEST_TMP}/stdin-no-work-breakdown" <(printf '[{"type":"Issue","id":"1","repo":"o/r","reason":"x"}]\n')
    run grep -qx 'https://discord.example.com/hook' "${TEST_TMP}/cmd_args"
    [ "${status}" -eq 1 ]
}

@test "notify_discord_no_work asks the tool for the title, handing it the owner and the counts with empty ones as 0 (#252)" {
    local payload_file="${TEST_TMP}/payload.json"
    _make_discord_text_cmd_stub
    printf 'No actionable work items found. (errors:  007 , human-driven: +2)\n' > "${TEST_TMP}/answer-no-work-title"
    printf 'the tool payload' > "${TEST_TMP}/answer-payload"
    make_stub curl "while [ \"\$#\" -gt 0 ]; do if [ \"\$1\" = -d ]; then printf '%s' \"\$2\" > '${payload_file}'; fi; shift; done"
    DISCORD_WEBHOOK_URL="https://discord.example.com/hook"
    run --separate-stderr notify_discord_no_work "" "" 0 x "" " 007 " "+2"
    [ "${status}" -eq 0 ]
    [ "$(sed -n '/^no-work-title$/,/^---$/p' "${TEST_TMP}/cmd_args")" = "$(printf '%s\n' no-work-title --owner '' \
        --blocked 0 --unchanged 0 --active-repo x --not-open 0 --errors ' 007 ' --human-driven +2 ---)" ]
    [ ! -s "${TEST_TMP}/stdin-no-work-title" ]
    [ "$(sed -n '/^payload$/,/^---$/p' "${TEST_TMP}/cmd_args")" = "$(printf '%s\n' payload no-work \
        --title 'No actionable work items found. (errors:  007 , human-driven: +2)' --description '' ---)" ]
    [ "$(cat "${payload_file}")" = "the tool payload" ]
}

@test "notify_discord_no_work warns and posts nothing when the tool gives no title, a refusal or one the shell cannot read (#252)" {
    local answer exit_status
    _make_discord_text_cmd_stub
    make_stub curl "printf 'posted\n' >> '${TEST_TMP}/posted'"
    DISCORD_WEBHOOK_URL="https://discord.example.com/hook"
    for exit_status in 1 2 3 125; do
        printf '[o] No actionable work items found.\n' > "${TEST_TMP}/answer-no-work-title"
        printf '%s' "${exit_status}" > "${TEST_TMP}/status-no-work-title"
        run --separate-stderr notify_discord_no_work o 1 0 0 0 0 0
        [ "${status}" -eq 0 ]
        [[ "${stderr}" == *"discord no-work-title failed (exit ${exit_status})"* ]]
        [[ "${stderr}" == *"Discord: failed to build the no-work title"* ]]
    done
    rm -f "${TEST_TMP}/status-no-work-title"
    for answer in '' 'No actionable work items found.' $'No actionable work items found.\n\n' \
        $'[o] No actionable work items found.\nmore\n' $'[p] No actionable work items found.\n' \
        $'No actionable work items found.\n' $'[o] No actionable work items found.(blocked: 1)\n' \
        $'[o] No actionable work items found. (bogus: 1)\n' $'[o] No actionable work items found. (blocked: x)\n' \
        $'[o] No actionable work items found. (unchanged: 1, blocked: 1)\n' \
        $'[o] No actionable work items found. (blocked: 1, blocked: 1)\n' \
        $'[o] No actionable work items found. (blocked: 1) \n' $'[o] No actionable work items found. ()\n' \
        $'[o] No actionable work items found. (blocked: 1,)\n'; do
        printf '%s' "${answer}" > "${TEST_TMP}/answer-no-work-title"
        run --separate-stderr notify_discord_no_work o 1 0 0 0 0 0
        [ "${status}" -eq 0 ]
        [[ "${stderr}" == *"discord no-work-title printed a title the shell cannot read"* ]]
        [[ "${stderr}" == *"Discord: failed to build the no-work title"* ]]
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr notify_discord_no_work o 1 0 0 0 0 0
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"discord no-work-title failed (exit 127)"* ]]
    [ ! -f "${TEST_TMP}/posted" ]
}

@test "notify_discord_no_work posts every title of the shape the tool prints (#252)" {
    local payload_file="${TEST_TMP}/payload.json" title
    printf 'the tool payload' > "${TEST_TMP}/answer-payload"
    _make_discord_text_cmd_stub
    make_stub curl "while [ \"\$#\" -gt 0 ]; do if [ \"\$1\" = -d ]; then printf '%s' \"\$2\" > '${payload_file}'; fi; shift; done"
    DISCORD_WEBHOOK_URL="https://discord.example.com/hook"
    for title in '[a b] No actionable work items found.' \
        '[a b] No actionable work items found. (blocked: 1, unchanged: 2, repo-active: 3, not-open: 4, errors: 5, human-driven: 6)' \
        $'[a b] No actionable work items found. (repo-active: \t\n+9223372036854775807\r, human-driven: -0)'; do
        printf '%s\n' "${title}" > "${TEST_TMP}/answer-no-work-title"
        rm -f "${TEST_TMP}/cmd_args" "${ORCHESTRATOR_STATE_DIR}"/.no_work_*
        run --separate-stderr notify_discord_no_work "a b" 0 0 0 0 0 0
        [ "${status}" -eq 0 ]
        [[ "${stderr}" != *"cannot read"* ]]
        [[ "${stderr}" != *"failed to build the no-work title"* ]]
        grep -qx 'payload' "${TEST_TMP}/cmd_args"
        [ -f "${payload_file}" ]
        rm -f "${payload_file}"
    done
}
