#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stand-in binary bodies are expanded when they run, not here

# The self-installed tool older than the bash checkout (#2095): check_orchestrator_cmd_capabilities (lib/self-install)
# asks the installed binary for --capabilities once a run, and orchestrator_cmd_supports sends a call to it only when
# it lists the command; any other call runs in bash, as with its area off, and the run logs one line at most. Discord
# (since slice 68 of ~70), the git reads (since slice 79 of ~100), the podman queries and session-outcome text
# heuristics (since slice 80 of ~101), the Claude result reads (since slice 81 of ~101), the per-item state counter
# and marker reads (since slice 82 of ~105), the last diagnostic, pre-check result, pull-duration baseline and
# rate-limit reads (since slice 83 of ~106), the daily digest's session-denials summary and first-day-due reads (since
# slice 84 of ~107), the Workflow project cache read (since slice 85 of ~107), the counter, rate-limit, marker,
# daily digest and project cache writes (since slice 86 of ~108) and the pre-check, last diagnostic, pull-duration,
# pre-flight and session-denials records (since slice 87 of ~108) have no bash to run instead, so the binary is asked
# for them whatever it lists. The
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
    ORCHESTRATOR_DOTNET_STATE=1
    _install_stand_in old

    run --separate-stderr check_orchestrator_cmd_capabilities

    [ "${status}" -eq 0 ]
    [ "$(_warnings | wc -l)" -eq 1 ]
    [[ "$(_warnings)" == *"Credfeto.Orchestrator.Cmd 9.9.9-main does not list its capabilities (it is older than this checkout), so git, state run in bash this run" ]]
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

