#!/usr/bin/env bats
# shellcheck disable=SC2329  # date is replaced for the functions under test, which call it
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them

# Golden parity cases for the Workflow project cache in the .NET rewrite (#252): load_project_cache, which asks the
# tool's state project-cache, and save_project_cache, which always asks its save-project-cache since slice 86 of ~108.
# test/fixtures/project-cache-parity.json holds, for each load case, the cache path (absent, or
# its content, a directory, a FIFO, or a symlink to a relative target holding one of those or nothing; optionally
# chmodded), the clock, the raw PROJECT_CACHE_TTL, REPO_FULL, the cache version and the locale (exported as LC_ALL),
# and what the pre-slice load_project_cache (the bash the tool replaced) returned (status) and left in _WF_PROJECT_ID,
# _WF_STATUS_FIELD_ID and _WF_OPTION_IDS (options: "<name>\t<id>\n" lines, sorted bytewise), and what load_project_cache
# passes the tool as --now and --ttl (tool_now, tool_ttl: its own arithmetic, `(( now = now, ttl = PROJECT_CACHE_TTL,
# 1 ))`; both null and the case "not-called" when that fails, a miss without asking the tool; else "answers"); and for
# each save case, the project, its Status field and its options (inserted in that order), the clock, the
# "<name>\t<id>\n" lines the bash before slice 86 passed the tool (its array's order; empty where an option holds a tab
# or a newline), the file it wrote, and what the tool must do the same: stdin, what bash sends it (stdin_format
# "lines": those lines; "marked", where an option holds a tab or a newline: an empty line, then a name line and an id
# line per option, each with a backslash doubled and a newline or tab written as \n or \t), and tool_status, what it
# exits with (0 written, 1 when mkdir -p or the write failed as bash's did, 3 refused). test/fixtures/
# project-cache-save-parity.json holds more save cases, each with the files under a state directory (as
# test/oneshot-state-writes-parity.bats builds them; the session directory is owner/repo in it, made first unless the
# case says no_session_dir), an optional umask, repo and cache_version, and what the function returned (status) and
# left (every path under the state directory afterwards). Every string but the raw inputs (now, ttl, repo,
# cache_version, locale, link, mode, umask) is printf %b text (only \\, \n, \r, \t and \xHH escapes), so a case can
# hold bytes that are not UTF-8, and the fixture stays ASCII. This file checks the shell functions against the
# fixtures, and Credfeto.Orchestrator.State.Tests (src/) asks the tool the same cases. A save case marked "refuses"
# (with why) is one the tool must refuse, exiting 3 and leaving every path as it was: an argument that is not UTF-8,
# or a cache path that is a FIFO with no reader, which bash would block on for ever (bash is never run on those:
# their status is what the function returns when the write fails, and left the files as built).
#
# The load cases were recorded from the bash load_project_cache had before it lost its fallback (slice 85), so the
# switched-off load test and the regenerate test only run on a tree that still has that bash
# (_wf_load_project_cache_with_tool); on a later tree the loads are checked through ORCHESTRATOR_PARITY_CMD only.
#
# The save cases were recorded from the bash save_project_cache had before slice 86 of ~108: on a tree without it they
# are checked through ORCHESTRATOR_PARITY_CMD only (a counting wrapper keeps what bash sends the tool), where the tool
# must exit with tool_status and the function return its status (or what PROJECT_CACHE_SAVE_STATUS_OVERRIDE says).
#
# An associative array's order is bash's own, so the written file (and stdin) is compared byte for byte only where
# this bash lists the options in the recorded order; it is always checked to list them in the order bash passes the
# tool, and bash to send what that order gives.
#
# To regenerate the recorded results after a change to the cases, run the regenerate tests with
# PROJECT_CACHE_REGENERATE (the loads and the saves of project-cache-parity.json; a tree from before slice 85, which
# still has the load's bash) or PROJECT_CACHE_SAVE_REGENERATE (project-cache-save-parity.json; a tree from before slice
# 86, which still has the save's bash) set to the file to write; each keeps the fixture's cases and records what the
# shell returns, sets, passes the tool, writes and leaves.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

