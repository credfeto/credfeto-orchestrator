#!/usr/bin/env bats
# shellcheck disable=SC2329  # date is replaced for the functions under test, which call it
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them

# Golden parity cases for the Workflow project cache in the .NET rewrite (#252): load_project_cache and
# save_project_cache, which ORCHESTRATOR_DOTNET_STATE hands to the tool's state project-cache and save-project-cache.
# test/fixtures/project-cache-parity.json holds, for each load case, the cache file (absent, a directory, or its
# content), the clock, the TTL and the cache version, and what load_project_cache returned (status) and left in
# _WF_PROJECT_ID, _WF_STATUS_FIELD_ID and _WF_OPTION_IDS (options: "<name>\t<id>\n" lines, sorted bytewise); and for
# each save case, the project, its Status field and its options (inserted in that order), the clock, and the
# "<name>\t<id>\n" lines bash passes the tool (its array's order) and the file it wrote. Every string is printf %b text
# (only \\, \n, \r, \t and \xHH escapes), so a case can hold bytes that are not UTF-8, and the fixture stays ASCII.
# This file checks the shell functions against the fixture, and Credfeto.Orchestrator.State.Tests (src/) asks the
# tool the same cases. A case marked "refuses" is one the tool must refuse, so bash answers it (or, for a save whose
# options hold a tab or a newline, one bash never asks it).
#
# An associative array's order is bash's own, so the written file is compared byte for byte only where this bash
# lists the options in the recorded order; it is always checked to list them in the order bash passes the tool.
#
# To regenerate the recorded results after a change to the cases, run the last test with PROJECT_CACHE_REGENERATE
# set to the file to write; it keeps the fixture's cases and records what the shell returns, sets and writes.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

PROJECT_CACHE_FIXTURE="${BATS_TEST_DIRNAME}/fixtures/project-cache-parity.json"

# Prints field $3 (a jq path) of case $2 of list $1 (loads or saves)
_pc_case() {
    jq -j --argjson i "$2" ".$1[\$i]$3" "${PROJECT_CACHE_FIXTURE}"
}

# Prints printf %b text $1 decoded, trailing newlines kept
_pc_decode() {
    local text
    text=$(
        printf '%b' "$1"
        printf x
    )
    printf '%s' "${text%x}"
}

# Prints stdin as printf %b text: printable ASCII as itself (a backslash doubled), \n, \r and \t, and any other byte
# as \xHH
_pc_escape() {
    local hex byte
    hex=$(od -An -v -tx1 | tr -d ' \n')
    while [ -n "${hex}" ]; do
        byte=${hex:0:2}
        hex=${hex:2}
        case "${byte}" in
            0a) printf '\\n' ;;
            0d) printf '\\r' ;;
            09) printf '\\t' ;;
            5c) printf '%s' "\\\\" ;;
            2[0-9a-f] | [3-6][0-9a-f] | 7[0-9a-e]) printf '%b' "\\x${byte}" ;;
            *) printf '\\x%s' "${byte}" ;;
        esac
    done
}

# The globals both functions read, with the session directory $1 made afresh, and date printing the case's clock $2
_pc_globals() {
    rm -rf "$1"
    mkdir -p "$1"
    SESSION_BASE_DIR="$1"
    REPO_FULL=owner/repo
    PROJECT_CACHE_VERSION=2
    PROJECT_CACHE_TTL=3600
    _PC_NOW="$2"
    date() { printf '%s\n' "${_PC_NOW}"; }
}

# Runs load case $2 in the session directory $1, as the caller set ORCHESTRATOR_DOTNET_STATE. Prints the project id,
# a \x1f, the Status field id, a \x1f, the option lines sorted bytewise, then a dot and the status; stderr goes to $3.
_pc_load_call() {
    local session="$1" index="$2" content status name
    (
        _pc_globals "${session}" "$(_pc_case loads "${index}" '.now')"
        PROJECT_CACHE_TTL=$(_pc_case loads "${index}" '.ttl // "3600"')
        if [ "$(_pc_case loads "${index}" '.dir // false')" = true ]; then
            mkdir -p "${session}/project-cache.json"
        elif content=$(_pc_case loads "${index}" '.content // empty') && [ -n "${content}" ]; then
            # printf writes a NUL byte the content holds, which a command substitution would drop
            printf '%b' "${content}" > "${session}/project-cache.json"
        fi
        # What a miss must leave as it was
        _WF_PROJECT_ID=PVT_before
        _WF_STATUS_FIELD_ID=PVTSSF_before
        _WF_OPTION_IDS=(["Before"]=opt_before)
        status=0
        load_project_cache || status=$?
        printf '%s\x1f%s\x1f' "${_WF_PROJECT_ID}" "${_WF_STATUS_FIELD_ID}"
        for name in "${!_WF_OPTION_IDS[@]}"; do
            printf '%s\t%s\n' "${name}" "${_WF_OPTION_IDS[${name}]}"
        done | LC_ALL=C sort
        printf '.%s' "${status}"
    ) 2> "$3"
}

