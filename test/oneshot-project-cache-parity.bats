#!/usr/bin/env bats
# shellcheck disable=SC2329  # date is replaced for the functions under test, which call it
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them

# Golden parity cases for the Workflow project cache in the .NET rewrite (#252): load_project_cache, which asks the
# tool's state project-cache, and save_project_cache, which ORCHESTRATOR_DOTNET_STATE hands to its
# save-project-cache. test/fixtures/project-cache-parity.json holds, for each load case, the cache path (absent, or
# its content, a directory, a FIFO, or a symlink to a relative target holding one of those or nothing; optionally
# chmodded), the clock, the raw PROJECT_CACHE_TTL, REPO_FULL, the cache version and the locale (exported as LC_ALL),
# and what the pre-slice load_project_cache (the bash the tool replaced) returned (status) and left in _WF_PROJECT_ID,
# _WF_STATUS_FIELD_ID and _WF_OPTION_IDS (options: "<name>\t<id>\n" lines, sorted bytewise), and what load_project_cache
# passes the tool as --now and --ttl (tool_now, tool_ttl: its own arithmetic, `(( now = now, ttl = PROJECT_CACHE_TTL,
# 1 ))`; both null and the case "not-called" when that fails, a miss without asking the tool; else "answers"); and for
# each save case, the project, its Status field and its options (inserted in that order), the clock, and the
# "<name>\t<id>\n" lines bash passes the tool (its array's order) and the file it wrote. Every string but the raw
# inputs (now, ttl, repo, cache_version, locale, link, mode) is printf %b text (only \\, \n, \r, \t and \xHH escapes),
# so a case can hold bytes that are not UTF-8, and the fixture stays ASCII. This file checks the shell functions against
# the fixture, and Credfeto.Orchestrator.State.Tests (src/) asks the tool the same cases. A save case marked "refuses"
# is one bash never asks the tool (its options hold a tab or a newline) or one the tool must refuse, so bash writes it.
#
# The load cases were recorded from the bash load_project_cache had before it lost its fallback (slice 85), so the
# switched-off load test and the regenerate test only run on a tree that still has that bash
# (_wf_load_project_cache_with_tool); on a later tree the loads are checked through ORCHESTRATOR_PARITY_CMD only.
#
# An associative array's order is bash's own, so the written file is compared byte for byte only where this bash
# lists the options in the recorded order; it is always checked to list them in the order bash passes the tool.
#
# To regenerate the recorded results after a change to the cases, run the last test with PROJECT_CACHE_REGENERATE
# set to the file to write, on a tree that still has the load's bash; it keeps the fixture's cases and records what
# the shell returns, sets, passes the tool and writes.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

PROJECT_CACHE_FIXTURE="${BATS_TEST_DIRNAME}/fixtures/project-cache-parity.json"

# Prints field $3 (a jq path) of case $2 of list $1 (loads or saves)
_pc_case() {
    jq -j --argjson i "$2" ".$1[\$i]$3" "${PROJECT_CACHE_FIXTURE}"
}

