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
# daily digest and project cache writes (since slice 86 of ~108), the pre-check, last diagnostic, pull-duration,
# pre-flight and session-denials records (since slice 87 of ~108), the per-item state directories (since slice 88
# of ~108, which deleted the state area's switch), the image pull and the secret's creation (since slice 89 of
# ~109) and the git writes other than the push, the clean and the pre-check's restore (since slice 90 of ~109) have no
# bash to run instead, so the binary is asked for them whatever it lists. The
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
    ORCHESTRATOR_DOTNET_PREDICATES=1
    _install_stand_in old

    run --separate-stderr check_orchestrator_cmd_capabilities

    [ "${status}" -eq 0 ]
    [ "$(_warnings | wc -l)" -eq 1 ]
    [[ "$(_warnings)" == *"Credfeto.Orchestrator.Cmd 9.9.9-main does not list its capabilities (it is older than this checkout), so predicate run in bash this run" ]]
    [[ "${stderr}" != *Usage* ]]
    [ "$(cat "${TEST_TMP}/calls")" = "--capabilities" ]
}

@test "the missing-commands line names only the commands of areas that are on, never discord (#2095)" {
    ORCHESTRATOR_DOTNET_PREDICATES=1
    printf 'discord payload work-item\ngit push-with-lease\npodman remove-container\npredicate issue-has-plan-comment\nstate marker\n' > "${TEST_TMP}/lacks"
    _install_stand_in

    run --separate-stderr check_orchestrator_cmd_capabilities

    [ "${status}" -eq 0 ]
    [ "$(_warnings | wc -l)" -eq 1 ]
    [[ "$(_warnings)" == *"lacks predicate issue-has-plan-comment, so those run in bash this run" ]]
}

@test "a git query the self-installed binary lacks is still asked, and with no answer it fails closed, running no git (#252)" {
    local repo="${TEST_TMP}/repo"
    git init -q -b main "${repo}"
    git -C "${repo}" -c user.name=t -c user.email=t@example.invalid commit -q --allow-empty -m one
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
    [ "${count}" -ge 2 ]
}