# Runs save case $2 in the session directory $1, as the caller set ORCHESTRATOR_DOTNET_STATE. Prints the lines
# _wf_assoc_to_lines gives the tool (printf %b text, empty when it refuses them), a \x1f, the file written (printf %b
# text), a \x1f, and the option lines of the file in its order (printf %b text); stderr goes to $3.
_pc_save_call() {
    local session="$1" index="$2" count option lines
    (
        _pc_globals "${session}" "$(_pc_case saves "${index}" '.now')"
        _WF_PROJECT_ID=$(_pc_decode "$(_pc_case saves "${index}" '.project_id')")
        _WF_STATUS_FIELD_ID=$(_pc_decode "$(_pc_case saves "${index}" '.status_field_id')")
        _WF_OPTION_IDS=()
        count=$(_pc_case saves "${index}" '.options | length')
        for ((option = 0; option < count; option++)); do
            _WF_OPTION_IDS["$(_pc_decode "$(_pc_case saves "${index}" ".options[${option}][0]")")"]=$(
                _pc_decode "$(_pc_case saves "${index}" ".options[${option}][1]")"
            )
        done
        lines=$(_wf_assoc_to_lines _WF_OPTION_IDS) || lines=""
        save_project_cache
        printf '%s' "${lines}${lines:+$'\n'}" | _pc_escape
        printf '\x1f'
        _pc_escape < "${session}/project-cache.json"
        printf '\x1f'
        jq -j '.option_ids | to_entries[] | "\(.key)\t\(.value)\n"' "${session}/project-cache.json" | _pc_escape
    ) 2> "$3"
}

