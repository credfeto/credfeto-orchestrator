#!/usr/bin/env bats
# shellcheck disable=SC2329  # date is replaced for the functions under test, which call it
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# ORCHESTRATOR_DOTNET_STATE (#252) and the Workflow project cache: when on, load_project_cache asks ORCHESTRATOR_CMD
# state project-cache and save_project_cache has ORCHESTRATOR_CMD state save-project-cache write the file, each
# running its bash version, with a warning, when the tool does not answer or write.
# test/oneshot-project-cache-parity.bats checks what both sides return, set and write.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# A stand-in for the tool: appends its arguments to ${TEST_TMP}/cmd_args (one a line, then ---), saves its stdin to
# ${TEST_TMP}/stdin, writes "tool stderr" to stderr only when it fails, prints ${TEST_TMP}/answer and exits with
# ${TEST_TMP}/status (0 when absent). It writes no file.
make_project_cache_cmd_stub() {
    make_stub_multiline fake-orchestrator \
        '{ printf "%s\n" "$@"; printf -- "---\n"; } >> "${TEST_TMP}/cmd_args"' \
        'cat > "${TEST_TMP}/stdin"' \
        'if [ -f "${TEST_TMP}/answer" ]; then cat "${TEST_TMP}/answer"; fi' \
        'status=0' \
        'if [ -f "${TEST_TMP}/status" ]; then status=$(cat "${TEST_TMP}/status"); fi' \
        'case "${status}" in 0 | 1 | 4) ;; *) printf "tool stderr\n" >&2 ;; esac' \
        'exit "${status}"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

_tool_answers() {
    printf '%s' "$1" > "${TEST_TMP}/answer"
    printf '%s' "$2" > "${TEST_TMP}/status"
}

# A cache file bash answers a hit from, and date fixed at its time
make_bash_cache() {
    REPO_FULL=owner/repo
    PROJECT_CACHE_VERSION=2
    PROJECT_CACHE_TTL=3600
    date() { printf '1700000100\n'; }
    jq -n '{repo: "owner/repo", project_id: "PVT_bash", status_field_id: "PVTSSF_bash",
        option_ids: {"Planning": "opt_bash"}, cache_version: "2", cached_at: 1700000000}' > "$(project_cache_file_path)"
}

# Runs load_project_cache, printing its status and what it left in the globals
run_load() {
    local status=0 name
    _WF_PROJECT_ID=PVT_before
    _WF_STATUS_FIELD_ID=PVTSSF_before
    _WF_OPTION_IDS=(["Before"]=opt_before)
    load_project_cache || status=$?
    printf '%s %s %s %s' "${status}" "${_WF_PROJECT_ID}" "${_WF_STATUS_FIELD_ID}" "${_WF_CACHED_REPO}"
    for name in "${!_WF_OPTION_IDS[@]}"; do
        printf ' [%s]=%s\n' "${name}" "${_WF_OPTION_IDS[${name}]}"
    done | LC_ALL=C sort | tr -d '\n'
}

