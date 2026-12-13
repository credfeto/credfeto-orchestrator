#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2329  # stand-in functions are called by the lib/state functions under test

# Golden parity cases for the lib/state writes in the .NET rewrite (#252). test/fixtures/state-writes-parity.json,
# test/fixtures/state-writes-steps-parity.json (more cases of the writes that always ask the tool since slice 86 of
# ~108, in a file of their own for the commit hook's size cap), test/fixtures/state-writes-records-parity.json (edge
# cases of the record writes that always ask the tool since slice 87 of ~108), test/fixtures/state-dirs-parity.json
# (the per-item state directories) and test/fixtures/state-dirs-steps-parity.json (edge cases of the directory steps,
# which always ask the tool since slice 88 of ~108) hold, for each case, the lib/state function, its arguments, the
# umask it runs under (022 unless given), the directory it runs in (cwd, a path under ORCHESTRATOR_STATE_DIR, for
# relative arguments; the bats working directory unless given),
# the files it finds under ORCHESTRATOR_STATE_DIR (each a regular file with its content and mode, a directory
# with its mode, a symbolic link, a hard link to another of the files or, with fifo, a FIFO; owner/repo, which is
# SESSION_BASE_DIR, is made first unless the case says
# no_session_dir; a regular file or directory marked old has its times set to 2001-01-01, a directory's once
# every file is made), the globals it reads, and what it printed (stdout), returned (status) and left behind (left:
# every path under ORCHESTRATOR_STATE_DIR afterwards, with its type (f, d or l), the mode of a file or directory, the
# content of a file and the target of a link, and old on a file or directory whose modification time is still
# 2001-01-01, so a touch shows). @STATE@ in an argument stands for the state directory's path, as does @STATE@ in the
# recorded stdout. The globals PARITY_IMAGE_SHA (printf %b text),
# PARITY_DAY and PARITY_NOW stand in for current_agent_image_sha, orchestrator_today and date -Iseconds, and a TZ
# global is exported, so date and the tool both see it (the digest cases' time zones); a case with date_rejects is
# only checked where date, in that time zone, rejects that day as the recording host's did (older coreutils move a
# skipped midnight instead); a case with a locale runs once, with LC_ALL exported as that locale, where the host has
# it. Arguments,
# contents, link targets and the recorded stdout are printf %b text (only \\, \n, \r, \t and \xHH escapes), so a case
# can hold bytes that are not UTF-8, and the fixture stays ASCII. Every case runs in C.UTF-8 and en_GB.UTF-8. This file
# checks the shell functions against the fixture, and Credfeto.Orchestrator.State.Tests (src/) builds the same files,
# asks the tool's writes and checks them against the same file. A case marked "refuses" is one the tool must refuse
# (or fail on without touching anything), so bash writes it.
#
# daily_digest_first_due_day always asks the tool since slice 84 of ~107 deleted its bash (STATE_WRITES_TOOL_READS):
# its cases hold what bash printed, returned and left behind before that slice, they run only through the tool (the
# switched-on test, given ORCHESTRATOR_PARITY_CMD), where the tool must answer each "answers" case and give no answer
# (the read returns 2, unknown) for any other, and regenerating keeps their recorded results as they are.
#
# The writes of STATE_WRITES_TOOL_WRITES always ask the tool since slice 86 of ~108 (STATE_WRITES_RECORD_WRITES since
# slice 87, STATE_WRITES_DIR_WRITES since slice 88) deleted their bash: their cases hold what that bash printed,
# returned and left behind, and tool_status, what the tool must exit with for the same steps (0 when every step bash
# took succeeded, 1 when one failed as bash's did, the highest over a function's calls; null when bash took no step
# the tool takes, so the tool is not asked; link-pivot-dir always 0, as the function always ran to its end). A case of
# link_pivot_pr_item_dir and its two callers also holds tool_stdout, the words link-pivot-dir must print, one per line,
# for the lines bash showed (issue-dir-failed, activity-failed, kept, remove-failed, link-failed; "" for none). A
# case marked "refuses" (with why) is one the tool must refuse, exiting 3 and leaving every path as it was: an argument
# that is not UTF-8, a write bash would block on for ever (a `>` or `>>` onto a FIFO with no reader: bash is never run
# on those, their stdout and status are what the function gives when that write fails and left is the files as built),
# for the prune, a day or retention period date -d is not given by lib/state, or, for the pull durations, a history
# size other than a plain positive number (lib/globals fixes it at 10). On a tree without that bash they run only
# through the tool (the switched-on test), which must
# exit with tool_status, print stdout, return the status (or what STATE_WRITES_STATUS_OVERRIDES says) and leave left.
#
# To regenerate the recorded results after a change to the cases, run the last test with STATE_WRITES_PARITY_REGENERATE
# set to a directory, on a tree from before slice 88 of ~108 (e2fee11b); it writes each fixture there under its own
# name, keeping its cases and recording what the shell prints, returns and leaves behind, and the tool_status (and
# tool_stdout) of each STATE_WRITES_TOOL_WRITES case from the steps bash ran and the lines it showed. A case whose
# function has no bash on that tree (slice 86's and 87's writes on e2fee11b) keeps its recorded results.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# The fixtures, each run in turn as STATE_WRITES_FIXTURE
STATE_WRITES_FIXTURES=("${BATS_TEST_DIRNAME}/fixtures/state-writes-parity.json"
    "${BATS_TEST_DIRNAME}/fixtures/state-writes-steps-parity.json"
    "${BATS_TEST_DIRNAME}/fixtures/state-writes-records-parity.json"
    "${BATS_TEST_DIRNAME}/fixtures/state-dirs-parity.json"
    "${BATS_TEST_DIRNAME}/fixtures/state-dirs-steps-parity.json")
STATE_WRITES_FIXTURE="${STATE_WRITES_FIXTURES[0]}"

# 0 while _check_state_writes_cases runs the cases whose function has bash on this tree through that bash, 1 while it
# runs the others through ORCHESTRATOR_CMD (the tests' "switched on" pass, named after the ORCHESTRATOR_DOTNET_STATE
# switch, which slice 88 of ~108 deleted: the harness sets it only on an older tree, in _state_writes_call)
STATE_WRITES_THROUGH_TOOL=0

# The time a file marked old starts with: 2001-01-01T00:00:00Z
STATE_WRITES_OLD_TIME=978307200

# Every lib/state function the cases call
STATE_WRITES_FUNCTIONS=(save_infra_failure_count save_pr_invocation_counts save_issue_invocation_counts
    save_env_unblock_attempts save_rate_limit save_precheck_result save_last_diagnostic mark_issue_plan_block
    mark_issue_blocked_replan mark_background_stall mark_env_unblock_cap_notified mark_capped_block_for_forgiveness
    clear_infra_failure_count clear_preflight_failure clear_runaway_blocked_marker clear_issue_plan_block_marker
    clear_issue_blocked_replan_marker clear_background_stall_marker clear_last_diagnostic clear_blocked_marker
    reset_env_unblock_attempts rearm_closed_issue_markers clear_owner_rate_limit record_pull_duration
    append_session_denials_line record_preflight_failure daily_digest_first_due_day save_daily_digest_marker
    prune_session_denials_files ensure_item_state_dir link_pivot_pr_item_dir link_pivot_pr_transcripts
    link_pivot_pr_codegraph_index)

