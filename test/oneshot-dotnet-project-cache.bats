#!/usr/bin/env bats
# shellcheck disable=SC2329  # date is replaced for the functions under test, which call it
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# The Workflow project cache and the .NET tool (#252). load_project_cache always asks ORCHESTRATOR_CMD state
# project-cache (since slice 85 of ~107: no switch, capability check or bash read), passing the clock and the TTL as
# bash's own arithmetic works them out; a non-answer, or an answer it cannot read, warns and returns 2 (unknown), which
# discover_or_create_workflow_project takes as no cache. save_project_cache always has ORCHESTRATOR_CMD state
# save-project-cache write the file (since slice 86 of ~108: no switch, capability check or bash write), giving it the
# options on stdin, and only warns when the tool does not. test/oneshot-project-cache-parity.bats checks what the tool
# answers and writes.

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

# A cache file the bash before slice 85 answered a hit from (PVT_bash), and date fixed at its time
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

# The project cache read's arguments, as the stand-in logged them, one a line, for the given --ttl and --now
_expected_args() {
    printf '%s\n' state project-cache --session-dir "${SESSION_BASE_DIR}" --repo owner/repo --cache-version 2 \
        --ttl "$1" --now "$2" ---
}

@test "load_project_cache asks ORCHESTRATOR_CMD state project-cache whatever ORCHESTRATOR_DOTNET_STATE says, with no capability check (#252)" {
    local switch
    make_project_cache_cmd_stub
    make_bash_cache
    # A binary that lists only the cache write: the read is asked all the same
    ORCHESTRATOR_CMD_CHECKED=1
    ORCHESTRATOR_CMD_CAPABILITIES=$'\n''state save-project-cache'$'\n'
    _tool_answers "" 1
    for switch in 0 1; do
        rm -f "${TEST_TMP}/cmd_args"
        ORCHESTRATOR_DOTNET_STATE=${switch}
        run --separate-stderr run_load
        [ "${output}" = "1 PVT_before PVTSSF_before  [Before]=opt_before" ]
        [ "${stderr}" = "" ]
        [ "$(cat "${TEST_TMP}/cmd_args")" = "$(_expected_args 3600 1700000100)" ]
    done
}

