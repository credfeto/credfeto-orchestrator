#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stand-in binary bodies are expanded when they run, not here

# The self-installed tool older than the bash checkout (#2095): check_orchestrator_cmd_capabilities (lib/self-install)
# asks the installed binary for --capabilities once a run, and orchestrator_cmd_supports sends a call to it only when
# it lists the command; any other call runs in bash, as with its area off, and the run logs one line at most. Discord
# (since slice 68 of ~70), the git reads (since slice 79 of ~100) and the podman queries and session-outcome text
# heuristics (since slice 80 of ~101) have no bash to run instead, so the binary is asked for them whatever it lists. The
# stand-in binaries here print a full usage text to stderr for any command they lack, as the real tool does, so a
# test sees it if one is ever asked.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

CAPABILITIES_FILE="${BATS_TEST_DIRNAME}/../src/Credfeto.Orchestrator.Install/capabilities.txt"

# Installs a stand-in binary as the self-installed current version and points ORCHESTRATOR_CMD at it, as lib/globals
# does. The stand-in logs each call's arguments as one line to ${TEST_TMP}/calls. With "old" it predates
# --capabilities and answers it with a usage error; otherwise it lists this checkout's commands except those in
# ${TEST_TMP}/lacks, one a line. Any command it lists prints ${TEST_TMP}/answer; any other gets the usage error.
_install_stand_in() {
    local kind="${1:-listed}" dir="${STUB_BIN}/install"
    mkdir -p "${dir}/9.9.9-main"
    touch "${TEST_TMP}/lacks"
    grep -vxF -f "${TEST_TMP}/lacks" "${CAPABILITIES_FILE}" > "${TEST_TMP}/listed" || true
    {
        printf '#!/usr/bin/env bash\n'
        printf 'printf "%%s\\n" "$*" >> "%s/calls"\n' "${TEST_TMP}"
        printf 'usage() { printf "credfeto-orchestrator: expected: %%s\\nUsage: credfeto-orchestrator <command>\\n  every command\\n" "$*" >&2; exit 2; }\n'
        if [ "${kind}" = old ]; then
            printf '[ "$1" != --capabilities ] || usage "$@"\n'
        else
            printf '[ "$1" != --capabilities ] || { cat "%s/listed"; exit 0; }\n' "${TEST_TMP}"
        fi
        printf 'if [ "$1 $2" = "discord payload" ]; then command="$1 $2 $3"; else command="$1 $2"; fi\n'
        printf 'grep -qxF -- "${command}" "%s/listed" || usage "$@"\n' "${TEST_TMP}"
        printf 'cat "%s/answer"\n' "${TEST_TMP}"
    } > "${dir}/9.9.9-main/Credfeto.Orchestrator.Cmd"
    chmod +x "${dir}/9.9.9-main/Credfeto.Orchestrator.Cmd"
    ln -sfn 9.9.9-main "${dir}/current"
    printf '{"from":"tool"}' > "${TEST_TMP}/answer"
    ORCHESTRATOR_CMD_INSTALL_DIR="${dir}"
    ORCHESTRATOR_CMD_FROM_ENVIRONMENT=0
    ORCHESTRATOR_CMD="${dir}/current/Credfeto.Orchestrator.Cmd"
}

# The lines warn printed to stderr
_warnings() {
    printf '%s\n' "${stderr}" | grep '^! ' || true
}

@test "a self-installed binary lacking a payload kind is still asked for it, and the notifier sends nothing (#2095)" {
    local payload status=0
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    printf 'discord payload work-item\n' > "${TEST_TMP}/lacks"
    _install_stand_in
    check_orchestrator_cmd_capabilities 2> "${TEST_TMP}/check-stderr"

    payload=$(build_discord_work_item_payload 3066993 Title https://example.invalid/1 owner/repo Issue "In Progress" "" \
        Medium 1 2 2> "${TEST_TMP}/stderr") || status=$?

    [ "${status}" -eq 1 ]
    [ -z "${payload}" ]
    [ ! -s "${TEST_TMP}/check-stderr" ]
    grep -q 'discord payload work-item failed (exit 2)' "${TEST_TMP}/stderr"
    [ "$(cat "${TEST_TMP}/calls")" = "--capabilities"$'\n'"discord payload work-item --color 3066993 --title Title --url https://example.invalid/1 --repository owner/repo --type Issue --status In Progress --substatus  --priority Medium --progress 1 --overall 2" ]
}

@test "a self-installed binary that predates --capabilities is asked for nothing else, and the run names every area on (#2095)" {
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    ORCHESTRATOR_DOTNET_PODMAN=1
    _install_stand_in old

    run --separate-stderr check_orchestrator_cmd_capabilities

    [ "${status}" -eq 0 ]
    [ "$(_warnings | wc -l)" -eq 1 ]
    [[ "$(_warnings)" == *"Credfeto.Orchestrator.Cmd 9.9.9-main does not list its capabilities (it is older than this checkout), so git, podman run in bash this run" ]]
    [[ "${stderr}" != *Usage* ]]
    [ "$(cat "${TEST_TMP}/calls")" = "--capabilities" ]
}