# Prints load case $1's inputs, each ended by a \x1f: now, ttl, repo, cache_version, locale, the path kind (content,
# dir, fifo or none), the content, link and mode (raw text; "" where the case has none)
_pc_load_inputs() {
    jq -j --argjson i "$1" '.loads[$i]
        | [.now, (.ttl // "3600"), (.repo // "owner/repo"), (.cache_version // "2"), (.locale // ""),
           (if .dir then "dir" elif .fifo then "fifo" elif has("content") then "content" else "none" end),
           (.content // ""), (.link // ""), (.mode // "")]
        | map(tostring + "\u001f") | join("")' "${PROJECT_CACHE_FIXTURE}"
}

# Succeeds when the host has locale $1 (C and POSIX always; en_GB.UTF-8 as en_GB.utf8 and so on)
_pc_have_locale() {
    local wanted
    case "$1" in
        "" | C | POSIX) return 0 ;;
    esac
    wanted=$(printf '%s' "$1" | tr '[:upper:]' '[:lower:]' | tr -d -- '-')
    locale -a 2> /dev/null | tr '[:upper:]' '[:lower:]' | tr -d -- '-' | grep -qxF -- "${wanted}"
}

# Succeeds when load case $1 can run here: its locale is installed, and a mode that takes away read permission is
# not given to root, who reads the file anyway
_pc_load_runs_here() {
    local fields=()
    IFS=$'\x1f' read -r -d '' -a fields < <(_pc_load_inputs "$1"; printf '\0') || true
    _pc_have_locale "${fields[4]}" || return 1
    if [ -n "${fields[8]}" ] && [ "$(id -u)" = 0 ]; then
        return 1
    fi
    return 0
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

# Sets up load case $2 in the session directory $1, in the current shell: the globals, the locale and the cache path
_pc_load_setup() {
    local session="$1" index="$2" fields=() path
    IFS=$'\x1f' read -r -d '' -a fields < <(_pc_load_inputs "${index}"; printf '\0') || true
    _pc_globals "${session}" "${fields[0]}"
    PROJECT_CACHE_TTL="${fields[1]}"
    REPO_FULL="${fields[2]}"
    PROJECT_CACHE_VERSION="${fields[3]}"
    if [ -n "${fields[4]}" ]; then
        export LC_ALL="${fields[4]}"
    fi
    path="${session}/project-cache.json"
    if [ -n "${fields[7]}" ]; then
        # The cache path is a symlink; what the case describes is made at its target, in its directory (nothing: a
        # dangling link)
        ln -s "${fields[7]}" "${path}"
        path="${session}/${fields[7]}"
        mkdir -p "${path%/*}"
    fi
    case "${fields[5]}" in
        dir) mkdir -p "${path}" ;;
        fifo) mkfifo "${path}" ;;
        # printf writes a NUL byte the content holds, which a command substitution would drop
        content) printf '%b' "${fields[6]}" > "${path}" ;;
    esac
    if [ -n "${fields[8]}" ]; then
        chmod "${fields[8]}" "${session}/project-cache.json"
    fi
}

# Prints what load_project_cache does with load case $2 (session directory $1): "answers", --now and --ttl, each ended
# by a \x1f, or "not-called" and two empty fields when its arithmetic fails and it does not ask the tool; nothing when
# the case could not be set up
_pc_tool_args() {
    (
        _pc_load_setup "$1" "$2"
        local now ttl
        now=$(date +%s)
        if (( now = now, ttl = PROJECT_CACHE_TTL, 1 )) 2> /dev/null; then
            printf 'answers\x1f%s\x1f%s\x1f' "${now}" "${ttl}"
        else
            printf 'not-called\x1f\x1f\x1f'
        fi
    )
}