# The functions among STATE_WRITES_FUNCTIONS that always ask the tool, with no bash to compare against
STATE_WRITES_TOOL_READS=(daily_digest_first_due_day)

# Returns 0 when case $1's function is one of STATE_WRITES_TOOL_READS
_state_writes_tool_read() {
    [[ " ${STATE_WRITES_TOOL_READS[*]} " == *" $(_state_writes_case "$1" '.function') "* ]]
}

# The record writes among STATE_WRITES_FUNCTIONS that always ask the tool since slice 87 of ~108, with no bash
STATE_WRITES_RECORD_WRITES=(save_precheck_result save_last_diagnostic record_pull_duration record_preflight_failure
    append_session_denials_line)

# The directory functions among STATE_WRITES_FUNCTIONS that always ask the tool since slice 88 of ~108, with no bash
# (ensure-item-dir, and link-pivot-dir through link_pivot_pr_item_dir)
STATE_WRITES_DIR_WRITES=(ensure_item_state_dir link_pivot_pr_item_dir link_pivot_pr_transcripts
    link_pivot_pr_codegraph_index)

# The functions among STATE_WRITES_FUNCTIONS whose writes always ask the tool (since slice 86 of ~108,
# STATE_WRITES_RECORD_WRITES since slice 87 and STATE_WRITES_DIR_WRITES since slice 88), with no bash
STATE_WRITES_TOOL_WRITES=(save_infra_failure_count save_pr_invocation_counts save_issue_invocation_counts
    save_env_unblock_attempts save_rate_limit clear_owner_rate_limit mark_capped_block_for_forgiveness
    mark_env_unblock_cap_notified mark_issue_plan_block mark_issue_blocked_replan mark_background_stall
    clear_infra_failure_count clear_preflight_failure clear_runaway_blocked_marker reset_env_unblock_attempts
    clear_issue_plan_block_marker clear_issue_blocked_replan_marker clear_background_stall_marker clear_last_diagnostic
    clear_blocked_marker rearm_closed_issue_markers save_daily_digest_marker prune_session_denials_files
    "${STATE_WRITES_RECORD_WRITES[@]}" "${STATE_WRITES_DIR_WRITES[@]}")

# The tool commands those functions run
STATE_WRITES_TOOL_COMMANDS=(save-infra-failures save-invocations save-env-unblock-attempts save-rate-limit
    clear-rate-limit mark clear save-digest-marker prune-session-denials save-precheck-result save-last-diagnostic
    record-pull-duration record-preflight-failure append-session-denials ensure-item-dir link-pivot-dir)

# The status a STATE_WRITES_TOOL_WRITES case must return through the tool, by function: a jq expression over the case
# (for example 'if .tool_status == 1 then 1 else .status end' for a function that now fails closed where its write
# fails); a function not listed must return the recorded status
declare -gA STATE_WRITES_STATUS_OVERRIDES=(
    [clear_runaway_blocked_marker]='if (.tool_status // 0) == 0 then .status else 1 end'
    [mark_issue_blocked_replan]='if (.tool_status // 0) == 0 then .status else 1 end'
    [mark_env_unblock_cap_notified]='if (.tool_status // 0) == 0 then .status else 1 end'
    # SLICE-88-STATUS-OVERRIDES: one line per STATE_WRITES_DIR_WRITES function whose return status changes in slice 88
    # of ~108 (from agent C's report), for example
    #   [ensure_item_state_dir]='if (.tool_status // 0) == 0 then .status else 1 end'
)

# Prints the files STATE_WRITES_TOOL_WRITES case $1 must leave through the tool, as JSON: $3 (its recorded left, or the
# files as built for a refused case), except that save_last_diagnostic asks state clear for its marker when the tool
# does not write it (slice 87 of ~108, so that an earlier session's diagnostic is never shown as the latest): when that
# clear exited 0 (the last line of the counting wrapper's log $2), the .last-diagnostic path is gone and its directory's
# time has moved
_state_writes_expected_left() {
    if [ "$(_state_writes_case "$1" '.function')" = save_last_diagnostic ] \
        && [ "$(_state_writes_case "$1" '.tool_status // 0')" != 0 ] \
        && tail -n 1 "$2" | grep -qx 'state clear 0'; then
        jq -c '[.[] | select(.path | endswith(".last-diagnostic")) | .path | sub("/[^/]*$"; "")] as $moved
            | [.[] | select(.path | endswith(".last-diagnostic") | not)
                | if (.path | IN($moved[])) then del(.old) else . end]' <<< "$3"
        return
    fi
    printf '%s' "$3"
}

# Returns 0 when case $1's function is one of STATE_WRITES_TOOL_WRITES
_state_writes_tool_write() {
    [[ " ${STATE_WRITES_TOOL_WRITES[*]} " == *" $(_state_writes_case "$1" '.function') "* ]]
}

# Returns 0 when case $1 is a write bash would block on for ever (a FIFO with no reader), which bash is never run on
_state_writes_bash_blocks() {
    [[ "$(_state_writes_case "$1" '.why // ""')" == "bash blocks"* ]]
}

# Succeeds on a tree whose slice 86 STATE_WRITES_TOOL_WRITES still have their bash (before slice 86 of ~108), which
# recorded their cases
_state_writes_have_bash_writes() {
    declare -f save_infra_failure_count | grep -q ORCHESTRATOR_DOTNET_STATE
}

# Succeeds on a tree whose STATE_WRITES_RECORD_WRITES still have their bash (before slice 87 of ~108, 668071ba or
# earlier), which recorded their cases
_state_writes_have_record_bash() {
    declare -f save_precheck_result | grep -q ORCHESTRATOR_DOTNET_STATE
}

# Succeeds on a tree whose STATE_WRITES_DIR_WRITES still have their bash (before slice 88 of ~108, e2fee11b or
# earlier), which recorded their cases; there the switch decides, so the harness turns it off for every call
# (_state_writes_call), and after that slice, with no switch left, it sets nothing
_state_writes_have_dir_bash() {
    declare -f ensure_item_state_dir | grep -q ORCHESTRATOR_DOTNET_STATE
}

# Returns 0 when case $1's function is one of STATE_WRITES_DIR_WRITES
_state_writes_dir_write() {
    [[ " ${STATE_WRITES_DIR_WRITES[*]} " == *" $(_state_writes_case "$1" '.function') "* ]]
}

# Returns 0 when case $1's function asks link-pivot-dir (link_pivot_pr_item_dir and its two callers)
_state_writes_link_pivot() {
    [[ "$(_state_writes_case "$1" '.function')" == link_pivot_pr_* ]]
}