@test "load_project_cache hands its options and the clock to ORCHESTRATOR_CMD state project-cache when switched on (#252)" {
    make_project_cache_cmd_stub
    make_bash_cache
    ORCHESTRATOR_DOTNET_STATE=1
    _tool_answers $'PVT_tool\nPVTSSF_tool\n' 1
    run_load > /dev/null
    [ "$(cat "${TEST_TMP}/cmd_args")" = "state
project-cache
--session-dir
${SESSION_BASE_DIR}
--repo
owner/repo
--cache-version
2
--ttl
3600
--now
1700000100
---" ]
}

@test "load_project_cache takes the tool's hit, its options replacing the old ones, without reading the file (#252)" {
    make_project_cache_cmd_stub
    make_bash_cache
    ORCHESTRATOR_DOTNET_STATE=1
    _tool_answers $'PVT_tool\nPVTSSF\ttab\n  In Progress \topt 2\nDone\t\nback\\slash\topt\\3\n' 0
    run --separate-stderr run_load
    [ "${output}" = "0 PVT_tool PVTSSF	tab owner/repo [  In Progress ]=opt 2 [Done]= [back\\slash]=opt\\3" ]
    [ "${stderr}" = "" ]
    _tool_answers $'PVT_tool\nPVTSSF_tool\n' 0
    run --separate-stderr run_load
    [ "${output}" = "0 PVT_tool PVTSSF_tool owner/repo" ]
}

@test "load_project_cache takes the tool's miss, leaving the globals as they were, though bash would hit (#252)" {
    make_project_cache_cmd_stub
    make_bash_cache
    ORCHESTRATOR_DOTNET_STATE=1
    _tool_answers "" 1
    run --separate-stderr run_load
    [ "${output}" = "1 PVT_before PVTSSF_before  [Before]=opt_before" ]
    [ "${stderr}" = "" ]
}

@test "load_project_cache answers in bash, with a warning, when the tool refuses, fails, is missing or answers no ids (#252)" {
    make_project_cache_cmd_stub
    make_bash_cache
    ORCHESTRATOR_DOTNET_STATE=1
    local exit_code
    for exit_code in 2 3 4 125; do
        # 4 is an answer to the state queries, but not one project-cache gives
        _tool_answers $'PVT_tool\nPVTSSF_tool\n' "${exit_code}"
        run --separate-stderr run_load
        [ "${output}" = "0 PVT_bash PVTSSF_bash owner/repo [Planning]=opt_bash" ]
        [[ "${stderr}" == *"answering in bash instead"* ]]
    done
    for answer in "" $'PVT_tool\n' $'\nPVTSSF_tool\n' $'PVT_tool\n\nPlanning\topt\n'; do
        _tool_answers "${answer}" 0
        run --separate-stderr run_load
        [ "${output}" = "0 PVT_bash PVTSSF_bash owner/repo [Planning]=opt_bash" ]
        [[ "${stderr}" == *"answering in bash instead"* ]]
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr run_load
    [ "${output}" = "0 PVT_bash PVTSSF_bash owner/repo [Planning]=opt_bash" ]
    [[ "${stderr}" == *"no-such-tool state project-cache failed (exit 127); answering in bash instead"* ]]
}

@test "the project cache never runs ORCHESTRATOR_CMD while ORCHESTRATOR_DOTNET_STATE is off (#252)" {
    make_project_cache_cmd_stub
    make_bash_cache
    ORCHESTRATOR_DOTNET_STATE=0
    run --separate-stderr run_load
    [ "${output}" = "0 PVT_bash PVTSSF_bash owner/repo [Planning]=opt_bash" ]
    _WF_PROJECT_ID=PVT_saved
    _WF_OPTION_IDS=(["Planning"]=opt1)
    save_project_cache
    [ "$(jq -r .project_id "$(project_cache_file_path)")" = PVT_saved ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
}

@test "save_project_cache has ORCHESTRATOR_CMD state save-project-cache write it, the options on stdin in bash's order (#252)" {
    make_project_cache_cmd_stub
    REPO_FULL=owner/repo
    PROJECT_CACHE_VERSION=2
    date() { printf '1700000000\n'; }
    ORCHESTRATOR_DOTNET_STATE=1
    _WF_PROJECT_ID=PVT_saved
    _WF_STATUS_FIELD_ID=PVTSSF_saved
    _WF_OPTION_IDS=(["Planning"]=opt1 ["In Progress"]=opt2 ["Done"]="")
    run --separate-stderr save_project_cache
    [ "${status}" -eq 0 ]
    [ "${stderr}" = "" ]
    [ ! -e "$(project_cache_file_path)" ]
    [ "$(cat "${TEST_TMP}/cmd_args")" = "state
save-project-cache
--session-dir
${SESSION_BASE_DIR}
--repo
owner/repo
--project-id
PVT_saved
--status-field-id
PVTSSF_saved
--cache-version
2
--cached-at
1700000000
---" ]
    local name expected=""
    for name in "${!_WF_OPTION_IDS[@]}"; do
        expected+="${name}"$'\t'"${_WF_OPTION_IDS[${name}]}"$'\n'
    done
    cmp "${TEST_TMP}/stdin" <(printf '%s' "${expected}")
    _WF_OPTION_IDS=()
    save_project_cache
    [ ! -s "${TEST_TMP}/stdin" ]
}

@test "save_project_cache writes in bash, with a warning, when the tool refuses or fails, and without asking it for an option holding a tab or a newline (#252)" {
    make_project_cache_cmd_stub
    REPO_FULL=owner/repo
    PROJECT_CACHE_VERSION=2
    ORCHESTRATOR_DOTNET_STATE=1
    _WF_PROJECT_ID=PVT_saved
    _WF_STATUS_FIELD_ID=PVTSSF_saved
    _WF_OPTION_IDS=(["Planning"]=opt1)
    local exit_code
    for exit_code in 2 3 125; do
        rm -f "$(project_cache_file_path)"
        _tool_answers "" "${exit_code}"
        run --separate-stderr save_project_cache
        [ "${status}" -eq 0 ]
        [[ "${stderr}" == *"writing it in bash instead"* ]]
        [ "$(jq -c .option_ids "$(project_cache_file_path)")" = '{"Planning":"opt1"}' ]
    done
    rm -f "$(project_cache_file_path)" "${TEST_TMP}/cmd_args"
    _tool_answers "" 0
    _WF_OPTION_IDS=(["Planning"]=$'opt\t1')
    run --separate-stderr save_project_cache
    [ "${stderr}" = "" ]
    [ "$(jq -c .option_ids "$(project_cache_file_path)")" = '{"Planning":"opt\t1"}' ]
    rm -f "$(project_cache_file_path)"
    _WF_OPTION_IDS=(["Planning"]=opt1 [$'In\nProgress']=opt2)
    run --separate-stderr save_project_cache
    [ "$(jq -r '.option_ids | keys | join(",")' "$(project_cache_file_path)")" = $'In\nProgress,Planning' ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
}