PROJECT_CACHE_FIXTURE="${BATS_TEST_DIRNAME}/fixtures/project-cache-parity.json"

# The fixtures whose saves are checked, each in turn as PROJECT_CACHE_FIXTURE
PROJECT_CACHE_SAVE_FIXTURES=("${PROJECT_CACHE_FIXTURE}" "${BATS_TEST_DIRNAME}/fixtures/project-cache-save-parity.json")

# The status a save case must return through the tool: a jq expression over the case (for example
# 'if .tool_status == 0 then 0 else 1 end' once the function fails closed); empty: the recorded status
PROJECT_CACHE_SAVE_STATUS_OVERRIDE=""

# The time a file marked old starts with: 2001-01-01T00:00:00Z
PROJECT_CACHE_OLD_TIME=978307200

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

# Builds save case $2's files under the state directory $1/state, as test/oneshot-state-writes-parity.bats does: the
# session directory owner/repo first unless the case says no_session_dir, then each file (a regular file with its
# content, a directory, a symbolic link, a hard link to another of the files or a FIFO), then the modes, last file
# first, and the times of the files and directories marked old
_pc_save_files() {
    local state_dir="$1/state" index="$2" count file path target modes=() old_dirs=()
    _pc_clear "$1"
    umask 022
    mkdir -p "${state_dir}"
    if [ "$(_pc_case saves "${index}" '.no_session_dir // false')" != true ]; then
        mkdir -p "${state_dir}/owner/repo"
    fi
    count=$(_pc_case saves "${index}" '.files | length')
    for ((file = 0; file < count; file++)); do
        path="${state_dir}/$(_pc_decode "$(_pc_case saves "${index}" ".files[${file}].path")")"
        mkdir -p "${path%/*}"
        if [ "$(_pc_case saves "${index}" ".files[${file}].dir // false")" = true ]; then
            mkdir -p "${path}"
            if [ "$(_pc_case saves "${index}" ".files[${file}].old // false")" = true ]; then
                old_dirs+=("${path}")
            fi
        elif target=$(_pc_case saves "${index}" ".files[${file}].link // empty") && [ -n "${target}" ]; then
            ln -s "$(_pc_decode "${target}")" "${path}"
        elif target=$(_pc_case saves "${index}" ".files[${file}].hardlink // empty") && [ -n "${target}" ]; then
            ln "${state_dir}/$(_pc_decode "${target}")" "${path}"
        elif [ "$(_pc_case saves "${index}" ".files[${file}].fifo // false")" = true ]; then
            mkfifo "${path}"
        else
            # printf writes a NUL byte the content holds, which a command substitution would drop
            printf '%b' "$(_pc_case saves "${index}" ".files[${file}].content")" > "${path}"
            if [ "$(_pc_case saves "${index}" ".files[${file}].old // false")" = true ]; then
                touch -d "@${PROJECT_CACHE_OLD_TIME}" "${path}"
            fi
        fi
        modes=("$(_pc_case saves "${index}" ".files[${file}].mode // empty")" "${path}" "${modes[@]}")
    done
    while [ "${#modes[@]}" -gt 0 ]; do
        [ -z "${modes[0]}" ] || chmod "${modes[0]}" "${modes[1]}"
        modes=("${modes[@]:2}")
    done
    for path in "${old_dirs[@]}"; do
        touch -d "@${PROJECT_CACHE_OLD_TIME}" "${path}"
    done
}

# Removes directory $1 and everything under it, read-only directories included
_pc_clear() {
    [ -e "$1" ] || return 0
    chmod -R u+rwx "$1"
    rm -rf "$1"
}

# Prints every path under directory $1 (links not followed) as one compact JSON array, as
# test/oneshot-state-writes-parity.bats's _state_writes_left does
_pc_left() {
    local path type mode old
    while IFS= read -r -d '' path; do
        type=$(cd "$1" && find "${path}" -maxdepth 0 -printf '%y')
        mode=$(cd "$1" && find "${path}" -maxdepth 0 -printf '%m')
        old=false
        if [ "$(cd "$1" && find "${path}" -maxdepth 0 -printf '%Ts')" = "${PROJECT_CACHE_OLD_TIME}" ]; then
            old=true
        fi
        case "${type}" in
            f)
                jq -n -c --arg path "$(printf '%s' "${path}" | _pc_escape)" --arg mode "$(printf '%04d' "${mode}")" \
                    --arg content "$(_pc_escape < "$1/${path}")" --argjson old "${old}" \
                    '{path: $path, type: "f", mode: $mode, content: $content} + if $old then {old: true} else {} end'
                ;;
            d)
                jq -n -c --arg path "$(printf '%s' "${path}" | _pc_escape)" --arg mode "$(printf '%04d' "${mode}")" \
                    --argjson old "${old}" \
                    '{path: $path, type: "d", mode: $mode} + if $old then {old: true} else {} end'
                ;;
            *)
                jq -n -c --arg path "$(printf '%s' "${path}" | _pc_escape)" --arg type "${type}" \
                    --arg target "$(readlink -n "$1/${path}" | _pc_escape)" \
                    '{path: $path, type: $type, target: $target}'
                ;;
        esac
    done < <(cd "$1" && find . -mindepth 1 -print0 | LC_ALL=C sort -z) | jq -s -c '.'
}

# Succeeds when save case $1 has the files of a state directory (project-cache-save-parity.json), rather than an empty
# session directory of its own
_pc_save_in_state() {
    [ "$(_pc_case saves "$1" ' | has("left")')" = true ]
}

# Prints a line of the marked stdin format for text $1: a backslash doubled, a newline as \n and a tab as \t
_pc_marked_line() {
    local text="${1//\\/\\\\}"
    text="${text//$'\n'/\\n}"
    printf '%s\n' "${text//$'\t'/\\t}"
}

# Prints what bash sends save-project-cache on stdin for _WF_OPTION_IDS in this bash's order: "<name>\t<id>\n" lines,
# or, where a name or id holds a tab or a newline, the marked format (an empty line, then a name line and an id line
# per option)
_pc_expected_stdin() {
    local name marked=0
    for name in "${!_WF_OPTION_IDS[@]}"; do
        case "${name}${_WF_OPTION_IDS[${name}]}" in
            *$'\t'* | *$'\n'*) marked=1 ;;
        esac
    done
    if [ "${marked}" = 0 ]; then
        for name in "${!_WF_OPTION_IDS[@]}"; do
            printf '%s\t%s\n' "${name}" "${_WF_OPTION_IDS[${name}]}"
        done
        return 0
    fi
    printf '\n'
    for name in "${!_WF_OPTION_IDS[@]}"; do
        _pc_marked_line "${name}"
        _pc_marked_line "${_WF_OPTION_IDS[${name}]}"
    done
}

# Runs save case $2 in directory $1 (its session directory $1/session, made afresh, or, for a case with the files of a
# state directory, $1/state/owner/repo over those files, under the case's umask). Prints, each printf %b text and
# ended by a \x1f: the lines the bash before slice 86 gave the tool (_wf_assoc_to_lines; empty when it refused them or
# has gone), the file written (read through the cache path), the option lines of that file in its order, what bash
# sends the tool on stdin for this bash's order of the options (_pc_expected_stdin), then the function's status.
# Its stderr goes to $3. Given $4, the steps that decide the tool's exit (mkdir and its status, and warn) are logged
# there; given $5, the files as built are listed there (_pc_left) before it runs.
_pc_save_call() {
    local root="$1" index="$2" steps_file="${4:-}" before_file="${5:-}" count option lines session status state=0
    if _pc_save_in_state "${index}"; then
        state=1
        _pc_save_files "${root}" "${index}"
        if [ -n "${before_file}" ]; then
            _pc_left "${root}/state" > "${before_file}"
        fi
    fi
    (
        if [ "${state}" = 1 ]; then
            session="${root}/state/owner/repo"
            SESSION_BASE_DIR="${session}"
            REPO_FULL=$(_pc_case saves "${index}" '.repo // "owner/repo"')
            PROJECT_CACHE_VERSION=$(_pc_case saves "${index}" '.cache_version // "2"')
            _PC_NOW=$(_pc_case saves "${index}" '.now')
            date() { printf '%s\n' "${_PC_NOW}"; }
            umask "$(_pc_case saves "${index}" '.umask // "022"')"
        else
            session="${root}/session"
            _pc_globals "${session}" "$(_pc_case saves "${index}" '.now')"
        fi
        _WF_PROJECT_ID=$(_pc_decode "$(_pc_case saves "${index}" '.project_id')")
        _WF_STATUS_FIELD_ID=$(_pc_decode "$(_pc_case saves "${index}" '.status_field_id')")
        _WF_OPTION_IDS=()
        count=$(_pc_case saves "${index}" '.options | length')
        for ((option = 0; option < count; option++)); do
            _WF_OPTION_IDS["$(_pc_decode "$(_pc_case saves "${index}" ".options[${option}][0]")")"]=$(
                _pc_decode "$(_pc_case saves "${index}" ".options[${option}][1]")"
            )
        done
        lines=$(_wf_assoc_to_lines _WF_OPTION_IDS 2> /dev/null) || lines=""
        if [ -n "${steps_file}" ]; then
            mkdir() {
                command mkdir "$@"
                local status=$?
                printf 'mkdir %s\n' "${status}" >> "${steps_file}"
                return "${status}"
            }
            warn() {
                printf 'warn\n' >> "${steps_file}"
                printf '\n! %s\n' "$*" >&2
            }
        fi
        status=0
        save_project_cache || status=$?
        printf '%s' "${lines}${lines:+$'\n'}" | _pc_escape
        printf '\x1f'
        # only a regular file (or a link to one) is read: opening a FIFO with no writer would block for ever
        if [ -f "${session}/project-cache.json" ]; then
            _pc_escape < "${session}/project-cache.json"
            printf '\x1f'
            jq -j '.option_ids | to_entries[] | "\(.key)\t\(.value)\n"' "${session}/project-cache.json" | _pc_escape
        else
            printf '\x1f'
        fi
        printf '\x1f'
        _pc_expected_stdin | _pc_escape
        printf '\x1f%s' "${status}"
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

# The state area's switch, which a tree from before slice 88 of ~108 still has (this tree has none); the name is split
# so it is not mistaken for a use of the switch
_PC_OLD_STATE_SWITCH="ORCHESTRATOR_DOTNET_""STATE"

# Succeeds on a tree whose save_project_cache still has its bash (before slice 86), which tested the switch and
# recorded the saves
_pc_save_has_bash() {
    declare -f save_project_cache | grep -q "${_PC_OLD_STATE_SWITCH}"
}

# Sets the state area's switch to $1 on a tree from before slice 88 of ~108: 0 runs the bash answer or write that tree
# still has, 1 the tool. Changes nothing on this tree, which reads no switch.
_pc_old_state_switch() {
    printf -v "${_PC_OLD_STATE_SWITCH}" '%s' "$1"
}

# Writes a counting ORCHESTRATOR_CMD to $1: it logs each call's first two words to $2, then runs
# ORCHESTRATOR_PARITY_CMD; a save-project-cache call has its stdin kept in $2.stdin and its exit status logged after
# the two words
_pc_counting_cmd() {
    {
        printf '#!/usr/bin/env bash\ncalls=%q\ntool=%q\n' "$2" "${ORCHESTRATOR_PARITY_CMD}"
        cat << 'EOF'
if [ "${2:-}" = save-project-cache ]; then
    cat > "${calls}.stdin"
    "${tool}" "$@" < "${calls}.stdin"
    status=$?
    printf '%s %s %s\n' "${1:-}" "${2:-}" "${status}" >> "${calls}"
    exit "${status}"
fi
printf '%s %s\n' "${1:-}" "${2:-}" >> "${calls}"
exec "${tool}" "$@"
EOF
    } > "$1"
    chmod +x "$1"
}

# Runs every load case and prints one line for each whose status or globals differ from the fixture; cases this host
# cannot run (_pc_load_runs_here) are skipped. As the caller set the mode ($2):
#   off    the bash answer (a tree that still has it, its state switch off: _pc_old_state_switch 0)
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

# Runs every save case of PROJECT_CACHE_FIXTURE with the bash from before slice 86 (switched off) but the ones bash
# blocks on, and prints one line for each whose file differs from the fixture (where this bash lists the options in
# the recorded order) or lists the options in another order than bash passes the tool, or, for a case with the files
# of a state directory, whose status or files left differ.
_check_pc_saves() {
    local root="$1" count index name result lines file order stdin status failures=0
    count=$(jq '.saves | length' "${PROJECT_CACHE_FIXTURE}")
    [ "${count}" -gt 0 ] || return 1
    for ((index = 0; index < count; index++)); do
        [[ "$(_pc_case saves "${index}" '.why // ""')" != "bash blocks"* ]] || continue
        name=$(_pc_case saves "${index}" '.name')
        result=$(_pc_save_call "${root}" "${index}" "${root}/save-${index}")
        IFS=$'\x1f' read -r -d '' lines file order stdin status < <(printf '%s\0' "${result}") || true
        if [ "${lines}" = "$(_pc_case saves "${index}" '.lines')" ] && [ "${file}" != "$(_pc_case saves "${index}" '.file')" ]; then
            printf 'save %d (%s): wrote [%s], expected [%s]\n' "${index}" "${name}" "${file}" \
                "$(_pc_case saves "${index}" '.file')"
            failures=$((failures + 1))
        fi
        # A file written (and readable) lists the options in bash's order, each text as jq reads it
        if [ -n "${lines}" ] && [ -n "${file}" ] && [ "$(_pc_case saves "${index}" '.tool_status')" = 0 ] &&
            [ "${order}" != "$(printf '%b' "${lines}" | jq -R -s -j . | _pc_escape)" ]; then
            printf 'save %d (%s): the file lists [%s], bash passes [%s]\n' "${index}" "${name}" "${order}" "${lines}"
            failures=$((failures + 1))
        fi
        if _pc_save_in_state "${index}"; then
            if [ "${status}" != "$(_pc_case saves "${index}" '.status')" ]; then
                printf 'save %d (%s): returned %s, expected %s\n' "${index}" "${name}" "${status}" \
                    "$(_pc_case saves "${index}" '.status')"
                failures=$((failures + 1))
            fi
            # Only where this bash orders the options as the recording did
            if [ "${stdin}" = "$(_pc_case saves "${index}" '.stdin')" ] &&
                [ "$(_pc_left "${root}/state")" != "$(_pc_case saves "${index}" '.left | tojson')" ]; then
                printf 'save %d (%s): left %s, expected %s\n' "${index}" "${name}" "$(_pc_left "${root}/state")" \
                    "$(_pc_case saves "${index}" '.left | tojson')"
                failures=$((failures + 1))
            fi
        fi
    done
    _pc_clear "${root}"
    [ "${failures}" -eq 0 ]
}

# Runs every save case of PROJECT_CACHE_FIXTURE through the tool (ORCHESTRATOR_CMD, the counting wrapper logging to
# $2) and prints one line for each way it differs from the fixture: bash must send the tool what this bash's order of
# the options gives in the case's stdin_format, the tool must exit with tool_status, a "refuses" case must leave every
# path as it was built, and an "answers" case must write the recorded file and, with the files of a state directory,
# return its status (PROJECT_CACHE_SAVE_STATUS_OVERRIDE) and leave left, where this bash orders the options as the
# recording did.
_check_pc_saves_tool() {
    local root="$1" calls="$2" count index name tool first result lines file order stdin status sent exits failures=0
    local expected_status
    count=$(jq '.saves | length' "${PROJECT_CACHE_FIXTURE}")
    [ "${count}" -gt 0 ] || return 1
    for ((index = 0; index < count; index++)); do
        name=$(_pc_case saves "${index}" '.name')
        tool=$(_pc_case saves "${index}" '.tool')
        first=$(($(wc -l < "${calls}") + 1))
        printf 'none' > "${calls}.stdin"
        result=$(_pc_save_call "${root}" "${index}" "${root}/save-${index}" "" "${root}/before")
        IFS=$'\x1f' read -r -d '' lines file order stdin status < <(printf '%s\0' "${result}") || true
        exits=$(tail -n "+${first}" "${calls}" | awk '$1 == "state" && $2 == "save-project-cache" { n++; m = $3 }
            END { printf "%s", (n == 1 ? m : (n ? "called " n " times" : "not called")) }')
        if [ "${exits}" != "$(_pc_case saves "${index}" '.tool_status')" ]; then
            printf 'save %d (%s): the tool exited %s, expected %s\n' "${index}" "${name}" "${exits}" \
                "$(_pc_case saves "${index}" '.tool_status')"
            failures=$((failures + 1))
        fi
        sent=$(_pc_escape < "${calls}.stdin")
        if [ "${sent}" != "${stdin}" ]; then
            printf 'save %d (%s): bash sent [%s], expected [%s]\n' "${index}" "${name}" "${sent}" "${stdin}"
            failures=$((failures + 1))
        fi
        if [ "${tool}" = refuses ]; then
            if _pc_save_in_state "${index}" && [ "$(_pc_left "${root}/state")" != "$(cat "${root}/before")" ]; then
                printf 'save %d (%s): refused, but left %s, not the files as built %s\n' "${index}" "${name}" \
                    "$(_pc_left "${root}/state")" "$(cat "${root}/before")"
                failures=$((failures + 1))
            fi
            continue
        fi
        # The rest only where this bash orders the options as the recording did
        [ "${stdin}" = "$(_pc_case saves "${index}" '.stdin')" ] || continue
        if [ "${file}" != "$(_pc_case saves "${index}" '.file')" ]; then
            printf 'save %d (%s): wrote [%s], expected [%s]\n' "${index}" "${name}" "${file}" \
                "$(_pc_case saves "${index}" '.file')"
            failures=$((failures + 1))
        fi
        _pc_save_in_state "${index}" || continue
        expected_status=$(_pc_case saves "${index}" " | ${PROJECT_CACHE_SAVE_STATUS_OVERRIDE:-.status}")
        if [ "${status}" != "${expected_status}" ]; then
            printf 'save %d (%s): returned %s, expected %s\n' "${index}" "${name}" "${status}" "${expected_status}"
            failures=$((failures + 1))
        fi
        if [ "$(_pc_left "${root}/state")" != "$(_pc_case saves "${index}" '.left | tojson')" ]; then
            printf 'save %d (%s): left %s, expected %s\n' "${index}" "${name}" "$(_pc_left "${root}/state")" \
                "$(_pc_case saves "${index}" '.left | tojson')"
            failures=$((failures + 1))
        fi
    done
    _pc_clear "${root}"
    [ "${failures}" -eq 0 ]
}

@test "load_project_cache returns and sets what the fixture records for every project cache parity case (#252)" {
    _pc_load_has_bash || skip "load_project_cache has no bash answer on this tree: checked through ORCHESTRATOR_PARITY_CMD"
    local root="${BATS_TEST_TMPDIR}/root"
    mkdir -p "${root}"
    _pc_old_state_switch 0
    run _check_pc_loads "${root}" off
    printf '%s\n' "${output}"
    [ "${status}" -eq 0 ]
}

@test "save_project_cache writes what the fixture records, its options in the order bash passes the tool (#252)" {
    _pc_save_has_bash || skip "save_project_cache has no bash on this tree: checked through ORCHESTRATOR_PARITY_CMD"
    [ "$(id -u)" != 0 ] || skip "permissions do not apply to root"
    local root="${BATS_TEST_TMPDIR}/root"
    mkdir -p "${root}"
    _pc_old_state_switch 0
    for PROJECT_CACHE_FIXTURE in "${PROJECT_CACHE_SAVE_FIXTURES[@]}"; do
        run _check_pc_saves "${root}"
        printf '%s\n' "${output}"
        [ "${status}" -eq 0 ]
    done
}

# The end-to-end check the plan asks for before each phase's PR: the same cases through the freshly built tool, given
# as ORCHESTRATOR_PARITY_CMD (for example a wrapper running the Release build of src/Credfeto.Orchestrator.Cmd).
# Skipped when it is not set, as in CI, which has no tool on PATH.
@test "every project cache parity case returns, sets and writes the same through ORCHESTRATOR_CMD when switched on (#252)" {
    [ -n "${ORCHESTRATOR_PARITY_CMD:-}" ] || skip "ORCHESTRATOR_PARITY_CMD is not set"
    local root="${BATS_TEST_TMPDIR}/root" calls="${BATS_TEST_TMPDIR}/calls"
    mkdir -p "${root}"
    _pc_old_state_switch 0
    if _pc_load_has_bash; then
        run _check_pc_loads "${root}" off
        [ "${status}" -eq 0 ]
    fi
    if _pc_load_has_bash; then
        _pc_old_state_switch 1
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
    # The saves: in bash on a tree that still has it, else through the tool
    if _pc_save_has_bash; then
        return 0
    fi
    [ "$(id -u)" != 0 ] || skip "permissions do not apply to root"
    : > "${calls}"
    _pc_counting_cmd "${BATS_TEST_TMPDIR}/counting-cmd" "${calls}"
    ORCHESTRATOR_CMD="${BATS_TEST_TMPDIR}/counting-cmd"
    for PROJECT_CACHE_FIXTURE in "${PROJECT_CACHE_SAVE_FIXTURES[@]}"; do
        run _check_pc_saves_tool "${root}" "${calls}"
        printf '%s %s\n' "${PROJECT_CACHE_FIXTURE##*/}" "${output}"
        [ "${status}" -eq 0 ]
    done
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
    [ "$(jq -s '[.[].saves[] | select(.tool == "answers")] | length' "${PROJECT_CACHE_SAVE_FIXTURES[@]}")" -gt 0 ]
    [ "$(jq -s '[.[].saves[] | select(.tool == "refuses")] | length' "${PROJECT_CACHE_SAVE_FIXTURES[@]}")" -gt 0 ]
    [ "$(jq -s '[.[].saves[] | select(.lines == null or .file == null or .stdin == null)] | length' \
        "${PROJECT_CACHE_SAVE_FIXTURES[@]}")" -eq 0 ]
    # What the tool exits with, the stdin format bash sends it, and why it refuses
    [ "$(jq -s '[.[].saves[] | select((.tool_status | IN(0, 1, 3) | not)
        or (.stdin_format | IN("lines", "marked") | not)
        or ((.tool == "refuses") != (.tool_status == 3)) or (.tool == "refuses" and (.why // "") == "")
        or ((.stdin_format == "marked") != (.stdin | startswith("\\n"))))] | length' \
        "${PROJECT_CACHE_SAVE_FIXTURES[@]}")" -eq 0 ]
    # The saves with the files of a state directory record what the function returned and left
    [ "$(jq -s '[.[].saves[] | select(has("files") and (.status == null or .left == null))] | length' \
        "${PROJECT_CACHE_SAVE_FIXTURES[@]}")" -eq 0 ]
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
    _pc_old_state_switch 0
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
        result=$(_pc_save_call "${root}" "${index}" /dev/null)
        IFS=$'\x1f' read -r -d '' lines file order < <(printf '%s\0' "${result}") || true
        jq -n -c --arg l "${lines}" --arg f "${file}" '{lines: $l, file: $f}' >> "${saves}"
    done
    jq -a --indent 2 --slurpfile l "${loads}" --slurpfile s "${saves}" \
        '.loads |= [to_entries[] | .value + $l[.key]] | .saves |= [to_entries[] | .value + $s[.key]]' \
        "${PROJECT_CACHE_FIXTURE}" > "${PROJECT_CACHE_REGENERATE}"
}

# Rewrites project-cache-save-parity.json's recorded results from the bash save_project_cache had before slice 86 of
# ~108 (PROJECT_CACHE_SAVE_REGENERATE names the file to write): the lines, file, status and files left, stdin and its
# format (_pc_expected_stdin), and tool_status from the steps bash ran: 3 for a case the tool refuses, 1 when mkdir -p
# failed or the write did (save_project_cache warned), else 0. The cases bash blocks on keep their recorded results.
@test "regenerate the project cache save parity fixture when PROJECT_CACHE_SAVE_REGENERATE is set (#252)" {
    [ -n "${PROJECT_CACHE_SAVE_REGENERATE:-}" ] || skip "PROJECT_CACHE_SAVE_REGENERATE is not set"
    _pc_save_has_bash || skip "regenerate on a tree from before slice 86 of ~108: save_project_cache has no bash here"
    [ "$(id -u)" != 0 ] || skip "permissions do not apply to root"
    local root="${BATS_TEST_TMPDIR}/root" count index result results="${BATS_TEST_TMPDIR}/saves"
    local steps="${BATS_TEST_TMPDIR}/steps" lines file order stdin status tool_status format
    PROJECT_CACHE_FIXTURE="${PROJECT_CACHE_SAVE_FIXTURES[1]}"
    _pc_old_state_switch 0
    : > "${results}"
    count=$(jq '.saves | length' "${PROJECT_CACHE_FIXTURE}")
    for ((index = 0; index < count; index++)); do
        if [[ "$(_pc_case saves "${index}" '.why // ""')" == "bash blocks"* ]]; then
            jq -c --argjson i "${index}" '.saves[$i] | {lines, file, status, left, tool_status, stdin_format, stdin}' \
                "${PROJECT_CACHE_FIXTURE}" >> "${results}"
            continue
        fi
        : > "${steps}"
        result=$(LC_ALL=C.UTF-8 _pc_save_call "${root}" "${index}" /dev/null "${steps}")
        IFS=$'\x1f' read -r -d '' lines file order stdin status < <(printf '%s\0' "${result}") || true
        tool_status=0
        if [ "$(_pc_case saves "${index}" '.tool')" = refuses ]; then
            tool_status=3
        elif grep -q -e '^warn' -e '^mkdir [1-9]' "${steps}"; then
            tool_status=1
        fi
        format=lines
        if [ "${stdin:0:2}" = '\n' ]; then
            format=marked
        fi
        jq -n -c --arg l "${lines}" --arg f "${file}" --argjson status "${status}" \
            --argjson left "$(_pc_left "${root}/state")" --argjson t "${tool_status}" --arg format "${format}" \
            --arg stdin "${stdin}" \
            '{lines: $l, file: $f, status: $status, left: $left, tool_status: $t, stdin_format: $format,
              stdin: $stdin}' \
            >> "${results}"
    done
    _pc_clear "${root}"
    jq -a --indent 2 --slurpfile s "${results}" '.saves |= [to_entries[] | .value + $s[.key]]' \
        "${PROJECT_CACHE_FIXTURE}" > "${PROJECT_CACHE_SAVE_REGENERATE}"
}