# Succeeds when this tree has the bash of STATE_WRITES_TOOL_WRITES case $1's function
_state_writes_case_has_bash() {
    if _state_writes_dir_write "$1"; then
        _state_writes_have_dir_bash
    elif [[ " ${STATE_WRITES_RECORD_WRITES[*]} " == *" $(_state_writes_case "$1" '.function') "* ]]; then
        _state_writes_have_record_bash
    else
        _state_writes_have_bash_writes
    fi
}

# Prints the status case $1 must return through the tool: its recorded status, or what STATE_WRITES_STATUS_OVERRIDES
# gives for its function
_state_writes_expected_status() {
    local function
    function=$(_state_writes_case "$1" '.function')
    _state_writes_case "$1" " | ${STATE_WRITES_STATUS_OVERRIDES[${function}]:-.status}"
}

# Succeeds when the host has locale $1 (C and POSIX always; en_GB.UTF-8 as en_GB.utf8 and so on)
_state_writes_have_locale() {
    local wanted
    case "$1" in
        C | POSIX) return 0 ;;
    esac
    wanted=$(printf '%s' "$1" | tr '[:upper:]' '[:lower:]' | tr -d -- '-')
    locale -a 2> /dev/null | tr '[:upper:]' '[:lower:]' | tr -d -- '-' | grep -qxF -- "${wanted}"
}

# The word link-pivot-dir prints for a line link_pivot_pr_item_dir shows with text $*, or 0 for any other line
_state_writes_word() {
    case "$*" in
        "Failed to create "*) printf 'issue-dir-failed' ;;
        "Failed to record pivot activity "*) printf 'activity-failed' ;;
        "Failed to remove empty "*) printf 'remove-failed' ;;
        "Failed to link PR "*) printf 'link-failed' ;;
        "PR #"*" already has "*) printf 'kept' ;;
        *) printf '0' ;;
    esac
}

# Replaces mkdir, chmod, touch, find, rmdir, ln, rm, mv and date (but for date -Iseconds) with functions that run the
# command and append its name and status to $1, one line each, for _state_writes_tool_status, and warn and info with
# ones that log "warn <word>" or "info <word>" first (_state_writes_word), for _state_writes_tool_stdout
_state_writes_log_steps() {
    _STATE_WRITES_STEPS="$1"
    eval "$(declare -f warn | sed '1s/^warn /_state_writes_warn /')"
    eval "$(declare -f info | sed '1s/^info /_state_writes_info /')"
    warn() {
        printf 'warn %s\n' "$(_state_writes_word "$*")" >> "${_STATE_WRITES_STEPS}"
        _state_writes_warn "$@"
    }
    info() {
        printf 'info %s\n' "$(_state_writes_word "$*")" >> "${_STATE_WRITES_STEPS}"
        _state_writes_info "$@"
    }
    mkdir() {
        command mkdir "$@"
        _state_writes_step mkdir "$?"
    }
    chmod() {
        command chmod "$@"
        _state_writes_step chmod "$?"
    }
    find() {
        command find "$@"
        _state_writes_step find "$?"
    }
    rmdir() {
        command rmdir "$@"
        _state_writes_step rmdir "$?"
    }
    ln() {
        command ln "$@"
        _state_writes_step ln "$?"
    }
    touch() {
        command touch "$@"
        _state_writes_step touch "$?"
    }
    rm() {
        command rm "$@"
        _state_writes_step rm "$?"
    }
    mv() {
        command mv "$@"
        _state_writes_step mv "$?"
    }
    date() {
        if [ "$*" = -Iseconds ]; then
            printf '%s\n' "${PARITY_NOW:-}"
        else
            command date "$@"
            _state_writes_step date "$?"
        fi
    }
}

# Appends step $1's status $2 to the step log, and returns $2
_state_writes_step() {
    printf '%s %s\n' "$1" "$2" >> "${_STATE_WRITES_STEPS}"
    return "$2"
}

# Prints what the tool must exit with for STATE_WRITES_TOOL_WRITES case $1, which bash ran with status $2 and the
# steps logged in $3, by the tool's rules for each command: 3 for a case it refuses; for the counters, the rate limit
# and the digest marker 1 when mkdir -p or the write failed (bash died, or the marker's group failed), else 0; for a
# mark 1 when touch failed (mkdir -p's failure is ignored); for a clear 1 when an rm -f failed; for the prune 1 when
# the cutoff date or an rm -f failed; for the precheck result, the last diagnostic and the session-denials line 1 when
# the write failed (bash warned: each warns exactly when its `>`, `>>` or mv -f failed; mkdir -p's failure is
# ignored); for the pull durations and the pre-flight record 1 when the function failed (mkdir -p, the arithmetic, the
# write or the mv), else 0; for ensure-item-dir 1 when mkdir -p or a chmod failed, else 0; for link-pivot-dir 0 (the
# function always ran to its end); null when bash ran no step the tool takes (a capped-block mark for an item under its
# caps), as then the tool is not asked
_state_writes_tool_status() {
    local index="$1" status="$2" steps="$3"
    if [ "$(_state_writes_case "${index}" '.tool')" = refuses ]; then
        printf '3'
        return 0
    fi
    case "$(_state_writes_case "${index}" '.function')" in
        ensure_item_state_dir)
            awk '($1 == "mkdir" || $1 == "chmod") && $2 != 0 { f = 1 } END { printf "%s", f + 0 }' "${steps}"
            ;;
        link_pivot_pr_*)
            printf '0'
            ;;
        mark_*)
            awk '$1 == "touch" { s = ($2 == 0 ? 0 : 1) } END { printf "%s", (s == "" ? "null" : s) }' "${steps}"
            ;;
        clear_* | reset_env_unblock_attempts | rearm_closed_issue_markers)
            awk '$1 == "rm" { n++; if ($2 != 0) f = 1 } END { printf "%s", (n ? f + 0 : "null") }' "${steps}"
            ;;
        prune_session_denials_files)
            awk '($1 == "date" || $1 == "rm") && $2 != 0 { f = 1 } END { printf "%s", f + 0 }' "${steps}"
            ;;
        save_precheck_result | save_last_diagnostic | append_session_denials_line)
            awk '$1 == "warn" { f = 1 } END { printf "%s", f + 0 }' "${steps}"
            ;;
        *)
            if [ "${status}" = 0 ]; then printf '0'; else printf '1'; fi
            ;;
    esac
}

# Prints, as printf %b text, the words link-pivot-dir must print for the lines link_pivot_pr_item_dir showed, from the
# steps logged in $1 (_state_writes_log_steps): one per line, in order
_state_writes_tool_stdout() {
    awk '($1 == "warn" || $1 == "info") && $2 != "0" { printf "%s\\n", $2 }' "$1"
}

# Writes a counting ORCHESTRATOR_CMD to $1: it runs ORCHESTRATOR_PARITY_CMD, then logs the call's first two words and
# its exit status to $2, and appends what a link-pivot-dir call printed to $2.stdout
_state_writes_counting_cmd() {
    {
        printf '#!/usr/bin/env bash\ncalls=%q\ntool=%q\n' "$2" "${ORCHESTRATOR_PARITY_CMD}"
        cat << 'EOF'
# Not through a temporary file: a case's umask (0777) would leave it unwritable
out=$(
    "${tool}" "$@"
    status=$?
    printf x
    exit "${status}"
)
status=$?
out=${out%x}
printf '%s' "${out}"
if [ "${2:-}" = link-pivot-dir ]; then
    printf '%s' "${out}" >> "${calls}.stdout"
fi
printf '%s %s %s\n' "${1:-}" "${2:-}" "${status}" >> "${calls}"
exit "${status}"
EOF
    } > "$1"
    chmod +x "$1"
}