@test "a podman query, text heuristic or Claude result read the self-installed binary lacks is still asked, and with no answer it fails closed (#252)" {
    local file="${TEST_TMP}/result.json"
    printf '%s' '{"type":"result","result":"Done."}' > "${file}"
    # The podman writes' switch puts podman among the areas that are on, so the binary's list is read and checked
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=1
    printf 'podman background-stall\npodman container-exists\npodman result-text\npodman result-type-check\n' \
        > "${TEST_TMP}/lacks"
    _install_stand_in
    check_orchestrator_cmd_capabilities 2> "${TEST_TMP}/check-stderr"

    run --separate-stderr claude_result_indicates_background_stall "I'll continue automatically once it completes."

    [ "${status}" -eq 2 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd podman background-stall failed (exit 2); taking its answer as unknown"* ]]
    [[ "${stderr}" != *Usage* ]]
    run --separate-stderr agent_container_exists orchestrator-org
    [ "${status}" -eq 2 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd podman container-exists failed (exit 2); taking its answer as unknown"* ]]
    run --separate-stderr claude_result_read result-text "${file}"
    [ "${status}" -eq 2 ]
    [ "${output}" = "" ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd podman result-text failed (exit 2); taking its answer as unknown"* ]]
    run --separate-stderr claude_result_is_result_type "${file}"
    [ "${status}" -eq 2 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd podman result-type-check failed (exit 2); taking its answer as unknown"* ]]
    [[ "${stderr}" != *Usage* ]]
    [ "$(grep -c '^podman background-stall --ctype ' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -cx 'podman container-exists --name orchestrator-org' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -cx "podman result-text --result ${file}" "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -cx "podman result-type-check --result ${file}" "${TEST_TMP}/calls")" -eq 1 ]
}

# One run's worth of a state write that ORCHESTRATOR_DOTNET_STATE still switches (until slice 88 of ~108) and that
# checks the binary's capabilities (orchestrator_cmd_supports state ensure-item-dir), making the directory in bash when
# it lacks it: the once-a-run check, then ensure_item_state_dir of a transcript directory for owner/repo and
# owner/other, each in a subshell with its own session directory as the callers have, printing one line per
# repository: the repository and the mode of the directory bash made, if any
_run_state_cycle() {
    local repo answers
    check_orchestrator_cmd_capabilities
    for repo in owner/repo owner/other; do
        answers=$(
            REPO_FULL=${repo}
            SESSION_BASE_DIR="${TEST_TMP}/sessions/${repo}"
            ensure_item_state_dir "${SESSION_BASE_DIR}/transcripts/PullRequest_7" > /dev/null
            if [ -d "${SESSION_BASE_DIR}/transcripts/PullRequest_7" ]; then
                printf '%s %s' "${repo}" "$(stat -c %a "${SESSION_BASE_DIR}/transcripts/PullRequest_7")"
            fi
            printf '|'
        )
        printf '%s\n' "${answers}"
    done
}

@test "a self-installed binary lacking the state writes is never asked them, and the run logs it in one line (#2095)" {
    local expected lines
    ORCHESTRATOR_DOTNET_STATE=1
    printf 'state ensure-item-dir\n' > "${TEST_TMP}/lacks"
    _install_stand_in
    expected=$(ORCHESTRATOR_DOTNET_STATE=0 _run_state_cycle)
    rm -f "${TEST_TMP}/calls"
    rm -rf "${TEST_TMP}/sessions"
    mapfile -t lines <<< "${expected}"
    [ "${#lines[@]}" -eq 2 ]
    [ "${lines[0]}" = "owner/repo 700|" ]
    [ "${lines[1]}" = "owner/other 700|" ]

    run --separate-stderr _run_state_cycle

    [ "${status}" -eq 0 ]
    [ "${output}" = "${expected}" ]
    [ "$(_warnings | wc -l)" -eq 1 ]
    [[ "$(_warnings)" == *"Credfeto.Orchestrator.Cmd 9.9.9-main is older than this checkout and lacks state ensure-item-dir, so those run in bash this run" ]]
    [[ "${stderr}" != *Usage* ]]
    [[ "${stderr}" != *expected:* ]]
    [ "$(cat "${TEST_TMP}/calls")" = "--capabilities" ]
}

@test "a self-installed binary that predates --capabilities is never asked a state write (#2095)" {
    local expected
    ORCHESTRATOR_DOTNET_STATE=1
    _install_stand_in old
    expected=$(ORCHESTRATOR_DOTNET_STATE=0 _run_state_cycle)
    rm -f "${TEST_TMP}/calls"
    rm -rf "${TEST_TMP}/sessions"

    run --separate-stderr _run_state_cycle

    [ "${status}" -eq 0 ]
    [ "${output}" = "${expected}" ]
    [ "$(_warnings | wc -l)" -eq 1 ]
    [[ "$(_warnings)" == *"Credfeto.Orchestrator.Cmd 9.9.9-main does not list its capabilities (it is older than this checkout), so state run in bash this run" ]]
    [[ "${stderr}" != *Usage* ]]
    [ "$(cat "${TEST_TMP}/calls")" = "--capabilities" ]
}

@test "a self-installed binary that lists the state writes is asked them, and nothing is logged (#2095)" {
    ORCHESTRATOR_DOTNET_STATE=1
    _install_stand_in

    run --separate-stderr _run_state_cycle

    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    # The tool made both (the stand-in makes nothing), so bash made no directory
    [ "${output}" = "|
|" ]
    [ "$(grep -c "^state ensure-item-dir " "${TEST_TMP}/calls")" -eq 2 ]
}

@test "an ORCHESTRATOR_CMD the environment set is never probed and is asked as before (#2095)" {
    ORCHESTRATOR_DOTNET_STATE=1
    printf 'state ensure-item-dir\n' > "${TEST_TMP}/lacks"
    _install_stand_in
    ORCHESTRATOR_CMD_FROM_ENVIRONMENT=1

    run --separate-stderr _run_state_cycle

    [ "${status}" -eq 0 ]
    [ "$(grep -c -- '--capabilities' "${TEST_TMP}/calls")" -eq 0 ]
    [ "$(grep -c '^state ensure-item-dir ' "${TEST_TMP}/calls")" -eq 2 ]
}

@test "with every ORCHESTRATOR_DOTNET area off the installed binary is still asked for its capabilities, logging nothing (#252)" {
    _install_stand_in

    run --separate-stderr _run_state_cycle

    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    [ "$(cat "${TEST_TMP}/calls")" = "--capabilities" ]
}

@test "with every ORCHESTRATOR_DOTNET area off a binary that predates --capabilities logs nothing, and gets no option line (#252)" {
    _install_stand_in old

    run --separate-stderr check_orchestrator_cmd_capabilities

    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    check_orchestrator_cmd_capabilities 2> /dev/null
    [ "${ORCHESTRATOR_CMD_CHECKED}" = 1 ]
    [[ "${ORCHESTRATOR_CMD_UNLISTED_OPTIONS}" == *$'\n'"state rate-limit --ctype"$'\n'* ]]
}

@test "the option lines a binary lacks are never named in the missing-commands line (#252)" {
    ORCHESTRATOR_DOTNET_STATE=1
    grep -e ' --' "${CAPABILITIES_FILE}" > "${TEST_TMP}/lacks"
    _install_stand_in

    run --separate-stderr check_orchestrator_cmd_capabilities

    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
}

@test "orchestrator_cmd_listed_options drops only the option pairs the checked binary does not list (#252)" {
    local orchestrator_cmd_args
    ORCHESTRATOR_CMD_UNLISTED_OPTIONS=$'state rate-limit --ctype\nstate rate-limit --collate\n'
    orchestrator_cmd_listed_options state rate-limit --state-dir --ctype --ctype C --owner o --collate ''
    [ "${orchestrator_cmd_args[*]}" = "--state-dir --ctype --owner o" ]
    orchestrator_cmd_listed_options state precheck-result --ctype C
    [ "${orchestrator_cmd_args[*]}" = "--ctype C" ]
    ORCHESTRATOR_CMD_UNLISTED_OPTIONS=""
    orchestrator_cmd_listed_options state rate-limit --ctype C --collate ''
    [ "${#orchestrator_cmd_args[@]}" -eq 4 ]
}

@test "a project cache read the self-installed binary lacks is still asked, and with no answer it is unknown, reading nothing in bash (#252)" {
    local status=0
    ORCHESTRATOR_DOTNET_STATE=1
    OWNER=owner
    REPO_FULL=owner/repo
    mkdir -p "${SESSION_BASE_DIR}"
    # A cache file the bash before slice 85 would have answered a hit from
    jq -n --argjson now "$(date +%s)" '{repo: "owner/repo", project_id: "PVT_bash", status_field_id: "PVTSSF_bash",
        option_ids: {"Planning": "opt_bash"}, cache_version: "2", cached_at: $now}' > "$(project_cache_file_path)"
    printf 'state project-cache\n' > "${TEST_TMP}/lacks"
    _install_stand_in
    check_orchestrator_cmd_capabilities 2> "${TEST_TMP}/check-stderr"
    _WF_PROJECT_ID=""
    PROJECT_CACHE_TTL=3600
    # shellcheck disable=SC2329  # load_project_cache calls it
    date() { printf '1700000100\n'; }

    load_project_cache 2> "${TEST_TMP}/stderr" || status=$?

    [ "${status}" -eq 2 ]
    [ -z "${_WF_PROJECT_ID}" ]
    grep -q 'Credfeto.Orchestrator.Cmd state project-cache failed (exit 2); taking its answer as unknown' "${TEST_TMP}/stderr"
    [ "$(cat "${TEST_TMP}/calls")" = "--capabilities"$'\n'"state project-cache --session-dir ${SESSION_BASE_DIR} --repo owner/repo --cache-version 2 --ttl 3600 --now 1700000100" ]
}

@test "a counter, marker, digest, project cache or record write the self-installed binary lacks is still asked, and with no answer it is taken as not made, nothing written in bash (#252)" {
    ORCHESTRATOR_DOTNET_STATE=1
    OWNER=owner
    REPO_FULL=owner/repo
    printf 'state save-project-cache\nstate mark\nstate save-digest-marker\nstate save-infra-failures\nstate save-precheck-result\n' \
        > "${TEST_TMP}/lacks"
    _install_stand_in
    check_orchestrator_cmd_capabilities 2> "${TEST_TMP}/check-stderr"
    _WF_PROJECT_ID=PVT_repo
    _WF_STATUS_FIELD_ID=PVTSSF
    _WF_OPTION_IDS=(["Planning"]=opt1)

    run --separate-stderr save_project_cache
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd state save-project-cache failed (exit 2); taking the state change as not made"* ]]
    run --separate-stderr mark_background_stall PullRequest 7
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd state mark failed (exit 2); taking the state change as not made"* ]]
    run --separate-stderr save_daily_digest_marker owner 2026-11-29
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd state save-digest-marker failed (exit 2); taking the state change as not made"* ]]
    run --separate-stderr save_infra_failure_count PullRequest 7 1
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"Failed to write infra-failure guard file: ${SESSION_BASE_DIR}/PullRequest_7.infra-failures"* ]]
    [[ "${stderr}" != *"in bash instead"* ]]
    run --separate-stderr save_precheck_result PullRequest_7 abc pass
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd state save-precheck-result failed (exit 2); taking the state change as not made"* ]]
    [[ "${stderr}" == *"Failed to cache the pre-check result for PullRequest_7 at abc"* ]]
    [ ! -e "${SESSION_BASE_DIR}/PullRequest_7.precheck" ]
    [ "$(grep -c '^state save-precheck-result --session-dir ' "${TEST_TMP}/calls")" -eq 1 ]
    [ ! -e "$(project_cache_file_path)" ]
    [ ! -e "${SESSION_BASE_DIR}/PullRequest_7.background-stall" ]
    [ ! -e "${SESSION_BASE_DIR}/PullRequest_7.infra-failures" ]
    [ ! -e "${ORCHESTRATOR_STATE_DIR}/owner/last-digest-sent" ]
    [ "$(grep -c '^state save-project-cache --session-dir ' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^state mark --session-dir ' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^state save-digest-marker --state-dir ' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^state save-infra-failures --session-dir ' "${TEST_TMP}/calls")" -eq 1 ]
}