# Prints what _pc_load_call printed ($1) as the project id, the Status field id and the option lines (each printf %b
# text) and the status, separated by \x1f
_pc_load_record() {
    local ids="${1%.*}" project_id status_field_id
    project_id=${ids%%$'\x1f'*}
    ids=${ids#*$'\x1f'}
    status_field_id=${ids%%$'\x1f'*}
    printf '%s\x1f%s\x1f%s\x1f%s' "$(printf '%s' "${project_id}" | _pc_escape)" "$(printf '%s' "${status_field_id}" | _pc_escape)" \
        "$(printf '%s' "${ids#*$'\x1f'}" | _pc_escape)" "${1##*.}"
}

# Runs every load case as the caller has set ORCHESTRATOR_DOTNET_STATE and prints one line for each whose status or
# globals differ from the fixture. Switched on, it also checks that the tool answered exactly the "answers" cases
# (load_project_cache warns when bash answers instead) and that the stderr matches the switched-off run's.
_check_pc_loads() {
    local root="$1" count index name tool result expected warned failures=0
    count=$(jq '.loads | length' "${PROJECT_CACHE_FIXTURE}")
    [ "${count}" -gt 0 ] || return 1
    for ((index = 0; index < count; index++)); do
        name=$(_pc_case loads "${index}" '.name')
        tool=$(_pc_case loads "${index}" '.tool')
        expected=$(_pc_case loads "${index}" ' | [.project_id, .status_field_id, .options, .status] | map(tostring) | join("\u001f")')
        result=$(_pc_load_record "$(_pc_load_call "${root}/session" "${index}" "${root}/load-${ORCHESTRATOR_DOTNET_STATE}-${index}")")
        if [ "${result}" != "${expected}" ]; then
            printf 'load %d (%s): [%s], expected [%s]\n' "${index}" "${name}" "${result}" "${expected}"
            failures=$((failures + 1))
        fi
        if [ "${ORCHESTRATOR_DOTNET_STATE}" = 1 ]; then
            warned=answers
            if grep -q 'answering in bash instead' "${root}/load-1-${index}"; then
                warned=refuses
            fi
            if [ "${warned}" != "${tool}" ]; then
                printf 'load %d (%s): the tool %s it, not %s\n' "${index}" "${name}" "${warned}" "${tool}"
                failures=$((failures + 1))
            fi
            if [ "${warned}" = answers ] && ! cmp -s "${root}/load-0-${index}" "${root}/load-1-${index}"; then
                printf 'load %d (%s): stderr differs from bash\n' "${index}" "${name}"
                failures=$((failures + 1))
            fi
        fi
    done
    [ "${failures}" -eq 0 ]
}

# Runs every save case as the caller has set ORCHESTRATOR_DOTNET_STATE and prints one line for each whose file
# differs from the fixture (where this bash lists the options in the recorded order) or lists the options in another
# order than bash passes the tool. Switched on, it also checks that the tool wrote exactly the "answers" cases and
# that the file and stderr match the switched-off run's.
_check_pc_saves() {
    local root="$1" count index name tool result lines file order warned failures=0
    count=$(jq '.saves | length' "${PROJECT_CACHE_FIXTURE}")
    [ "${count}" -gt 0 ] || return 1
    for ((index = 0; index < count; index++)); do
        name=$(_pc_case saves "${index}" '.name')
        tool=$(_pc_case saves "${index}" '.tool')
        result=$(_pc_save_call "${root}/session" "${index}" "${root}/save-${ORCHESTRATOR_DOTNET_STATE}-${index}")
        IFS=$'\x1f' read -r -d '' lines file order < <(printf '%s\0' "${result}") || true
        if [ "${lines}" = "$(_pc_case saves "${index}" '.lines')" ] && [ "${file}" != "$(_pc_case saves "${index}" '.file')" ]; then
            printf 'save %d (%s): wrote [%s], expected [%s]\n' "${index}" "${name}" "${file}" \
                "$(_pc_case saves "${index}" '.file')"
            failures=$((failures + 1))
        fi
        if [ -n "${lines}" ] && [ "${order}" != "${lines}" ]; then
            printf 'save %d (%s): the file lists [%s], bash passes [%s]\n' "${index}" "${name}" "${order}" "${lines}"
            failures=$((failures + 1))
        fi
        if [ "${ORCHESTRATOR_DOTNET_STATE}" = 1 ]; then
            printf '%s' "${file}" > "${root}/file-1-${index}"
            warned=answers
            if [ "$(_pc_case saves "${index}" '.options | length')" -gt 0 ] && [ -z "${lines}" ] ||
                grep -q 'in bash instead' "${root}/save-1-${index}"; then
                warned=refuses
            fi
            if [ "${warned}" != "${tool}" ]; then
                printf 'save %d (%s): the tool %s it, not %s\n' "${index}" "${name}" "${warned}" "${tool}"
                failures=$((failures + 1))
            fi
            if ! cmp -s "${root}/file-0-${index}" "${root}/file-1-${index}"; then
                printf 'save %d (%s): the file differs from bash\n' "${index}" "${name}"
                failures=$((failures + 1))
            fi
            if [ "${warned}" = answers ] && ! cmp -s "${root}/save-0-${index}" "${root}/save-1-${index}"; then
                printf 'save %d (%s): stderr differs from bash\n' "${index}" "${name}"
                failures=$((failures + 1))
            fi
        else
            printf '%s' "${file}" > "${root}/file-0-${index}"
        fi
    done
    [ "${failures}" -eq 0 ]
}

@test "load_project_cache returns and sets what the fixture records for every project cache parity case (#252)" {
    local root="${BATS_TEST_TMPDIR}/root"
    mkdir -p "${root}"
    ORCHESTRATOR_DOTNET_STATE=0
    run _check_pc_loads "${root}"
    printf '%s\n' "${output}"
    [ "${status}" -eq 0 ]
}

@test "save_project_cache writes what the fixture records, its options in the order bash passes the tool (#252)" {
    local root="${BATS_TEST_TMPDIR}/root"
    mkdir -p "${root}"
    ORCHESTRATOR_DOTNET_STATE=0
    run _check_pc_saves "${root}"
    printf '%s\n' "${output}"
    [ "${status}" -eq 0 ]
}

# The end-to-end check the plan asks for before each phase's PR: the same cases through the freshly built tool, given
# as ORCHESTRATOR_PARITY_CMD (for example a wrapper running the Release build of src/Credfeto.Orchestrator.Cmd).
# Skipped when it is not set, as in CI, which has no tool on PATH.
@test "every project cache parity case returns, sets and writes the same through ORCHESTRATOR_CMD when switched on (#252)" {
    [ -n "${ORCHESTRATOR_PARITY_CMD:-}" ] || skip "ORCHESTRATOR_PARITY_CMD is not set"
    local root="${BATS_TEST_TMPDIR}/root"
    mkdir -p "${root}"
    ORCHESTRATOR_DOTNET_STATE=0
    run _check_pc_loads "${root}"
    [ "${status}" -eq 0 ]
    run _check_pc_saves "${root}"
    [ "${status}" -eq 0 ]
    ORCHESTRATOR_DOTNET_STATE=1
    ORCHESTRATOR_CMD="${ORCHESTRATOR_PARITY_CMD}"
    run _check_pc_loads "${root}"
    printf '%s\n' "${output}"
    [ "${status}" -eq 0 ]
    run _check_pc_saves "${root}"
    printf '%s\n' "${output}"
    [ "${status}" -eq 0 ]
}

@test "the project cache parity fixture has load cases the tool answers and refuses, hits and misses, and saves (#252)" {
    [ "$(jq '[.loads[] | select(.tool == "answers" and .status == 0)] | length' "${PROJECT_CACHE_FIXTURE}")" -gt 0 ]
    [ "$(jq '[.loads[] | select(.tool == "answers" and .status == 1)] | length' "${PROJECT_CACHE_FIXTURE}")" -gt 0 ]
    [ "$(jq '[.loads[] | select(.tool == "refuses")] | length' "${PROJECT_CACHE_FIXTURE}")" -gt 0 ]
    [ "$(jq '[.saves[] | select(.tool == "answers")] | length' "${PROJECT_CACHE_FIXTURE}")" -gt 0 ]
    [ "$(jq '[.saves[] | select(.tool == "refuses")] | length' "${PROJECT_CACHE_FIXTURE}")" -gt 0 ]
    [ "$(jq '[.loads[] | select(.status == null or .options == null)] | length' "${PROJECT_CACHE_FIXTURE}")" -eq 0 ]
    [ "$(jq '[.saves[] | select(.lines == null or .file == null)] | length' "${PROJECT_CACHE_FIXTURE}")" -eq 0 ]
}

# Rewrites the fixture's recorded results from the shell functions: PROJECT_CACHE_REGENERATE names the file to write.
@test "regenerate the project cache parity fixture when PROJECT_CACHE_REGENERATE is set (#252)" {
    [ -n "${PROJECT_CACHE_REGENERATE:-}" ] || skip "PROJECT_CACHE_REGENERATE is not set"
    local root="${BATS_TEST_TMPDIR}/root" count index result loads="${BATS_TEST_TMPDIR}/loads" saves="${BATS_TEST_TMPDIR}/saves"
    local ids options lines file order
    mkdir -p "${root}"
    ORCHESTRATOR_DOTNET_STATE=0
    : > "${loads}"
    count=$(jq '.loads | length' "${PROJECT_CACHE_FIXTURE}")
    for ((index = 0; index < count; index++)); do
        result=$(_pc_load_record "$(_pc_load_call "${root}/session" "${index}" /dev/null)")
        IFS=$'\x1f' read -r -d '' ids options lines file < <(printf '%s\0' "${result}") || true
        jq -n -c --arg p "${ids}" --arg s "${options}" --arg o "${lines}" --argjson status "${file}" \
            '{project_id: $p, status_field_id: $s, options: $o, status: $status}' >> "${loads}"
    done
    : > "${saves}"
    count=$(jq '.saves | length' "${PROJECT_CACHE_FIXTURE}")
    for ((index = 0; index < count; index++)); do
        result=$(_pc_save_call "${root}/session" "${index}" /dev/null)
        IFS=$'\x1f' read -r -d '' lines file order < <(printf '%s\0' "${result}") || true
        jq -n -c --arg l "${lines}" --arg f "${file}" '{lines: $l, file: $f}' >> "${saves}"
    done
    jq --slurpfile l "${loads}" --slurpfile s "${saves}" \
        '.loads |= [to_entries[] | .value + $l[.key]] | .saves |= [to_entries[] | .value + $s[.key]]' \
        "${PROJECT_CACHE_FIXTURE}" > "${PROJECT_CACHE_REGENERATE}"
}