# Prints the highest exit status the tool log $1 holds, from line $2 on, for STATE_WRITES_TOOL_COMMANDS calls, or null
# when it holds none
_state_writes_tool_exits() {
    tail -n "+$2" "$1" | awk -v commands=" ${STATE_WRITES_TOOL_COMMANDS[*]} " \
        '$1 == "state" && index(commands, " " $2 " ") { n++; if ($3 + 0 > m) m = $3 + 0 }
         END { printf "%s", (n ? m + 0 : "null") }'
}

# Prints field $2 (a jq path) of case $1
_state_writes_case() {
    jq -j --argjson i "$1" ".cases[\$i]$2" "${STATE_WRITES_FIXTURE}"
}

# Prints printf %b text $1 decoded, trailing newlines kept
_state_writes_decode() {
    local text
    text=$(
        printf '%b' "$1"
        printf x
    )
    printf '%s' "${text%x}"
}

# Builds case $2's files under the state directory $1, then sets their modes, last file first, so a directory's own
# mode comes after the files made in it, and last the times of each directory marked old
_state_writes_files() {
    local state_dir="$1" index="$2" count file path target modes=() old_dirs=()
    count=$(_state_writes_case "${index}" '.files | length')
    for ((file = 0; file < count; file++)); do
        path="${state_dir}/$(_state_writes_decode "$(_state_writes_case "${index}" ".files[${file}].path")")"
        mkdir -p "${path%/*}"
        if [ "$(_state_writes_case "${index}" ".files[${file}].dir // false")" = true ]; then
            mkdir -p "${path}"
            if [ "$(_state_writes_case "${index}" ".files[${file}].old // false")" = true ]; then
                old_dirs+=("${path}")
            fi
        elif target=$(_state_writes_case "${index}" ".files[${file}].link // empty") && [ -n "${target}" ]; then
            ln -s "$(_state_writes_decode "${target}")" "${path}"
        elif target=$(_state_writes_case "${index}" ".files[${file}].hardlink // empty") && [ -n "${target}" ]; then
            ln "${state_dir}/$(_state_writes_decode "${target}")" "${path}"
        elif [ "$(_state_writes_case "${index}" ".files[${file}].fifo // false")" = true ]; then
            mkfifo "${path}"
        else
            # printf writes a NUL byte the content holds, which a command substitution would drop
            printf '%b' "$(_state_writes_case "${index}" ".files[${file}].content")" > "${path}"
            if [ "$(_state_writes_case "${index}" ".files[${file}].old // false")" = true ]; then
                touch -d "@${STATE_WRITES_OLD_TIME}" "${path}"
            fi
        fi
        modes=("$(_state_writes_case "${index}" ".files[${file}].mode // empty")" "${path}" "${modes[@]}")
    done
    while [ "${#modes[@]}" -gt 0 ]; do
        [ -z "${modes[0]}" ] || chmod "${modes[0]}" "${modes[1]}"
        modes=("${modes[@]:2}")
    done
    for path in "${old_dirs[@]}"; do
        touch -d "@${STATE_WRITES_OLD_TIME}" "${path}"
    done
}

# Removes directory $1 and everything under it, read-only directories included
_state_writes_clear() {
    [ -e "$1" ] || return 0
    chmod -R u+rwx "$1"
    rm -rf "$1"
}

# Runs case $2's lib/state function over its files, built afresh in directory $1, under the case's umask (and
# locale), in its cwd (under the state directory) when it has one, with @STATE@ in an argument standing for the state
# directory. Prints what the function printed, the state directory's path as @STATE@, then a dot and its status (1
# when it died); its stderr goes to $3. Given $4, the steps it runs are logged there (_state_writes_log_steps); given
# $5, the files as built are listed there (_state_writes_left) before it runs. On a tree from before slice 88 of ~108
# (_state_writes_have_dir_bash) the call runs with ORCHESTRATOR_DOTNET_STATE=0, so the directory functions run bash.
_state_writes_call() {
    local root="$1" index="$2" stderr_file="$3" steps_file="${4:-}" before_file="${5:-}" function count arg decoded
    local args=() name value case_umask case_locale case_cwd output
    function=$(_state_writes_case "${index}" '.function')
    case_locale=$(_state_writes_case "${index}" '.locale // empty')
    case_umask=$(_state_writes_case "${index}" '.umask // "022"')
    case_cwd=$(_state_writes_case "${index}" '.cwd // empty')
    count=$(_state_writes_case "${index}" '.args | length')
    for ((arg = 0; arg < count; arg++)); do
        # printf -v keeps an argument's trailing newlines, which a command substitution would drop
        printf -v decoded '%b' "$(_state_writes_case "${index}" ".args[${arg}]")"
        args+=("${decoded//@STATE@/${root}/state}")
    done
    _state_writes_clear "${root}"
    umask 022
    mkdir -p "${root}/state"
    if [ "$(_state_writes_case "${index}" '.no_session_dir // false')" != true ]; then
        mkdir -p "${root}/state/owner/repo"
    fi
    _state_writes_files "${root}/state" "${index}"
    if [ -n "${before_file}" ]; then
        _state_writes_left "${root}/state" > "${before_file}"
    fi
    output=$(
        (
            if [ -n "${case_locale}" ]; then
                export LC_ALL="${case_locale}"
            fi
            umask "${case_umask}"
            ORCHESTRATOR_STATE_DIR="${root}/state"
            OWNER=owner
            REPO=repo
            REPO_FULL=owner/repo
            SESSION_BASE_DIR="${root}/state/owner/repo"
            while IFS=$'\x1f' read -r name value; do
                [ -n "${name}" ] && printf -v "${name}" '%s' "${value}"
            done < <(jq -r --argjson i "${index}" '.cases[$i].globals // {} | to_entries[] | "\(.key)\u001f\(.value)"' \
                "${STATE_WRITES_FIXTURE}")
            if [ -n "${TZ+set}" ]; then
                export TZ
            fi
            current_agent_image_sha() {
                printf '%b\n' "${PARITY_IMAGE_SHA:-}"
            }
            orchestrator_today() {
                printf '%s\n' "${PARITY_DAY:-}"
            }
            date() {
                if [ "$*" = -Iseconds ]; then
                    printf '%s\n' "${PARITY_NOW:-}"
                else
                    command date "$@"
                fi
            }
            if _state_writes_have_dir_bash; then
                ORCHESTRATOR_DOTNET_STATE=0
            fi
            if [ -n "${case_cwd}" ]; then
                cd "${root}/state/$(_state_writes_decode "${case_cwd}")" || exit 98
            fi
            if [ -n "${steps_file}" ]; then
                _state_writes_log_steps "${steps_file}"
            fi
            [[ " ${STATE_WRITES_FUNCTIONS[*]} " == *" ${function} "* ]] || exit 99
            "${function}" "${args[@]}"

        ) 2> "${stderr_file}"
        printf '.%s' "$?"
    )
    printf '%s' "${output//"${root}/state"/@STATE@}"
}

# Prints stdin as printf %b text: printable ASCII as itself (a backslash doubled), \n, \r and \t, and any other byte
# as \xHH, so a recorded output can hold bytes that are not UTF-8
_state_writes_escape() {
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

# Prints every path under the state directory $1 (links not followed) as one compact JSON array of {path, type, mode,
# content} (a file) or {path, type, mode} (a directory), each with old: true while its modification time is
# STATE_WRITES_OLD_TIME, or {path, type, target} (a link), sorted bytewise by path, the names, contents and targets as
# printf %b text
_state_writes_left() {
    local path type mode old
    while IFS= read -r -d '' path; do
        type=$(cd "$1" && find "${path}" -maxdepth 0 -printf '%y')
        mode=$(cd "$1" && find "${path}" -maxdepth 0 -printf '%m')
        old=false
        if [ "$(cd "$1" && find "${path}" -maxdepth 0 -printf '%Ts')" = "${STATE_WRITES_OLD_TIME}" ]; then
            old=true
        fi
        case "${type}" in
            f)
                jq -n -c --arg path "$(printf '%s' "${path}" | _state_writes_escape)" --arg mode "$(printf '%04d' "${mode}")" \
                    --arg content "$(_state_writes_escape < "$1/${path}")" --argjson old "${old}" \
                    '{path: $path, type: "f", mode: $mode, content: $content} + if $old then {old: true} else {} end'
                ;;
            d)
                jq -n -c --arg path "$(printf '%s' "${path}" | _state_writes_escape)" --arg mode "$(printf '%04d' "${mode}")" \
                    --argjson old "${old}" '{path: $path, type: "d", mode: $mode} + if $old then {old: true} else {} end'
                ;;
            *)
                jq -n -c --arg path "$(printf '%s' "${path}" | _state_writes_escape)" --arg type "${type}" \
                    --arg target "$(readlink -n "$1/${path}" | _state_writes_escape)" \
                    '{path: $path, type: $type, target: $target}'
                ;;
        esac
    done < <(cd "$1" && find . -mindepth 1 -print0 | LC_ALL=C sort -z) | jq -s -c '.'
}

# Runs every case for the locale the caller set in LC_ALL, as the caller has set STATE_WRITES_THROUGH_TOOL, and prints
# one line for each whose output, status or files left behind differ from the fixture. A case with a locale of its
# own runs once (in the C.UTF-8 pass), in that locale, where the host has it. Switched off, it skips the
# STATE_WRITES_TOOL_READS cases, which have no bash to run, and the STATE_WRITES_TOOL_WRITES cases on a tree without
# their bash (on a tree with it, they run in bash, but for the writes bash blocks on). Switched on, it also checks that
# the tool did exactly the "answers" cases (lib/state warns when bash writes, removes or answers instead, or when it
# takes a read's answer as unknown) and that the stderr of a write the tool did matches what the switched-off run left
# in $1/stderr-0-<case>; on a tree without their bash it runs the STATE_WRITES_TOOL_WRITES cases through the tool
# (ORCHESTRATOR_CMD, a counting wrapper whose log is $2), which must exit with each case's tool_status, and leave every
# path as it was for a case it refuses (_check_state_writes_tool_case).
_check_state_writes_cases() {
    local root="$1" calls="${2:-}" count index name tool result expected expected_status left failures=0 warned
    local tool_read
    local case_locale
    count=$(jq '.cases | length' "${STATE_WRITES_FIXTURE}")
    [ "${count}" -gt 0 ] || return 1
    for ((index = 0; index < count; index++)); do
        name=$(_state_writes_case "${index}" '.name')
        tool=$(_state_writes_case "${index}" '.tool')
        if _state_writes_date_differs "${index}"; then
            continue
        fi
        case_locale=$(_state_writes_case "${index}" '.locale // empty')
        if [ -n "${case_locale}" ]; then
            if [ "${LC_ALL}" != C.UTF-8 ] || ! _state_writes_have_locale "${case_locale}"; then
                continue
            fi
        fi
        tool_read=0
        if _state_writes_tool_read "${index}"; then
            tool_read=1
            [ "${STATE_WRITES_THROUGH_TOOL}" = 1 ] || continue
        elif _state_writes_tool_write "${index}"; then
            if _state_writes_case_has_bash "${index}"; then
                # This tree's bash recorded the case: only switched off, and never where bash blocks
                [ "${STATE_WRITES_THROUGH_TOOL}" = 0 ] || continue
                ! _state_writes_bash_blocks "${index}" || continue
            else
                [ "${STATE_WRITES_THROUGH_TOOL}" = 1 ] || continue
                _check_state_writes_tool_case "${root}" "${calls}" "${index}" || failures=$((failures + 1))
                continue
            fi
        fi
        expected=$(
            printf '%b' "$(_state_writes_case "${index}" '.stdout')"
            printf x
        )
        expected_status=$(_state_writes_case "${index}" '.status')
        result=$(_state_writes_call "${root}/case" "${index}" "${root}/stderr-${STATE_WRITES_THROUGH_TOOL}-${index}")
        if [ "${tool_read}" = 1 ]; then
            warned=answers
            if grep -q 'taking its answer as unknown' "${root}/stderr-1-${index}"; then
                warned=refuses
            fi
            if [ "${warned}" != "${tool}" ]; then
                printf 'case %d (%s): the tool %s it, not %s\n' "${index}" "${name}" "${warned}" "${tool}"
                failures=$((failures + 1))
            fi
            # A read the tool gives no answer for returns 2 (unknown), whatever bash answered
            if [ "${warned}" = refuses ]; then
                if [ "${result##*.}" != 2 ] || [ -n "${result%.*}" ]; then
                    printf 'case %d (%s): printed [%s] status %s with no answer, expected nothing and status 2\n' \
                        "${index}" "${name}" "$(printf '%s' "${result%.*}" | _state_writes_escape)" "${result##*.}"
                    failures=$((failures + 1))
                fi
                continue
            fi
        fi
        if [ "${result%.*}x" != "${expected}" ] || [ "${result##*.}" != "${expected_status}" ]; then
            printf 'case %d (%s): printed [%s] status %s, expected [%s] status %s\n' "${index}" "${name}" \
                "$(printf '%s' "${result%.*}" | _state_writes_escape)" "${result##*.}" \
                "$(_state_writes_case "${index}" '.stdout')" "${expected_status}"
            failures=$((failures + 1))
        fi
        left=$(_state_writes_left "${root}/case/state")
        if [ "${left}" != "$(_state_writes_case "${index}" '.left | tojson')" ]; then
            printf 'case %d (%s): left %s, expected %s\n' "${index}" "${name}" "${left}" \
                "$(_state_writes_case "${index}" '.left | tojson')"
            failures=$((failures + 1))
        fi
        if [ "${STATE_WRITES_THROUGH_TOOL}" = 1 ] && [ "${tool_read}" = 0 ]; then
            warned=answers
            if grep -qE '((writing|removing) it|answering) in bash instead' "${root}/stderr-1-${index}"; then
                warned=refuses
            fi
            if [ "${warned}" != "${tool}" ]; then
                printf 'case %d (%s): the tool %s it, not %s\n' "${index}" "${name}" "${warned}" "${tool}"
                failures=$((failures + 1))
            fi
            if [ "${warned}" = answers ] && ! cmp -s "${root}/stderr-0-${index}" "${root}/stderr-1-${index}"; then
                printf 'case %d (%s): stderr differs from bash\n' "${index}" "${name}"
                failures=$((failures + 1))
            fi
        fi
    done
    _state_writes_clear "${root}/case"
    [ "${failures}" -eq 0 ]
}

# Runs STATE_WRITES_TOOL_WRITES case $3 through the tool (ORCHESTRATOR_CMD, the counting wrapper logging to $2) in
# directory $1 and prints one line for each way it differs from the fixture: the tool's exit (the highest over the
# function's calls) must be the case's tool_status; an "answers" case must print stdout, return its status
# (_state_writes_expected_status) and leave left, and link-pivot-dir must have printed its tool_stdout (the counting
# wrapper's $2.stdout); a "refuses" case must leave every path as it was built.
_check_state_writes_tool_case() {
    local root="$1" calls="$2" index="$3" name tool first result exits expected expected_status left failures=0
    local printed
    name=$(_state_writes_case "${index}" '.name')
    tool=$(_state_writes_case "${index}" '.tool')
    first=$(($(wc -l < "${calls}") + 1))
    : > "${calls}.stdout"
    result=$(_state_writes_call "${root}/case" "${index}" "${root}/stderr-1-${index}" "" "${root}/before")
    exits=$(_state_writes_tool_exits "${calls}" "${first}")
    if [ "${exits}" != "$(_state_writes_case "${index}" '.tool_status')" ]; then
        printf 'case %d (%s): the tool exited %s, expected %s\n' "${index}" "${name}" "${exits}" \
            "$(_state_writes_case "${index}" '.tool_status')"
        failures=$((failures + 1))
    fi
    if [ "${tool}" = answers ] && _state_writes_link_pivot "${index}"; then
        printed=$(_state_writes_escape < "${calls}.stdout")
        if [ "${printed}" != "$(_state_writes_case "${index}" '.tool_stdout')" ]; then
            printf 'case %d (%s): link-pivot-dir printed [%s], expected [%s]\n' "${index}" "${name}" "${printed}" \
                "$(_state_writes_case "${index}" '.tool_stdout')"
            failures=$((failures + 1))
        fi
    fi
    left=$(_state_writes_left "${root}/case/state")
    if [ "${tool}" = refuses ]; then
        expected=$(_state_writes_expected_left "${index}" "${calls}" "$(cat "${root}/before")")
        if [ "${left}" != "${expected}" ]; then
            printf 'case %d (%s): refused, but left %s, not the files as built %s\n' "${index}" "${name}" "${left}" \
                "${expected}"
            failures=$((failures + 1))
        fi
        [ "${failures}" -eq 0 ]
        return
    fi
    expected=$(
        printf '%b' "$(_state_writes_case "${index}" '.stdout')"
        printf x
    )
    expected_status=$(_state_writes_expected_status "${index}")
    if [ "${result%.*}x" != "${expected}" ] || [ "${result##*.}" != "${expected_status}" ]; then
        printf 'case %d (%s): printed [%s] status %s, expected [%s] status %s\n' "${index}" "${name}" \
            "$(printf '%s' "${result%.*}" | _state_writes_escape)" "${result##*.}" \
            "$(_state_writes_case "${index}" '.stdout')" "${expected_status}"
        failures=$((failures + 1))
    fi
    expected=$(_state_writes_expected_left "${index}" "${calls}" "$(_state_writes_case "${index}" '.left | tojson')")
    if [ "${left}" != "${expected}" ]; then
        printf 'case %d (%s): left %s, expected %s\n' "${index}" "${name}" "${left}" "${expected}"
        failures=$((failures + 1))
    fi
    [ "${failures}" -eq 0 ]
}

# True when case $1 records how date rejects a day (date_rejects) and this host's date, in the case's time zone, takes
# that day instead, so the recorded results do not hold here
_state_writes_date_differs() {
    local day
    day=$(_state_writes_case "$1" '.date_rejects // empty')
    [ -n "${day}" ] || return 1
    TZ=$(_state_writes_case "$1" '.globals.TZ // empty') command date -d "${day}" > /dev/null 2>&1
}

# The locales the cases run in: C.UTF-8, and en_GB.UTF-8 as well where the host has it
_state_writes_locales() {
    printf 'C.UTF-8\n'
    if locale -a 2> /dev/null | grep -qix 'en_GB.utf-\?8'; then
        printf 'en_GB.UTF-8\n'
    fi
}

# The read-only file and directory cases only fail for a user that permissions apply to
_state_writes_skip_root() {
    [ "$(id -u)" != 0 ] || skip "permissions do not apply to root"
}

@test "the lib/state writes print, return and leave what the fixture records for every state writes parity case (#252)" {
    _state_writes_skip_root
    local root="${BATS_TEST_TMPDIR}/root" locale
    mkdir -p "${root}"
    STATE_WRITES_THROUGH_TOOL=0
    for STATE_WRITES_FIXTURE in "${STATE_WRITES_FIXTURES[@]}"; do
        while IFS= read -r locale; do
            LC_ALL="${locale}" run _check_state_writes_cases "${root}"
            if [ "${status}" -ne 0 ]; then
                printf '%s %s: %s\n' "${STATE_WRITES_FIXTURE##*/}" "${locale}" "${output}"
            fi
            [ "${status}" -eq 0 ]
        done < <(_state_writes_locales)
    done
}

# The end-to-end check the plan asks for before each phase's PR: the same cases through the freshly built tool, given
# as ORCHESTRATOR_PARITY_CMD (for example a wrapper running the Release build of src/Credfeto.Orchestrator.Cmd), with
# the stderr compared with the switched-off run's. Skipped when it is not set, as in CI, which has no tool on PATH.
@test "every state writes parity case prints, returns and leaves the same through ORCHESTRATOR_CMD when switched on (#252)" {
    [ -n "${ORCHESTRATOR_PARITY_CMD:-}" ] || skip "ORCHESTRATOR_PARITY_CMD is not set"
    _state_writes_skip_root
    local root="${BATS_TEST_TMPDIR}/root" calls="${BATS_TEST_TMPDIR}/calls" locale
    mkdir -p "${root}"
    : > "${calls}"
    _state_writes_counting_cmd "${BATS_TEST_TMPDIR}/counting-cmd" "${calls}"
    for STATE_WRITES_FIXTURE in "${STATE_WRITES_FIXTURES[@]}"; do
        while IFS= read -r locale; do
            STATE_WRITES_THROUGH_TOOL=0
            LC_ALL="${locale}" run _check_state_writes_cases "${root}"
            [ "${status}" -eq 0 ]
            STATE_WRITES_THROUGH_TOOL=1
            ORCHESTRATOR_CMD="${BATS_TEST_TMPDIR}/counting-cmd"
            LC_ALL="${locale}" run _check_state_writes_cases "${root}" "${calls}"
            if [ "${status}" -ne 0 ]; then
                printf '%s %s: %s\n' "${STATE_WRITES_FIXTURE##*/}" "${locale}" "${output}"
            fi
            [ "${status}" -eq 0 ]
        done < <(_state_writes_locales)
    done
}

# The whole daily digest rollover (send_daily_digest_if_due), switched off and on: builds scenario $2's files under
# $1/state, runs the rollover for owner with the Discord send stubbed (it prints each digest, and fails for the day in
# parity_fail), and writes what it printed to $3/stdout, its stderr to $3/stderr and the files left to $3/left. Both
# runs use the same $1, so the paths in their messages are the same.
_digest_rollover_run() {
    local root="$1" scenario="$2" out="$3" state="$1/state/owner"
    _state_writes_clear "${root}"
    mkdir -p "${state}"
    case "${scenario}" in
        yesterday)
            printf 'a\towner/a\tIssue\t1\t2\t1\t0\tgit,gh\n' > "${state}/session-denials.2026-11-27"
            ;;
        catch-up)
            printf '2026-11-23\n' > "${state}/last-digest-sent"
            printf 'a\towner/a\tIssue\t1\t0\t0\t0\t-\n' > "${state}/session-denials.2026-11-23"
            printf 'a\towner/b\tPullRequest\t2\t1\t0\t1\tcurl\n' > "${state}/session-denials.2026-11-25"
            ;;
        clamped)
            printf '2026-01-01\n' > "${state}/last-digest-sent"
            printf 'a\towner/a\tIssue\t1\t0\t0\t0\t-\n' > "${state}/session-denials.2026-11-26"
            printf 'old\n' > "${state}/session-denials.2026-10-01"
            ;;
        failed-send)
            printf '2026-11-24\n' > "${state}/last-digest-sent"
            touch "${state}/session-denials.2026-11-24" "${state}/session-denials.2026-11-25" "${state}/session-denials.2026-11-26"
            ;;
        sent-today)
            printf '2026-11-28\n' > "${state}/last-digest-sent"
            touch "${state}/session-denials.2026-11-27" "${state}/session-denials.2020-01-01"
            ;;
        prune)
            touch "${state}/session-denials.2020-01-01" "${state}/session-denials.2026-10-28" "${state}/session-denials.2026-10-29"
            mkdir "${state}/session-denials.2019-01-01"
            touch "${state}/kept" "${state}/session-denials.2020-01-01"$'\xff'
            ln -s kept "${state}/session-denials.2019-06-01"
            ;;
        marker-in-the-way)
            printf '2026-11-26\n' > "${state}/last-digest-sent"
            touch "${state}/session-denials.2026-11-26"
            mkdir "${state}/last-digest-sent.tmp"
            ;;
        skipped-midnight)
            touch "${state}/session-denials.2026-03-07" "${state}/session-denials.2026-03-08"
            ;;
    esac
    (
        ORCHESTRATOR_STATE_DIR="${root}/state"
        SESSION_DENIALS_RETENTION_DAYS=30
        # Not named today or day: lib/state's locals of those names would hide them from the stand-ins
        parity_today=2026-11-28
        parity_fail=""
        if [ "${scenario}" = failed-send ]; then
            parity_fail=2026-11-25
        fi
        if [ "${scenario}" = skipped-midnight ]; then
            parity_today=2026-03-09
            export TZ=America/Havana
        fi
        orchestrator_today() { printf '%s\n' "${parity_today}"; }
        notify_discord_daily_digest() {
            printf 'digest %s %s %s %s\n' "$1" "$2" "$3" "$4"
            [ "$2" != "${parity_fail}" ]
        }
        send_daily_digest_if_due owner
    ) > "${out}/stdout" 2> "${out}/stderr"
    _state_writes_left "${root}/state" > "${out}/left"
}