@test "load_project_cache passes PROJECT_CACHE_TTL and the clock as bash's arithmetic works them out (#252)" {
    local ttl expected
    make_project_cache_cmd_stub
    make_bash_cache
    _tool_answers "" 1
    unset NO_SUCH_TTL_VARIABLE
    for ttl in '3600=3600' '7200/2=3600' '010=8' '0x10=16' '-5=-5' ' 42 =42' 'NO_SUCH_TTL_VARIABLE=0' '=0' \
        '99999999999999999999=7766279631452241919'; do
        rm -f "${TEST_TMP}/cmd_args"
        PROJECT_CACHE_TTL=${ttl%%=*}
        expected=${ttl#*=}
        load_project_cache || true
        [ "$(cat "${TEST_TMP}/cmd_args")" = "$(_expected_args "${expected}" 1700000100)" ]
    done
    # The clock as date printed it, read as bash reads an integer: nothing is 0
    PROJECT_CACHE_TTL=3600
    rm -f "${TEST_TMP}/cmd_args"
    date() { printf '\n'; }
    load_project_cache || true
    [ "$(cat "${TEST_TMP}/cmd_args")" = "$(_expected_args 3600 0)" ]
}

@test "load_project_cache takes a TTL bash cannot evaluate for a miss, without asking the tool (#252)" {
    local ttl
    make_project_cache_cmd_stub
    make_bash_cache
    _tool_answers $'\nPVT_tool\nPVTSSF_tool\n' 0
    for ttl in 'bad bad' '1/0' '09' '(' ; do
        PROJECT_CACHE_TTL=${ttl}
        run --separate-stderr run_load
        [ "${output}" = "1 PVT_before PVTSSF_before  [Before]=opt_before" ]
        [ ! -e "${TEST_TMP}/cmd_args" ]
    done
}

@test "load_project_cache reads the tool's hit: the escaped ids, then each option's name and id, in order, the last of a repeated name winning (#252)" {
    local key
    make_project_cache_cmd_stub
    make_bash_cache
    _WF_PROJECT_ID=PVT_before
    _WF_OPTION_IDS=(["Before"]=opt_before)
    _WF_CACHED_REPO=""
    _WF_CREATION_FAILED=1
    _WF_CONVERSION_FAILED=1
    # Each id with every \ doubled and every newline written \n; option names and ids raw, a tab kept in either
    printf '%s\n' '' 'PVT\\x\ny\\n' "SF\\\\\\\\" 'Planning' 'opt\1' $'Tab\tName' $'id\twith\ttabs' 'Planning' 'opt_last' \
        '@' 'at_id' '*' 'star_id' 'Done' '' '  In Progress ' ' opt 2 ' '\c' '\n' > "${TEST_TMP}/answer"
    load_project_cache
    [ "${_WF_PROJECT_ID}" = $'PVT\\x\ny\\n' ]
    [ "${_WF_STATUS_FIELD_ID}" = "SF\\\\" ]
    [ "${_WF_CACHED_REPO}" = owner/repo ]
    [ -z "${_WF_CREATION_FAILED}" ]
    [ -z "${_WF_CONVERSION_FAILED}" ]
    [ "${#_WF_OPTION_IDS[@]}" -eq 7 ]
    [ "${_WF_OPTION_IDS[Planning]}" = opt_last ]
    key=$'Tab\tName'
    [ "${_WF_OPTION_IDS[${key}]}" = $'id\twith\ttabs' ]
    key='@'
    [ "${_WF_OPTION_IDS[${key}]}" = at_id ]
    key='*'
    [ "${_WF_OPTION_IDS[${key}]}" = star_id ]
    [ "${_WF_OPTION_IDS[Done]+set}" = set ]
    [ -z "${_WF_OPTION_IDS[Done]}" ]
    key='  In Progress '
    [ "${_WF_OPTION_IDS[${key}]}" = ' opt 2 ' ]
    key='\c'
    [ "${_WF_OPTION_IDS[${key}]}" = '\n' ]
    [ -z "${_WF_OPTION_IDS[Before]+set}" ]
    # A hit with no options empties them
    _tool_answers $'\nPVT_tool\nPVTSSF_tool\n' 0
    run --separate-stderr run_load
    [ "${output}" = "0 PVT_tool PVTSSF_tool owner/repo" ]
    [ "${stderr}" = "" ]
}

@test "load_project_cache still reads an older tool's hit: the two ids, then a <name>\\t<id> line per option (#252)" {
    make_project_cache_cmd_stub
    make_bash_cache
    _tool_answers $'PVT_old\nPVTSSF\ttab\n  In Progress \topt 2\n\nDone\t\nback\\slash\topt\\3\nDone\tagain\n' 0
    run --separate-stderr run_load
    [ "${output}" = "0 PVT_old PVTSSF	tab owner/repo [  In Progress ]=opt 2 [Done]=again [back\\slash]=opt\\3" ]
    [ "${stderr}" = "" ]
    _tool_answers $'PVT_old\nPVTSSF_old\n' 0
    run --separate-stderr run_load
    [ "${output}" = "0 PVT_old PVTSSF_old owner/repo" ]
}

@test "load_project_cache takes the tool's miss, leaving the globals as they were, though the file holds a hit (#252)" {
    make_project_cache_cmd_stub
    make_bash_cache
    _tool_answers "" 1
    run --separate-stderr run_load
    [ "${output}" = "1 PVT_before PVTSSF_before  [Before]=opt_before" ]
    [ "${stderr}" = "" ]
}

@test "load_project_cache returns 2 (unknown), with a warning, when the tool refuses, fails or is missing, reading nothing in bash (#252)" {
    local exit_code
    make_project_cache_cmd_stub
    # A file the bash before slice 85 would have answered a hit from: nothing reads it now
    make_bash_cache
    for exit_code in 2 3 4 125 126 130; do
        # 4 is an answer to the rate-limit read only
        _tool_answers $'\nPVT_tool\nPVTSSF_tool\n' "${exit_code}"
        run --separate-stderr run_load
        [ "${output}" = "2 PVT_before PVTSSF_before  [Before]=opt_before" ]
        [[ "${stderr}" == *"fake-orchestrator state project-cache failed (exit ${exit_code}); taking its answer as unknown"* ]]
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr run_load
    [ "${output}" = "2 PVT_before PVTSSF_before  [Before]=opt_before" ]
    [[ "${stderr}" == *"no-such-tool state project-cache failed (exit 127); taking its answer as unknown"* ]]
}

@test "load_project_cache returns 2 (unknown), with a warning, for a hit it cannot read, leaving the globals as they were (#252)" {
    local answer
    make_project_cache_cmd_stub
    make_bash_cache
    for answer in "" $'\n' $'PVT_tool\n' $'PVT_tool\nPVTSSF_tool' $'\nPVT_tool\nPVTSSF_tool' $'\nPVT_tool\nPVTSSF_tool\nPlanning\n' \
        $'\n\nPVTSSF_tool\n' $'\nPVT_tool\n\n' $'PVT_tool\n\nPlanning\topt\n' $'\nPVT_tool\nPVTSSF_tool\n\nopt\n' \
        $'\nPVT_tool\nPVTSSF_tool\nPlanning\nopt\nDone\n'; do
        _tool_answers "${answer}" 0
        run --separate-stderr run_load
        [ "${output}" = "2 PVT_before PVTSSF_before  [Before]=opt_before" ]
        [[ "${stderr}" == *"fake-orchestrator state project-cache answered a hit this cannot read; taking its answer as unknown"* ]]
    done
}

@test "discover_or_create_workflow_project discovers the board live when the project cache read is unknown or a miss, and not when it is a hit (#252)" {
    local exit_code
    make_project_cache_cmd_stub
    make_bash_cache
    make_stub gh 'printf "%s\n" "$*" >> "${TEST_TMP}/gh_calls"; exit 1'
    for exit_code in 3 1; do
        rm -f "${TEST_TMP}/gh_calls"
        _tool_answers $'\nPVT_tool\nPVTSSF_tool\n' "${exit_code}"
        _WF_PROJECT_ID=PVT_before
        _WF_CACHED_REPO=""
        _WF_CACHE=()
        discover_or_create_workflow_project 2> "${TEST_TMP}/stderr"
        # Live discovery reset the globals and asked GitHub, which failed here: no id is served
        [ -s "${TEST_TMP}/gh_calls" ]
        grep -q '^api graphql ' "${TEST_TMP}/gh_calls"
        [ -z "${_WF_PROJECT_ID}" ]
        [ -z "${_WF_CACHED_REPO}" ]
        [ -z "${_WF_CACHE["owner/repo:discovered"]:-}" ]
    done
    grep -q 'GraphQL query failed' "${TEST_TMP}/stderr"
    rm -f "${TEST_TMP}/gh_calls"
    _tool_answers $'\nPVT_tool\nPVTSSF_tool\nPlanning\nopt_tool\n' 0
    _WF_CACHE=()
    discover_or_create_workflow_project
    [ ! -e "${TEST_TMP}/gh_calls" ]
    [ "${_WF_PROJECT_ID}" = PVT_tool ]
    [ "${_WF_CACHED_REPO}" = owner/repo ]
    [ "${_WF_CACHE["owner/repo:discovered"]}" = 1 ]
    [ "${_WF_CACHE["owner/repo:opt:Planning"]}" = opt_tool ]
}

@test "save_project_cache asks ORCHESTRATOR_CMD state save-project-cache whatever ORCHESTRATOR_DOTNET_STATE says, with no capability check, mkdir or bash write (#252)" {
    local switch
    make_project_cache_cmd_stub
    REPO_FULL=owner/repo
    PROJECT_CACHE_VERSION=2
    date() { printf '1700000000\n'; }
    orchestrator_cmd_supports() {
        printf '%s\n' "$*" >> "${TEST_TMP}/supports"
        return 1
    }
    SESSION_BASE_DIR="${TEST_TMP}/new-sessions/owner/repo"
    _WF_PROJECT_ID=PVT_saved
    _WF_STATUS_FIELD_ID=PVTSSF_saved
    _WF_OPTION_IDS=(["Planning"]=opt1)
    for switch in 0 1; do
        rm -f "${TEST_TMP}/cmd_args"
        ORCHESTRATOR_DOTNET_STATE=${switch}
        run --separate-stderr save_project_cache
        [ "${status}" -eq 0 ]
        [ "${stderr}" = "" ]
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
        # The tool makes the session directory and writes the file; the stand-in does neither, and nor does bash
        [ ! -e "${TEST_TMP}/new-sessions" ]
    done
    [ ! -e "${TEST_TMP}/supports" ]
}

@test "save_project_cache gives the tool the options on stdin as <name>\\t<id> lines, in bash's order (#252)" {
    make_project_cache_cmd_stub
    REPO_FULL=owner/repo
    PROJECT_CACHE_VERSION=2
    _WF_PROJECT_ID=PVT_saved
    _WF_STATUS_FIELD_ID=PVTSSF_saved
    _WF_OPTION_IDS=(["Planning"]=opt1 ["In Progress"]=opt2 ["Done"]="" ['a\b']='c\d')
    run --separate-stderr save_project_cache
    [ "${status}" -eq 0 ]
    [ "${stderr}" = "" ]
    local name expected=""
    for name in "${!_WF_OPTION_IDS[@]}"; do
        expected+="${name}"$'\t'"${_WF_OPTION_IDS[${name}]}"$'\n'
    done
    cmp "${TEST_TMP}/stdin" <(printf '%s' "${expected}")
    _WF_OPTION_IDS=()
    save_project_cache
    [ ! -s "${TEST_TMP}/stdin" ]
}

@test "save_project_cache gives the tool the marked format when an option name or id holds a tab or a newline (#252)" {
    make_project_cache_cmd_stub
    REPO_FULL=owner/repo
    PROJECT_CACHE_VERSION=2
    _WF_PROJECT_ID=PVT_saved
    _WF_STATUS_FIELD_ID=PVTSSF_saved
    _WF_OPTION_IDS=(["Planning"]=$'opt\t1' [$'In\nProgress']='a\b' ["Done"]="")
    run --separate-stderr save_project_cache
    [ "${status}" -eq 0 ]
    [ "${stderr}" = "" ]
    # An empty first line, then each name and id on a line of its own, in bash's order: \ doubled, newline as \n, tab
    # as \t, which printf %b decodes back to the option
    local name expected=$'\n' value decoded
    for name in "${!_WF_OPTION_IDS[@]}"; do
        for value in "${name}" "${_WF_OPTION_IDS[${name}]}"; do
            value=${value//\\/\\\\}
            value=${value//$'\n'/\\n}
            expected+="${value//$'\t'/\\t}"$'\n'
        done
    done
    cmp "${TEST_TMP}/stdin" <(printf '%s' "${expected}")
    [ "$(grep -c '' "${TEST_TMP}/stdin")" -eq 7 ]
    printf -v decoded '%b' "$(sed -n 2p "${TEST_TMP}/stdin")"
    [ -n "${_WF_OPTION_IDS[${decoded}]+set}" ]
    grep -qxF 'a\\b' "${TEST_TMP}/stdin"
    grep -qxF 'opt\t1' "${TEST_TMP}/stdin"
    grep -qxF 'In\nProgress' "${TEST_TMP}/stdin"
}

@test "save_project_cache warns, writing nothing in bash, when the tool does not write the cache (#252)" {
    make_project_cache_cmd_stub
    REPO_FULL=owner/repo
    PROJECT_CACHE_VERSION=2
    _WF_PROJECT_ID=PVT_saved
    _WF_STATUS_FIELD_ID=PVTSSF_saved
    _WF_OPTION_IDS=(["Planning"]=opt1)
    local exit_code
    for exit_code in 1 2 3 125 127; do
        _tool_answers "" "${exit_code}"
        [ "${exit_code}" != 127 ] || ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
        run --separate-stderr save_project_cache
        [ "${status}" -eq 0 ]
        [[ "${stderr}" == *"state save-project-cache failed (exit ${exit_code}); taking the state change as not made"* ]]
        [[ "${stderr}" == *"Workflow project: failed to write disk cache ${SESSION_BASE_DIR}/project-cache.json"* ]]
        [[ "${stderr}" != *"in bash instead"* ]]
        [ ! -e "$(project_cache_file_path)" ]
    done
}