@test "a podman query, text heuristic or Claude result read the self-installed binary lacks is still asked, and with no answer it fails closed (#252)" {
    local file="${TEST_TMP}/result.json"
    printf '%s' '{"type":"result","result":"Done."}' > "${file}"
    # The plan-approval predicates' switch puts an area on, so the binary's list is read and checked
    ORCHESTRATOR_DOTNET_PREDICATES=1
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

# One run's worth of a plan-approval predicate, which ORCHESTRATOR_DOTNET_PREDICATES still switches and which checks the
# binary's capabilities (orchestrator_cmd_supports predicate issue-has-plan-comment), answering with jq when it lacks
# it: the once-a-run check, then issue_json_has_plan_comment of an Issue with a plan and of one without, each in a
# subshell, printing one line per Issue: its name and the predicate's status. jq answers 0 then 1; the stand-in binary
# exits 0 for any command it lists, so a tool answer shows as 0 for both.
_run_predicate_cycle() {
    local name json status
    check_orchestrator_cmd_capabilities
    for name in planned unplanned; do
        json='{"comments":[{"body":"hello"}]}'
        [ "${name}" = unplanned ] || json='{"comments":[{"body":"## Implementation Plan"}]}'
        status=0
        (issue_json_has_plan_comment "${json}") || status=$?
        printf '%s %s\n' "${name}" "${status}"
    done
}

@test "a self-installed binary lacking a switched predicate is never asked it, and the run logs it in one line (#2095)" {
    local expected
    ORCHESTRATOR_DOTNET_PREDICATES=1
    printf 'predicate issue-has-plan-comment\n' > "${TEST_TMP}/lacks"
    _install_stand_in
    expected=$(ORCHESTRATOR_DOTNET_PREDICATES=0 _run_predicate_cycle)
    [ "${expected}" = $'planned 0\nunplanned 1' ]
    rm -f "${TEST_TMP}/calls"

    run --separate-stderr _run_predicate_cycle

    [ "${status}" -eq 0 ]
    [ "${output}" = "${expected}" ]
    [ "$(_warnings | wc -l)" -eq 1 ]
    [[ "$(_warnings)" == *"Credfeto.Orchestrator.Cmd 9.9.9-main is older than this checkout and lacks predicate issue-has-plan-comment, so those run in bash this run" ]]
    [[ "${stderr}" != *Usage* ]]
    [[ "${stderr}" != *expected:* ]]
    [ "$(cat "${TEST_TMP}/calls")" = "--capabilities" ]
}

@test "a self-installed binary that predates --capabilities is never asked a switched predicate (#2095)" {
    local expected
    ORCHESTRATOR_DOTNET_PREDICATES=1
    _install_stand_in old
    expected=$(ORCHESTRATOR_DOTNET_PREDICATES=0 _run_predicate_cycle)
    rm -f "${TEST_TMP}/calls"

    run --separate-stderr _run_predicate_cycle

    [ "${status}" -eq 0 ]
    [ "${output}" = "${expected}" ]
    [ "$(_warnings | wc -l)" -eq 1 ]
    [[ "$(_warnings)" == *"Credfeto.Orchestrator.Cmd 9.9.9-main does not list its capabilities (it is older than this checkout), so predicate run in bash this run" ]]
    [[ "${stderr}" != *Usage* ]]
    [ "$(cat "${TEST_TMP}/calls")" = "--capabilities" ]
}

@test "a self-installed binary that lists the switched predicates is asked them, and nothing is logged (#2095)" {
    ORCHESTRATOR_DOTNET_PREDICATES=1
    _install_stand_in

    run --separate-stderr _run_predicate_cycle

    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    # The tool answered both (the stand-in says yes to anything), so jq answered neither
    [ "${output}" = $'planned 0\nunplanned 0' ]
    [ "$(grep -c "^predicate issue-has-plan-comment" "${TEST_TMP}/calls")" -eq 2 ]
}

@test "an ORCHESTRATOR_CMD the environment set is never probed and is asked as before (#2095)" {
    ORCHESTRATOR_DOTNET_PREDICATES=1
    printf 'predicate issue-has-plan-comment\n' > "${TEST_TMP}/lacks"
    _install_stand_in
    ORCHESTRATOR_CMD_FROM_ENVIRONMENT=1

    run --separate-stderr _run_predicate_cycle

    [ "${status}" -eq 0 ]
    [ "$(grep -c -- '--capabilities' "${TEST_TMP}/calls")" -eq 0 ]
    [ "$(grep -c '^predicate issue-has-plan-comment' "${TEST_TMP}/calls")" -eq 2 ]
}

@test "with every ORCHESTRATOR_DOTNET area off the installed binary is still asked for its capabilities, logging nothing (#252)" {
    _install_stand_in

    run --separate-stderr _run_predicate_cycle

    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    [ "${output}" = $'planned 0\nunplanned 1' ]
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
    # The plan-approval predicates' switch puts an area on, so a missing command would be named
    ORCHESTRATOR_DOTNET_PREDICATES=1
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

@test "the per-item state directories are asked of a self-installed binary that lacks them, never named in its lacks line, and with no answer fail closed (#252)" {
    local switch="ORCHESTRATOR_DOTNET_""STATE"
    # The deleted switch, set in the environment, turns no area on; the plan-approval predicates' switch puts an area
    # on, so the binary's list is read and checked
    export "${switch}=1"
    ORCHESTRATOR_DOTNET_PREDICATES=1
    SESSION_BASE_DIR="${TEST_TMP}/item-state/owner/repo"
    printf 'state ensure-item-dir\nstate link-pivot-dir\npredicate issue-has-plan-comment\n' > "${TEST_TMP}/lacks"
    _install_stand_in

    run --separate-stderr check_orchestrator_cmd_capabilities

    [ "$(_warnings | wc -l)" -eq 1 ]
    [[ "$(_warnings)" == *"lacks predicate issue-has-plan-comment, so those run in bash this run" ]]
    check_orchestrator_cmd_capabilities 2> /dev/null
    run --separate-stderr ensure_item_state_dir "${SESSION_BASE_DIR}/transcripts/PullRequest_7"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd state ensure-item-dir failed (exit 2); taking the state change as not made"* ]]
    run --separate-stderr ensure_item_state_dir "${SESSION_BASE_DIR}/codegraph/PullRequest_7" quiet
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd state ensure-item-dir failed (exit 2); taking the state change as not made"* ]]
    [[ "${stderr}" != *Usage* ]]
    run --separate-stderr link_pivot_pr_transcripts 5 7
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd state link-pivot-dir failed (exit 2), so PR #7 transcripts may not be linked to Issue #5 and may be kept in a directory of their own"* ]]
    [ ! -e "${TEST_TMP}/item-state" ]
    [ "$(grep -c '^state ensure-item-dir --dir ' "${TEST_TMP}/calls")" -eq 2 ]
    [ "$(grep -c '^state link-pivot-dir --issue-dir ' "${TEST_TMP}/calls")" -eq 1 ]
}

@test "the podman writes are asked of a self-installed binary that lacks them, never named in its lacks line, and with no answer fail (#252)" {
    ORCHESTRATOR_DOTNET_PREDICATES=1
    make_stub podman 'printf "%s\n" "$*" >> "${TEST_TMP}/podman_args"'
    printf '%s\n' 'podman pull-image' 'podman create-secret' 'podman remove-container' 'podman prune-images' \
        'podman remove-secrets' 'podman run-container' 'predicate issue-has-plan-comment' > "${TEST_TMP}/lacks"
    _install_stand_in

    run --separate-stderr check_orchestrator_cmd_capabilities

    [ "$(_warnings | wc -l)" -eq 1 ]
    [[ "$(_warnings)" == *"lacks predicate issue-has-plan-comment, so those run in bash this run" ]]
    check_orchestrator_cmd_capabilities 2> /dev/null
    run --separate-stderr pull_image img:latest
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd podman pull-image failed (exit 2); the pull not done"* ]]
    printf 'not-a-real-secret' > "${TEST_TMP}/secret"
    run --separate-stderr create_secret claude-oauth-org < "${TEST_TMP}/secret"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd podman create-secret failed (exit 2); the secret's creation not done"* ]]
    [ ! -e "${TEST_TMP}/podman_args" ]
    [ "$(grep -cx 'podman pull-image --image img:latest' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -cx 'podman create-secret --name claude-oauth-org' "${TEST_TMP}/calls")" -eq 1 ]
    run --separate-stderr remove_container orchestrator-org quiet
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd podman remove-container failed (exit 2); the removal not done"* ]]
    run --separate-stderr cleanup_dangling_images
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd podman prune-images failed (exit 2); the prune not done"* ]]
    run --separate-stderr remove_podman_secrets claude-oauth-org
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd podman remove-secrets failed (exit 2); the secrets' removal not done"* ]]
    PODMAN_RUN_ARGS=(run --rm)
    run --separate-stderr run_container_with_timeout 60 "${TEST_TMP}/out" "${TEST_TMP}/err" img:latest --version
    [ "${status}" -eq 125 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd podman run-container failed (exit 2); the run not done"* ]]
    [[ "${stderr}" != *Usage* ]]
    [ ! -e "${TEST_TMP}/podman_args" ]
    [ "$(grep -cx 'podman remove-container --name orchestrator-org --hide-output' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -cx 'podman prune-images' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -cx 'podman remove-secrets --name claude-oauth-org' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^podman run-container --timeout 60 ' "${TEST_TMP}/calls")" -eq 1 ]
}

@test "the git writes with no bash version are asked of a self-installed binary that lacks them, never named in its lacks line, and with no answer fail, running no git (#252)" {
    local repo="${TEST_TMP}/repo" command
    git init -q -b main "${repo}"
    git -C "${repo}" -c user.name=t -c user.email=t@example.invalid commit -q --allow-empty -m one
    ORCHESTRATOR_DOTNET_PREDICATES=1
    REPO_WORK_DIR="${repo}"
    OWNER=org
    REPO=repo
    for command in reset-origin-remote fetch-prune checkout-branch rebase-onto checkout-tracking-branch stash-push \
        stash-drop clone pull-ff-only checkout-detached push-with-lease clean-ignored restore-checkout; do
        printf 'git %s\n' "${command}" >> "${TEST_TMP}/lacks"
    done
    printf 'predicate issue-has-plan-comment\n' >> "${TEST_TMP}/lacks"
    _install_stand_in

    run --separate-stderr check_orchestrator_cmd_capabilities

    [ "$(_warnings | wc -l)" -eq 1 ]
    [[ "$(_warnings)" == *"lacks predicate issue-has-plan-comment, so those run in bash this run" ]]
    check_orchestrator_cmd_capabilities 2> /dev/null
    make_stub git 'printf "%s\n" "$*" >> "${TEST_TMP}/git_args"'
    run --separate-stderr reset_origin_remote
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd git reset-origin-remote failed (exit 2); the origin remote's reset not done"* ]]
    run --separate-stderr fetch_origin_prune
    [ "${status}" -eq 1 ]
    run --separate-stderr checkout_branch main
    [ "${status}" -eq 1 ]
    run --separate-stderr rebase_onto_origin_main abort
    [ "${status}" -eq 1 ]
    run --separate-stderr checkout_tracking_branch main
    [ "${status}" -eq 1 ]
    run --separate-stderr stash_push_checkout message
    [ "${status}" -eq 1 ]
    run --separate-stderr drop_stash 'stash@{0}'
    [ "${status}" -eq 1 ]
    run --separate-stderr clone_repository git@github.com:org/repo.git "${TEST_TMP}/clone"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd git clone failed (exit 2); the clone not done"* ]]
    run --separate-stderr pull_fast_forward "${repo}"
    [ "${status}" -eq 1 ]
    run --separate-stderr checkout_detached HEAD
    [ "${status}" -eq 1 ]
    run --separate-stderr push_with_lease
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd git push-with-lease failed (exit 2); the push not done"* ]]
    run --separate-stderr clean_ignored_files
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd git clean-ignored failed (exit 2); the clean not done"* ]]
    run --separate-stderr restore_checkout main
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"Credfeto.Orchestrator.Cmd git restore-checkout failed (exit 2); the restore not done"* ]]
    [ ! -e "${TEST_TMP}/git_args" ]
    [ ! -e "${TEST_TMP}/clone" ]
    for command in reset-origin-remote fetch-prune checkout-branch rebase-onto checkout-tracking-branch stash-push \
        stash-drop clone pull-ff-only checkout-detached push-with-lease clean-ignored restore-checkout; do
        grep -q "^git ${command} " "${TEST_TMP}/calls"
    done
}

@test "a project cache read the self-installed binary lacks is still asked, and with no answer it is unknown, reading nothing in bash (#252)" {
    local status=0
    # The plan-approval predicates' switch puts an area on, so the binary's list is read and checked
    ORCHESTRATOR_DOTNET_PREDICATES=1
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
    # The plan-approval predicates' switch puts an area on, so the binary's list is read and checked
    ORCHESTRATOR_DOTNET_PREDICATES=1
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