# The scenarios _digest_rollover_run builds, each with whether the tool does all of its digest state (answers) or
# leaves some of it to bash (refuses): since slice 86 of ~108 the tool does all of it (the marker in the way is a
# write it fails, as bash's did)
DIGEST_ROLLOVER_SCENARIOS=(yesterday:answers catch-up:answers clamped:answers failed-send:answers sent-today:answers
    prune:answers marker-in-the-way:answers skipped-midnight:answers)

@test "the daily digest rollover prints, sends and leaves the same switched on through ORCHESTRATOR_CMD (#252)" {
    [ -n "${ORCHESTRATOR_PARITY_CMD:-}" ] || skip "ORCHESTRATOR_PARITY_CMD is not set"
    _state_writes_skip_root
    local root="${BATS_TEST_TMPDIR}/rollover" locale entry scenario tool file refused failures=0
    while IFS= read -r locale; do
        for entry in "${DIGEST_ROLLOVER_SCENARIOS[@]}"; do
            scenario=${entry%%:*}
            tool=${entry#*:}
            # Before slice 86 of ~108, bash took the marker over when the tool's write failed (exit 1), with a warning
            if [ "${scenario}" = marker-in-the-way ] && _state_writes_have_bash_writes; then
                tool=refuses
            fi
            mkdir -p "${root}/off" "${root}/on"
            # The first day due always comes from the tool, so both runs ask the same one for it
            ORCHESTRATOR_CMD="${ORCHESTRATOR_PARITY_CMD}" LC_ALL="${locale}" \
                _digest_rollover_run "${root}/run" "${scenario}" "${root}/off"
            ORCHESTRATOR_CMD="${ORCHESTRATOR_PARITY_CMD}" LC_ALL="${locale}" \
                _digest_rollover_run "${root}/run" "${scenario}" "${root}/on"
            for file in stdout left; do
                if ! cmp -s "${root}/off/${file}" "${root}/on/${file}"; then
                    printf '%s %s: %s differs\n' "${locale}" "${scenario}" "${file}"
                    failures=$((failures + 1))
                fi
            done
            # The fallback's own warnings and the tool's reason for refusing come on top of bash's stderr (since slice
            # 86 of ~108 the digest writes ask the tool switched off too, so its reasons are in both)
            if ! cmp -s <(grep -v -e '^$' -e '^credfeto-orchestrator: state: ' "${root}/off/stderr") \
                <(grep -v -e '^$' -e ' in bash instead$' -e '^credfeto-orchestrator: state: ' "${root}/on/stderr"); then
                printf '%s %s: stderr differs\n' "${locale}" "${scenario}"
                failures=$((failures + 1))
            fi
            if grep -q 'taking its answer as unknown' "${root}/off/stderr" "${root}/on/stderr"; then
                printf '%s %s: the tool gave no first day due\n' "${locale}" "${scenario}"
                failures=$((failures + 1))
            fi
            refused=answers
            if grep -q ' in bash instead$' "${root}/on/stderr"; then
                refused=refuses
            fi
            if [ "${refused}" != "${tool}" ]; then
                printf '%s %s: the tool %s, not %s\n' "${locale}" "${scenario}" "${refused}" "${tool}"
                failures=$((failures + 1))
            fi
        done
    done < <(_state_writes_locales)
    [ "${failures}" -eq 0 ]
}

@test "the state writes parity fixture covers every lib/state write the tool makes, each written and refused (#252)" {
    local function
    for function in "${STATE_WRITES_FUNCTIONS[@]}"; do
        [ "$(jq -s --arg f "${function}" '[.[].cases[] | select(.function == $f and .tool == "answers")] | length' "${STATE_WRITES_FIXTURES[@]}")" -gt 0 ]
        # A read or write that always asks the tool need not have a case it refuses
        [[ " ${STATE_WRITES_TOOL_READS[*]} ${STATE_WRITES_TOOL_WRITES[*]} " != *" ${function} "* ]] || continue
        [ "$(jq -s --arg f "${function}" '[.[].cases[] | select(.function == $f and .tool == "refuses")] | length' "${STATE_WRITES_FIXTURES[@]}")" -gt 0 ]
    done
    [ "$(jq -s '[.[].cases[] | select(.stdout == null or .status == null or .left == null)] | length' "${STATE_WRITES_FIXTURES[@]}")" -eq 0 ]
    # Every case of a write that always asks the tool says what the tool exits with, and a refused one why
    [ "$(jq -s --arg writes " ${STATE_WRITES_TOOL_WRITES[*]} " '[.[].cases[]
        | select(.function as $f | $writes | contains(" " + $f + " "))
        | select((has("tool_status") | not) or (.tool == "refuses" and ((.why // "") == "" or .tool_status != 3))
            or (.tool == "answers" and (.tool_status | IN(0, 1, null) | not)))] | length' \
        "${STATE_WRITES_FIXTURES[@]}")" -eq 0 ]
    # Every link-pivot-dir case says what the tool prints (words from the set, each ended by a newline) and exits 0
    # unless refused; every ensure-item-dir case exits 0 or 1 unless refused
    [ "$(jq -s '[.[].cases[] | select(.function | startswith("link_pivot_pr_"))
        | select((.tool_stdout | type) != "string"
            or (.tool_stdout | test("^((issue-dir-failed|activity-failed|kept|remove-failed|link-failed)\\\\n)*$") | not)
            or (.tool == "answers" and .tool_status != 0))] | length' "${STATE_WRITES_FIXTURES[@]}")" -eq 0 ]
    [ "$(jq -s '[.[].cases[] | select(.function == "ensure_item_state_dir" and .tool == "answers"
        and (.tool_status | IN(0, 1) | not))] | length' "${STATE_WRITES_FIXTURES[@]}")" -eq 0 ]
}

# Rewrites the fixtures' recorded results from the shell functions: STATE_WRITES_PARITY_REGENERATE names the directory
# each is written to, under its own name. The STATE_WRITES_TOOL_READS cases keep their recorded results, which only a
# tree from before slice 84 of ~107 (191f6a3f or earlier) can record, as do the writes bash blocks on. Only a tree
# from before slice 88 of ~108 (e2fee11b or earlier) has the bash of the STATE_WRITES_DIR_WRITES, one from before
# slice 87 (668071ba or earlier) that of the STATE_WRITES_RECORD_WRITES, and one from before slice 86 (cb54e190 or
# earlier) that of the other STATE_WRITES_TOOL_WRITES, whose tool_status (and, for link-pivot-dir, tool_stdout) it
# records from the steps bash ran and the lines it showed (_state_writes_tool_status, _state_writes_tool_stdout); a
# STATE_WRITES_TOOL_WRITES case without its bash here keeps its recorded results.
@test "regenerate the state writes parity fixture when STATE_WRITES_PARITY_REGENERATE is set (#252)" {
    [ -n "${STATE_WRITES_PARITY_REGENERATE:-}" ] || skip "STATE_WRITES_PARITY_REGENERATE is not set"
    _state_writes_skip_root
    _state_writes_have_dir_bash \
        || skip "regenerate on a tree from before slice 88 of ~108: the writes have no bash here"
    local root="${BATS_TEST_TMPDIR}/root" count index result results="${BATS_TEST_TMPDIR}/results"
    local steps="${BATS_TEST_TMPDIR}/steps" tool_status tool_stdout
    mkdir -p "${root}" "${STATE_WRITES_PARITY_REGENERATE}"
    STATE_WRITES_THROUGH_TOOL=0
    for STATE_WRITES_FIXTURE in "${STATE_WRITES_FIXTURES[@]}"; do
        count=$(jq '.cases | length' "${STATE_WRITES_FIXTURE}")
        : > "${results}"
        for ((index = 0; index < count; index++)); do
            if _state_writes_tool_read "${index}"; then
                jq -c --argjson i "${index}" '.cases[$i] | {stdout, status, left}' "${STATE_WRITES_FIXTURE}" >> "${results}"
                continue
            fi
            if _state_writes_bash_blocks "${index}" \
                || { _state_writes_tool_write "${index}" && ! _state_writes_case_has_bash "${index}"; }; then
                jq -c --argjson i "${index}" '.cases[$i] | {stdout, status, left, tool_status}
                    + if has("tool_stdout") then {tool_stdout} else {} end' "${STATE_WRITES_FIXTURE}" >> "${results}"
                continue
            fi
            : > "${steps}"
            result=$(LC_ALL=C.UTF-8 _state_writes_call "${root}/case" "${index}" /dev/null "${steps}")
            tool_status='"none"'
            if _state_writes_tool_write "${index}"; then
                tool_status=$(_state_writes_tool_status "${index}" "${result##*.}" "${steps}")
            fi
            tool_stdout='"none"'
            if _state_writes_link_pivot "${index}"; then
                tool_stdout='""'
                if [ "$(_state_writes_case "${index}" '.tool')" = answers ]; then
                    tool_stdout=$(jq -n -c --arg s "$(_state_writes_tool_stdout "${steps}")" '$s')
                fi
            fi
            jq -n -c --arg stdout "$(printf '%s' "${result%.*}" | _state_writes_escape)" --argjson status "${result##*.}" \
                --argjson left "$(_state_writes_left "${root}/case/state")" --argjson tool_status "${tool_status}" \
                --argjson tool_stdout "${tool_stdout}" \
                '{stdout: $stdout, status: $status, left: $left}
                 + if $tool_status == "none" then {} else {tool_status: $tool_status} end
                 + if $tool_stdout == "none" then {} else {tool_stdout: $tool_stdout} end' >> "${results}"
        done
        _state_writes_clear "${root}/case"
        jq -a --indent 2 --slurpfile r "${results}" '.cases |= [to_entries[] | .value + $r[.key]]' \
            "${STATE_WRITES_FIXTURE}" \
            > "${STATE_WRITES_PARITY_REGENERATE}/${STATE_WRITES_FIXTURE##*/}"
    done
}