# Runs load case $2 in the session directory $1. Prints the project id, a \x1f, the Status field id, a \x1f, the
# option lines sorted bytewise, then a dot and the status; stderr goes to $3.
_pc_load_call() {
    local session="$1" index="$2" status name
    (
        _pc_load_setup "${session}" "${index}"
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

# Succeeds on a tree whose load_project_cache still has its bash answer (before slice 85), which recorded the fixture
_pc_load_has_bash() {
    declare -F _wf_load_project_cache_with_tool > /dev/null
}

# Writes a counting ORCHESTRATOR_CMD to $1: it logs each call's first two words to $2, then runs
# ORCHESTRATOR_PARITY_CMD
_pc_counting_cmd() {
    {
        printf '#!/usr/bin/env bash\ncalls=%q\ntool=%q\n' "$2" "${ORCHESTRATOR_PARITY_CMD}"
        cat << 'EOF'
printf '%s %s\n' "${1:-}" "${2:-}" >> "${calls}"
exec "${tool}" "$@"
EOF
    } > "$1"
    chmod +x "$1"
}

# Runs every load case and prints one line for each whose status or globals differ from the fixture; cases this host
# cannot run (_pc_load_runs_here) are skipped. As the caller set the mode ($2):
#   off    the bash answer (a tree that still has it, ORCHESTRATOR_DOTNET_STATE=0)
#   on     that tree switched on through ORCHESTRATOR_CMD: only the results are compared, as its bash answers whatever
#          the tool does not (that tree passes the raw TTL and reads only the older answer format)
#   tool   a tree without the bash answer: ORCHESTRATOR_CMD (a counting wrapper, $3 its log) must be asked exactly
#          once for each "answers" case and never for a "not-called" one
_check_pc_loads() {
    local root="$1" mode="$2" calls="${3:-}" count index name tool result expected asked before after failures=0
    count=$(jq '.loads | length' "${PROJECT_CACHE_FIXTURE}")
    [ "${count}" -gt 0 ] || return 1
    for ((index = 0; index < count; index++)); do
        _pc_load_runs_here "${index}" || continue
        name=$(_pc_case loads "${index}" '.name')
        tool=$(_pc_case loads "${index}" '.tool')
        expected=$(_pc_case loads "${index}" ' | [.project_id, .status_field_id, .options, .status] | map(tostring) | join("\u001f")')
        before=0
        if [ "${mode}" = tool ]; then
            before=$(grep -c '^state project-cache$' "${calls}" || true)
        fi
        result=$(_pc_load_record "$(_pc_load_call "${root}/session" "${index}" "${root}/load-${mode}-${index}")")
        if [ "${result}" != "${expected}" ]; then
            printf 'load %d (%s): [%s], expected [%s]\n' "${index}" "${name}" "${result}" "${expected}"
            failures=$((failures + 1))
        fi
        if [ "${mode}" = tool ]; then
            after=$(grep -c '^state project-cache$' "${calls}" || true)
            asked=$((after - before))
            if [ "${tool}" = answers ] && [ "${asked}" -ne 1 ]; then
                printf 'load %d (%s): the tool was asked %d times, not once\n' "${index}" "${name}" "${asked}"
                failures=$((failures + 1))
            elif [ "${tool}" = not-called ] && [ "${asked}" -ne 0 ]; then
                printf 'load %d (%s): the tool was asked, not not-called\n' "${index}" "${name}"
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
    _pc_load_has_bash || skip "load_project_cache has no bash answer on this tree: checked through ORCHESTRATOR_PARITY_CMD"
    local root="${BATS_TEST_TMPDIR}/root"
    mkdir -p "${root}"
    ORCHESTRATOR_DOTNET_STATE=0
    run _check_pc_loads "${root}" off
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
    local root="${BATS_TEST_TMPDIR}/root" calls="${BATS_TEST_TMPDIR}/calls"
    mkdir -p "${root}"
    ORCHESTRATOR_DOTNET_STATE=0
    if _pc_load_has_bash; then
        run _check_pc_loads "${root}" off
        [ "${status}" -eq 0 ]
    fi
    run _check_pc_saves "${root}"
    [ "${status}" -eq 0 ]
    if _pc_load_has_bash; then
        ORCHESTRATOR_DOTNET_STATE=1
        ORCHESTRATOR_CMD="${ORCHESTRATOR_PARITY_CMD}"
        run _check_pc_loads "${root}" on
    else
        : > "${calls}"
        _pc_counting_cmd "${BATS_TEST_TMPDIR}/counting-cmd" "${calls}"
        ORCHESTRATOR_CMD="${BATS_TEST_TMPDIR}/counting-cmd"
        run _check_pc_loads "${root}" tool "${calls}"
    fi
    printf '%s\n' "${output}"
    [ "${status}" -eq 0 ]
    ORCHESTRATOR_DOTNET_STATE=1
    ORCHESTRATOR_CMD="${ORCHESTRATOR_PARITY_CMD}"
    run _check_pc_saves "${root}"
    printf '%s\n' "${output}"
    [ "${status}" -eq 0 ]
}

@test "the project cache parity fixture has load cases the tool answers and does not ask it, hits and misses, and saves (#252)" {
    [ "$(jq '[.loads[] | select(.tool == "answers" and .status == 0)] | length' "${PROJECT_CACHE_FIXTURE}")" -gt 0 ]
    [ "$(jq '[.loads[] | select(.tool == "answers" and .status == 1)] | length' "${PROJECT_CACHE_FIXTURE}")" -gt 0 ]
    [ "$(jq '[.loads[] | select(.tool == "not-called")] | length' "${PROJECT_CACHE_FIXTURE}")" -gt 0 ]
    [ "$(jq '[.loads[] | select(.tool != "answers" and .tool != "not-called")] | length' "${PROJECT_CACHE_FIXTURE}")" -eq 0 ]
    [ "$(jq '[.loads[] | select(.status == null or .options == null)] | length' "${PROJECT_CACHE_FIXTURE}")" -eq 0 ]
    # tool_now and tool_ttl: decimal integers bash prints, both null exactly when the tool is not called (a miss)
    [ "$(jq '[.loads[] | select(has("tool_now") and has("tool_ttl") | not)] | length' "${PROJECT_CACHE_FIXTURE}")" -eq 0 ]
    [ "$(jq '[.loads[] | select(.tool == "answers")
        | select([.tool_now, .tool_ttl] | all(type == "string" and test("^(0|-?[1-9][0-9]*)$")) | not)] | length' \
        "${PROJECT_CACHE_FIXTURE}")" -eq 0 ]
    [ "$(jq '[.loads[] | select(.tool == "not-called")
        | select(.tool_now != null or .tool_ttl != null or .status != 1)] | length' "${PROJECT_CACHE_FIXTURE}")" -eq 0 ]
    [ "$(jq '[.saves[] | select(.tool == "answers")] | length' "${PROJECT_CACHE_FIXTURE}")" -gt 0 ]
    [ "$(jq '[.saves[] | select(.tool == "refuses")] | length' "${PROJECT_CACHE_FIXTURE}")" -gt 0 ]
    [ "$(jq '[.saves[] | select(.lines == null or .file == null)] | length' "${PROJECT_CACHE_FIXTURE}")" -eq 0 ]
}

# Rewrites the fixture's recorded results from the shell functions: PROJECT_CACHE_REGENERATE names the file to write.
# Every load case is recorded in its own locale (or the caller's), whether or not this host has it, so run it where
# every locale the cases name is installed.
@test "regenerate the project cache parity fixture when PROJECT_CACHE_REGENERATE is set (#252)" {
    [ -n "${PROJECT_CACHE_REGENERATE:-}" ] || skip "PROJECT_CACHE_REGENERATE is not set"
    _pc_load_has_bash || skip "regenerate on a pre-slice tree: load_project_cache has no bash answer on this tree"
    local root="${BATS_TEST_TMPDIR}/root" count index result loads="${BATS_TEST_TMPDIR}/loads" saves="${BATS_TEST_TMPDIR}/saves"
    local ids options lines file order tool now ttl
    mkdir -p "${root}"
    ORCHESTRATOR_DOTNET_STATE=0
    : > "${loads}"
    count=$(jq '.loads | length' "${PROJECT_CACHE_FIXTURE}")
    for ((index = 0; index < count; index++)); do
        result=$(_pc_load_record "$(_pc_load_call "${root}/session" "${index}" /dev/null)")
        IFS=$'\x1f' read -r -d '' ids options lines file < <(printf '%s\0' "${result}") || true
        tool=""
        IFS=$'\x1f' read -r -d '' tool now ttl < <(_pc_tool_args "${root}/session" "${index}"; printf '\0') || true
        # A case whose setup failed would pass for not-called
        [ -n "${tool}" ] || { printf 'load %d could not be set up\n' "${index}"; return 1; }
        jq -n -c --arg p "${ids}" --arg s "${options}" --arg o "${lines}" --argjson status "${file}" \
            --arg tool "${tool}" --arg now "${now}" --arg ttl "${ttl}" \
            '{tool: $tool, project_id: $p, status_field_id: $s, options: $o, status: $status}
             + if $tool == "answers" then {tool_now: $now, tool_ttl: $ttl} else {tool_now: null, tool_ttl: null} end' \
            >> "${loads}"
    done
    : > "${saves}"
    count=$(jq '.saves | length' "${PROJECT_CACHE_FIXTURE}")
    for ((index = 0; index < count; index++)); do
        result=$(_pc_save_call "${root}/session" "${index}" /dev/null)
        IFS=$'\x1f' read -r -d '' lines file order < <(printf '%s\0' "${result}") || true
        jq -n -c --arg l "${lines}" --arg f "${file}" '{lines: $l, file: $f}' >> "${saves}"
    done
    jq -a --indent 2 --slurpfile l "${loads}" --slurpfile s "${saves}" \
        '.loads |= [to_entries[] | .value + $l[.key]] | .saves |= [to_entries[] | .value + $s[.key]]' \
        "${PROJECT_CACHE_FIXTURE}" > "${PROJECT_CACHE_REGENERATE}"
}