@test "the missing-commands line names only the commands of areas that are on, never discord (#2095)" {
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    printf 'discord payload work-item\ngit fetch-prune\nstate marker\n' > "${TEST_TMP}/lacks"
    _install_stand_in

    run --separate-stderr check_orchestrator_cmd_capabilities

    [ "${status}" -eq 0 ]
    [ "$(_warnings | wc -l)" -eq 1 ]
    [[ "$(_warnings)" == *"lacks git fetch-prune, so those run in bash this run" ]]
}

@test "a git query the self-installed binary lacks is still asked, and with no answer it fails closed, running no git (#252)" {
    local repo="${TEST_TMP}/repo"
    git init -q -b main "${repo}"
    git -C "${repo}" -c user.name=t -c user.email=t@example.invalid commit -q --allow-empty -m one
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    REPO_WORK_DIR="${repo}"
    printf 'git head-sha\n' > "${TEST_TMP}/lacks"
    _install_stand_in
    check_orchestrator_cmd_capabilities 2> "${TEST_TMP}/check-stderr"

    run --separate-stderr checkout_head_sha

    [ "${status}" -eq 1 ]
    [ "${output}" = "" ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd git head-sha gave no answer (exit 2)"* ]]
    [[ "${stderr}" != *Usage* ]]
    [ "$(cat "${TEST_TMP}/calls")" = "--capabilities"$'\n'"git head-sha --repo ${repo}" ]
}

@test "a plan-approval predicate the self-installed binary lacks is answered by jq, not reported as a tool failure (#2095)" {
    ORCHESTRATOR_DOTNET_PREDICATES=1
    printf 'predicate issue-has-plan-comment\n' > "${TEST_TMP}/lacks"
    _install_stand_in
    check_orchestrator_cmd_capabilities 2> "${TEST_TMP}/check-stderr"

    run --separate-stderr issue_json_has_plan_comment '{"comments":[{"body":"## Implementation Plan"}]}'

    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    run --separate-stderr issue_json_has_plan_comment '{"comments":[{"body":"hello"}]}'
    [ "${status}" -eq 1 ]
    [ "$(cat "${TEST_TMP}/calls")" = "--capabilities" ]
}

@test "orchestrator_cmd_supports lets every command through until a binary was checked (#2095)" {
    ORCHESTRATOR_CMD_CHECKED=0
    ORCHESTRATOR_CMD_CAPABILITIES=""

    run orchestrator_cmd_supports podman no-such-query

    [ "${status}" -eq 0 ]
}

@test "main checks the binary's capabilities right after the self-install, before any tool call (#2095)" {
    declare -f main | grep -A1 '^ *self_install_orchestrator_cmd;$' | grep -q '^ *check_orchestrator_cmd_capabilities;$'
}

@test "every command lib/ checks with orchestrator_cmd_supports by name is in the committed capability list (#2095)" {
    local line count=0
    [ "$(head -n 1 "${CAPABILITIES_FILE}")" = "credfeto-orchestrator capabilities 1" ]
    while IFS= read -r line; do
        if ! grep -qxF -- "${line}" "${CAPABILITIES_FILE}"; then
            printf 'not in the capability list: %s\n' "${line}" >&2
            return 1
        fi
        count=$((count + 1))
    done < <(grep -ohE 'orchestrator_cmd_supports [a-z]+ [a-z-]+( [a-z-]+)?(;| \|\|)' "${REPO_ROOT}"/lib/* \
        | sed -E 's/^orchestrator_cmd_supports //; s/(;| \|\|)$//' | sort -u)
    [ "${count}" -ge 3 ]
}

@test "a podman query or text heuristic the self-installed binary lacks is still asked, and with no answer it fails closed (#252)" {
    ORCHESTRATOR_DOTNET_PODMAN=1
    printf 'podman background-stall\npodman container-exists\n' > "${TEST_TMP}/lacks"
    _install_stand_in
    check_orchestrator_cmd_capabilities 2> "${TEST_TMP}/check-stderr"

    run --separate-stderr claude_result_indicates_background_stall "I'll continue automatically once it completes."

    [ "${status}" -eq 2 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd podman background-stall failed (exit 2); taking its answer as unknown"* ]]
    [[ "${stderr}" != *Usage* ]]
    run --separate-stderr agent_container_exists orchestrator-org
    [ "${status}" -eq 2 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd podman container-exists failed (exit 2); taking its answer as unknown"* ]]
    [ "$(grep -c '^podman background-stall --ctype ' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -cx 'podman container-exists --name orchestrator-org' "${TEST_TMP}/calls")" -eq 1 ]
}

# Writes the Claude JSON results the result reads are run over: a finished session with one Bash denial, and an error
_write_result_files() {
    printf '%s' '{"type":"result","result":"Done.","terminal_reason":"completed","permission_denials":[{"tool_name":"Bash","tool_input":{"command":"git push"}}]}' \
        > "${TEST_TMP}/result-1.json"
    printf '%s' '{"type":"result","is_error":true,"result":"Failed."}' > "${TEST_TMP}/result-2.json"
}

# Prints 1 when the command in its arguments succeeds, 0 when it fails
_answer() {
    if "$@"; then printf '1'; else printf '0'; fi
}

# One run's worth of the Claude result reads (lib/podman), which ORCHESTRATOR_DOTNET_PODMAN still switches: the
# once-a-run check, then each read of each result file, each in a subshell as the callers do, printing one line of
# answers per file
_run_result_cycle() {
    local file answers
    check_orchestrator_cmd_capabilities
    for file in "${TEST_TMP}/result-1.json" "${TEST_TMP}/result-2.json"; do
        answers=$(
            printf '%s|' "$(claude_result_read result-text "${file}")"
            printf '%s|' "$(claude_result_read result-terminal-reason "${file}")"
            _answer claude_result_is_result_type "${file}"
            printf '|%s|' "$(claude_result_permission_denials_summary "${file}")"
            printf '%s' "$(claude_result_denied_command_names "${file}")"
        )
        printf '%s\n' "${answers}"
    done
}

@test "a self-installed binary lacking the Claude result reads is never asked them, and the run logs it in one line (#2095)" {
    local expected lines
    ORCHESTRATOR_DOTNET_PODMAN=1
    _write_result_files
    printf 'podman %s\n' denials-summary denied-command-names result-terminal-reason result-text result-type-check \
        > "${TEST_TMP}/lacks"
    _install_stand_in
    expected=$(ORCHESTRATOR_DOTNET_PODMAN=0 _run_result_cycle)
    mapfile -t lines <<< "${expected}"
    [ "${#lines[@]}" -eq 2 ]
    [ "${lines[0]}" = "Done.|completed|1|- Bash: git push|git" ]
    [ "${lines[1]}" = "Failed.||1||" ]

    run --separate-stderr _run_result_cycle

    [ "${status}" -eq 0 ]
    [ "${output}" = "${expected}" ]
    [ "$(_warnings | wc -l)" -eq 1 ]
    [[ "$(_warnings)" == *"Credfeto.Orchestrator.Cmd 9.9.9-main is older than this checkout and lacks podman denials-summary, podman denied-command-names, podman result-terminal-reason, podman result-text, podman result-type-check, so those run in bash this run" ]]
    [[ "${stderr}" != *Usage* ]]
    [[ "${stderr}" != *expected:* ]]
    [ "$(cat "${TEST_TMP}/calls")" = "--capabilities" ]
}

@test "a self-installed binary that predates --capabilities is never asked a Claude result read (#2095)" {
    local expected
    ORCHESTRATOR_DOTNET_PODMAN=1
    _write_result_files
    _install_stand_in old
    expected=$(ORCHESTRATOR_DOTNET_PODMAN=0 _run_result_cycle)

    run --separate-stderr _run_result_cycle

    [ "${status}" -eq 0 ]
    [ "${output}" = "${expected}" ]
    [ "$(_warnings | wc -l)" -eq 1 ]
    [[ "$(_warnings)" == *"Credfeto.Orchestrator.Cmd 9.9.9-main does not list its capabilities (it is older than this checkout), so podman run in bash this run" ]]
    [[ "${stderr}" != *Usage* ]]
    [ "$(cat "${TEST_TMP}/calls")" = "--capabilities" ]
}

@test "a self-installed binary that lists the Claude result reads is asked them, and nothing is logged (#2095)" {
    local query
    ORCHESTRATOR_DOTNET_PODMAN=1
    _write_result_files
    _install_stand_in

    run --separate-stderr _run_result_cycle

    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    for query in result-text result-terminal-reason result-type-check denials-summary denied-command-names; do
        [ "$(grep -c "^podman ${query} " "${TEST_TMP}/calls")" -eq 2 ]
    done
}

@test "an ORCHESTRATOR_CMD the environment set is never probed and is asked as before (#2095)" {
    ORCHESTRATOR_DOTNET_PODMAN=1
    _write_result_files
    printf 'podman result-text\n' > "${TEST_TMP}/lacks"
    _install_stand_in
    ORCHESTRATOR_CMD_FROM_ENVIRONMENT=1

    run --separate-stderr _run_result_cycle

    [ "${status}" -eq 0 ]
    [ "$(grep -c -- '--capabilities' "${TEST_TMP}/calls")" -eq 0 ]
    [ "$(grep -c '^podman result-text ' "${TEST_TMP}/calls")" -eq 2 ]
}

@test "with every ORCHESTRATOR_DOTNET area off the installed binary is never run (#2095)" {
    _write_result_files
    _install_stand_in

    run --separate-stderr _run_result_cycle

    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    [ ! -e "${TEST_TMP}/calls" ]
    [ "${ORCHESTRATOR_CMD_CHECKED}" = 0 ]
}
