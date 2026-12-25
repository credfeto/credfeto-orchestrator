#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stand-in binary bodies are expanded when they run, not here

# The tick through the tool's run (slice 109 of ~117 of #252, lib/pinned-exec): with ORCHESTRATOR_DOTNET_RUN=1,
# exec_oneshot_through_tool hands the tick to the self-installed tool's `run exec --start-up`, which runs the start-up
# checks (slice 110 of ~119: the required tools, the .env read, the version line; slice 111: the stale-checkout check
# and its Discord notice; slice 112 of ~120: validate_config, the signing key check, preload_ssh_keys; slice 113:
# the cgroup leaf and the disk-space guard, handing back the cgroup parent; slice 114 of ~122: the run lock on
# descriptor 9 and the daily digest, handing back ORCHESTRATOR_RUN_LOCKED=1; slice 115: the GitHub health gate, the
# owner's repository invitations and the login, handing back ORCHESTRATOR_RUN_GH_ME) and then the same oneshot again,
# and the re-run (take_run_exec_mark, take_run_start_up_mark) skips what the first pass and the tool did. Every way it
# cannot hand over runs the tick in bash as with the switch off. The stand-in tool here logs each call to
# ${TEST_TMP}/calls, answers --capabilities with this checkout's list less ${TEST_TMP}/lacks, `run check` with
# ${TEST_TMP}/check-answer and the status in ${TEST_TMP}/check-status (its arguments NUL-joined in
# ${TEST_TMP}/check-argv), and `run exec` by recording its arguments and environment mark (or, with
# ${TEST_TMP}/exec-back present, by asking itself the start-up checks' config commands, printing the version line,
# taking the run lock as main does (not with ${TEST_TMP}/not-locked, nor with ${TEST_TMP}/left-to-bash, which hands
# back ORCHESTRATOR_RUN_LOCKED=0; the digest it leaves out: nothing is due) and running the oneshot it names with an
# empty ORCHESTRATOR_RUN_CGROUP_PARENT, ORCHESTRATOR_RUN_LOCKED=1 and ORCHESTRATOR_RUN_GH_ME, the login in
# ${TEST_TMP}/gh-me or stand-in-login, as if it had run the GitHub steps without a word (no login with
# ${TEST_TMP}/no-login-mark; none of the three with ${TEST_TMP}/no-cgroup-parent), as the real tool does when every
# check passes outside a system service). `state digest-due` answers nothing due.
# `config required-tools` answers nothing (all found), `config env` with ${TEST_TMP}/env-answer (nothing without it:
# no .env; each call's environment marks are logged to ${TEST_TMP}/env-env), `git commits-behind` with
# ${TEST_TMP}/behind (no answer without it), `config validate` nothing (valid), `config disk-space` 20 GiB, enough,
# `discovery github-gate` with ${TEST_TMP}/gate-answer (no answer without it), `github repo-invitations` none and
# `github whoami` from-bash (no answer with ${TEST_TMP}/no-whoami) and `discovery work-queue` with
# ${TEST_TMP}/queue-answer (no answer without it, which ends a whole run that gets that far). With the login handed back
# the exec-back also reads the work queue as the tool's run does (slice 116 of ~122: the "Fetching priorities" line, a
# second login lookup when the login is empty, the stand-in's work-queue answer, whose failure it warns of and dies on)
# and hands the answer back on a descriptor in ORCHESTRATOR_RUN_WORK_QUEUE (not with ${TEST_TMP}/no-queue-mark), then
# (slice 118 of ~123) drives the re-run's loop over the answer's items (_loop_serve; ${TEST_TMP}/loop-replies scripts
# its answers, and with ${TEST_TMP}/no-loop-mark it hands no loop over).
# With ORCHESTRATOR_PARITY_CMD set, two tests run the real tool's run, config commands and GitHub health gate instead.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

CAPABILITIES_FILE="${BATS_TEST_DIRNAME}/../src/Credfeto.Orchestrator.Install/capabilities.txt"

# The run options of the start-up checks (slices 109-114) and of the GitHub steps after the lock (slice 115)
START_UP_OPTIONS=(start-up state-dir config-dir work retention-days)
GITHUB_STEP_OPTIONS=(status-url mcp-url login-attempts login-delay component serious-impact outage-status)
# and of the work queue after the login (slice 116)
QUEUE_OPTIONS=(priorities-url priorities-attempts priorities-delay)
# and the one that runs the re-run as the tool's child (slice 117), and the one that drives its loop (slice 118)
CHILD_OPTIONS=(child)
LOOP_OPTIONS=(loop)
# and the one that has the run read a pull-request item's pull request (slice 119)
PR_OPTIONS=(pr-read)
# and the one that has it take that pull request's Blocked step (slice 120)
PR_BLOCKED_OPTIONS=(pr-blocked)
# and the one that has it take the Blocked side of one it found Blocked (slice 121)
PR_BLOCKED_SIDE_OPTIONS=(pr-blocked-side)
# and the one that has it post the Discord blocked notice of one its side left Blocked (slice 122)
PR_BLOCKED_NOTICE_OPTIONS=(pr-blocked-notice)
PR_STANDOFF_OPTIONS=(pr-standoff)

# Prints a capability list as ORCHESTRATOR_CMD_CAPABILITIES holds one (newline-led, its last newline left to the
# caller): `run <command>` and `run <command> --<option>` for each command in $1 and each option after it
_run_capabilities() {
    local commands="$1" command option
    shift
    printf '\n'
    for command in ${commands}; do
        printf 'run %s\n' "${command}"
        for option in "$@"; do printf 'run %s --%s\n' "${command}" "${option}"; done
    done
}

# What this slice's tool lists of run, and of run exec alone before --loop (take_run_start_up_mark reads only that)
RUN_CAPABILITIES="$(_run_capabilities "check exec" "${START_UP_OPTIONS[@]}" "${GITHUB_STEP_OPTIONS[@]}" "${QUEUE_OPTIONS[@]}" "${CHILD_OPTIONS[@]}" "${LOOP_OPTIONS[@]}" "${PR_OPTIONS[@]}" "${PR_BLOCKED_OPTIONS[@]}" "${PR_BLOCKED_SIDE_OPTIONS[@]}" "${PR_BLOCKED_NOTICE_OPTIONS[@]}" "${PR_STANDOFF_OPTIONS[@]}")"$'\n'
EXEC_CAPABILITIES="$(_run_capabilities exec "${START_UP_OPTIONS[@]}" "${GITHUB_STEP_OPTIONS[@]}" "${QUEUE_OPTIONS[@]}" "${CHILD_OPTIONS[@]}")"$'\n'
# and with --loop (slice 118), which the start-up mark tests before it leave out: a re-run taking the work queue under a
# tool that lists it also takes the loop, or warns
LOOP_EXEC_CAPABILITIES="${EXEC_CAPABILITIES}run exec --loop"$'\n'
# and with --pr-read (slice 119), which take_run_start_up_mark reads once the loop is taken
PR_EXEC_CAPABILITIES="${LOOP_EXEC_CAPABILITIES}run exec --pr-read"$'\n'
# and with --pr-blocked (slice 120), which it reads with --pr-read
BLOCKED_EXEC_CAPABILITIES="${PR_EXEC_CAPABILITIES}run exec --pr-blocked"$'\n'
# and with --pr-blocked-side (slice 121), which it reads with --pr-blocked
SIDE_EXEC_CAPABILITIES="${BLOCKED_EXEC_CAPABILITIES}run exec --pr-blocked-side"$'\n'
# and with --pr-blocked-notice (slice 122), which it reads with --pr-blocked-side
NOTICE_EXEC_CAPABILITIES="${SIDE_EXEC_CAPABILITIES}run exec --pr-blocked-notice"$'\n'
# and with --pr-standoff (slice 123), which it reads with --pr-blocked
STANDOFF_EXEC_CAPABILITIES="${NOTICE_EXEC_CAPABILITIES}run exec --pr-standoff"$'\n'

# The GitHub steps' arguments the hand-over passes with lib/globals' defaults (the status URL is test_helper's)
_github_step_arguments() {
    printf -- '--status-url %s --mcp-url %s --login-attempts %s --login-delay %s' "${GITHUB_STATUS_URL}" \
        "${ORCHESTRATOR_CFWF_MCP_URL}" "${GH_USER_RETRY_ATTEMPTS}" "${GH_USER_RETRY_DELAY_SECS}"
    printf -- ' --priorities-url %s --priorities-attempts %s --priorities-delay %s' "${PRIORITIES_URL}" \
        "${PRIORITIES_FETCH_RETRY_ATTEMPTS}" "${PRIORITIES_FETCH_RETRY_DELAY_SECS}"
    printf -- ' --component %s' "Git Operations" "Pull Requests" Issues "API Requests" Webhooks Actions
    printf -- ' --serious-impact %s' major critical
    printf -- ' --outage-status %s' partial_outage major_outage
}

setup() {
    setup_isolated_env
    source_oneshot
    unset ORCHESTRATOR_RUN_EXEC SSH_AUTH_SOCK
    ORCHESTRATOR_DOTNET_RUN=1
    ONESHOT_RUN_REEXEC=0
    _install_run_stand_in
}

teardown() {
    cleanup_stubs
}

# The loop's side of the tool's run (slice 118 of ~123), for the stand-in tool and _loop_parent: runs $3... as a child
# with ORCHESTRATOR_RUN_LOOP naming two anonymous pipes this process holds (the child gets neither) and answers each
# request the child's run_loop_next_item writes, as the tool's run does, over $2 items; or, with $1/loop-replies, with
# its lines in turn: "item <n>", "end", "raw <printf format>" (written as it is) or "close" (the pipe the child reads is
# closed: it reads the end, or cannot open it). Each request is logged to $1/loop-requests as "<kind> <index>". Returns
# the child's status. A pull request read (slice 119 of ~126) is logged the same way, its eleven values and the count of
# its environment's entries to $1/pr-requests (a line, "|" between) and the entries to $1/pr-environ, and answered with
# $1/pr-replies' lines in turn: "read <verdict> <reason, - for none> <file under $1> [<prefix>]" (the file held open,
# its descriptor the answer's, after the prefix when one is given), "raw <printf format>", "close" or "none" (no
# answer); refused without it. A Blocked step (slice 120 of ~127) likewise: its eight values and the count to
# $1/blocked-requests, the entries to $1/blocked-environ, answered with $1/blocked-replies' lines in turn: "verdict <v>",
# "raw <printf format>", "close" or "none"; refused without it. What the child's and this function's stdout and stderr
# are once a Blocked step's count is read goes to $1/blocked-fds (a line, a space between). A Blocked side (slice 121 of
# ~128) likewise: its twelve values and the count to $1/side-requests, the entries to $1/side-environ, answered with
# $1/side-replies' lines in turn: "side <v>", "raw <printf format>", "close" or "none"; refused without it. A Discord
# blocked notice (slice 122 of ~128) likewise: its sixteen values and the count to $1/notice-requests, the entries to
# $1/notice-environ, answered with $1/notice-replies' lines in turn: "notice <v>", "raw <printf format>", "close" or
# "none"; refused without it. A stand-off check (slice 123 of ~132) likewise: its seventeen values and the count to
# $1/standoff-requests, the entries to $1/standoff-environ, answered with $1/standoff-replies' lines in turn:
# "standoff <v> [<logins>]", "raw <printf format>", "close" or "none"; refused without it.
_loop_serve() {
    local t="$1" items="$2" to from child given=0 kind index reply status=0 asked=0 held="" value count n
    local verdict reason file prefix part="" kept="" blocked_asked=0 side_asked=0 notice_asked=0 me="${BASHPID}"
    local standoff_asked=0 logins
    local -a values
    shift 2
    exec {to}<> <(:) {from}<> <(:)
    export ORCHESTRATOR_RUN_LOOP="${to}:${from}"
    "$@" {to}<&- {from}<&- &
    child=$!
    unset ORCHESTRATOR_RUN_LOOP
    while kill -0 "${child}" 2> /dev/null; do
        # a read that times out keeps what it had read (a request arriving as it timed out), so nothing is lost
        IFS= read -r -t 0.1 -d '' -u "${from}" part || {
            kept+="${part}"
            continue
        }
        kind="${kept}${part}" kept=""
        IFS= read -r -d '' -u "${from}" index
        printf '%s %s\n' "${kind}" "${index}" >> "${t}/loop-requests"
        if [ "${kind}" = pr ]; then
            values=()
            for n in 1 2 3 4 5 6 7 8 9 10 11; do
                IFS= read -r -d '' -u "${from}" value
                values+=("${value}")
            done
            IFS= read -r -d '' -u "${from}" count
            (IFS='|' && printf '%s|%s\n' "${values[*]}" "${count}") >> "${t}/pr-requests"
            for ((n = 0; n < count; n++)); do
                IFS= read -r -d '' -u "${from}" value
                printf '%s\0' "${value}" >> "${t}/pr-environ"
            done
            asked=$((asked + 1))
            reply="raw read\\0refused\\0\\0\\0"
            [ ! -e "${t}/pr-replies" ] || reply=$(sed -n "${asked}p" "${t}/pr-replies")
            if [[ "${reply}" == "read "* ]]; then
                read -r _ verdict reason file prefix <<< "${reply}"
                [ -z "${held}" ] || exec {held}<&-
                exec {held}< "${t}/${file}"
                [ "${reason}" != - ] || reason=""
                reply="read ${prefix}${held}"
            fi
        elif [ "${kind}" = blocked ]; then
            values=()
            for n in 1 2 3 4 5 6 7 8; do
                IFS= read -r -d '' -u "${from}" value
                values+=("${value}")
            done
            IFS= read -r -d '' -u "${from}" count
            # the child's stdout and stderr, then this function's, while the request is still being written (an
            # environment larger than a pipe holds keeps its writer waiting here): the run compares the child's with its
            # own as soon as the request is whole
            printf '%s %s %s %s\n' "$(readlink "/proc/${child}/fd/1")" "$(readlink "/proc/${child}/fd/2")" \
                "$(readlink "/proc/${me}/fd/1")" "$(readlink "/proc/${me}/fd/2")" >> "${t}/blocked-fds"
            (IFS='|' && printf '%s|%s\n' "${values[*]}" "${count}") >> "${t}/blocked-requests"
            for ((n = 0; n < count; n++)); do
                IFS= read -r -d '' -u "${from}" value
                printf '%s\0' "${value}" >> "${t}/blocked-environ"
            done
            blocked_asked=$((blocked_asked + 1))
            reply="verdict refused"
            [ ! -e "${t}/blocked-replies" ] || reply=$(sed -n "${blocked_asked}p" "${t}/blocked-replies")
        elif [ "${kind}" = blocked-side ]; then
            values=()
            for n in 1 2 3 4 5 6 7 8 9 10 11 12; do
                IFS= read -r -d '' -u "${from}" value
                values+=("${value}")
            done
            IFS= read -r -d '' -u "${from}" count
            (IFS='|' && printf '%s|%s\n' "${values[*]}" "${count}") >> "${t}/side-requests"
            for ((n = 0; n < count; n++)); do
                IFS= read -r -d '' -u "${from}" value
                printf '%s\0' "${value}" >> "${t}/side-environ"
            done
            side_asked=$((side_asked + 1))
            reply="side refused"
            [ ! -e "${t}/side-replies" ] || reply=$(sed -n "${side_asked}p" "${t}/side-replies")
        elif [ "${kind}" = blocked-notice ]; then
            values=()
            for n in 1 2 3 4 5 6 7 8 9 10 11 12 13 14 15 16; do
                IFS= read -r -d '' -u "${from}" value
                values+=("${value}")
            done
            IFS= read -r -d '' -u "${from}" count
            (IFS='|' && printf '%s|%s\n' "${values[*]}" "${count}") >> "${t}/notice-requests"
            for ((n = 0; n < count; n++)); do
                IFS= read -r -d '' -u "${from}" value
                printf '%s\0' "${value}" >> "${t}/notice-environ"
            done
            notice_asked=$((notice_asked + 1))
            reply="notice refused"
            [ ! -e "${t}/notice-replies" ] || reply=$(sed -n "${notice_asked}p" "${t}/notice-replies")
        elif [ "${kind}" = standoff ]; then
            values=()
            for n in 1 2 3 4 5 6 7 8 9 10 11 12 13 14 15 16 17; do
                IFS= read -r -d '' -u "${from}" value
                values+=("${value}")
            done
            IFS= read -r -d '' -u "${from}" count
            (IFS='|' && printf '%s|%s\n' "${values[*]}" "${count}") >> "${t}/standoff-requests"
            for ((n = 0; n < count; n++)); do
                IFS= read -r -d '' -u "${from}" value
                printf '%s\0' "${value}" >> "${t}/standoff-environ"
            done
            standoff_asked=$((standoff_asked + 1))
            reply="standoff refused"
            [ ! -e "${t}/standoff-replies" ] || reply=$(sed -n "${standoff_asked}p" "${t}/standoff-replies")
        elif [ -e "${t}/loop-replies" ]; then
            reply=$(sed -n "$((given + 1))p" "${t}/loop-replies")
        elif [ "${given}" -lt "${items}" ]; then
            reply="item ${given}"
        else
            reply=end
        fi
        [ "${kind}" = pr ] || [ "${kind}" = blocked ] || [ "${kind}" = blocked-side ] || [ "${kind}" = blocked-notice ] \
            || [ "${kind}" = standoff ] || given=$((given + 1))
        [ -n "${to}" ] || continue
        case "${reply}" in
            "item "*) printf 'item\0%s\0' "${reply#item }" >&"${to}" ;;
            "read "*) printf 'read\0%s\0%s\0%s\0' "${verdict}" "${reason}" "${reply#read }" >&"${to}" ;;
            "verdict "*) printf 'blocked\0%s\0' "${reply#verdict }" >&"${to}" ;;
            "side "*) printf 'blocked-side\0%s\0' "${reply#side }" >&"${to}" ;;
            "notice "*) printf 'blocked-notice\0%s\0' "${reply#notice }" >&"${to}" ;;
            "standoff "*)
                read -r _ verdict logins <<< "${reply}"
                printf 'standoff\0%s\0%s\0' "${verdict}" "${logins}" >&"${to}"
                ;;
            end) printf 'end\0' >&"${to}" ;;
            "raw "*)
                # shellcheck disable=SC2059  # the reply is the format
                printf "${reply#raw }" >&"${to}"
                ;;
            close)
                exec {to}>&-
                to=""
                ;;
        esac
    done
    wait "${child}" || status=$?
    return "${status}"
}

# The stand-in self-installed tool, as lib/globals finds it: <state>/orchestrator/bin/current names 9.9.9-main, a link
# to a directory under STUB_BIN (the temp directory may be noexec)
_install_run_stand_in() {
    local bin="${XDG_STATE_HOME}/orchestrator/bin" real="${STUB_BIN}/tool-9.9.9-main"
    mkdir -p "${bin}" "${real}"
    touch "${TEST_TMP}/lacks"
    printf 'ready\n' > "${TEST_TMP}/check-answer"
    printf '0' > "${TEST_TMP}/check-status"
    {
        printf '#!/usr/bin/env bash\n'
        printf 't=%q\n' "${TEST_TMP}"
        declare -f _loop_serve
        printf 'printf "%%s\\n" "$*" >> "${t}/calls"\n'
        printf 'case "$1 ${2:-}" in\n'
        printf '    "--capabilities ") grep -vxF -f "${t}/lacks" %q; exit 0 ;;\n' "${CAPABILITIES_FILE}"
        printf '    "run check")\n'
        printf '        printf "%%s\\0" "$@" > "${t}/check-argv"\n'
        printf '        [ ! -e "${t}/unrunnable-after-check" ] || chmod -x "$0"\n'
        printf '        cat "${t}/check-answer"; exit "$(cat "${t}/check-status")" ;;\n'
        printf '    "run exec")\n'
        printf '        printf "mark=%%s\\n" "${ORCHESTRATOR_RUN_EXEC-unset}" >> "${t}/exec-env"\n'
        printf '        shift 2; o=""; d=""; s=""; w=""; c=""; la=""; pu=""; pa=""; pd=""\n'
        printf '        while [ "$1" != -- ]; do\n'
        printf '            case "$1" in --start-up | --child | --loop | --pr-read | --pr-blocked | --pr-blocked-side | --pr-blocked-notice | --pr-standoff) shift; continue ;; --oneshot) o="$2" ;; --oneshot-dir) d="$2" ;; --state-dir) s="$2" ;; --owner) w="$2" ;; esac\n'
        printf '            case "$1" in --command) c="$2" ;; --login-attempts) la="$2" ;; --priorities-url) pu="$2" ;; --priorities-attempts) pa="$2" ;; --priorities-delay) pd="$2" ;; esac\n'
        printf '            shift 2\n'
        printf '        done\n'
        printf '        shift\n'
        printf '        [ -e "${t}/exec-back" ] || { printf "exec %%s\\n" "${o}"; exit 0; }\n'
        printf '        "$0" config required-tools; "$0" config env\n'
        printf '        printf "\\n→ oneshot version: %%s\\n" "$(git -C "${d}" rev-parse --short HEAD 2> /dev/null || printf unknown)"\n'
        printf '        "$0" config validate --from-run; "$0" config disk-space --from-run > /dev/null\n'
        printf '        [ ! -e "${t}/no-cgroup-parent" ] || { "${o}" "$@"; exit "$?"; }\n'
        cat << 'STAND_IN'
        if [ -e "${t}/left-to-bash" ]; then
            export ORCHESTRATOR_RUN_LOCKED=0
        elif [ ! -e "${t}/not-locked" ]; then
            mkdir -p "${s}/locks" || { printf '\n✗ Failed to create lock directory at %s\n' "${s}/locks" >&2; exit 1; }
            exec 9> "${s}/locks/${w:-_global}.lock"
            flock --exclusive --nonblock 9 || { printf "\n→ Another oneshot instance is already running for '%s' - exiting cleanly\n" "${w:-global}"; exit 0; }
            export ORCHESTRATOR_RUN_LOCKED=1
            if [ ! -e "${t}/no-login-mark" ]; then
                ORCHESTRATOR_RUN_GH_ME=stand-in-login
                [ ! -e "${t}/gh-me" ] || ORCHESTRATOR_RUN_GH_ME=$(cat "${t}/gh-me")
                export ORCHESTRATOR_RUN_GH_ME
            fi
            if [ -n "${ORCHESTRATOR_RUN_GH_ME+set}" ] && [ ! -e "${t}/no-queue-mark" ]; then
                printf '\n→ Fetching priorities from %s...\n' "${pu}"
                u="${ORCHESTRATOR_RUN_GH_ME}" n=0
                while [ -z "${u}" ] && [ "${n}" -lt "${la}" ]; do u=$("$0" github whoami) || u=""; n=$((n + 1)); done
                [ -n "${u}" ] || printf '\n! Failed to determine current GitHub user after %s attempt(s)\n' "${la}" >&2
                export ORCHESTRATOR_RUN_GH_ME="${u}"
                q=$(mktemp) rc=0
                "$0" discovery work-queue --url "${pu}" ${u:+--user "${u}"} ${w:+--owner "${w}"} \
                    --skip-repos "${ORCHESTRATOR_SKIP_REPOS-}" --attempts "${pa}" --delay-secs "${pd}" > "${q}" || rc=$?
                if [ "${rc}" -ne 0 ]; then
                    rm -f "${q}"
                    printf '\n! %s discovery work-queue failed (exit %s) - cannot read the work list\n' "${c}" "${rc}" >&2
                    printf '\n✗ Failed to read the work list from priorities\n' >&2
                    exit 1
                fi
                items=$(tr '\0' '\n' < "${q}" | sed -n 2p)
                exec {fd}< "${q}"
                rm -f "${q}"
                export ORCHESTRATOR_RUN_WORK_QUEUE="${fd}"
                if [ ! -e "${t}/no-loop-mark" ]; then
                    ORCHESTRATOR_RUN_CGROUP_PARENT="" _loop_serve "${t}" "${items}" "${o}" "$@"
                    exit "$?"
                fi
            fi
        fi
STAND_IN
        printf '        ORCHESTRATOR_RUN_CGROUP_PARENT="" "${o}" "$@"; exit "$?" ;;\n'
        printf '    "config required-tools") exit 0 ;;\n'
        printf '    "config env")\n'
        printf '        printf "mark=%%s cgroup=%%s locked=%%s gh_me=%%s queue=%%s loop=%%s\\n" "${ORCHESTRATOR_RUN_EXEC-unset}" "${ORCHESTRATOR_RUN_CGROUP_PARENT-unset}" "${ORCHESTRATOR_RUN_LOCKED-unset}" "${ORCHESTRATOR_RUN_GH_ME-unset}" "${ORCHESTRATOR_RUN_WORK_QUEUE-unset}" "${ORCHESTRATOR_RUN_LOOP-unset}" >> "${t}/env-env"\n'
        printf '        cat "${t}/env-answer" 2> /dev/null; exit 0 ;;\n'
        printf '    "git commits-behind") [ -e "${t}/behind" ] || exit 9; cat "${t}/behind"; exit 0 ;;\n'
        printf '    "config validate") exit 0 ;;\n'
        printf '    "config disk-space") printf "20971520\\n"; exit 0 ;;\n'
        printf '    "state digest-due") exit 0 ;;\n'
        printf '    "discovery github-gate") [ -e "${t}/gate-answer" ] || exit 9; cat "${t}/gate-answer"; exit 0 ;;\n'
        printf '    "github repo-invitations") exit 0 ;;\n'
        printf '    "github whoami") [ ! -e "${t}/no-whoami" ] || exit 9; printf "from-bash\\n"; exit 0 ;;\n'
        printf '    "discovery work-queue") [ -e "${t}/queue-answer" ] || exit 9; cat "${t}/queue-answer"; exit 0 ;;\n'
        printf 'esac\n'
        printf 'exit 9\n'
    } > "${real}/Credfeto.Orchestrator.Cmd"
    chmod +x "${real}/Credfeto.Orchestrator.Cmd"
    ln -sfn "${real}" "${bin}/9.9.9-main"
    ln -sfn 9.9.9-main "${bin}/current"
    ORCHESTRATOR_CMD_INSTALL_DIR="${bin}"
    ORCHESTRATOR_CMD_FROM_ENVIRONMENT=0
    ORCHESTRATOR_CMD="${bin}/current/Credfeto.Orchestrator.Cmd"
}

_checked() {
    check_orchestrator_cmd_capabilities
    rm -f "${TEST_TMP}/calls"
}

_run_calls() {
    grep '^run ' "${TEST_TMP}/calls" 2> /dev/null || true
}

# --- the hand-over ----------------------------------------------------------------------------------------------------

@test "with the switch off nothing is asked and nothing is said" {
    _checked
    ORCHESTRATOR_DOTNET_RUN=0

    run --separate-stderr exec_oneshot_through_tool acme --owner acme

    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ -z "${stderr}" ]
    [ ! -e "${TEST_TMP}/calls" ]
}

@test "the switch is off by default, and on for the test bed" {
    run env -u ORCHESTRATOR_DOTNET_RUN -u ORCHESTRATOR_DOTNET_TESTBED_OWNERS bash -c 'source "'"${REPO_ROOT}"'/oneshot"
        apply_dotnet_test_bed_defaults credfeto > /dev/null 2>&1
        printf "%s|" "${ORCHESTRATOR_DOTNET_RUN}"
        apply_dotnet_test_bed_defaults funfair-tech > /dev/null 2>&1
        printf "%s" "${ORCHESTRATOR_DOTNET_RUN}"'

    [ "${status}" -eq 0 ]
    [ "${output}" = "0|1" ]
}

@test "the check and the exec get the same arguments, the exec the PID as its mark" {
    _checked
    ORCHESTRATOR_CHECKOUT_DIR="${TEST_TMP}/the checkout"
    USER=not-the-login-name
    [ "${ORCHESTRATOR_CHECKOUT_DIR}" != "${ONESHOT_DIR}" ]

    run --separate-stderr exec_oneshot_through_tool acme --owner acme

    [ "${status}" -eq 0 ]
    [ "${output}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${ORCHESTRATOR_CMD} runs this tick's oneshot again"$'\n'"exec $0" ]
    [ -z "${stderr}" ]
    [ "$(_run_calls | wc -l)" -eq 2 ]
    local check exec
    check=$(_run_calls | sed -n 1p)
    exec=$(_run_calls | sed -n 2p)
    [ "${check#run check }" = "${exec#run exec }" ]
    [[ "${check}" =~ ^run\ check\ --oneshot\ (.*)\ --ignored-signals\ [0-9a-f]{16}\ --blocked-signals\ [0-9a-f]{16}\ --open-files\ ([0-9]+|unlimited)\ (--start-up\ .*)\ --\ --owner\ acme$ ]]
    [ "${BASH_REMATCH[1]}" = "$0" ]
    [ "${BASH_REMATCH[3]}" = "--start-up --command ${ORCHESTRATOR_CMD} --env-file ${XDG_CONFIG_HOME}/orchestrator/.env --oneshot-dir ${ONESHOT_DIR} --checkout-dir ${ORCHESTRATOR_CHECKOUT_DIR} --user $(id -un) --state-dir ${ORCHESTRATOR_STATE_DIR} --config-dir ${XDG_CONFIG_HOME} --work ${WORK} --retention-days 30 $(_github_step_arguments) --owner acme --path ${PATH} --home ${HOME} --child --loop --pr-read --pr-blocked --pr-blocked-side --pr-blocked-notice --pr-standoff" ]
    [ "$(cat "${TEST_TMP}/exec-env")" = "mark=$$" ]
}

@test "the signal sets and open-files limit passed are what a command this shell runs is given" {
    _checked

    run --separate-stderr bash -c 'trap "" PIPE USR1; ulimit -Sn 777; source "'"${REPO_ROOT}"'/oneshot"
        ORCHESTRATOR_CMD="'"${ORCHESTRATOR_CMD}"'"; ORCHESTRATOR_CMD_CHECKED=1
        ORCHESTRATOR_CMD_CAPABILITIES='"'${RUN_CAPABILITIES}'"'
        ORCHESTRATOR_DOTNET_RUN=1
        cat /proc/self/status > "'"${TEST_TMP}"'/own"
        exec_oneshot_through_tool ""'

    [ "${status}" -eq 0 ]
    local ignored blocked
    ignored=$(grep '^SigIgn:' "${TEST_TMP}/own" | cut -f2)
    blocked=$(grep '^SigBlk:' "${TEST_TMP}/own" | cut -f2)
    [ "$((16#${ignored} & (1 << 12)))" -ne 0 ]
    [ "$((16#${ignored} & (1 << 9)))" -ne 0 ]
    [[ "$(_run_calls | sed -n 2p)" == *" --ignored-signals ${ignored} --blocked-signals ${blocked} --open-files 777 --start-up "* ]]
}

@test "bash's own SIGQUIT and the signals it blocks while it waits are not passed on" {
    # SIGQUIT at its default, as under systemd: bats runs a test as a background job, which ignores it
    run env --default-signal=QUIT bash -c 'source "'"${REPO_ROOT}"'/oneshot"
        own=$(< /proc/self/status)
        while read -r k v; do [ "${k}" != SigIgn: ] || printf "%s|" "${v}"; done <<< "${own}"
        _run_exec_signal_sets'

    [ "${status}" -eq 0 ]
    local own="${output%%|*}" passed="${output#*|}"
    [ "$((16#${own} & (1 << 2)))" -ne 0 ]
    [[ "${passed}" =~ ^[0-9a-f]{16}\ [0-9a-f]{16}$ ]]
    [ "$((16#${passed%% *} & (1 << 2)))" -eq 0 ]
}

@test "no arguments are passed on as none" {
    _checked

    run exec_oneshot_through_tool ""

    [ "${status}" -eq 0 ]
    [[ "$(_run_calls | sed -n 2p)" == *" --open-files "*" --" ]]
}

@test "a tool that is not the checked self-installed one is never asked, and the tick runs in bash" {
    ORCHESTRATOR_CMD_CHECKED=0

    run --separate-stderr exec_oneshot_through_tool acme --owner acme

    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: ${ORCHESTRATOR_CMD} is not the self-installed tool, whose commands are checked" ]
    [ -z "$(_run_calls)" ]
}

@test "a tool that does not list run check or run exec is never asked, and the tick runs in bash" {
    local lacks
    for lacks in "run check" "run exec" $'run check\nrun exec'; do
        printf '%s\n' "${lacks}" > "${TEST_TMP}/lacks"
        _checked

        run --separate-stderr exec_oneshot_through_tool acme --owner acme

        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: the installed tool does not list run" ]
        [ -z "$(_run_calls)" ]
    done
}

@test "a tool that lists run but not with --start-up (slice 109's) is never asked, and the tick runs in bash" {
    local lacks
    for lacks in "run check --start-up" "run exec --start-up" $'run check --start-up\nrun exec --start-up'; do
        printf '%s\n' "${lacks}" > "${TEST_TMP}/lacks"
        _checked

        run --separate-stderr exec_oneshot_through_tool acme --owner acme

        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: the installed tool does not list run with --start-up" ]
        [ -z "$(_run_calls)" ]
    done
}

@test "a tool that lists run with --start-up but not --state-dir (slice 110's) is never asked, and the tick runs in bash" {
    local lacks
    for lacks in "run check --state-dir" "run exec --state-dir" $'run check --state-dir\nrun exec --state-dir'; do
        printf '%s\n' "${lacks}" > "${TEST_TMP}/lacks"
        _checked

        run --separate-stderr exec_oneshot_through_tool acme --owner acme

        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: the installed tool does not list run with --state-dir" ]
        [ -z "$(_run_calls)" ]
    done
}

@test "a tool that lists run with --state-dir but not --config-dir (slice 111's) is never asked, and the tick runs in bash" {
    local lacks
    for lacks in "run check --config-dir" "run exec --config-dir" $'run check --config-dir\nrun exec --config-dir'; do
        printf '%s\n' "${lacks}" > "${TEST_TMP}/lacks"
        _checked

        run --separate-stderr exec_oneshot_through_tool acme --owner acme

        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: the installed tool does not list run with --config-dir" ]
        [ -z "$(_run_calls)" ]
    done
}

@test "a tool that lists run with --config-dir but not --work (slice 112's) is never asked, and the tick runs in bash" {
    local lacks
    for lacks in "run check --work" "run exec --work" $'run check --work\nrun exec --work'; do
        printf '%s\n' "${lacks}" > "${TEST_TMP}/lacks"
        _checked

        run --separate-stderr exec_oneshot_through_tool acme --owner acme

        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: the installed tool does not list run with --work" ]
        [ -z "$(_run_calls)" ]
    done
}

@test "a tool that lists run with --work but not --retention-days (slice 113's) is never asked, and the tick runs in bash" {
    local lacks
    for lacks in "run check --retention-days" "run exec --retention-days" $'run check --retention-days\nrun exec --retention-days'; do
        printf '%s\n' "${lacks}" > "${TEST_TMP}/lacks"
        _checked

        run --separate-stderr exec_oneshot_through_tool acme --owner acme

        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: the installed tool does not list run with --retention-days" ]
        [ -z "$(_run_calls)" ]
    done
}

@test "a tool that lists run with --retention-days but not each GitHub step option (slice 114's) is never asked, and the tick runs in bash" {
    local option lacks
    for option in status-url mcp-url login-attempts login-delay component serious-impact outage-status; do
        for lacks in "run check --${option}" "run exec --${option}" "run check --${option}"$'\n'"run exec --${option}"; do
            printf '%s\n' "${lacks}" > "${TEST_TMP}/lacks"
            _checked

            run --separate-stderr exec_oneshot_through_tool acme --owner acme

            [ "${status}" -eq 0 ]
            [ -z "${output}" ]
            [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: the installed tool does not list run with --${option}" ]
            [ -z "$(_run_calls)" ]
        done
    done
}

@test "an option line with more after it or for the other command does not count as the GitHub step option" {
    local option command caps
    for option in "${GITHUB_STEP_OPTIONS[@]}"; do
        for command in check exec; do
            for caps in "run ${command} --${option} x" "run ${command} --${option}x" "run ${command} x --${option}"; do
                _checked
                ORCHESTRATOR_CMD_CAPABILITIES="${ORCHESTRATOR_CMD_CAPABILITIES/$'\n'"run ${command} --${option}"$'\n'/$'\n'"${caps}"$'\n'}"
                [[ "${ORCHESTRATOR_CMD_CAPABILITIES}" != *$'\n'"run ${command} --${option}"$'\n'* ]]

                run --separate-stderr exec_oneshot_through_tool acme --owner acme

                [ "${status}" -eq 0 ]
                [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: the installed tool does not list run with --${option}" ]
                [ -z "$(_run_calls)" ]
            done
        done
    done
}

@test "the GitHub steps' values are passed as the gate, the invitations and the login read them, each list item in order" {
    local -a argv expected
    local i j
    _checked
    GITHUB_STATUS_URL="file://${TEST_TMP}/the status.json"
    ORCHESTRATOR_CFWF_MCP_URL="http://127.0.0.1:9/the mcp"
    GH_USER_RETRY_ATTEMPTS=12 GH_USER_RETRY_DELAY_SECS=0
    GITHUB_HEALTH_COMPONENTS=("Git Operations" "a --component b" "" Actions)
    GITHUB_HEALTH_SERIOUS_IMPACTS=(critical)
    GITHUB_HEALTH_OUTAGE_STATUSES=(major_outage "partial outage")

    run exec_oneshot_through_tool acme --owner acme

    [ "${status}" -eq 0 ]
    mapfile -d '' -t argv < "${TEST_TMP}/check-argv"
    expected=(--retention-days 30 --status-url "file://${TEST_TMP}/the status.json" --mcp-url "http://127.0.0.1:9/the mcp"
        --login-attempts 12 --login-delay 0 --priorities-url "${PRIORITIES_URL}"
        --priorities-attempts "${PRIORITIES_FETCH_RETRY_ATTEMPTS}" --priorities-delay "${PRIORITIES_FETCH_RETRY_DELAY_SECS}"
        --component "Git Operations" --component "a --component b" --component ""
        --component Actions --serious-impact critical --outage-status major_outage --outage-status "partial outage"
        --owner acme --path "${PATH}")
    for i in "${!argv[@]}"; do [ "${argv[i]}" != --retention-days ] || break; done
    [ "${argv[i]}" = --retention-days ]
    for j in "${!expected[@]}"; do
        [ "${argv[i + j]}" = "${expected[j]}" ]
    done
    # the exec gets the same
    [ "$(_run_calls | sed -n 1p)" = "run check ${argv[*]:2}" ]
    [ "$(_run_calls | sed -n 2p)" = "run exec ${argv[*]:2}" ]

    # empty lists pass nothing
    _checked
    GITHUB_HEALTH_COMPONENTS=() GITHUB_HEALTH_SERIOUS_IMPACTS=() GITHUB_HEALTH_OUTAGE_STATUSES=()
    run exec_oneshot_through_tool acme --owner acme
    [[ "$(_run_calls | sed -n 1p)" == *" --login-attempts 12 --login-delay 0 --priorities-url ${PRIORITIES_URL} --priorities-attempts ${PRIORITIES_FETCH_RETRY_ATTEMPTS} --priorities-delay ${PRIORITIES_FETCH_RETRY_DELAY_SECS} --owner acme --path "* ]]
}

@test "a tool that lists run with the GitHub step options but not each work-queue option (slice 115's) is never asked, and the tick runs in bash" {
    local option lacks
    for option in "${QUEUE_OPTIONS[@]}"; do
        for lacks in "run check --${option}" "run exec --${option}" "run check --${option}"$'\n'"run exec --${option}"; do
            printf '%s\n' "${lacks}" > "${TEST_TMP}/lacks"
            _checked

            run --separate-stderr exec_oneshot_through_tool acme --owner acme

            [ "${status}" -eq 0 ]
            [ -z "${output}" ]
            [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: the installed tool does not list run with --${option}" ]
            [ -z "$(_run_calls)" ]
        done
    done
}

@test "a tool that lists run with the work-queue options but not --child (slice 116's) is never asked, and the tick runs in bash" {
    local lacks
    for lacks in "run check --child" "run exec --child" $'run check --child\nrun exec --child'; do
        printf '%s\n' "${lacks}" > "${TEST_TMP}/lacks"
        _checked

        run --separate-stderr exec_oneshot_through_tool acme --owner acme

        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: the installed tool does not list run with --child" ]
        [ -z "$(_run_calls)" ]
    done
}

@test "a tool that lists run with --child but not --loop (slice 117's) is never asked, and the tick runs in bash" {
    local lacks
    for lacks in "run check --loop" "run exec --loop" $'run check --loop\nrun exec --loop'; do
        printf '%s\n' "${lacks}" > "${TEST_TMP}/lacks"
        _checked

        run --separate-stderr exec_oneshot_through_tool acme --owner acme

        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: the installed tool does not list run with --loop" ]
        [ -z "$(_run_calls)" ]
    done
}

@test "--child and --loop are passed once, last before --, so the tool runs the re-run as its child and drives its loop (slices 117-118)" {
    _checked

    run exec_oneshot_through_tool acme --owner acme --child

    [ "${status}" -eq 0 ]
    local line
    for line in "$(_run_calls | sed -n 1p)" "$(_run_calls | sed -n 2p)"; do
        [[ "${line}" == *" --home ${HOME} --child --loop --pr-read --pr-blocked --pr-blocked-side --pr-blocked-notice --pr-standoff -- --owner acme --child" ]]
        [ "$(grep -o -- ' --child' <<< "${line}" | wc -l)" -eq 2 ]
        [ "$(grep -o -- ' --loop' <<< "${line}" | wc -l)" -eq 1 ]
    done
}

@test "the work queue's feed URL and retries are passed as read_work_queue reads them, an empty URL as empty" {
    local -a argv
    local i
    for PRIORITIES_URL in "http://127.0.0.1:9/the feed?x=1" ""; do
        _checked
        PRIORITIES_FETCH_RETRY_ATTEMPTS=12 PRIORITIES_FETCH_RETRY_DELAY_SECS=0

        run exec_oneshot_through_tool acme --owner acme

        [ "${status}" -eq 0 ]
        mapfile -d '' -t argv < "${TEST_TMP}/check-argv"
        for i in "${!argv[@]}"; do [ "${argv[i]}" != --login-delay ] || break; done
        [ "${argv[i]}" = --login-delay ]
        [ "${argv[i + 2]}" = --priorities-url ]
        [ "${argv[i + 3]}" = "${PRIORITIES_URL}" ]
        [ "${argv[i + 4]}" = --priorities-attempts ]
        [ "${argv[i + 5]}" = 12 ]
        [ "${argv[i + 6]}" = --priorities-delay ]
        [ "${argv[i + 7]}" = 0 ]
        [ "$(_run_calls | sed -n 2p)" = "run exec ${argv[*]:2}" ]
    done
}

@test "the GitHub steps' values are lib/globals' defaults unless the environment sets them" {
    run env GH_USER_RETRY_ATTEMPTS=7 GH_USER_RETRY_DELAY_SECS=0 ORCHESTRATOR_CFWF_MCP_URL=http://x/mcp GITHUB_STATUS_URL=file:///s \
        bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s|" "${GITHUB_STATUS_URL}" "${ORCHESTRATOR_CFWF_MCP_URL}" \
            "${GH_USER_RETRY_ATTEMPTS}" "${GH_USER_RETRY_DELAY_SECS}"'
    [ "${output}" = "file:///s|http://x/mcp|7|0|" ]
    run env -u GH_USER_RETRY_ATTEMPTS -u GH_USER_RETRY_DELAY_SECS -u ORCHESTRATOR_CFWF_MCP_URL -u GITHUB_STATUS_URL \
        bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s|" "${GITHUB_STATUS_URL}" "${ORCHESTRATOR_CFWF_MCP_URL}" \
            "${GH_USER_RETRY_ATTEMPTS}" "${GH_USER_RETRY_DELAY_SECS}"'
    [ "${output}" = "https://www.githubstatus.com/api/v2/summary.json|https://workflow-mcp.markridgwell.com/mcp|3|2|" ]
}

@test "the retention period is SESSION_DENIALS_RETENTION_DAYS, which the daily digest prunes by" {
    _checked
    SESSION_DENIALS_RETENTION_DAYS=7
    run exec_oneshot_through_tool ""
    [[ "$(_run_calls | sed -n 1p)" == *" --work ${WORK} --retention-days 7 --status-url ${GITHUB_STATUS_URL} --mcp-url "* ]]
}

@test "WORK is passed as the disk-space guard reads it, even when empty" {
    local line
    _checked
    WORK="${TEST_TMP}/the work"
    run exec_oneshot_through_tool ""
    line=$(_run_calls | sed -n 1p)
    [[ "${line}" == *" --config-dir ${XDG_CONFIG_HOME} --work ${TEST_TMP}/the work --retention-days 30 $(_github_step_arguments) --path "* ]]

    _checked
    WORK=""
    run exec_oneshot_through_tool ""
    line=$(_run_calls | sed -n 1p)
    [[ "${line}" == *" --config-dir ${XDG_CONFIG_HOME} --work  --retention-days 30 $(_github_step_arguments) --path "* ]]
}

@test "the config directory is validate_config's: XDG_CONFIG_HOME, else HOME's .config" {
    local line
    _checked
    XDG_CONFIG_HOME="${TEST_TMP}/the config"
    run exec_oneshot_through_tool ""
    line=$(_run_calls | sed -n 1p)
    [[ "${line}" == *" --state-dir ${ORCHESTRATOR_STATE_DIR} --config-dir ${TEST_TMP}/the config --work ${WORK} --retention-days 30 $(_github_step_arguments) --path "* ]]

    _checked
    unset XDG_CONFIG_HOME
    run exec_oneshot_through_tool ""
    line=$(_run_calls | sed -n 1p)
    [[ "${line}" == *" --state-dir ${ORCHESTRATOR_STATE_DIR} --config-dir ${HOME}/.config --work ${WORK} --retention-days 30 $(_github_step_arguments) --path "* ]]
}

@test "the state directory is always passed, the owner only when main has one, and neither after --" {
    local line
    _checked
    ORCHESTRATOR_STATE_DIR="${TEST_TMP}/the state"

    run exec_oneshot_through_tool "" --x
    line=$(_run_calls | sed -n 1p)
    [[ "${line}" == *" --user $(id -un) --state-dir ${ORCHESTRATOR_STATE_DIR} --config-dir ${XDG_CONFIG_HOME} --work ${WORK} --retention-days 30 $(_github_step_arguments) --path "* ]]
    [[ "${line}" != *" --owner "* ]]
    [[ "${line}" == *" -- --x" ]]

    _checked
    run exec_oneshot_through_tool "a.b-c" --owner a.b-c
    line=$(_run_calls | sed -n 1p)
    [[ "${line}" == *" --state-dir ${ORCHESTRATOR_STATE_DIR} --config-dir ${XDG_CONFIG_HOME} --work ${WORK} --retention-days 30 $(_github_step_arguments) --owner a.b-c --path "*" -- --owner a.b-c" ]]

    _checked
    run exec_oneshot_through_tool
    [ "${status}" -eq 0 ]
    line=$(_run_calls | sed -n 1p)
    [[ "${line}" != *" --owner "* ]]
    [[ "${line}" == *" --" ]]
}

@test "the start-up values: PATH and HOME only when set, the socket only when not empty, the user as id -un" {
    local line
    _checked
    export SSH_AUTH_SOCK="${TEST_TMP}/agent sock"
    run exec_oneshot_through_tool ""
    line=$(_run_calls | sed -n 1p)
    [[ "${line}" == *" --user $(id -un) --state-dir ${ORCHESTRATOR_STATE_DIR} --config-dir ${XDG_CONFIG_HOME} --work ${WORK} --retention-days 30 $(_github_step_arguments) --path ${PATH} --home ${HOME} --ssh-auth-sock ${SSH_AUTH_SOCK} --child --loop --pr-read --pr-blocked --pr-blocked-side --pr-blocked-notice --pr-standoff --" ]]

    _checked
    SSH_AUTH_SOCK=""
    run bash -c 'unset HOME; source "'"${REPO_ROOT}"'/oneshot"
        ORCHESTRATOR_CMD="'"${ORCHESTRATOR_CMD}"'"; ORCHESTRATOR_CMD_CHECKED=1
        ORCHESTRATOR_CMD_CAPABILITIES='"'${RUN_CAPABILITIES}'"'
        ORCHESTRATOR_DOTNET_RUN=1 XDG_CONFIG_HOME=/x
        exec_oneshot_through_tool ""'
    line=$(_run_calls | sed -n 1p)
    [[ "${line}" == *" --env-file /x/orchestrator/.env "* ]]
    [[ "${line}" == *" --path ${PATH} --child --loop --pr-read --pr-blocked --pr-blocked-side --pr-blocked-notice --pr-standoff --" ]]
    [[ "${line}" != *" --home "* ]]
    [[ "${line}" != *" --ssh-auth-sock "* ]]
}

@test "a published tool, which lists no run, is never asked, and the tick runs in bash" {
    grep -v '^run ' "${CAPABILITIES_FILE}" > "${TEST_TMP}/lacks.all"
    grep '^run ' "${CAPABILITIES_FILE}" > "${TEST_TMP}/lacks"
    _checked

    run --separate-stderr exec_oneshot_through_tool acme --owner acme

    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"the installed tool does not list run" ]]
    [ -z "$(_run_calls)" ]
}

@test "a check that fails is no answer: the exec is never tried and the tick runs in bash" {
    local status_code
    for status_code in 1 2 3 9 126 127 130; do
        _checked
        printf '%s' "${status_code}" > "${TEST_TMP}/check-status"

        run --separate-stderr exec_oneshot_through_tool acme --owner acme

        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: ${ORCHESTRATOR_CMD} run check gave no answer (exit ${status_code})" ]
        [ "$(_run_calls | wc -l)" -eq 1 ]
    done
}

@test "a check that answers anything but ready on one line is no answer: the exec is never tried" {
    local answer
    # printf formats, so an answer can hold a NUL byte (a bash string cannot)
    for answer in "" "ready" 'ready\n\n' 'Ready\n' 'ready \n' ' ready\n' 'ready\nready\n' 'ready\r\n' 'yes\n' \
        're\0ady\n' 'ready\0\n' 'ready\n\0' '\0ready\n' '\0' 'ready\n\0\0'; do
        _checked
        # shellcheck disable=SC2059 # the answer is the format
        printf "${answer}" > "${TEST_TMP}/check-answer"

        run --separate-stderr exec_oneshot_through_tool acme --owner acme

        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: ${ORCHESTRATOR_CMD} run check did not answer ready" ]
        [ "$(_run_calls | wc -l)" -eq 1 ]
    done
}

@test "the check gets no stdin" {
    _checked
    printf '#!/usr/bin/env bash\n[ "$2" = check ] || exit 0\ncat > %q/check-stdin\nprintf "ready\\n"\n' "${TEST_TMP}" > "${STUB_BIN}/check-reader"
    chmod +x "${STUB_BIN}/check-reader"
    ORCHESTRATOR_CMD="${STUB_BIN}/check-reader"

    run exec_oneshot_through_tool acme --owner acme <<< "the tick's own stdin"

    [ -e "${TEST_TMP}/check-stdin" ]
    [ ! -s "${TEST_TMP}/check-stdin" ]
}

@test "an exec that fails runs the tick in bash, with the mark removed and execfail as it was" {
    _checked
    touch "${TEST_TMP}/unrunnable-after-check"

    run --separate-stderr bash -c 'source "'"${REPO_ROOT}"'/oneshot"
        ORCHESTRATOR_CMD="'"${ORCHESTRATOR_CMD}"'"; ORCHESTRATOR_CMD_CHECKED=1
        ORCHESTRATOR_CMD_CAPABILITIES='"'${RUN_CAPABILITIES}'"'
        ORCHESTRATOR_DOTNET_RUN=1
        exec_oneshot_through_tool acme --owner acme
        printf "returned mark=%s execfail=%s\n" "${ORCHESTRATOR_RUN_EXEC-unset}" "$(shopt -q execfail && echo on || echo off)"
        env | grep -c "^ORCHESTRATOR_RUN_EXEC=" || true'

    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: ${ORCHESTRATOR_CMD} could not be run" ]]
    [[ "${output}" == *$'returned mark=unset execfail=off\n0' ]]
}

@test "unreadable signal sets run the tick in bash without asking" {
    _checked
    _run_exec_signal_sets() { return 1; }

    run --separate-stderr exec_oneshot_through_tool acme --owner acme

    [ "${status}" -eq 0 ]
    [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: this process's signal sets could not be read" ]
    [ -z "$(_run_calls)" ]
}

@test "an open-files limit that cannot be read or is not a number runs the tick in bash without asking" {
    local limit
    # shellcheck disable=SC2329 # replaces the builtin for exec_oneshot_through_tool
    ulimit() {
        [ "${limit}" != fail ] || return 1
        printf '%s\n' "${limit}"
    }
    for limit in fail "" 12x -1 " 5" "5 " 0x10; do
        _checked

        run --separate-stderr exec_oneshot_through_tool acme --owner acme

        [ "${status}" -eq 0 ]
        [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: this process's open-files limit could not be read" ]
        [ -z "$(_run_calls)" ]
    done

    limit=unlimited
    _checked
    run --separate-stderr exec_oneshot_through_tool acme --owner acme
    [[ "$(_run_calls | sed -n 1p)" == *" --open-files unlimited --start-up "*" -- --owner acme" ]]
}

# --- the re-run -------------------------------------------------------------------------------------------------------

@test "take_run_exec_mark marks a re-run only for its parent's PID (the tool's, slice 117), and always removes the mark" {
    local mark expected
    [ "$$" != "${PPID}" ]
    for mark in "${PPID}" "$$" "1" "" "${PPID} " "x${PPID}" "0${PPID}" unset; do
        if [ "${mark}" = unset ]; then
            unset ORCHESTRATOR_RUN_EXEC
        else
            export ORCHESTRATOR_RUN_EXEC="${mark}"
        fi
        expected=0
        [ "${mark}" != "${PPID}" ] || expected=1

        take_run_exec_mark

        [ "${ONESHOT_RUN_REEXEC}" = "${expected}" ]
        [ -z "${ORCHESTRATOR_RUN_EXEC+set}" ]
        [ "$(env | grep -c '^ORCHESTRATOR_RUN_EXEC=')" = 0 ]
    done
}

@test "take_run_exec_mark takes the tool's cgroup parent only in a re-run, and removes it only there" {
    local mark parent
    for mark in "${PPID}" "$$" "1" unset; do
        for parent in "/system.slice/o.service" "" $'/a\nb' unset; do
            if [ "${mark}" = unset ]; then unset ORCHESTRATOR_RUN_EXEC; else export ORCHESTRATOR_RUN_EXEC="${mark}"; fi
            if [ "${parent}" = unset ]; then
                unset ORCHESTRATOR_RUN_CGROUP_PARENT
            else
                export ORCHESTRATOR_RUN_CGROUP_PARENT="${parent}"
            fi
            _ONESHOT_RUN_CGROUP_PARENT=stale _ONESHOT_RUN_CGROUP_PARENT_GIVEN=stale

            take_run_exec_mark

            if [ "${mark}" = "${PPID}" ]; then
                [ -z "${ORCHESTRATOR_RUN_CGROUP_PARENT+set}" ]
                [ "$(env | grep -c '^ORCHESTRATOR_RUN_CGROUP_PARENT=')" = 0 ]
                if [ "${parent}" = unset ]; then
                    [ "${_ONESHOT_RUN_CGROUP_PARENT_GIVEN}" = 0 ]
                    [ -z "${_ONESHOT_RUN_CGROUP_PARENT}" ]
                else
                    [ "${_ONESHOT_RUN_CGROUP_PARENT_GIVEN}" = 1 ]
                    [ "${_ONESHOT_RUN_CGROUP_PARENT}" = "${parent}" ]
                fi
            else
                [ "${_ONESHOT_RUN_CGROUP_PARENT_GIVEN}" = 0 ]
                [ -z "${_ONESHOT_RUN_CGROUP_PARENT}" ]
                if [ "${parent}" = unset ]; then
                    [ -z "${ORCHESTRATOR_RUN_CGROUP_PARENT+set}" ]
                else
                    [ "${ORCHESTRATOR_RUN_CGROUP_PARENT}" = "${parent}" ]
                fi
            fi
        done
    done
}

@test "take_run_exec_mark takes the tool's lock mark only in a re-run, only as 1 or 0, and removes it only there" {
    local mark locked
    for mark in "${PPID}" "$$" "1" unset; do
        for locked in 1 "" 0 " 1" "1 " 2 unset; do
            if [ "${mark}" = unset ]; then unset ORCHESTRATOR_RUN_EXEC; else export ORCHESTRATOR_RUN_EXEC="${mark}"; fi
            if [ "${locked}" = unset ]; then unset ORCHESTRATOR_RUN_LOCKED; else export ORCHESTRATOR_RUN_LOCKED="${locked}"; fi
            _ONESHOT_RUN_LOCKED=stale

            take_run_exec_mark

            if [ "${mark}" = "${PPID}" ]; then
                [ -z "${ORCHESTRATOR_RUN_LOCKED+set}" ]
                [ "$(env | grep -c '^ORCHESTRATOR_RUN_LOCKED=')" = 0 ]
                case "${locked}" in
                    0 | 1) [ "${_ONESHOT_RUN_LOCKED}" = "${locked}" ] ;;
                    *) [ -z "${_ONESHOT_RUN_LOCKED}" ] ;;
                esac
            else
                [ -z "${_ONESHOT_RUN_LOCKED}" ]
                if [ "${locked}" = unset ]; then
                    [ -z "${ORCHESTRATOR_RUN_LOCKED+set}" ]
                else
                    [ "${ORCHESTRATOR_RUN_LOCKED}" = "${locked}" ]
                fi
            fi
        done
    done
}

@test "take_run_exec_mark takes the tool's login only in a re-run, an empty one as given, and removes it only there" {
    local mark login
    for mark in "${PPID}" "$$" "1" unset; do
        for login in tool-login "" " " $'a\nb' unset; do
            if [ "${mark}" = unset ]; then unset ORCHESTRATOR_RUN_EXEC; else export ORCHESTRATOR_RUN_EXEC="${mark}"; fi
            if [ "${login}" = unset ]; then unset ORCHESTRATOR_RUN_GH_ME; else export ORCHESTRATOR_RUN_GH_ME="${login}"; fi
            _ONESHOT_RUN_GH_ME=stale _ONESHOT_RUN_GH_ME_GIVEN=stale

            take_run_exec_mark

            if [ "${mark}" = "${PPID}" ]; then
                [ -z "${ORCHESTRATOR_RUN_GH_ME+set}" ]
                [ "$(env | grep -c '^ORCHESTRATOR_RUN_GH_ME=')" = 0 ]
                if [ "${login}" = unset ]; then
                    [ "${_ONESHOT_RUN_GH_ME_GIVEN}" = 0 ]
                    [ -z "${_ONESHOT_RUN_GH_ME}" ]
                else
                    [ "${_ONESHOT_RUN_GH_ME_GIVEN}" = 1 ]
                    [ "${_ONESHOT_RUN_GH_ME}" = "${login}" ]
                fi
            else
                [ "${_ONESHOT_RUN_GH_ME_GIVEN}" = 0 ]
                [ -z "${_ONESHOT_RUN_GH_ME}" ]
                if [ "${login}" = unset ]; then
                    [ -z "${ORCHESTRATOR_RUN_GH_ME+set}" ]
                else
                    [ "${ORCHESTRATOR_RUN_GH_ME}" = "${login}" ]
                    [ "$(env | grep -c '^ORCHESTRATOR_RUN_GH_ME=')" = 1 ]
                fi
            fi
        done
    done
}

@test "take_run_exec_mark reads the tool's work-queue answer off its descriptor only in a re-run, then closes it and removes the name" {
    local mark fd
    for mark in "${PPID}" "$$" "1" unset; do
        printf '%s\0' ok 1 '[{"id":1}]' 0 1 Issue o/r 'High priority' ok > "${TEST_TMP}/answer"
        exec {fd}< "${TEST_TMP}/answer"
        rm -f "${TEST_TMP}/answer"
        if [ "${mark}" = unset ]; then unset ORCHESTRATOR_RUN_EXEC; else export ORCHESTRATOR_RUN_EXEC="${mark}"; fi
        export ORCHESTRATOR_RUN_WORK_QUEUE="${fd}"
        _ONESHOT_RUN_WORK_QUEUE=(stale) _ONESHOT_RUN_WORK_QUEUE_GIVEN=stale

        take_run_exec_mark

        if [ "${mark}" = "${PPID}" ]; then
            [ -z "${ORCHESTRATOR_RUN_WORK_QUEUE+set}" ]
            [ "$(env | grep -c '^ORCHESTRATOR_RUN_WORK_QUEUE=')" = 0 ]
            [ "${_ONESHOT_RUN_WORK_QUEUE_GIVEN}" = 1 ]
            [ "${#_ONESHOT_RUN_WORK_QUEUE[@]}" -eq 9 ]
            [ "${_ONESHOT_RUN_WORK_QUEUE[2]}" = '[{"id":1}]' ]
            [ "${_ONESHOT_RUN_WORK_QUEUE[7]}" = 'High priority' ]
            [ "${_ONESHOT_RUN_WORK_QUEUE[8]}" = ok ]
            [ ! -e "/proc/self/fd/${fd}" ]
        else
            [ "${_ONESHOT_RUN_WORK_QUEUE_GIVEN}" = 0 ]
            [ "${#_ONESHOT_RUN_WORK_QUEUE[@]}" -eq 0 ]
            [ "${ORCHESTRATOR_RUN_WORK_QUEUE}" = "${fd}" ]
            [ -e "/proc/self/fd/${fd}" ]
            exec {fd}<&-
        fi
    done
    unset ORCHESTRATOR_RUN_EXEC ORCHESTRATOR_RUN_WORK_QUEUE
}

@test "_take_run_work_queue reads only a plain descriptor number from 10 open on a regular file, and leaves any other alone" {
    local fd pipe dir lock value
    printf '%s\0' ok 0 '[]' 0 > "${TEST_TMP}/answer"
    exec {fd}< "${TEST_TMP}/answer"
    exec {pipe}< <(printf '%s\0' ok 0 '[]' 0)
    exec {dir}< "${TEST_TMP}"
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/locks"
    exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock"
    for value in "" 9 "0${fd}" "00${fd}" " ${fd}" "${fd} " "+${fd}" "-${fd}" "${fd}x" "1e1" "١٠" 1234567890 \
        99999 "${pipe}" "${dir}" 0 1 2 $'10\n'; do
        _ONESHOT_RUN_WORK_QUEUE=() _ONESHOT_RUN_WORK_QUEUE_GIVEN=0
        run --separate-stderr _take_run_work_queue "${value}"
        [ "${status}" -eq 0 ]
        [ -z "${output}${stderr}" ]
        _take_run_work_queue "${value}"
        [ "${_ONESHOT_RUN_WORK_QUEUE_GIVEN}" = 0 ]
        [ "${#_ONESHOT_RUN_WORK_QUEUE[@]}" -eq 0 ]
    done
    # the lock, the pipe and the directory are still open; the pipe still holds its answer
    [ -e /proc/self/fd/9 ] && [ -e "/proc/self/fd/${pipe}" ] && [ -e "/proc/self/fd/${dir}" ]
    exec {pipe}<&- {dir}<&-

    _take_run_work_queue "${fd}"
    [ "${_ONESHOT_RUN_WORK_QUEUE_GIVEN}" = 1 ]
    [ "${_ONESHOT_RUN_WORK_QUEUE[*]}" = "ok 0 [] 0" ]
    [ ! -e "/proc/self/fd/${fd}" ]

    # an empty answer is taken as given, for the re-run's parse to refuse
    : > "${TEST_TMP}/empty"
    exec {fd}< "${TEST_TMP}/empty"
    _take_run_work_queue "${fd}"
    [ "${_ONESHOT_RUN_WORK_QUEUE_GIVEN}" = 1 ]
    [ "${#_ONESHOT_RUN_WORK_QUEUE[@]}" -eq 0 ]
    [ ! -e "/proc/self/fd/${fd}" ]
}

@test "sourced, no work queue is taken, and a descriptor named in the environment stays open" {
    printf '%s\0' ok 0 '[]' 0 > "${TEST_TMP}/answer"
    run bash -c 'exec 17< "'"${TEST_TMP}"'/answer"; export ORCHESTRATOR_RUN_WORK_QUEUE=17; source "'"${REPO_ROOT}"'/oneshot"
        printf "%s|" "${ONESHOT_RUN_QUEUE_DONE}" "${_ONESHOT_RUN_WORK_QUEUE_GIVEN}" "${#_ONESHOT_RUN_WORK_QUEUE[@]}" "${ORCHESTRATOR_RUN_WORK_QUEUE}"
        [ -e /proc/self/fd/17 ] && printf open'
    [ "${output}" = "0|0|0|17|open" ]
}

@test "sourced, the GitHub steps are not marked done and no login is taken" {
    run env ORCHESTRATOR_RUN_GH_ME=from-the-environment bash -c 'source "'"${REPO_ROOT}"'/oneshot"
        printf "%s|" "${ONESHOT_RUN_GITHUB_DONE}" "${_ONESHOT_RUN_GH_ME_GIVEN}" "${_ONESHOT_RUN_GH_ME}" "${_GH_ME}" "${ORCHESTRATOR_RUN_GH_ME}"'
    [ "${output}" = "0|0|||from-the-environment|" ]
}

@test "a re-run skips pinned execution and the self-install" {
    ONESHOT_RUN_REEXEC=1
    export ORCHESTRATOR_SELF_UPDATE_MANAGED=1
    pinned_exec_resolve() { touch "${TEST_TMP}/resolved"; }
    _self_install_locked() { touch "${TEST_TMP}/installed"; }

    run --separate-stderr exec_pinned_oneshot --owner acme
    [ "${status}" -eq 0 ]
    [ -z "${output}${stderr}" ]
    run --separate-stderr self_install_orchestrator_cmd
    [ "${status}" -eq 0 ]
    [ -z "${output}${stderr}" ]

    [ ! -e "${TEST_TMP}/resolved" ]
    [ ! -e "${TEST_TMP}/installed" ]
}

@test "main takes the mark before pinned execution and hands over right after the capabilities check" {
    local body
    body=$(declare -f main)
    grep -A1 '^ *take_run_exec_mark;$' <<< "${body}" | grep -q '^ *exec_pinned_oneshot "\${main_args\[@\]}";$'
    grep -A1 '^ *check_orchestrator_cmd_capabilities;$' <<< "${body}" \
        | grep -q '^ *\[ "\${ONESHOT_RUN_REEXEC}" = 1 \] || exec_oneshot_through_tool "\${owner_filter}" "\${main_args\[@\]}";$'
}

@test "take_run_start_up_mark marks only the tool's re-run under a checked tool that lists run exec --start-up, --state-dir, --config-dir, --work and --retention-days" {
    local reexec checked caps expected all=$'\nrun exec --start-up\nrun exec --state-dir\nrun exec --config-dir\nrun exec --work\nrun exec --retention-days\n'
    _ONESHOT_RUN_CGROUP_PARENT_GIVEN=1 _ONESHOT_RUN_CGROUP_PARENT=
    for reexec in 0 1; do
        for checked in 0 1; do
            for caps in "${all}" $'\nrun exec --start-up\n' $'\nrun exec --state-dir\n' $'\nrun exec\n' \
                $'\nrun exec --start-up\nrun exec --state-dir\n' $'\nrun exec --config-dir\n' \
                $'\nrun exec --start-up\nrun exec --config-dir\n' $'\nrun exec --state-dir\nrun exec --config-dir\n' \
                $'\nrun check --start-up\nrun check --state-dir\nrun check --config-dir\n' \
                $'\nrun exec --start-up x\nrun exec --state-dir\nrun exec --config-dir\n' \
                $'\nrun exec --start-up\nrun exec --state-dir\nrun check --config-dir\n' \
                $'\nrun exec --start-up\nrun exec --state-dir\nrun exec --config-dir x\n' \
                $'\nrun exec --start-up\nrun exec --state-dir\nrun exec --config-dir\n' \
                $'\nrun exec --start-up\nrun exec --state-dir\nrun exec --config-dir\nrun check --work\n' \
                $'\nrun exec --start-up\nrun exec --state-dir\nrun exec --config-dir\nrun exec --work\n' \
                $'\nrun exec --start-up\nrun exec --state-dir\nrun exec --config-dir\nrun exec --work\nrun check --retention-days\n' \
                $'\nrun exec --start-up\nrun exec --state-dir\nrun exec --config-dir\nrun exec --work\nrun exec --retention-days x\n' ""; do
                ONESHOT_RUN_REEXEC="${reexec}" ORCHESTRATOR_CMD_CHECKED="${checked}"
                ORCHESTRATOR_CMD_CAPABILITIES="${caps}"
                ONESHOT_RUN_START_UP_DONE=x ONESHOT_RUN_CGROUP_DONE=x
                expected=0
                [ "${reexec}${checked}${caps}" != "11${all}" ] || expected=1

                take_run_start_up_mark

                [ "${ONESHOT_RUN_START_UP_DONE}" = "${expected}" ]
                [ "${ONESHOT_RUN_CGROUP_DONE}" = "${expected}" ]
            done
        done
    done
}

@test "take_run_start_up_mark takes the handed-back cgroup parent; none or another warns and leaves the leaf to bash" {
    local given parent
    ONESHOT_RUN_REEXEC=1 ORCHESTRATOR_CMD_CHECKED=1
    ORCHESTRATOR_CMD_CAPABILITIES="${EXEC_CAPABILITIES}"
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/locks"
    exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/_global.lock"
    _ONESHOT_RUN_LOCKED=1 _ONESHOT_RUN_GH_ME_GIVEN=1 _ONESHOT_RUN_GH_ME=tool-login
    _ONESHOT_RUN_WORK_QUEUE_GIVEN=1 _ONESHOT_RUN_WORK_QUEUE=(ok 0 '[]' 0)
    for parent in "" "/system.slice/o.service" "/system.slice/" $'/system.slice/a\nb'; do
        _ONESHOT_RUN_CGROUP_PARENT_GIVEN=1 _ONESHOT_RUN_CGROUP_PARENT="${parent}" PODMAN_CGROUP_PARENT=stale
        take_run_start_up_mark 2> "${TEST_TMP}/quiet"
        [ "${ONESHOT_RUN_START_UP_DONE}" = 1 ]
        [ "${ONESHOT_RUN_CGROUP_DONE}" = 1 ]
        [ "${PODMAN_CGROUP_PARENT}" = "${parent}" ]
        [ ! -s "${TEST_TMP}/quiet" ]
    done
    for given in 0 1; do
        for parent in "/user.slice/x" "/system.slice" "system.slice/o.service" " /system.slice/o.service" "x"; do
            [ "${given}" = 1 ] || parent=""
            _ONESHOT_RUN_CGROUP_PARENT_GIVEN="${given}" _ONESHOT_RUN_CGROUP_PARENT="${parent}" PODMAN_CGROUP_PARENT=""
            run --separate-stderr take_run_start_up_mark
            [ "${status}" -eq 0 ]
            [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): ${ORCHESTRATOR_CMD} gave no cgroup parent; setting up the cgroup leaf and checking the disk space in bash" ]
            take_run_start_up_mark 2> /dev/null
            [ "${ONESHOT_RUN_START_UP_DONE}" = 1 ]
            [ "${ONESHOT_RUN_CGROUP_DONE}" = 0 ]
            [ -z "${PODMAN_CGROUP_PARENT}" ]
        done
    done
}

@test "take_run_start_up_mark takes the run lock as done only when the tool said so and descriptor 9 is the owner's lock file; one it left to bash is quiet" {
    local owner locked fd expected
    ONESHOT_RUN_REEXEC=1 ORCHESTRATOR_CMD_CHECKED=1
    ORCHESTRATOR_CMD_CAPABILITIES="${EXEC_CAPABILITIES}"
    _ONESHOT_RUN_CGROUP_PARENT_GIVEN=1 _ONESHOT_RUN_CGROUP_PARENT="" _ONESHOT_RUN_GH_ME_GIVEN=1 _ONESHOT_RUN_GH_ME=tool-login
    _ONESHOT_RUN_WORK_QUEUE_GIVEN=1 _ONESHOT_RUN_WORK_QUEUE=(ok 0 '[]' 0)
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/locks"
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): ${ORCHESTRATOR_CMD} did not hand over the run lock; taking it and running the daily digest in bash"
    for owner in "" acme; do
        for locked in 1 0 ""; do
            for fd in own other global link closed; do
                case "${fd}" in
                    own) exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/${owner:-_global}.lock" ;;
                    other) exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/other.lock" ;;
                    global)
                        # the other key: the no-owner run's lock for an owner's run, and an owner's for the no-owner run
                        if [ -n "${owner}" ]; then exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/_global.lock"; else exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock"; fi
                        ;;
                    link)
                        ln -sfn "${ORCHESTRATOR_STATE_DIR}/locks/${owner:-_global}.lock" "${TEST_TMP}/lock-link"
                        exec 9> "${TEST_TMP}/lock-link"
                        ;;
                    closed) exec 9>&- ;;
                esac
                _ONESHOT_RUN_LOCKED="${locked}"
                expected=0
                [ "${locked}" != 1 ] || [ "${fd}" = other ] || [ "${fd}" = global ] || [ "${fd}" = closed ] || expected=1

                take_run_start_up_mark "${owner}" 2> "${TEST_TMP}/said"

                [ "${ONESHOT_RUN_LOCK_DONE}" = "${expected}" ]
                [ "${ONESHOT_RUN_GITHUB_DONE}" = "${expected}" ]
                [ "${ONESHOT_RUN_CGROUP_DONE}" = 1 ]
                if [ "${expected}" = 1 ] || [ "${locked}" = 0 ]; then
                    [ ! -s "${TEST_TMP}/said" ]
                else
                    [ "$(cat "${TEST_TMP}/said")" = $'\n'"${warning}" ]
                fi
            done
        done
    done
}

@test "take_run_start_up_mark leaves the run lock to bash without the cgroup parent, saying only that" {
    ONESHOT_RUN_REEXEC=1 ORCHESTRATOR_CMD_CHECKED=1 _ONESHOT_RUN_LOCKED=1
    ORCHESTRATOR_CMD_CAPABILITIES="${EXEC_CAPABILITIES}"
    _ONESHOT_RUN_CGROUP_PARENT_GIVEN=0 _ONESHOT_RUN_CGROUP_PARENT=""
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/locks"
    exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock"

    take_run_start_up_mark acme 2> "${TEST_TMP}/said"

    [ "${ONESHOT_RUN_LOCK_DONE}" = 0 ]
    [ "$(cat "${TEST_TMP}/said")" = $'\n'"! The tool's run (ORCHESTRATOR_DOTNET_RUN): ${ORCHESTRATOR_CMD} gave no cgroup parent; setting up the cgroup leaf and checking the disk space in bash" ]
}

@test "take_run_start_up_mark leaves the GitHub steps to the tool's run only with the lock, run exec listing their options and a login handed back" {
    local login option caps
    ONESHOT_RUN_REEXEC=1 ORCHESTRATOR_CMD_CHECKED=1 ORCHESTRATOR_CMD_CAPABILITIES="${EXEC_CAPABILITIES}"
    _ONESHOT_RUN_CGROUP_PARENT_GIVEN=1 _ONESHOT_RUN_CGROUP_PARENT=""
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/locks"
    exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock"
    _ONESHOT_RUN_LOCKED=1 _ONESHOT_RUN_WORK_QUEUE_GIVEN=1 _ONESHOT_RUN_WORK_QUEUE=(ok 0 '[]' 0)
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): ${ORCHESTRATOR_CMD} did not hand over the GitHub login; running the GitHub health gate, the invitations and the login in bash"

    # a login handed back, an empty one too (the tool's run could not resolve it): the re-run keeps it, without a word
    for login in tool-login "" " "; do
        _ONESHOT_RUN_GH_ME_GIVEN=1 _ONESHOT_RUN_GH_ME="${login}" _GH_ME=stale ONESHOT_RUN_GITHUB_DONE=x
        take_run_start_up_mark acme 2> "${TEST_TMP}/said"
        [ "${ONESHOT_RUN_LOCK_DONE}" = 1 ]
        [ "${ONESHOT_RUN_GITHUB_DONE}" = 1 ]
        [ "${_GH_ME}" = "${login}" ]
        [ ! -s "${TEST_TMP}/said" ]
    done

    # none handed back: one warning, and bash runs the three (_GH_ME as it was)
    _ONESHOT_RUN_GH_ME_GIVEN=0 _ONESHOT_RUN_GH_ME="" _GH_ME=stale ONESHOT_RUN_GITHUB_DONE=x
    take_run_start_up_mark acme 2> "${TEST_TMP}/said"
    [ "${ONESHOT_RUN_LOCK_DONE}" = 1 ]
    [ "${ONESHOT_RUN_GITHUB_DONE}" = 0 ]
    [ "${_GH_ME}" = stale ]
    [ "$(cat "${TEST_TMP}/said")" = $'\n'"${warning}" ]

    # a tool that does not list run exec with one of the options (only run check, or the line with more after it)
    for option in "${GITHUB_STEP_OPTIONS[@]}"; do
        for caps in "${EXEC_CAPABILITIES/$'\n'"run exec --${option}"$'\n'/$'\n'}" \
            "${EXEC_CAPABILITIES/$'\n'"run exec --${option}"$'\n'/$'\n'"run check --${option}"$'\n'}" \
            "${EXEC_CAPABILITIES/$'\n'"run exec --${option}"$'\n'/$'\n'"run exec --${option} x"$'\n'}"; do
            [ "${caps}" != "${EXEC_CAPABILITIES}" ]
            ORCHESTRATOR_CMD_CAPABILITIES="${caps}"
            _ONESHOT_RUN_GH_ME_GIVEN=1 _ONESHOT_RUN_GH_ME=tool-login _GH_ME=stale ONESHOT_RUN_GITHUB_DONE=x
            take_run_start_up_mark acme 2> "${TEST_TMP}/said"
            [ "${ONESHOT_RUN_LOCK_DONE}" = 1 ]
            [ "${ONESHOT_RUN_GITHUB_DONE}" = 0 ]
            [ "${_GH_ME}" = stale ]
            [ "$(cat "${TEST_TMP}/said")" = $'\n'"${warning}" ]
        done
    done
    ORCHESTRATOR_CMD_CAPABILITIES="${EXEC_CAPABILITIES}"

    # the lock left to bash, said (0) or not (anything else), or another lock on descriptor 9: the GitHub steps stay in
    # bash with no word of them, whatever login was handed back
    local lock_warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): ${ORCHESTRATOR_CMD} did not hand over the run lock; taking it and running the daily digest in bash"
    local locked
    for locked in 0 "" other; do
        _ONESHOT_RUN_LOCKED="${locked}"
        if [ "${locked}" = other ]; then
            _ONESHOT_RUN_LOCKED=1
            exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/other.lock"
        fi
        _ONESHOT_RUN_GH_ME_GIVEN=1 _ONESHOT_RUN_GH_ME=tool-login _GH_ME=stale ONESHOT_RUN_GITHUB_DONE=x
        take_run_start_up_mark acme 2> "${TEST_TMP}/said"
        [ "${ONESHOT_RUN_LOCK_DONE}" = 0 ]
        [ "${ONESHOT_RUN_GITHUB_DONE}" = 0 ]
        [ "${_GH_ME}" = stale ]
        if [ "${locked}" = 0 ]; then
            [ ! -s "${TEST_TMP}/said" ]
        else
            [ "$(cat "${TEST_TMP}/said")" = $'\n'"${lock_warning}" ]
        fi
    done
    exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock"
    _ONESHOT_RUN_LOCKED=1

    # no cgroup parent, not the re-run, an unchecked tool: nothing is done
    local case
    for case in no-cgroup-parent not-the-re-run unchecked; do
        ONESHOT_RUN_REEXEC=1 ORCHESTRATOR_CMD_CHECKED=1 _ONESHOT_RUN_CGROUP_PARENT_GIVEN=1
        case "${case}" in
            no-cgroup-parent) _ONESHOT_RUN_CGROUP_PARENT_GIVEN=0 ;;
            not-the-re-run) ONESHOT_RUN_REEXEC=0 ;;
            unchecked) ORCHESTRATOR_CMD_CHECKED=0 ;;
        esac
        _ONESHOT_RUN_GH_ME_GIVEN=1 _ONESHOT_RUN_GH_ME=tool-login _GH_ME=stale ONESHOT_RUN_GITHUB_DONE=x
        take_run_start_up_mark acme 2> /dev/null
        [ "${ONESHOT_RUN_GITHUB_DONE}" = 0 ]
        [ "${_GH_ME}" = stale ]
    done
}

@test "take_run_start_up_mark takes the work queue as read only after the GitHub steps, with run exec listing its options and an answer read_work_queue takes" {
    local answer option caps
    ONESHOT_RUN_REEXEC=1 ORCHESTRATOR_CMD_CHECKED=1 ORCHESTRATOR_CMD_CAPABILITIES="${EXEC_CAPABILITIES}"
    _ONESHOT_RUN_CGROUP_PARENT_GIVEN=1 _ONESHOT_RUN_CGROUP_PARENT=""
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/locks"
    exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock"
    _ONESHOT_RUN_LOCKED=1 _ONESHOT_RUN_GH_ME_GIVEN=1 _ONESHOT_RUN_GH_ME=tool-login
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): ${ORCHESTRATOR_CMD} did not hand over the work queue; reading it in bash"

    # answers read_work_queue takes: the work list's globals are set from them, without a word
    _ONESHOT_RUN_WORK_QUEUE_GIVEN=1 _ONESHOT_RUN_WORK_QUEUE=(ok 2 '[{"id":1},{"id":2}]' 1 'x/y' 1 Issue o/r High 2 PullRequest o/s Low ok bad-repo)
    _WORK_LIST_COUNT=stale ONESHOT_RUN_QUEUE_DONE=x
    take_run_start_up_mark acme 2> "${TEST_TMP}/said"
    [ ! -s "${TEST_TMP}/said" ]
    [ "${ONESHOT_RUN_GITHUB_DONE}" = 1 ]
    [ "${ONESHOT_RUN_QUEUE_DONE}" = 1 ]
    [ "${_WORK_LIST_COUNT}" = 2 ]
    [ "${_WORK_LIST_JSON}" = '[{"id":1},{"id":2}]' ]
    [ "${_WORK_ITEM_FIELDS[*]}" = "1 Issue o/r High 2 PullRequest o/s Low" ]
    [ "${_ITEM_GATES[*]}" = "ok bad-repo" ]
    [ "${_ITEM_GATES_IGNORED[*]}" = x/y ]
    _ONESHOT_RUN_WORK_QUEUE=(ok 0 '[]' 0)
    take_run_start_up_mark acme 2> "${TEST_TMP}/said"
    [ ! -s "${TEST_TMP}/said" ]
    [ "${ONESHOT_RUN_QUEUE_DONE}" = 1 ]
    [ "${_WORK_LIST_COUNT}" = 0 ]

    # none handed back, or one read_work_queue would not take (a gate it does not know among them): one warning, the
    # globals empty, and main reads the queue itself
    for answer in none "" unreachable unparseable 'unreachable|u' 'unparseable|u' 'ok|0|[]' 'ok|0|[]|1|x' 'ok|x|[]|0' \
        'ok|1|[{"id":1}]|0|1|Issue|o/r|High' 'ok|1|[{"id":1}]|0|1|Issue|o/r|High|approved' \
        'ok|1|[{"id":1}]|0|1|Issue|o/r|High|ok|ok' 'OK|0|[]|0'; do
        _ONESHOT_RUN_WORK_QUEUE=() _ONESHOT_RUN_WORK_QUEUE_GIVEN=1
        if [ "${answer}" = none ]; then
            _ONESHOT_RUN_WORK_QUEUE_GIVEN=0
        elif [ -n "${answer}" ]; then
            IFS='|' read -r -a _ONESHOT_RUN_WORK_QUEUE <<< "${answer}"
        fi
        _WORK_LIST_COUNT=stale _ITEM_GATES=(stale) ONESHOT_RUN_QUEUE_DONE=x
        take_run_start_up_mark acme 2> "${TEST_TMP}/said"
        [ "${ONESHOT_RUN_GITHUB_DONE}" = 1 ]
        [ "${ONESHOT_RUN_QUEUE_DONE}" = 0 ]
        # (none handed back leaves them to read_work_queue, which empties them first)
        [ "${answer}" = none ] || [ -z "${_WORK_LIST_COUNT}" ]
        [ "${answer}" = none ] || [ "${#_ITEM_GATES[@]}" -eq 0 ]
        [ "$(cat "${TEST_TMP}/said")" = $'\n'"${warning}" ]
    done

    # a tool that does not list run exec with one of the options (only run check, or the line with more after it)
    for option in "${QUEUE_OPTIONS[@]}"; do
        for caps in "${EXEC_CAPABILITIES/$'\n'"run exec --${option}"$'\n'/$'\n'}" \
            "${EXEC_CAPABILITIES/$'\n'"run exec --${option}"$'\n'/$'\n'"run check --${option}"$'\n'}" \
            "${EXEC_CAPABILITIES/$'\n'"run exec --${option}"$'\n'/$'\n'"run exec --${option} x"$'\n'}"; do
            [ "${caps}" != "${EXEC_CAPABILITIES}" ]
            ORCHESTRATOR_CMD_CAPABILITIES="${caps}"
            _ONESHOT_RUN_WORK_QUEUE_GIVEN=1 _ONESHOT_RUN_WORK_QUEUE=(ok 0 '[]' 0) ONESHOT_RUN_QUEUE_DONE=x
            take_run_start_up_mark acme 2> "${TEST_TMP}/said"
            [ "${ONESHOT_RUN_GITHUB_DONE}" = 1 ]
            [ "${ONESHOT_RUN_QUEUE_DONE}" = 0 ]
            [ "$(cat "${TEST_TMP}/said")" = $'\n'"${warning}" ]
        done
    done
    ORCHESTRATOR_CMD_CAPABILITIES="${EXEC_CAPABILITIES}"

    # without the GitHub steps (no login handed back) the queue is bash's too, with only the login's warning
    _ONESHOT_RUN_GH_ME_GIVEN=0 _ONESHOT_RUN_WORK_QUEUE_GIVEN=1 _ONESHOT_RUN_WORK_QUEUE=(ok 0 '[]' 0) ONESHOT_RUN_QUEUE_DONE=x
    take_run_start_up_mark acme 2> "${TEST_TMP}/said"
    [ "${ONESHOT_RUN_GITHUB_DONE}" = 0 ]
    [ "${ONESHOT_RUN_QUEUE_DONE}" = 0 ]
    [ "$(grep -c 'did not hand over' "${TEST_TMP}/said")" -eq 1 ]
    [ "$(grep -c 'work queue' "${TEST_TMP}/said")" -eq 0 ]

    # nor without the lock, or outside the re-run
    _ONESHOT_RUN_GH_ME_GIVEN=1 _ONESHOT_RUN_LOCKED=0 ONESHOT_RUN_QUEUE_DONE=x
    take_run_start_up_mark acme 2> /dev/null
    [ "${ONESHOT_RUN_QUEUE_DONE}" = 0 ]
    _ONESHOT_RUN_LOCKED=1 ONESHOT_RUN_REEXEC=0 ONESHOT_RUN_QUEUE_DONE=x
    take_run_start_up_mark acme 2> /dev/null
    [ "${ONESHOT_RUN_QUEUE_DONE}" = 0 ]
}

@test "main skips its Fetching line and read_work_queue only when the re-run took the work queue" {
    local body
    body=$(declare -f main)
    grep -q '^ *\[ "\${ONESHOT_RUN_QUEUE_DONE}" = 1 \] || info "Fetching priorities from \${PRIORITIES_URL}\.\.\.";$' <<< "${body}"
    grep -q '^ *\[ "\${ONESHOT_RUN_QUEUE_DONE}" = 1 \] || read_work_queue "\${owner_filter}" || queue_rc=\$?;$' <<< "${body}"
    [ "$(grep -c 'read_work_queue' <<< "${body}")" -eq 1 ]
}

@test "after the tool's start-up checks the re-run skips them: the required tools, the version line and the rest" {
    local body
    body=$(declare -f main)
    grep -A1 '^ *\[ "\${ONESHOT_RUN_REEXEC}" = 1 \] || exec_oneshot_through_tool "\${owner_filter}" "\${main_args\[@\]}";$' <<< "${body}" \
        | grep -q '^ *take_run_start_up_mark "\${owner_filter}";$'
    grep -A1 '^ *take_run_start_up_mark "\${owner_filter}";$' <<< "${body}" \
        | grep -q '^ *\[ "\${ONESHOT_RUN_START_UP_DONE}" = 1 \] || check_required_tools;$'
    [ "$(grep -c 'check_required_tools' <<< "${body}")" -eq 1 ]
    [ "$(grep -c '|| info "oneshot version: ' <<< "${body}")" -eq 2 ]
    [ "$(grep -c 'info "oneshot version: ' <<< "${body}")" -eq 2 ]
    # the stale-checkout check (slice 111): the tool ran it, so it is skipped here
    grep -q '^ *if \[ "\${ONESHOT_RUN_START_UP_DONE}" != 1 \] && \[ -n "\${ORCHESTRATOR_SELF_UPDATE_MANAGED:-}" \] && behind_count=\$(git_commits_behind ' <<< "${body}"
    [ "$(grep -c 'notify_discord_self_update_stale' <<< "${body}")" -eq 1 ]
    # validate_config, the signing key check and preload_ssh_keys (slice 112): the tool ran them too
    grep -q '^ *\[ "\${ONESHOT_RUN_START_UP_DONE}" = 1 \] || validate_config "\${owner_filter}";$' <<< "${body}"
    grep -q '^ *if \[ "\${ONESHOT_RUN_START_UP_DONE}" != 1 \] && \[ -n "\${GIT_SIGNING_KEY}" \]; then$' <<< "${body}"
    grep -q '^ *\[ "\${ONESHOT_RUN_START_UP_DONE}" = 1 \] || preload_ssh_keys;$' <<< "${body}"
    [ "$(grep -c 'validate_config' <<< "${body}")" -eq 1 ]
    [ "$(grep -c 'list-secret-keys' <<< "${body}")" -eq 1 ]
    [ "$(grep -c 'preload_ssh_keys' <<< "${body}")" -eq 1 ]
    # setup_cgroup_leaf and the disk-space guard (slice 113): the tool ran them unless it handed back no cgroup parent
    grep -A1 '^ *\[ "\${ONESHOT_RUN_START_UP_DONE}" = 1 \] || preload_ssh_keys;$' <<< "${body}" \
        | grep -q '^ *\[ "\${ONESHOT_RUN_CGROUP_DONE}" = 1 \] || setup_cgroup_leaf;$'
    grep -q '^ *if \[ "\${ONESHOT_RUN_CGROUP_DONE}" != 1 \] && ! check_disk_space; then$' <<< "${body}"
    [ "$(grep -c 'setup_cgroup_leaf' <<< "${body}")" -eq 1 ]
    [ "$(grep -c 'check_disk_space' <<< "${body}")" -eq 1 ]
    [ "$(grep -c 'notify_discord_low_disk_space' <<< "${body}")" -eq 1 ]
    # the run lock and the daily digest (slice 114): the tool took the lock and ran the digest unless it said otherwise
    grep -q '^ *take_run_start_up_mark "\${owner_filter}";$' <<< "${body}"
    grep -q '^ *\[ "\${ONESHOT_RUN_LOCK_DONE}" = 1 \] || mkdir -p "\${lock_dir}" || die "Failed to create lock directory at \${lock_dir}";$' <<< "${body}"
    grep -q '^ *\[ "\${ONESHOT_RUN_LOCK_DONE}" = 1 \] || exec 9> "\${lock_dir}/\${owner_filter:-_global}.lock";$' <<< "${body}"
    grep -q '^ *if \[ "\${ONESHOT_RUN_LOCK_DONE}" != 1 \] && ! flock --exclusive --nonblock 9; then$' <<< "${body}"
    grep -q '^ *\[ "\${ONESHOT_RUN_LOCK_DONE}" = 1 \] || run_daily_digest_rollover "\${owner_filter}";$' <<< "${body}"
    [ "$(grep -c 'flock' <<< "${body}")" -eq 1 ]
    [ "$(grep -c 'run_daily_digest_rollover' <<< "${body}")" -eq 1 ]
    # the GitHub health gate, the invitations and the login (slice 115): the tool ran them unless it handed back no login
    grep -A1 '^ *\[ "\${ONESHOT_RUN_LOCK_DONE}" = 1 \] || run_daily_digest_rollover "\${owner_filter}";$' <<< "${body}" \
        | grep -q '^ *\[ "\${ONESHOT_RUN_GITHUB_DONE}" = 1 \] || github_health_gate || exit 0;$'
    grep -A1 '^ *\[ "\${ONESHOT_RUN_GITHUB_DONE}" = 1 \] || github_health_gate || exit 0;$' <<< "${body}" \
        | grep -q '^ *\[ "\${ONESHOT_RUN_GITHUB_DONE}" = 1 \] || accept_owner_repo_invitations "\${owner_filter}";$'
    grep -B1 '^ *\[ "\${ONESHOT_RUN_QUEUE_DONE}" = 1 \] || info "Fetching priorities from \${PRIORITIES_URL}...";$' <<< "${body}" \
        | grep -q '^ *\[ "\${ONESHOT_RUN_GITHUB_DONE}" = 1 \] || resolve_gh_me || warn "Fetching priorities without the user parameter";$'
    [ "$(grep -c 'github_health_gate' <<< "${body}")" -eq 1 ]
    [ "$(grep -c 'accept_owner_repo_invitations' <<< "${body}")" -eq 1 ]
    # (resolve_gh_me's other call is an item's, later in the loop)
    [ "$(grep -c 'resolve_gh_me' <<< "${body}")" -eq 2 ]
    [ "$(grep -c 'ONESHOT_RUN_GITHUB_DONE' <<< "${body}")" -eq 3 ]
}

@test "sourced, nothing is marked done: load_env_config warns as before" {
    printf 'warn first\n' > "${TEST_TMP}/env-answer"

    [ "${ONESHOT_RUN_START_UP_DONE}" = 0 ]
    load_env_config 2> "${TEST_TMP}/loud"
    [ "$(cat "${TEST_TMP}/loud")" = $'\n! first' ]
}

@test "after the tool's start-up checks load_env_config applies the .env without repeating its warnings" {
    printf 'warn first\nset GIT_USER_NAME=me\nwarn second\n' > "${TEST_TMP}/env-answer"

    ONESHOT_RUN_START_UP_DONE=1
    load_env_config 2> "${TEST_TMP}/quiet"
    [ "${GIT_USER_NAME}" = me ]
    [ ! -s "${TEST_TMP}/quiet" ]

    ONESHOT_RUN_START_UP_DONE=0
    GIT_USER_NAME=""
    load_env_config 2> "${TEST_TMP}/loud"
    [ "${GIT_USER_NAME}" = me ]
    [ "$(cat "${TEST_TMP}/loud")" = $'\n! first\n\n! second' ]
}

@test "after the tool's start-up checks a line the re-run does not apply still stops the run" {
    printf 'warn first\nset NOT_A_SETTING=x\n' > "${TEST_TMP}/env-answer"
    ONESHOT_RUN_START_UP_DONE=1

    run --separate-stderr load_env_config

    [ "${status}" -eq 1 ]
    [[ "${stderr}" != *"first"* ]]
    [[ "${stderr}" == *"config env printed a line oneshot does not apply" ]]
}

# --- a whole run ------------------------------------------------------------------------------------------------------

# The lock directory as a file, so a whole run stops at the first step after the start-up checks the tool runs (the
# lock, whose mkdir dies)
_block_the_lock() {
    mkdir -p "${ORCHESTRATOR_STATE_DIR}"
    rm -rf "${ORCHESTRATOR_STATE_DIR}/locks"
    touch "${ORCHESTRATOR_STATE_DIR}/locks"
}

# setup_cgroup_leaf reads the cgroup of whatever runs the tests (a CI runner's is a system service's): a stand-in cut
# answers one outside /system.slice for it, so the switched-off run's leaf does nothing, as the re-run the stand-in
# tool hands an empty parent does, and every other cut is the real one
_pin_the_cgroup() {
    local real
    real=$(command -v cut)
    printf '#!/usr/bin/env bash\n[ "$*" != "-d: -f3 /proc/self/cgroup" ] || { printf "%%s\\n" /user.slice; exit 0; }\nexec %q "$@"\n' \
        "${real}" > "${STUB_BIN}/cut"
    chmod +x "${STUB_BIN}/cut"
}

# Runs the real oneshot as a process with the switch set to $1, to the lock (_block_the_lock), and prints its stdout and
# stderr; the stand-in's version is pinned, so the self-install has nothing to do
_oneshot_to_the_lock() {
    _block_the_lock
    [ -x "${STUB_BIN}/cut" ] || _pin_the_cgroup
    env -u ORCHESTRATOR_CMD -u ORCHESTRATOR_RUN_EXEC -u SSH_AUTH_SOCK -u ORCHESTRATOR_SELF_UPDATE_MANAGED \
        -u ORCHESTRATOR_RUN_CGROUP_PARENT ORCHESTRATOR_DOTNET_RUN="$1" ORCHESTRATOR_CMD_VERSION=9.9.9-main \
        "${REPO_ROOT}/oneshot" --owner acme 2>&1
}

@test "a whole run with the switch on gives the switched-off run's output and status, after the hand-over line" {
    touch "${TEST_TMP}/exec-back"

    run _oneshot_to_the_lock 0
    local off_status="${status}" off_output="${output}"
    [ "$(sed '$d' "${TEST_TMP}/calls")" = $'--capabilities\nconfig required-tools --path '"${PATH}"' --home '"${HOME}"$'\nconfig env\nconfig validate --config-dir '"${XDG_CONFIG_HOME}"' --uid '"${EUID}"' --owner acme --missing GIT_USER_NAME --missing GIT_USER_EMAIL --missing GIT_SIGNING_KEY' ]
    [[ "$(tail -n 1 "${TEST_TMP}/calls")" == "config disk-space --work "*" --home ${HOME}" ]]
    [[ "${off_output}" == *"Failed to create lock directory at ${ORCHESTRATOR_STATE_DIR}/locks" ]]
    rm -f "${TEST_TMP}/calls" "${TEST_TMP}/env-env"

    run _oneshot_to_the_lock 1

    [ "${status}" -eq "${off_status}" ]
    [ "${status}" -ne 0 ]
    [ "${output}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd runs this tick's oneshot again"$'\n'"${off_output}" ]
    [ "$(grep -c '^run check ' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^run exec ' "${TEST_TMP}/calls")" -eq 1 ]
    # the tool's run stops at the lock: there is no re-run
    [ "$(grep -c '^--capabilities$' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^config required-tools$' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^config required-tools ' "${TEST_TMP}/calls")" -eq 0 ]
    [ "$(grep -c '^config env$' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^config validate --from-run$' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^config validate ' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^config disk-space ' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^config disk-space --from-run$' "${TEST_TMP}/calls")" -eq 1 ]
}

# Runs the real oneshot as $1 (_oneshot_to_the_lock) does, past the lock and the daily digest to the GitHub health gate,
# which the stand-in gives no answer, so the run dies there; with ${TEST_TMP}/gate-answer it carries on past the
# invitations and the login to the work list, which the stand-in gives no answer either
_oneshot_to_the_health_gate() {
    mkdir -p "${ORCHESTRATOR_STATE_DIR}"
    [ -x "${STUB_BIN}/cut" ] || _pin_the_cgroup
    env -u ORCHESTRATOR_CMD -u ORCHESTRATOR_RUN_EXEC -u SSH_AUTH_SOCK -u ORCHESTRATOR_SELF_UPDATE_MANAGED \
        -u ORCHESTRATOR_RUN_CGROUP_PARENT -u ORCHESTRATOR_RUN_LOCKED -u ORCHESTRATOR_RUN_GH_ME ORCHESTRATOR_DOTNET_RUN="$1" \
        ORCHESTRATOR_CMD_VERSION=9.9.9-main "${REPO_ROOT}/oneshot" --owner acme 2>&1
}

# The stand-in's answer to `discovery work-queue`: an empty work list, on which a whole run ends with status 0
_empty_queue_answer() {
    printf '%s\0' ok 0 '[]' 0 > "${TEST_TMP}/queue-answer"
}

@test "a whole run past the lock: the re-run neither takes the lock nor runs the daily digest the tool's run did" {
    touch "${TEST_TMP}/exec-back" "${TEST_TMP}/gate-answer"
    _empty_queue_answer

    run _oneshot_to_the_health_gate 0
    local off_status="${status}" off_output="${output}"
    [ "${off_status}" -eq 0 ]
    [[ "${off_output}" == *$'\n'"→ Fetching priorities from ${PRIORITIES_URL}..."$'\n\n'"✓ No open work items found in priorities" ]]
    [ "$(grep -c '^state digest-due --state-dir '"${ORCHESTRATOR_STATE_DIR}"' --owner acme ' "${TEST_TMP}/calls")" -eq 1 ]
    [ -d "${ORCHESTRATOR_STATE_DIR}/locks" ]
    rm -rf "${TEST_TMP}/calls" "${TEST_TMP}/env-env" "${ORCHESTRATOR_STATE_DIR:?}/locks"

    run _oneshot_to_the_health_gate 1

    [ "${status}" -eq "${off_status}" ]
    [ "${output}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd runs this tick's oneshot again"$'\n'"${off_output}" ]
    [ -e "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock" ]
    [ "$(grep -c '^state ' "${TEST_TMP}/calls")" -eq 0 ]
    [ "$(grep -c '^discovery work-queue ' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^config env$' "${TEST_TMP}/calls")" -eq 2 ]
    # the re-run's load_env_config: neither the mark, the cgroup parent, the lock mark nor the login reaches what the
    # re-run starts
    [ "$(tail -n 1 "${TEST_TMP}/env-env")" = "mark=unset cgroup=unset locked=unset gh_me=unset queue=unset loop=unset" ]
}

@test "a whole run past the work queue: the re-run neither says it fetches nor reads the queue the tool's run read" {
    touch "${TEST_TMP}/exec-back" "${TEST_TMP}/gate-answer"
    printf 'from-the-tool\n' > "${TEST_TMP}/gh-me"
    _empty_queue_answer
    export ORCHESTRATOR_SKIP_REPOS="o/r, bad"

    run _oneshot_to_the_health_gate 0
    local off_status="${status}" off_output="${output}"
    [ "${off_status}" -eq 0 ]
    [ "$(grep -c '^discovery work-queue --url '"${PRIORITIES_URL}"' --user from-bash --owner acme --skip-repos o/r, bad --attempts 3 --delay-secs 2$' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^→ Fetching priorities from ' <<< "${off_output}")" -eq 1 ]
    rm -rf "${TEST_TMP}/calls" "${ORCHESTRATOR_STATE_DIR:?}/locks"

    run _oneshot_to_the_health_gate 1

    [ "${status}" -eq "${off_status}" ]
    [ "${output}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd runs this tick's oneshot again"$'\n'"${off_output}" ]
    # the one read is the tool's run's (the stand-in's), with the tool's login
    [ "$(grep -c '^discovery ' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^discovery work-queue --url '"${PRIORITIES_URL}"' --user from-the-tool --owner acme --skip-repos o/r, bad --attempts 3 --delay-secs 2$' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^→ Fetching priorities from ' <<< "${output}")" -eq 1 ]
}

@test "a re-run the tool handed no work queue warns once, then says it fetches and reads the queue itself" {
    touch "${TEST_TMP}/exec-back" "${TEST_TMP}/gate-answer" "${TEST_TMP}/no-queue-mark"
    _empty_queue_answer

    run _oneshot_to_the_health_gate 0
    local off_status="${status}" off_output="${output}"
    rm -rf "${TEST_TMP}/calls" "${ORCHESTRATOR_STATE_DIR:?}/locks"

    run _oneshot_to_the_health_gate 1

    [ "${status}" -eq "${off_status}" ]
    local tool="${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd"
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): ${tool} did not hand over the work queue; reading it in bash"
    [[ "${output}" == *$'\n'"${warning}"$'\n'* ]]
    [ "$(grep -c "did not hand over" <<< "${output}")" -eq 1 ]
    [ "${output/$'\n'"${warning}"$'\n'/}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${tool} runs this tick's oneshot again"$'\n'"${off_output}" ]
    [ "$(grep -c '^discovery work-queue .* --user stand-in-login ' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^github ' "${TEST_TMP}/calls")" -eq 0 ]
}

@test "a work queue the tool's run cannot read ends the run there, as bash ends it" {
    touch "${TEST_TMP}/exec-back" "${TEST_TMP}/gate-answer"

    run _oneshot_to_the_health_gate 0
    local off_status="${status}" off_output="${output}"
    [ "${off_status}" -eq 1 ]
    [[ "${off_output}" == *" discovery work-queue failed (exit 9) - cannot read the work list"$'\n\n'"✗ Failed to read the work list from priorities" ]]
    rm -rf "${TEST_TMP}/calls" "${TEST_TMP}/env-env" "${ORCHESTRATOR_STATE_DIR:?}/locks"

    run _oneshot_to_the_health_gate 1

    [ "${status}" -eq "${off_status}" ]
    [ "${output}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd runs this tick's oneshot again"$'\n'"${off_output}" ]
    # no re-run
    [ "$(grep -c '^config env$' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^discovery work-queue ' "${TEST_TMP}/calls")" -eq 1 ]
}

@test "a whole run whose lock another run holds stops in the tool's run as in bash: the line, status 0, no digest" {
    touch "${TEST_TMP}/exec-back"
    # held only on descriptor 9, the run lock: the self-install's lock (8) is free
    make_stub flock '[ "$*" != "--exclusive --nonblock 9" ] || exit 1'

    run _oneshot_to_the_health_gate 0
    local off_output="${output}"
    [ "${status}" -eq 0 ]
    [[ "${off_output}" == *$'\n'"→ Another oneshot instance is already running for 'acme' - exiting cleanly" ]]
    [ "$(grep -c '^state ' "${TEST_TMP}/calls")" -eq 0 ]
    rm -f "${TEST_TMP}/calls"

    run _oneshot_to_the_health_gate 1

    [ "${status}" -eq 0 ]
    [ "${output}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd runs this tick's oneshot again"$'\n'"${off_output}" ]
    [ "$(grep -c '^config env$' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^discovery ' "${TEST_TMP}/calls")" -eq 0 ]
}

@test "a re-run the tool did not hand the lock to warns, then takes the lock and runs the daily digest itself" {
    touch "${TEST_TMP}/exec-back" "${TEST_TMP}/not-locked"

    run _oneshot_to_the_health_gate 0
    local off_output="${output}"
    rm -rf "${TEST_TMP}/calls" "${ORCHESTRATOR_STATE_DIR:?}/locks"

    run _oneshot_to_the_health_gate 1

    [ "${status}" -eq 1 ]
    local tool="${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd"
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): ${tool} did not hand over the run lock; taking it and running the daily digest in bash"
    [[ "${output}" == *$'\n'"${warning}"$'\n'* ]]
    [ "${output/$'\n'"${warning}"$'\n'/}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${tool} runs this tick's oneshot again"$'\n'"${off_output}" ]
    [ "$(grep -c '^state digest-due ' "${TEST_TMP}/calls")" -eq 1 ]
    [ -e "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock" ]
    [ "$(grep -c '^discovery github-gate ' "${TEST_TMP}/calls")" -eq 1 ]
}

@test "a re-run the tool left the lock to takes it and runs the daily digest itself, saying nothing more" {
    touch "${TEST_TMP}/exec-back" "${TEST_TMP}/left-to-bash" "${TEST_TMP}/gate-answer"

    run _oneshot_to_the_health_gate 0
    local off_status="${status}" off_output="${output}"
    rm -rf "${TEST_TMP}/calls" "${ORCHESTRATOR_STATE_DIR:?}/locks"

    run _oneshot_to_the_health_gate 1

    [ "${status}" -eq "${off_status}" ]
    [ "${output}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd runs this tick's oneshot again"$'\n'"${off_output}" ]
    [ "$(grep -c '^state digest-due ' "${TEST_TMP}/calls")" -eq 1 ]
    [ -e "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock" ]
    # and the GitHub steps, the lock's, are bash's too
    [ "$(grep -c '^discovery github-gate ' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^github repo-invitations --owner acme$' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^github whoami$' "${TEST_TMP}/calls")" -eq 1 ]
}

@test "a lock file bash cannot open: the run says bash's own line either way" {
    touch "${TEST_TMP}/exec-back" "${TEST_TMP}/left-to-bash"
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock"

    run _oneshot_to_the_health_gate 0
    local off_status="${status}" off_output="${output}"
    [[ "${off_output}" == *"${ORCHESTRATOR_STATE_DIR}/locks/acme.lock: Is a directory"* ]]
    rm -f "${TEST_TMP}/calls"

    run _oneshot_to_the_health_gate 1

    [ "${status}" -eq "${off_status}" ]
    [ "${output}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd runs this tick's oneshot again"$'\n'"${off_output}" ]
}

@test "a whole run past the GitHub steps: the re-run runs neither the gate, the invitations nor the login the tool's run did, and keeps its login" {
    touch "${TEST_TMP}/exec-back" "${TEST_TMP}/gate-answer"
    printf 'from-the-tool\n' > "${TEST_TMP}/gh-me"

    run _oneshot_to_the_health_gate 0
    local off_status="${status}" off_output="${output}"
    [ "${off_status}" -eq 1 ]
    [[ "${off_output}" == *"Failed to read the work list from priorities" ]]
    [ "$(grep -c '^discovery github-gate --url ' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^github repo-invitations --owner acme$' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^github whoami$' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^discovery work-queue .* --user from-bash --owner acme ' "${TEST_TMP}/calls")" -eq 1 ]
    rm -rf "${TEST_TMP}/calls" "${ORCHESTRATOR_STATE_DIR:?}/locks"

    run _oneshot_to_the_health_gate 1

    [ "${status}" -eq "${off_status}" ]
    [ "${output}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd runs this tick's oneshot again"$'\n'"${off_output}" ]
    [ "$(grep -c '^discovery github-gate ' "${TEST_TMP}/calls")" -eq 0 ]
    [ "$(grep -c '^github ' "${TEST_TMP}/calls")" -eq 0 ]
    [ "$(grep -c '^discovery work-queue .* --user from-the-tool --owner acme ' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^discovery ' "${TEST_TMP}/calls")" -eq 1 ]
}

@test "a re-run handed an empty login does not look it up again before the work list, whose own lookup still runs" {
    touch "${TEST_TMP}/exec-back" "${TEST_TMP}/gate-answer" "${TEST_TMP}/gh-me" "${TEST_TMP}/no-whoami"
    export GH_USER_RETRY_ATTEMPTS=1 GH_USER_RETRY_DELAY_SECS=0
    local failed="! Failed to determine current GitHub user after 1 attempt(s)"
    local without="! Fetching priorities without the user parameter"

    run _oneshot_to_the_health_gate 0
    local off_status="${status}" off_output="${output}"
    [ "${off_status}" -eq 1 ]
    [ "$(grep -c "^${failed}$" <<< "${off_output}")" -eq 2 ]
    [ "$(grep -c "^${without}$" <<< "${off_output}")" -eq 1 ]
    [ "$(grep -c '^github whoami$' "${TEST_TMP}/calls")" -eq 2 ]
    rm -rf "${TEST_TMP}/calls" "${ORCHESTRATOR_STATE_DIR:?}/locks"

    run _oneshot_to_the_health_gate 1

    [ "${status}" -eq "${off_status}" ]
    # the tool's run said both (the stand-in says nothing); the re-run only work list's lookup
    [ "${output}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd runs this tick's oneshot again"$'\n'"${off_output/$'\n'"${failed}"$'\n\n'"${without}"$'\n'/}" ]
    [ "$(grep -c "^${failed}$" <<< "${output}")" -eq 1 ]
    [ "$(grep -c "^${without}$" <<< "${output}")" -eq 0 ]
    [ "$(grep -c '^github whoami$' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^discovery github-gate ' "${TEST_TMP}/calls")" -eq 0 ]
    [ "$(grep -c '^github repo-invitations ' "${TEST_TMP}/calls")" -eq 0 ]
    [ "$(grep -c '^discovery work-queue ' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^discovery work-queue .* --user ' "${TEST_TMP}/calls")" -eq 0 ]
}

@test "a re-run the tool handed no login warns once, then runs the gate, the invitations and the login itself" {
    touch "${TEST_TMP}/exec-back" "${TEST_TMP}/gate-answer" "${TEST_TMP}/no-login-mark"

    run _oneshot_to_the_health_gate 0
    local off_status="${status}" off_output="${output}"
    rm -rf "${TEST_TMP}/calls" "${ORCHESTRATOR_STATE_DIR:?}/locks"

    run _oneshot_to_the_health_gate 1

    [ "${status}" -eq "${off_status}" ]
    local tool="${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd"
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): ${tool} did not hand over the GitHub login; running the GitHub health gate, the invitations and the login in bash"
    [[ "${output}" == *$'\n'"${warning}"$'\n'* ]]
    [ "$(grep -c "did not hand over" <<< "${output}")" -eq 1 ]
    [ "${output/$'\n'"${warning}"$'\n'/}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${tool} runs this tick's oneshot again"$'\n'"${off_output}" ]
    [ "$(grep -c '^state ' "${TEST_TMP}/calls")" -eq 0 ]
    [ "$(grep -c '^discovery github-gate ' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^github repo-invitations --owner acme$' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^github whoami$' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^discovery work-queue .* --user from-bash ' "${TEST_TMP}/calls")" -eq 1 ]

    # and a login that cannot be found is looked up, and warned about, as in bash
    rm -rf "${TEST_TMP}/calls" "${ORCHESTRATOR_STATE_DIR:?}/locks"
    touch "${TEST_TMP}/no-whoami"
    export GH_USER_RETRY_ATTEMPTS=1 GH_USER_RETRY_DELAY_SECS=0
    run _oneshot_to_the_health_gate 0
    off_status="${status}" off_output="${output}"
    [[ "${off_output}" == *$'\n'"! Fetching priorities without the user parameter"$'\n'* ]]
    rm -rf "${TEST_TMP}/calls" "${ORCHESTRATOR_STATE_DIR:?}/locks"
    run _oneshot_to_the_health_gate 1
    [ "${status}" -eq "${off_status}" ]
    [ "${output/$'\n'"${warning}"$'\n'/}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${tool} runs this tick's oneshot again"$'\n'"${off_output}" ]
    [ "$(grep -c '^github whoami$' "${TEST_TMP}/calls")" -eq 2 ]
    rm -f "${TEST_TMP}/no-whoami"

    # and a gate that gives no answer stops it as in bash
    rm -rf "${TEST_TMP}/calls" "${TEST_TMP}/gate-answer" "${ORCHESTRATOR_STATE_DIR:?}/locks"
    run _oneshot_to_the_health_gate 0
    off_status="${status}" off_output="${output}"
    [[ "${off_output}" == *" discovery github-gate gave no answer" ]]
    rm -rf "${TEST_TMP}/calls" "${ORCHESTRATOR_STATE_DIR:?}/locks"
    run _oneshot_to_the_health_gate 1
    [ "${status}" -eq "${off_status}" ]
    [ "${output/$'\n'"${warning}"$'\n'/}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${tool} runs this tick's oneshot again"$'\n'"${off_output}" ]
}

@test "a re-run the tool handed no cgroup parent warns, then sets the leaf up and checks the disk space itself" {
    touch "${TEST_TMP}/exec-back" "${TEST_TMP}/no-cgroup-parent"

    run _oneshot_to_the_lock 0
    local off_output="${output}"
    rm -f "${TEST_TMP}/calls"

    run _oneshot_to_the_lock 1

    [ "${status}" -ne 0 ]
    local tool="${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd"
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): ${tool} gave no cgroup parent; setting up the cgroup leaf and checking the disk space in bash"
    [[ "${output}" == *$'\n'"${warning}"$'\n'* ]]
    [ "${output/$'\n'"${warning}"$'\n'/}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${tool} runs this tick's oneshot again"$'\n'"${off_output}" ]
    [ "$(grep -c '^config disk-space --from-run$' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^config disk-space --work ' "${TEST_TMP}/calls")" -eq 1 ]
}

@test "in a run the unit started, the re-run leaves the stale check to the tool; switched off bash still runs it" {
    touch "${TEST_TMP}/exec-back"
    printf '3\n' > "${TEST_TMP}/behind"
    _block_the_lock

    run --separate-stderr env -u ORCHESTRATOR_CMD -u ORCHESTRATOR_RUN_EXEC -u SSH_AUTH_SOCK \
        ORCHESTRATOR_SELF_UPDATE_MANAGED=1 ORCHESTRATOR_DOTNET_RUN=0 ORCHESTRATOR_CMD_VERSION=9.9.9-main \
        "${REPO_ROOT}/oneshot" --owner acme
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"This checkout is 3 commit(s) behind origin/main"* ]]
    [ "$(grep -c '^git commits-behind ' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^config validate ' "${TEST_TMP}/calls")" -eq 0 ]
    [ "$(grep -c '^config disk-space ' "${TEST_TMP}/calls")" -eq 0 ]
    rm -f "${TEST_TMP}/calls"

    run --separate-stderr env -u ORCHESTRATOR_CMD -u ORCHESTRATOR_RUN_EXEC -u SSH_AUTH_SOCK \
        ORCHESTRATOR_SELF_UPDATE_MANAGED=1 ORCHESTRATOR_DOTNET_RUN=1 ORCHESTRATOR_CMD_VERSION=9.9.9-main \
        "${REPO_ROOT}/oneshot" --owner acme
    [ "${status}" -ne 0 ]
    [[ "${stderr}" != *"commit(s) behind origin/main"* ]]
    [ "$(grep -c '^run exec ' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^git commits-behind ' "${TEST_TMP}/calls")" -eq 0 ]
    [ "$(grep -c '^config validate --from-run$' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^config disk-space ' "${TEST_TMP}/calls")" -eq 1 ]
}

# Puts the real tool (ORCHESTRATOR_PARITY_CMD) behind the self-installed path for its run, config and state commands
# (logged to ${TEST_TMP}/calls) and the GitHub health gate, which reads GITHUB_STATUS_URL; every other command goes to
# the stand-in. Each discovery and github command is logged to ${TEST_TMP}/github-calls with who ran it (bash: the
# oneshot, else the tool's run), the cfwf MCP server URL it was given and its stdin, so a run that bash and one that the
# tool made the GitHub steps' reads in can be compared line by line. The GitHub reads are the stand-in's answers in
# both runs, as the real ones need the MCP server; gh is a stand-in that logs its arguments to ${TEST_TMP}/gh-calls and
# accepts only invitation 101.
_use_the_real_tool() {
    local stand_in="${STUB_BIN}/tool-9.9.9-main/Credfeto.Orchestrator.Cmd"
    mv "${stand_in}" "${stand_in}.stand-in"
    {
        printf '#!/usr/bin/env bash\n'
        printf 't=%q real=%q stand_in=%q\n' "${TEST_TMP}" "${ORCHESTRATOR_PARITY_CMD}" "${stand_in}.stand-in"
        cat << 'WRAPPER'
case "$1" in
    discovery | github)
        mapfile -d '' -t parent < "/proc/${PPID}/cmdline"
        by=tool
        [[ "${parent[1]-}" != */oneshot ]] || by=bash
        printf '%s by=%s mcp=%s stdin=%s\n' "$*" "${by}" "${ORCHESTRATOR_CFWF_MCP_URL-unset}" "$(readlink /proc/self/fd/0)" \
            >> "${t}/github-calls"
        [ "$1 ${2:-}" != "discovery github-gate" ] || exec "${real}" "$@"
        ;;
    run | config | state)
        printf '%s\n' "$*" >> "${t}/calls"
        exec "${real}" "$@"
        ;;
esac
exec "${stand_in}" "$@"
WRAPPER
    } > "${stand_in}"
    chmod +x "${stand_in}"
    # the real tool's required-tools check looks for gh on PATH, and the invitations are accepted with it
    printf '#!/usr/bin/env bash\nprintf "%%s\\n" "$*" >> %q/gh-calls\n[ "$*" = "api -X PATCH user/repository_invitations/101" ]\n' \
        "${TEST_TMP}" > "${STUB_BIN}/gh"
    chmod +x "${STUB_BIN}/gh"
    # and its config checks read the files (and ask gpg for the signing key) the stand-in only pretends are there
    mkdir -p "${XDG_CONFIG_HOME}/orchestrator/tokens" "${XDG_CONFIG_HOME}/gh"
    printf 'GIT_USER_NAME=Bot\nGIT_USER_EMAIL=bot@example.com\nGIT_SIGNING_KEY=ABCDEF\n' > "${XDG_CONFIG_HOME}/orchestrator/.env"
    printf 'github.com:\n    user: bot\n' > "${XDG_CONFIG_HOME}/gh/hosts.yml"
    printf 'token\n' > "${XDG_CONFIG_HOME}/orchestrator/tokens/acme"
    chmod 600 "${XDG_CONFIG_HOME}/orchestrator/tokens/acme"
    printf '#!/bin/sh\nexit 0\n' > "${STUB_BIN}/gpg"
    chmod +x "${STUB_BIN}/gpg"
}

# Removes what one whole run left that would change the next: the logs, the lock, the owner's directory (the marker the
# daily digest moved) and the expired invitations' markers
_forget_the_run() {
    rm -rf "${TEST_TMP}/calls" "${TEST_TMP}/github-calls" "${TEST_TMP}/gh-calls" "${TEST_TMP}/env-env" \
        "${ORCHESTRATOR_STATE_DIR:?}/locks" "${ORCHESTRATOR_STATE_DIR:?}/acme" "${ORCHESTRATOR_STATE_DIR:?}/repo-invitations"
}

# --- the loop (slice 118 of ~123) -------------------------------------------------------------------------------------

# Runs bash -c $1 as _loop_serve's child over $2 items (0 without it), this oneshot sourced first (an answer waited for
# LOOP_SECS seconds when set) and the mark taken as the re-run takes it (the parent, this test, is the tool's run):
# prints what the script prints, stderr merged
_in_the_loop() {
    _loop_serve "${TEST_TMP}" "${2:-0}" bash -c 'source "$1"; _RUN_LOOP_ANSWER_SECS="${LOOP_SECS:-30}"
        ORCHESTRATOR_RUN_EXEC="${PPID}"; take_run_exec_mark; eval "$2"' \
        bash "${REPO_ROOT}/oneshot" "$1" 2>&1
}

@test "take_run_exec_mark takes the loop's channel in a re-run only when it names two pipes of its parent, and removes it" {
    run _in_the_loop 'printf "%s|%s|%s|%s" "${_ONESHOT_RUN_LOOP_READ}" "${_ONESHOT_RUN_LOOP_WRITE}" "${ONESHOT_RUN_REEXEC}" "${ORCHESTRATOR_RUN_LOOP-unset}"'
    [ "${status}" -eq 0 ]
    [[ "${output}" =~ ^([1-9][0-9]*)\|([1-9][0-9]*)\|1\|unset$ ]]
    [ "${BASH_REMATCH[1]}" != "${BASH_REMATCH[2]}" ]

    # a value that is not two plain descriptor numbers, or one that is not a pipe of the parent: nothing taken
    local value
    exec {regular}< "${CAPABILITIES_FILE}"
    for value in "" 12 x:y ":12" "12:" "12:13:14" "012:13" "12:013" " 12:13" "12:13 " "1234567890:12" "12:${regular}" \
        "${regular}:12" "99999:99998" $'\xd9\xa1\xd9\xa2:12' "+12:13"; do
        run _in_the_loop 'ORCHESTRATOR_RUN_LOOP="$CASE" ORCHESTRATOR_RUN_EXEC="${PPID}" take_run_exec_mark
            printf "%s|%s|%s" "${_ONESHOT_RUN_LOOP_READ}" "${_ONESHOT_RUN_LOOP_WRITE}" "${ORCHESTRATOR_RUN_LOOP-unset}"'
        [ "${status}" -eq 0 ]
        [ "${output}" = "||unset" ]
    done
    exec {regular}<&-

    # outside the re-run the mark is not taken
    run _in_the_loop 'ORCHESTRATOR_RUN_EXEC=1 ORCHESTRATOR_RUN_LOOP=5:6 take_run_exec_mark; printf "%s|%s" "${_ONESHOT_RUN_LOOP_READ}" "${ONESHOT_RUN_REEXEC}"'
    [ "${output}" = "|0" ]
}

@test "take_run_start_up_mark takes the loop only after the work queue, with run exec listing --loop and a channel taken" {
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): ${ORCHESTRATOR_CMD} did not hand over the loop; running the loop in bash"
    ONESHOT_RUN_REEXEC=1 ORCHESTRATOR_CMD_CHECKED=1 ORCHESTRATOR_CMD_CAPABILITIES="${LOOP_EXEC_CAPABILITIES}"
    _ONESHOT_RUN_CGROUP_PARENT_GIVEN=1 _ONESHOT_RUN_CGROUP_PARENT=""
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/locks"
    exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock"
    _ONESHOT_RUN_LOCKED=1 _ONESHOT_RUN_GH_ME_GIVEN=1 _ONESHOT_RUN_GH_ME=tool-login
    _ONESHOT_RUN_WORK_QUEUE_GIVEN=1 _ONESHOT_RUN_WORK_QUEUE=(ok 0 '[]' 0)

    _ONESHOT_RUN_LOOP_READ=12 _ONESHOT_RUN_LOOP_WRITE=13 ONESHOT_RUN_LOOP=x
    take_run_start_up_mark acme 2> "${TEST_TMP}/said"
    [ ! -s "${TEST_TMP}/said" ]
    [ "${ONESHOT_RUN_QUEUE_DONE}" = 1 ]
    [ "${ONESHOT_RUN_LOOP}" = 1 ]

    # no channel taken: one warning, the loop bash's own
    _ONESHOT_RUN_LOOP_READ="" _ONESHOT_RUN_LOOP_WRITE="" ONESHOT_RUN_LOOP=x
    take_run_start_up_mark acme 2> "${TEST_TMP}/said"
    [ "${ONESHOT_RUN_QUEUE_DONE}" = 1 ]
    [ "${ONESHOT_RUN_LOOP}" = 0 ]
    [ "$(cat "${TEST_TMP}/said")" = $'\n'"${warning}" ]

    # run exec without --loop (slice 117's tool): no loop, not a word
    local caps
    for caps in "${LOOP_EXEC_CAPABILITIES/$'\n'"run exec --loop"$'\n'/$'\n'}" \
        "${LOOP_EXEC_CAPABILITIES/$'\n'"run exec --loop"$'\n'/$'\n'"run check --loop"$'\n'}"; do
        [ "${caps}" != "${LOOP_EXEC_CAPABILITIES}" ]
        ORCHESTRATOR_CMD_CAPABILITIES="${caps}" _ONESHOT_RUN_LOOP_READ=12 ONESHOT_RUN_LOOP=x
        take_run_start_up_mark acme 2> "${TEST_TMP}/said"
        [ ! -s "${TEST_TMP}/said" ]
        [ "${ONESHOT_RUN_QUEUE_DONE}" = 1 ]
        [ "${ONESHOT_RUN_LOOP}" = 0 ]
    done
    ORCHESTRATOR_CMD_CAPABILITIES="${LOOP_EXEC_CAPABILITIES}"

    # without the work queue handed over the loop is bash's, with only the queue's warning
    _ONESHOT_RUN_WORK_QUEUE_GIVEN=0 _ONESHOT_RUN_LOOP_READ=12 ONESHOT_RUN_LOOP=x
    take_run_start_up_mark acme 2> "${TEST_TMP}/said"
    [ "${ONESHOT_RUN_QUEUE_DONE}" = 0 ]
    [ "${ONESHOT_RUN_LOOP}" = 0 ]
    [ "$(grep -c 'loop' "${TEST_TMP}/said")" -eq 0 ]

    # nor outside the re-run
    _ONESHOT_RUN_WORK_QUEUE_GIVEN=1 ONESHOT_RUN_REEXEC=0 ONESHOT_RUN_LOOP=x
    take_run_start_up_mark acme 2> /dev/null
    [ "${ONESHOT_RUN_LOOP}" = 0 ]
}

@test "without the loop handed over run_loop_next_item is main's own test and says nothing" {
    local index count
    ONESHOT_RUN_LOOP=0 _ONESHOT_RUN_LOOP_READ=12 _ONESHOT_RUN_LOOP_WRITE=13
    for index in 0 1 2 3; do
        for count in 0 1 2 3; do
            run --separate-stderr run_loop_next_item "${index}" "${count}"
            [ -z "${output}" ]
            [ -z "${stderr}" ]
            if [ "${index}" -lt "${count}" ]; then [ "${status}" -eq 0 ]; else [ "${status}" -eq 1 ]; fi
        done
    done
}

# The steps of a loop over $1 items as main takes them (a line each: the index and run or end), then the rest of the
# script in $2, through _in_the_loop with the loop taken
_loop_steps() {
    _in_the_loop 'ONESHOT_RUN_LOOP=1; i=0
        while run_loop_next_item "${i}" '"$1"'; do printf "%s run\n" "${i}"; i=$((i + 1)); done
        printf "%s end\n" "${i}"; printf "loop=%s\n" "${ONESHOT_RUN_LOOP}"' "$1"
}

@test "with the loop taken each item is the tool's run's answer, one round trip an item, and the end its answer" {
    run _loop_steps 3

    [ "${status}" -eq 0 ]
    [ "${output}" = $'0 run\n1 run\n2 run\n3 end\nloop=1' ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nnext 1\nnext 2\nnext 3' ]

    rm -f "${TEST_TMP}/loop-requests"
    run _loop_steps 0
    [ "${output}" = $'0 end\nloop=1' ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = "next 0" ]
}

@test "an answer other than the item main would run next, or the end once every item has run, warns once and main's test runs the rest" {
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): ${ORCHESTRATOR_CMD} gave no usable answer for the next work item; running the rest of the loop in bash"
    local replies at expected i
    # an answer that never ends is waited for this long
    export LOOP_SECS=1
    # each: the replies, then the request the bad one answers (the requests stop there)
    while IFS='|' read -r replies at; do
        tr ';' '\n' <<< "${replies}" > "${TEST_TMP}/loop-replies"
        rm -f "${TEST_TMP}/loop-requests"
        expected=""
        for i in 0 1 2; do
            [ "${i}" -ne "${at}" ] || expected+=$'\n'"${warning}"$'\n'
            expected+="${i} run"$'\n'
        done
        [ "${at}" -ne 3 ] || expected+=$'\n'"${warning}"$'\n'
        expected+=$'3 end\nloop=0'

        run _loop_steps 3

        [ "${status}" -eq 0 ]
        [ "${output}" = "${expected}" ]
        [ "$(tail -n 1 "${TEST_TMP}/loop-requests")" = "next ${at}" ]
        [ "$(wc -l < "${TEST_TMP}/loop-requests")" -eq $((at + 1)) ]
    done << 'CASES'
item 1|0
item 0;item 0|1
item 0;item 2|1
end|0
item 0;item 1;end|2
item 0;item 1;item 2;item 3|3
raw item\0\x30\x30\0|0
raw item\0 0\0|0
raw item\0\x30 \0|0
raw item \0\x30\0|0
raw Item\0\x30\0|0
raw item\0|0
raw item\0\x30|0
raw \0|0
raw junk\0|0
raw end\0|0
raw end|0
close|0
item 0;close|1
CASES
}

# The stand-in's answer to `discovery work-queue`: three items the loop passes over at their gates (a bad id, a bad type
# and a repository ORCHESTRATOR_SKIP_REPOS names), so a whole run ends after the loop with no GitHub read
_three_item_queue_answer() {
    printf '%s\0' ok 3 '[{"id":"x"},{"id":2},{"id":3}]' 0 x Issue o/r High 2 Bogus o/r Low 3 Issue o/s High \
        bad-id bad-type skip-setting > "${TEST_TMP}/queue-answer"
}

@test "a whole run with items: the tool's run drives the loop, a round trip an item, and the output is the switched-off run's" {
    touch "${TEST_TMP}/exec-back" "${TEST_TMP}/gate-answer"
    _three_item_queue_answer

    run _oneshot_to_the_health_gate 0
    local off_status="${status}" off_output="${output}"
    [[ "${off_output}" == *"Non-numeric id from priorities API: x - skipping this item"* ]]
    [[ "${off_output}" == *"Unexpected itemType from priorities API: Bogus - skipping this item"* ]]
    [[ "${off_output}" == *"No actionable work items found across all priorities"* ]]
    rm -rf "${TEST_TMP}/calls" "${TEST_TMP}/env-env" "${ORCHESTRATOR_STATE_DIR:?}/locks"
    [ ! -e "${TEST_TMP}/loop-requests" ]

    run _oneshot_to_the_health_gate 1

    [ "${status}" -eq "${off_status}" ]
    [ "${output}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd runs this tick's oneshot again"$'\n'"${off_output}" ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nnext 1\nnext 2\nnext 3' ]
    # nothing the re-run starts gets the channel's name
    [ "$(tail -n 1 "${TEST_TMP}/env-env")" = "mark=unset cgroup=unset locked=unset gh_me=unset queue=unset loop=unset" ]
}

@test "a whole run whose tool's run answers out of turn warns once, and bash runs the rest of the loop as switched off" {
    touch "${TEST_TMP}/exec-back" "${TEST_TMP}/gate-answer"
    _three_item_queue_answer
    printf 'item 0\nitem 2\n' > "${TEST_TMP}/loop-replies"

    run _oneshot_to_the_health_gate 0
    local off_status="${status}" off_output="${output}"
    rm -rf "${TEST_TMP}/calls" "${ORCHESTRATOR_STATE_DIR:?}/locks"

    run _oneshot_to_the_health_gate 1

    [ "${status}" -eq "${off_status}" ]
    local tool="${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd"
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): ${tool} gave no usable answer for the next work item; running the rest of the loop in bash"
    [ "$(grep -c 'no usable answer' <<< "${output}")" -eq 1 ]
    [ "${output/$'\n'"${warning}"$'\n'/}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${tool} runs this tick's oneshot again"$'\n'"${off_output}" ]
    # the warning comes after the first item's line and before the second's
    [[ "${output}" == *"Non-numeric id from priorities API: x"*"${warning}"*"Unexpected itemType from priorities API: Bogus"* ]]
    [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nnext 1' ]
}

@test "a re-run the tool handed no loop warns once, then runs the loop in bash" {
    touch "${TEST_TMP}/exec-back" "${TEST_TMP}/gate-answer" "${TEST_TMP}/no-loop-mark"
    _three_item_queue_answer

    run _oneshot_to_the_health_gate 0
    local off_status="${status}" off_output="${output}"
    rm -rf "${TEST_TMP}/calls" "${ORCHESTRATOR_STATE_DIR:?}/locks"

    run _oneshot_to_the_health_gate 1

    [ "${status}" -eq "${off_status}" ]
    local tool="${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd"
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): ${tool} did not hand over the loop; running the loop in bash"
    [ "$(grep -c 'did not hand over' <<< "${output}")" -eq 1 ]
    [ "${output/$'\n'"${warning}"$'\n'/}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${tool} runs this tick's oneshot again"$'\n'"${off_output}" ]
    [ ! -e "${TEST_TMP}/loop-requests" ]
}

@test "main's loop asks run_loop_next_item for each item, with the index it would run next and the count" {
    local body
    body=$(declare -f main)
    grep -q '^ *while run_loop_next_item "\${item_index}" "\${item_count}"; do$' <<< "${body}"
    [ "$(grep -c 'item_index}" -lt' <<< "${body}")" -eq 0 ]
}

@test "a whole run through the real tool's run gives the switched-off run's output and status (ORCHESTRATOR_PARITY_CMD)" {
    [ -n "${ORCHESTRATOR_PARITY_CMD:-}" ] || skip "ORCHESTRATOR_PARITY_CMD is not set"
    _use_the_real_tool

    run _oneshot_to_the_lock 0
    local off_status="${status}" off_output="${output}"
    [[ "${off_output}" == *"Failed to create lock directory at ${ORCHESTRATOR_STATE_DIR}/locks" ]]
    rm -f "${TEST_TMP}/calls" "${TEST_TMP}/env-env"

    run _oneshot_to_the_lock 1

    [ "${status}" -eq "${off_status}" ]
    [ "${status}" -ne 0 ]
    [ "${output}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd runs this tick's oneshot again"$'\n'"${off_output}" ]
    [ "$(grep -c '^run exec ' "${TEST_TMP}/calls")" -eq 1 ]

    # past the lock and the daily digest, the GitHub health gate (healthy: test_helper's status file), the invitations
    # (none) and the login, to the work list, which the stand-in gives no answer
    _forget_the_run
    run _oneshot_to_the_health_gate 0
    off_status="${status}" off_output="${output}"
    [ "$(grep -c '^state digest-due ' "${TEST_TMP}/calls")" -eq 1 ]
    [ -e "${ORCHESTRATOR_STATE_DIR}/acme/last-digest-sent" ]
    [[ "${off_output}" == *"Failed to read the work list from priorities" ]]
    _forget_the_run

    run _oneshot_to_the_health_gate 1

    [ "${status}" -eq "${off_status}" ]
    [ "${output}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd runs this tick's oneshot again"$'\n'"${off_output}" ]
    [ "$(grep -c '^state ' "${TEST_TMP}/calls")" -eq 0 ]
    # the gate, the invitations, the login and (slice 116) the work queue, which ends the tool's run as it ends bash's
    [ "$(grep -c ' by=tool ' "${TEST_TMP}/github-calls")" -eq 4 ]
    [ "$(grep -c '^discovery work-queue .* by=tool ' "${TEST_TMP}/github-calls")" -eq 1 ]

    # a work queue the stand-in answers (slice 116): the tool's run reads it and hands it to the re-run, which works
    # through it as bash does: an empty list, then two items the loop skips at their gates
    local answer
    for answer in empty items; do
        if [ "${answer}" = empty ]; then
            printf '%s\0' ok 0 '[]' 0 > "${TEST_TMP}/queue-answer"
        else
            printf '%s\0' ok 2 '[{"id":1},{"id":2}]' 1 'x y' 1 Issue 'acme/bad repo' High 2 PullRequest acme/r2 Low \
                bad-repo skip-setting > "${TEST_TMP}/queue-answer"
        fi
        _forget_the_run
        run _oneshot_to_the_health_gate 0
        off_status="${status}" off_output="${output}"
        [ "${off_status}" -eq 0 ]
        _forget_the_run

        run _oneshot_to_the_health_gate 1

        [ "${status}" -eq "${off_status}" ]
        [ "${output}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd runs this tick's oneshot again"$'\n'"${off_output}" ]
        [ "$(grep -c '^discovery work-queue .* by=tool ' "${TEST_TMP}/github-calls")" -eq 1 ]
        [ "$(grep -c ' by=bash ' "${TEST_TMP}/github-calls")" -eq 0 ]
    done
    [[ "${output}" == *"Malformed repository from priorities API: acme/bad repo - skipping this item"* ]]
    rm -f "${TEST_TMP}/queue-answer"
}

# Runs a whole run to the work list (or to the gate's skip) with the switch off and then on, through the real tool's
# run, and checks they say and do the same: the output (after the hand-over line), the status, the GitHub steps' and
# the work list's reads (bash's in the first, the tool's run's in the second, since slice 116 the work list's too), gh's
# calls and the expired invitation's marker
_the_github_steps_alike() {
    _forget_the_run
    run _oneshot_to_the_health_gate 0
    local off_status="${status}" off_output="${output}"
    local off_reads off_gh
    off_reads=$(cat "${TEST_TMP}/github-calls")
    off_gh=$(cat "${TEST_TMP}/gh-calls" 2> /dev/null || true)
    [ -n "${off_reads}" ]
    [[ "${off_reads}" != *" by=tool "* ]]
    local off_marker=absent
    [ ! -f "${ORCHESTRATOR_STATE_DIR}/repo-invitations/acme/102.expired-warned" ] || off_marker=present
    _forget_the_run

    run _oneshot_to_the_health_gate 1

    [ "${status}" -eq "${off_status}" ]
    [ "${output}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd runs this tick's oneshot again"$'\n'"${off_output}" ]
    [ "$(grep -c '^run exec ' "${TEST_TMP}/calls")" -eq 1 ]
    # the same reads in the same order, every one the tool's run's: the gate, the invitations, the login and the work
    # list (with its own login lookup when the login was not found)
    local on_reads
    on_reads=$(cat "${TEST_TMP}/github-calls")
    local on_masked="${on_reads// by=tool / }" off_masked="${off_reads// by=tool / }"
    [ "${on_masked// by=bash / }" = "${off_masked// by=bash / }" ]
    [ "$(grep -c ' by=bash ' <<< "${on_reads}")" -eq 0 ]
    [ "$(cat "${TEST_TMP}/gh-calls" 2> /dev/null || true)" = "${off_gh}" ]
    local on_marker=absent
    [ ! -f "${ORCHESTRATOR_STATE_DIR}/repo-invitations/acme/102.expired-warned" ] || on_marker=present
    [ "${on_marker}" = "${off_marker}" ]
}

@test "the GitHub steps through the real tool's run say and do what bash does (ORCHESTRATOR_PARITY_CMD)" {
    [ -n "${ORCHESTRATOR_PARITY_CMD:-}" ] || skip "ORCHESTRATOR_PARITY_CMD is not set"
    _use_the_real_tool
    export ORCHESTRATOR_CFWF_MCP_URL="http://127.0.0.1:9/the mcp" GH_USER_RETRY_ATTEMPTS=2 GH_USER_RETRY_DELAY_SECS=0
    # the stand-in's invitations: one accepted, one expired, one gh refuses, two bash skips
    local stand_in="${STUB_BIN}/tool-9.9.9-main/Credfeto.Orchestrator.Cmd.stand-in"
    sed -i 's|^    "github repo-invitations") exit 0 ;;$|    "github repo-invitations") cat "${t}/invitations" 2> /dev/null; exit 0 ;;|' "${stand_in}"
    grep -q 'cat "${t}/invitations"' "${stand_in}"
    printf '101\tacme/new-repo\tfalse\n102\tacme/old-repo\ttrue\n103\tacme/refused\tfalse\nx1\tacme/bad-id\tfalse\n104\tacme/bad repo\tfalse\n' \
        > "${TEST_TMP}/invitations"

    # a minor incident on a component the gate watches: a warning, and the tick carries on
    printf '%s' '{"components":[{"name":"Git Operations","status":"degraded_performance"}],"incidents":[{"name":"Slow pushes","status":"investigating","impact":"minor","created_at":"2026-12-21T10:00:00Z","components":[{"name":"Git Operations"}]}]}' \
        > "${TEST_TMP}/status.json"
    export GITHUB_STATUS_URL="file://${TEST_TMP}/status.json"
    _the_github_steps_alike
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"Slow pushes"* ]]
    [[ "${output}" == *"✓ Accepted the invitation to acme/new-repo"* ]]
    [[ "${output}" == *"The invitation to acme/old-repo has expired"* ]]
    [[ "${output}" == *"Could not accept the invitation to acme/refused"* ]]
    [ "$(cat "${TEST_TMP}/gh-calls")" = $'api -X PATCH user/repository_invitations/101\napi -X PATCH user/repository_invitations/103' ]
    [ "$(grep -c ' mcp=http://127.0.0.1:9/the mcp stdin=/dev/null$' "${TEST_TMP}/github-calls")" -eq "$(wc -l < "${TEST_TMP}/github-calls")" ]
    [ "$(grep -c '^discovery work-queue .* --user from-bash .* by=tool ' "${TEST_TMP}/github-calls")" -eq 1 ]

    # the expired invitation's marker already there: no word of it, either way
    _forget_the_run
    printf '102\tacme/old-repo\ttrue\n' > "${TEST_TMP}/invitations"
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/repo-invitations/acme"
    touch "${ORCHESTRATOR_STATE_DIR}/repo-invitations/acme/102.expired-warned"
    run _oneshot_to_the_health_gate 0
    local quiet_off="${output}"
    [[ "${quiet_off}" != *"old-repo"* ]]
    rm -rf "${TEST_TMP}/calls" "${TEST_TMP}/github-calls" "${ORCHESTRATOR_STATE_DIR:?}/locks" "${ORCHESTRATOR_STATE_DIR:?}/acme"
    run _oneshot_to_the_health_gate 1
    [ "${output}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd runs this tick's oneshot again"$'\n'"${quiet_off}" ]
    [ "$(grep -c '^github repo-invitations .* by=tool ' "${TEST_TMP}/github-calls")" -eq 1 ]

    # the login that cannot be found: both of its warnings and the work list's own lookup, all from the tool's run
    rm -f "${TEST_TMP}/invitations"
    touch "${TEST_TMP}/no-whoami"
    _the_github_steps_alike
    [ "$(grep -c '^! Failed to determine current GitHub user after 2 attempt(s)$' <<< "${output}")" -eq 2 ]
    [ "$(grep -c '^! Fetching priorities without the user parameter$' <<< "${output}")" -eq 1 ]
    [ "$(grep -c '^github whoami by=tool ' "${TEST_TMP}/github-calls")" -eq 4 ]
    [ "$(grep -c '^discovery work-queue .* by=tool ' "${TEST_TMP}/github-calls")" -eq 1 ]
    [ "$(grep -c '^discovery work-queue .* --user ' "${TEST_TMP}/github-calls")" -eq 0 ]
    rm -f "${TEST_TMP}/no-whoami"

    # a login count the tool's run does not take (ten digits, which bash takes): its check refuses it, and the tick runs
    # in bash after the one warning
    export GH_USER_RETRY_ATTEMPTS=1000000000
    _forget_the_run
    run _oneshot_to_the_health_gate 0
    local off_status="${status}" off_output="${output}"
    _forget_the_run
    run _oneshot_to_the_health_gate 1
    [ "${status}" -eq "${off_status}" ]
    [ "${output}" = $'\n'"! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: ${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd run check gave no answer (exit 3)"$'\n'"${off_output}" ]
    [ "$(grep -c '^run exec ' "${TEST_TMP}/calls")" -eq 0 ]
    [ "$(grep -c ' by=tool ' "${TEST_TMP}/github-calls")" -eq 0 ]
    export GH_USER_RETRY_ATTEMPTS=2

    # a login already in the environment (_GH_ME, which resolve_gh_me keeps): neither looks it up
    export _GH_ME=from-the-environment
    _the_github_steps_alike
    [ "$(grep -c '^github whoami ' "${TEST_TMP}/github-calls")" -eq 0 ]
    [ "$(grep -c '^discovery work-queue .* --user from-the-environment .* by=tool ' "${TEST_TMP}/github-calls")" -eq 1 ]
    unset _GH_ME

    # a serious incident: the gate's skip warns and ends the tick with status 0 before the invitations
    printf '%s' '{"components":[{"name":"Pull Requests","status":"major_outage"}],"incidents":[{"name":"PRs are down","status":"investigating","impact":"major","created_at":"2026-12-21T10:00:00Z","components":[{"name":"Pull Requests"}]}]}' \
        > "${TEST_TMP}/status.json"
    _the_github_steps_alike
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PRs are down"* ]]
    [ "$(grep -c '^github ' "${TEST_TMP}/github-calls")" -eq 0 ]

    # a status that cannot be read: the gate fails open
    rm -f "${TEST_TMP}/status.json"
    _the_github_steps_alike
    [ "${status}" -eq 1 ]
    [ "$(grep -c '^github whoami by=tool ' "${TEST_TMP}/github-calls")" -eq 1 ]
}

# --- the pull request read (slice 119 of ~126) ------------------------------------------------------------------------

# The fields a tool prints for a pull request (pr-fields-for with the assignee answer last, 21; pr-fields without, 20):
# state $1, Blocked $2, a value with a space, a newline and a tab, and an empty one
_pr_fields() {
    printf '%s\0' "$1" draft MERGED-STATE 'a b'$'\n''c'$'\t' '' f5 f6 f7 f8 f9 "$2" m1 m2 m3 r1 r2 r3 r4 l1 $'l2\n'
    [ "${3:-21}" -ne 21 ] || printf '%s\0' assignee
}

# Runs main's read of pull request 5 of acme/r1, item 0 of a loop of one the tool's run drives (_in_the_loop), with the
# read handed over when $1 is on: fetch_pr_json prints $PR_JSON (with two newlines) and returns $PR_FETCH_RC, mktemp
# fails with PR_NO_MKTEMP set, the retry values are PR_ATTEMPTS and PR_DELAY when set (and the answer is waited for
# PR_SECS seconds when set), and the tool (ORCHESTRATOR_CMD) prints ${TEST_TMP}/pr-fields and exits $PR_TOOL_RC;
# _GH_ME is $PR_ME. Prints what the read said and left: its status, _PR_READ, pr_json and the fields globals; with
# PR_TWICE set it reads it again after.
_pr_read_in_the_loop() {
    local on="$1"
    printf '#!/usr/bin/env bash\ncat %q; exit "${PR_TOOL_RC:-0}"\n' "${TEST_TMP}/pr-fields" > "${STUB_BIN}/pr-tool"
    chmod +x "${STUB_BIN}/pr-tool"
    export PR_ON="${on}" PR_TOOL="${STUB_BIN}/pr-tool" PR_JSON='{"n":5}'
    _in_the_loop 'ONESHOT_RUN_LOOP=1; ONESHOT_RUN_PR_READ=0; [ "${PR_ON}" != on ] || ONESHOT_RUN_PR_READ=1
        ORCHESTRATOR_CMD="${PR_TOOL}" REPO_FULL=acme/r1 _GH_ME="${PR_ME-bot}"
        fetch_pr_json() { printf "%s\n\n" "${PR_JSON}"; return "${PR_FETCH_RC:-0}"; }
        [ -z "${PR_ATTEMPTS+set}" ] || GH_ITEM_FETCH_RETRY_ATTEMPTS="${PR_ATTEMPTS}"
        [ -z "${PR_DELAY+set}" ] || GH_ITEM_FETCH_RETRY_DELAY_SECS="${PR_DELAY}"
        [ -z "${PR_SECS:-}" ] || _RUN_PR_READ_ANSWER_SECS="${PR_SECS}"
        [ -z "${PR_NO_MKTEMP:-}" ] || mktemp() { return 1; }
        _PR_FIELDS=(old) _PR_FIELDS_ME=old _PR_FIELDS_BLOCKED=old _PR_FIELDS_MERGE=(old) _PR_FIELDS_ROUTING=(old)
        _PR_FIELDS_LABELS=(old) pr_json=old
        run_loop_next_item 0 1 || printf "no item\n"
        for n in 1 ${PR_TWICE:+2}; do
            rc=0
            pr_read_for_item 0 5 || rc=$?
            printf "rc=%s read=%s json=[%s] me=[%s] blocked=[%s] pr-read=%s\n" "${rc}" "${_PR_READ}" "${pr_json}" \
                "${_PR_FIELDS_ME}" "${_PR_FIELDS_BLOCKED}" "${ONESHOT_RUN_PR_READ}"
            printf "[%s]" "${_PR_FIELDS[@]}"; printf "\n"
            printf "[%s]" "${_PR_FIELDS_MERGE[@]}" "|" "${_PR_FIELDS_ROUTING[@]}" "|" "${_PR_FIELDS_LABELS[@]}"; printf "\n"
            [ "$(pr_field state)" = OPEN ] && printf "state open\n" || printf "state not open\n"
            [ -z "${PR_SHOW_BY_RUN:-}" ] || printf "by-run=[%s]\n" "${_PR_READ_BY_RUN}"
        done' 1
}

# Each read main can make, with the switch off (bash) and with the tool's run answering as read_pr_fields would: the
# same output, every global the same, the run asked once
@test "a pull request read the tool's run answers leaves main exactly what bash's own read leaves" {
    local name state blocked count me fetch_rc tool_rc no_mktemp reply off
    while IFS='|' read -r name state blocked count me fetch_rc tool_rc no_mktemp reply; do
        _pr_fields "${state//\\n/$'\n'}" "${blocked}" "${count}" > "${TEST_TMP}/pr-fields"
        export PR_ME="${me}" PR_FETCH_RC="${fetch_rc}" PR_TOOL_RC="${tool_rc}" PR_NO_MKTEMP="${no_mktemp}"
        rm -f "${TEST_TMP}/loop-requests" "${TEST_TMP}/pr-requests" "${TEST_TMP}/pr-replies" "${TEST_TMP}/pr-environ"

        run _pr_read_in_the_loop off
        [ "${status}" -eq 0 ]
        off="${output}"
        [ "$(cat "${TEST_TMP}/loop-requests")" = "next 0" ]

        # the run's answer: the pull request as $(fetch_pr_json) gave it, then (closed, open) the tool's fields
        rm -f "${TEST_TMP}/loop-requests"
        printf '%s\0' '{"n":5}' > "${TEST_TMP}/pr-content"
        case "${reply}" in read\ open\ * | read\ closed\ *) cat "${TEST_TMP}/pr-fields" >> "${TEST_TMP}/pr-content" ;; esac
        printf '%s pr-content\n' "${reply}" > "${TEST_TMP}/pr-replies"

        run _pr_read_in_the_loop on

        [ "${status}" -eq 0 ]
        echo "${name}"
        [ "${output}" = "${off//pr-read=0/pr-read=1}" ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\npr 0' ]
    done << 'CASES'
open|OPEN|false|21|bot|0|0||read open -
open without a login|OPEN|false|20||0|0||read open -
open and Blocked|OPEN|true|21|bot|0|0||read open -
OPEN and a newline|OPEN\n|false|21|bot|0|0||read open -
merged|MERGED|false|21|bot|0|0||read closed -
closed|CLOSED|false|20||0|0||read closed -
no state||false|21|bot|0|0||read closed -
the fetch failing|OPEN|false|21|bot|1|0||read fetch-failed -
the tool failing|OPEN|false|21|bot|0|3||read fields-failed exit:3
the tool failing without a login|OPEN|false|20||0|1||read fields-failed exit:1
too few fields|OPEN|false|20|bot|0|0||read fields-failed count:20
too many fields|OPEN|false|21||0|0||read fields-failed count:21
no word on Blocked|OPEN||21|bot|0|0||read fields-failed blocked
mktemp failing|OPEN|false|21|bot|0|0|1|read fields-failed mktemp
CASES
}

@test "a pull request read asks the tool's run with main's values and the environment a command of this shell gets" {
    _pr_fields OPEN false > "${TEST_TMP}/pr-fields"
    {
        printf '%s\0' '{"n":5}'
        cat "${TEST_TMP}/pr-fields"
    } > "${TEST_TMP}/pr-content"
    printf 'read open - pr-content\n' > "${TEST_TMP}/pr-replies"
    export GH_ITEM_FETCH_RETRY_ATTEMPTS=4 GH_ITEM_FETCH_RETRY_DELAY_SECS=0 ORCHESTRATOR_CFWF_MCP_URL="http://x/the mcp"

    run _pr_read_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "$(cat "${TEST_TMP}/pr-requests")" = "5|acme/r1|bot|4|0|${STUB_BIN}/pr-tool|http://x/the mcp|set|${PATH}|set|${HOME}|$(tr -cd '\0' < "${TEST_TMP}/pr-environ" | wc -c)" ]
    # what cat read from /proc/self/environ: the exported variables, "_" cat's path
    tr '\0' '\n' < "${TEST_TMP}/pr-environ" | grep -qx "ORCHESTRATOR_CFWF_MCP_URL=http://x/the mcp"
    tr '\0' '\n' < "${TEST_TMP}/pr-environ" | grep -qx "HOME=${HOME}"
    [[ "$(tr '\0' '\n' < "${TEST_TMP}/pr-environ" | tail -n 1)" == _=*/cat ]]
}

# An answer the shell could not have given itself: one warning, the read bash's, and every read after it bash's
@test "a pull request read answered in a way read_pr_fields could not, refused or not answered in time, warns once and bash reads every pull request" {
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): ${STUB_BIN}/pr-tool gave no usable answer for the read of PR #5; reading pull requests in bash"
    local reply content off
    export PR_TWICE=1 PR_SECS=2
    _pr_fields OPEN false > "${TEST_TMP}/pr-fields"
    run _pr_read_in_the_loop off
    off="${output}"
    [[ "${off}" == *"state open"* ]]
    while IFS='|' read -r reply content; do
        rm -f "${TEST_TMP}/loop-requests" "${TEST_TMP}/pr-requests"
        printf '%b' "${content}" > "${TEST_TMP}/pr-content"
        printf '%s\n' "${reply}" > "${TEST_TMP}/pr-replies"

        run _pr_read_in_the_loop on

        echo "${reply} ${content}"
        [ "${status}" -eq 0 ]
        [ "$(grep -c 'no usable answer' <<< "${output}")" -eq 1 ]
        [ "${output/$'\n'"${warning}"$'\n'/}" = "${off}" ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\npr 0' ]
    done << 'CASES'
read refused - pr-content|
read open - pr-content|{"n":5}\0OPEN\0
read open - pr-content|{"n":5}\0OPEN\0d\0m\0h\0t\0s\0c\0j\0b\0l\0false\0a\0b\0c\0d\0e\0f\0g\0h\0i\0x\0y\0
read closed - pr-content|{"n":5}\0OPEN\0d\0m\0h\0t\0s\0c\0j\0b\0l\0false\0a\0b\0c\0d\0e\0f\0g\0h\0i\0x\0
read open - pr-content|{"n":5}\0CLOSED\0d\0m\0h\0t\0s\0c\0j\0b\0l\0false\0a\0b\0c\0d\0e\0f\0g\0h\0i\0x\0
read open - pr-content|{"n":5}\0OPEN\0d\0m\0h\0t\0s\0c\0j\0b\0l\0maybe\0a\0b\0c\0d\0e\0f\0g\0h\0i\0x\0
read open x pr-content|{"n":5}\0OPEN\0d\0m\0h\0t\0s\0c\0j\0b\0l\0false\0a\0b\0c\0d\0e\0f\0g\0h\0i\0x\0
read Open - pr-content|{"n":5}\0OPEN\0d\0m\0h\0t\0s\0c\0j\0b\0l\0false\0a\0b\0c\0d\0e\0f\0g\0h\0i\0x\0
read fetch-failed - pr-content|{"n":5}\0x\0
read fetch-failed - pr-content|
read fetch-failed blocked pr-content|{"n":5}\0
read fields-failed - pr-content|{"n":5}\0
read fields-failed exit:0 pr-content|{"n":5}\0
read fields-failed exit:x pr-content|{"n":5}\0
read fields-failed exit: pr-content|{"n":5}\0
read fields-failed count:21 pr-content|{"n":5}\0
read fields-failed count:020 pr-content|{"n":5}\0
read fields-failed count: pr-content|{"n":5}\0
read fields-failed count:-1 pr-content|{"n":5}\0
read fields-failed mktemp pr-content|{"n":5}\0x\0
read fields-failed nothing pr-content|{"n":5}\0
read open - pr-content ../fd/|{"n":5}\0OPEN\0d\0m\0h\0t\0s\0c\0j\0b\0l\0false\0a\0b\0c\0d\0e\0f\0g\0h\0i\0x\0
read open - pr-content /../fd/|{"n":5}\0OPEN\0d\0m\0h\0t\0s\0c\0j\0b\0l\0false\0a\0b\0c\0d\0e\0f\0g\0h\0i\0x\0
raw read\0open\0\0\0|
raw read\0open\0\0\x30\0|
raw read\0open\0\0\x39\x39\x39\0|
raw read\0open\0\0\x78\0|
raw read\0open\0\0|
raw read\0|
none|
raw junk\0|
raw end\0|
close|
CASES
}

@test "the read is bash's own, without a word, when it is not handed over or its retry values are not plain numbers" {
    _pr_fields OPEN false > "${TEST_TMP}/pr-fields"
    run _pr_read_in_the_loop off
    local off="${output}" value
    [[ "${off}" == *"rc=0 read=open json=[{\"n\":5}] me=[bot] blocked=[false] pr-read=0"* ]]
    for value in "" x " 3" "3 " 03 -1 1234567890 $'\xd9\xa1'; do
        rm -f "${TEST_TMP}/loop-requests"
        export PR_ATTEMPTS="${value}"
        run _pr_read_in_the_loop on
        [ "${output}" = "${off//pr-read=0/pr-read=1}" ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = "next 0" ]
        rm -f "${TEST_TMP}/loop-requests"
        export PR_ATTEMPTS=3 PR_DELAY="${value}"
        run _pr_read_in_the_loop on
        [ "${output}" = "${off//pr-read=0/pr-read=1}" ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = "next 0" ]
        unset PR_ATTEMPTS PR_DELAY
    done
    # nor with the loop not the tool's run's
    rm -f "${TEST_TMP}/loop-requests"
    run _in_the_loop 'ONESHOT_RUN_LOOP=0 ONESHOT_RUN_PR_READ=1; fetch_pr_json() { return 1; }; pr_read_for_item 0 5; printf "%s\n" "$? ${_PR_READ}"'
    [ "${output}" = "1 fetch-failed" ]
    [ ! -e "${TEST_TMP}/loop-requests" ]
}

@test "take_run_start_up_mark hands the pull request read over only with the loop taken and run exec listing --pr-read" {
    ONESHOT_RUN_REEXEC=1 ORCHESTRATOR_CMD_CHECKED=1 ORCHESTRATOR_CMD_CAPABILITIES="${PR_EXEC_CAPABILITIES}"
    _ONESHOT_RUN_CGROUP_PARENT_GIVEN=1 _ONESHOT_RUN_CGROUP_PARENT=""
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/locks"
    exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock"
    _ONESHOT_RUN_LOCKED=1 _ONESHOT_RUN_GH_ME_GIVEN=1 _ONESHOT_RUN_GH_ME=tool-login
    _ONESHOT_RUN_WORK_QUEUE_GIVEN=1 _ONESHOT_RUN_WORK_QUEUE=(ok 0 '[]' 0)

    _ONESHOT_RUN_LOOP_READ=12 _ONESHOT_RUN_LOOP_WRITE=13 ONESHOT_RUN_PR_READ=x
    take_run_start_up_mark acme 2> "${TEST_TMP}/said"
    [ ! -s "${TEST_TMP}/said" ]
    [ "${ONESHOT_RUN_LOOP}" = 1 ]
    [ "${ONESHOT_RUN_PR_READ}" = 1 ]

    # slice 118's tool, which lists no --pr-read (or lists it for check alone): the loop, not the read, not a word
    local caps
    for caps in "${LOOP_EXEC_CAPABILITIES}" "${LOOP_EXEC_CAPABILITIES}run check --pr-read"$'\n'; do
        ORCHESTRATOR_CMD_CAPABILITIES="${caps}" ONESHOT_RUN_PR_READ=x
        take_run_start_up_mark acme 2> "${TEST_TMP}/said"
        [ ! -s "${TEST_TMP}/said" ]
        [ "${ONESHOT_RUN_LOOP}" = 1 ]
        [ "${ONESHOT_RUN_PR_READ}" = 0 ]
    done
    ORCHESTRATOR_CMD_CAPABILITIES="${PR_EXEC_CAPABILITIES}"

    # no loop taken: no read either
    _ONESHOT_RUN_LOOP_READ="" ONESHOT_RUN_PR_READ=x
    take_run_start_up_mark acme 2> /dev/null
    [ "${ONESHOT_RUN_LOOP}" = 0 ]
    [ "${ONESHOT_RUN_PR_READ}" = 0 ]
    _ONESHOT_RUN_LOOP_READ=12 ONESHOT_RUN_REEXEC=0 ONESHOT_RUN_PR_READ=x
    take_run_start_up_mark acme 2> /dev/null
    [ "${ONESHOT_RUN_PR_READ}" = 0 ]
}

@test "main reads a pull-request item's pull request through pr_read_for_item, with the index of the item it runs" {
    local body
    body=$(declare -f main)
    grep -q '^ *if ! pr_read_for_item "\$((item_index - 1))" "\${item_id}"; then$' <<< "${body}"
    # the direct path's read only: the open-PR pivot reads its pull request itself
    [ "$(grep -cE '(^|[ !])pr_json=\$\(fetch_pr_json "\$\{item_id\}"\)' <<< "${body}")" -eq 0 ]
    [ "$(grep -c 'pr_read_for_item ' <<< "${body}")" -eq 1 ]
}

# --- the Blocked step (slice 120 of ~127) -----------------------------------------------------------------------------

# Runs main's Blocked step for pull request 5 of acme/r1, item 0 of a loop of one the tool's run drives (_in_the_loop),
# asked of the run when $1 is on: the read is the run's (_PR_READ_BY_RUN 0, or PB_READ_BY when set), its fields say
# Blocked when PB_FIELDS is true (false by default), ORCHESTRATOR_CMD is /opt/the-tool and SESSION_BASE_DIR is
# PB_SESSION or /s/sessions; ORCHESTRATOR_CMD_UNLISTED_OPTIONS is PB_UNLISTED, and the loop is not the run's with
# PB_NO_LOOP set. reset_pr_invocation_counts_if_capped stands in for bash's own step, printing "bash step <id> <repo>"
# and returning PB_RESET_RC (with PB_DIE set it dies as save_pr_invocation_counts does), and _json_has_blocked_label
# prints "json read" and says not Blocked; the answer is waited for PB_SECS seconds when set. Prints the step's status,
# _PR_BLOCKED_REARMED and ONESHOT_RUN_PR_BLOCKED; with PB_TWICE set it takes the step again after.
_pr_blocked_in_the_loop() {
    export PB_ON="$1"
    _in_the_loop 'ONESHOT_RUN_LOOP=1 ONESHOT_RUN_PR_BLOCKED=0; [ "${PB_ON}" != on ] || ONESHOT_RUN_PR_BLOCKED=1
        [ -z "${PB_NO_LOOP:-}" ] || ONESHOT_RUN_LOOP=0
        _PR_READ_BY_RUN="${PB_READ_BY-0}" _PR_FIELDS_BLOCKED="${PB_FIELDS:-false}" ORCHESTRATOR_CMD=/opt/the-tool
        SESSION_BASE_DIR="${PB_SESSION:-/s/sessions}" ORCHESTRATOR_CMD_UNLISTED_OPTIONS="${PB_UNLISTED:-}"
        reset_pr_invocation_counts_if_capped() {
            printf "bash step %s %s\n" "$1" "$2"
            [ -z "${PB_DIE:-}" ] || die "Failed to write invocation guard file: $(pr_invocation_guard_file_path "$1")"
            return "${PB_RESET_RC:-0}"
        }
        _json_has_blocked_label() { printf "json read\n"; return 1; }
        [ -z "${PB_SECS:-}" ] || _RUN_PR_BLOCKED_ANSWER_SECS="${PB_SECS}"
        run_loop_next_item 0 1 || printf "no item\n"
        for n in 1 ${PB_TWICE:+2}; do
            rc=0
            pr_blocked_for_item 0 5 acme/r1 || rc=$?
            printf "rc=%s rearmed=%s pr-blocked=%s\n" "${rc}" "${_PR_BLOCKED_REARMED}" "${ONESHOT_RUN_PR_BLOCKED}"
            [ -z "${PB_SHOW_BY_RUN:-}" ] || printf "by-run=[%s]\n" "${_PR_BLOCKED_BY_RUN}"
            [ -z "${PB_SHOW_UNBLOCKED_BY:-}" ] || printf "unblocked-by=[%s]\n" "${_PR_UNBLOCKED_BY_RUN}"
        done' 1
}

# Each verdict the run can give for the read's fields, as main's own lines give the step, and the re-arm left to main
# unless the run did it
@test "a Blocked step the tool's run answers gives main the status its own lines give, and the re-arm when the run did it" {
    local fields reply expected
    while IFS='|' read -r fields reply expected; do
        rm -f "${TEST_TMP}/loop-requests" "${TEST_TMP}/blocked-requests" "${TEST_TMP}/blocked-environ"
        printf '%s\n' "${reply}" > "${TEST_TMP}/blocked-replies"
        export PB_FIELDS="${fields}"

        run _pr_blocked_in_the_loop on

        echo "${fields} ${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = "${expected}" ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked 0' ]
    done << 'CASES'
false|verdict unblocked|rc=0 rearmed=1 pr-blocked=1
false|verdict still-blocked|rc=1 rearmed=0 pr-blocked=1
true|verdict blocked|rc=1 rearmed=0 pr-blocked=1
false|verdict unknown|rc=2 rearmed=0 pr-blocked=1
CASES
    # bash's own lines give the same statuses, with the re-arm left to main
    for expected in "0|rc=0" "1|rc=1" "2|rc=2"; do
        export PB_FIELDS=false PB_RESET_RC="${expected%%|*}"
        run _pr_blocked_in_the_loop off
        [ "${output}" = "bash step 5 acme/r1"$'\n'"${expected#*|} rearmed=0 pr-blocked=0" ]
    done
    export PB_FIELDS=true
    run _pr_blocked_in_the_loop off
    [ "${output}" = "rc=1 rearmed=0 pr-blocked=0" ]
}

@test "a Blocked step the tool's run could not write the counters in dies as bash's own step dies" {
    export PB_SESSION="${TEST_TMP}/sessions" PB_DIE=1
    run _pr_blocked_in_the_loop off
    [ "${status}" -eq 1 ]
    local off="${output}"
    [[ "${off}" == *"✗ Failed to write invocation guard file: ${TEST_TMP}/sessions/PullRequest_5.invocations" ]]
    printf 'verdict died\n' > "${TEST_TMP}/blocked-replies"
    rm -f "${TEST_TMP}/loop-requests"

    run _pr_blocked_in_the_loop on

    [ "${status}" -eq 1 ]
    [ "${output}" = "${off#bash step 5 acme/r1$'\n'}" ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked 0' ]
}

# Nothing ran: bash takes the step itself, for this pull request and every later one
@test "a Blocked step the tool's run refuses warns once and is bash's, and so is every later one" {
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): /opt/the-tool refused the Blocked step of PR #5; taking it and every later one in bash"
    export PB_TWICE=1 PB_RESET_RC=2
    printf 'verdict refused\n' > "${TEST_TMP}/blocked-replies"

    run _pr_blocked_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "${output}" = $'\n'"${warning}"$'\nbash step 5 acme/r1\nrc=2 rearmed=0 pr-blocked=0\nbash step 5 acme/r1\nrc=2 rearmed=0 pr-blocked=0' ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked 0' ]

    # the refusal of a pull request whose fields say Blocked: bash's own lines take it for Blocked
    rm -f "${TEST_TMP}/loop-requests"
    export PB_FIELDS=true
    run _pr_blocked_in_the_loop on
    [ "${output}" = $'\n'"${warning}"$'\nrc=1 rearmed=0 pr-blocked=0\nrc=1 rearmed=0 pr-blocked=0' ]
}

# The run may have written state: the step is not taken again, the pull request skipped this tick (2)
@test "a Blocked step answered in a way main's step could not give, or not in time, warns once, skips the pull request and leaves every later one to bash" {
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): /opt/the-tool gave no usable answer for the Blocked step of PR #5; skipping it this tick and taking the step in bash for later pull requests"
    local fields reply second
    export PB_TWICE=1 PB_SECS=1
    while IFS='|' read -r fields reply; do
        rm -f "${TEST_TMP}/loop-requests"
        printf '%s\n' "${reply}" > "${TEST_TMP}/blocked-replies"
        export PB_FIELDS="${fields}"
        second="rc=1 rearmed=0 pr-blocked=0"
        [ "${fields}" = true ] || second="bash step 5 acme/r1"$'\n'"rc=0 rearmed=0 pr-blocked=0"

        run _pr_blocked_in_the_loop on

        echo "${fields} ${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = $'\n'"${warning}"$'\nrc=2 rearmed=0 pr-blocked=0\n'"${second}" ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked 0' ]
    done << 'CASES'
true|verdict unblocked
true|verdict still-blocked
true|verdict unknown
true|verdict died
false|verdict blocked
false|verdict Unblocked
false|verdict unblocked x
false|verdict
false|raw blocked\0un\0blocked\0
false|raw blocked\0unblocked
false|raw blocked\0refused
false|raw blocked\0
false|raw Blocked\0unblocked\0
false|raw junk\0
false|raw end\0
false|raw item\00\0
false|none
true|none
false|close
CASES
}

@test "the Blocked step asks the tool's run with main's values and the environment a command of this shell gets" {
    printf 'verdict unblocked\n' > "${TEST_TMP}/blocked-replies"
    # exported names of run_pr_blocked's own locals: what cat read was read before them
    export PB_SESSION="${TEST_TMP}/the sessions" secs=outer kind=outer

    run _pr_blocked_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "$(cat "${TEST_TMP}/blocked-requests")" = "5|acme/r1|${TEST_TMP}/the sessions|/opt/the-tool|set|${PATH}|set|${HOME}|$(tr -cd '\0' < "${TEST_TMP}/blocked-environ" | wc -c)" ]
    tr '\0' '\n' < "${TEST_TMP}/blocked-environ" | grep -qx "HOME=${HOME}"
    tr '\0' '\n' < "${TEST_TMP}/blocked-environ" | grep -qx "secs=outer"
    tr '\0' '\n' < "${TEST_TMP}/blocked-environ" | grep -qx "kind=outer"
    [[ "$(tr '\0' '\n' < "${TEST_TMP}/blocked-environ" | tail -n 1)" == _=*/cat ]]
}

# The run compares the child's standard files with its own as soon as the request is whole (kcmp): the request is
# written without redirecting this shell's own stdout or stderr meanwhile, or the run would see the loop's pipe or
# /dev/null there and refuse at random
@test "the Blocked step's request is written with this shell's stdout and stderr left as they are" {
    printf 'verdict unblocked\n' > "${TEST_TMP}/blocked-replies"
    # more environment than a pipe holds: the request's writer is still writing when the run has read the count
    PB_LARGE="$(head -c 100000 /dev/zero | tr '\0' x)"
    export PB_LARGE

    run _pr_blocked_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "${output}" = "rc=0 rearmed=1 pr-blocked=1" ]
    local child_out child_err own_out own_err
    read -r child_out child_err own_out own_err < "${TEST_TMP}/blocked-fds"
    echo "${child_out} ${child_err} ${own_out} ${own_err}"
    [ -n "${own_out}" ]
    [ "${child_out}" = "${own_out}" ]
    [ "${child_err}" = "${own_err}" ]
    tr '\0' '\n' < "${TEST_TMP}/blocked-environ" | grep -q '^PB_LARGE=x'
}

# Bash's own read of the environment it would hand the run failing: one warning, bash takes the step, and every
# later one
@test "the Blocked step is bash's own, with one warning, when this shell's environment cannot be read" {
    printf 'verdict unblocked\n' > "${TEST_TMP}/blocked-replies"
    # shellcheck disable=SC2329 # replaces cat for run_pr_blocked's environment read
    cat() { [ "${1-}" != /proc/self/environ ] || return 1; command cat "$@"; }
    export -f cat

    run _pr_blocked_in_the_loop on

    unset -f cat
    echo "${output}"
    [ "${status}" -eq 0 ]
    [ "$(grep -c "this shell's environment could not be read for the Blocked step of PR #5; taking it and every later one in bash" <<< "${output}")" -eq 1 ]
    [ "$(grep -v "environment could not be read" <<< "${output}" | grep -v '^$')" = $'bash step 5 acme/r1\nrc=0 rearmed=0 pr-blocked=0' ]
    [ ! -e "${TEST_TMP}/blocked-requests" ]
}

# The re-arm a step the run took is that step's alone: a later step bash takes gets main's own re-arm again
@test "a Blocked step bash takes after one the tool's run re-armed is re-armed by main" {
    printf 'verdict unblocked\nverdict refused\n' > "${TEST_TMP}/blocked-replies"
    export PB_TWICE=1

    run _pr_blocked_in_the_loop on

    echo "${output}"
    [ "${status}" -eq 0 ]
    [ "$(grep -v "refused the Blocked step" <<< "${output}" | grep -v '^$')" = $'rc=0 rearmed=1 pr-blocked=1\nbash step 5 acme/r1\nrc=0 rearmed=0 pr-blocked=0' ]
}

@test "the Blocked step is bash's own, without a word, when it is not asked of the run" {
    local expected=$'bash step 5 acme/r1\nrc=0 rearmed=0 pr-blocked=0' variable value
    run _pr_blocked_in_the_loop off
    [ "${output}" = "${expected}" ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = "next 0" ]
    # the read not the run's, fields that say neither true nor false (bash reads the JSON), a state marker option an
    # older tool would not take, the loop not the run's
    for variable in PB_READ_BY=1 PB_READ_BY= PB_FIELDS=old "PB_UNLISTED=state marker --kind" PB_NO_LOOP=1; do
        rm -f "${TEST_TMP}/loop-requests"
        value="${expected/pr-blocked=0/pr-blocked=1}"
        [ "${variable}" != PB_FIELDS=old ] || value="json read"$'\n'"${value}"
        export "${variable?}"

        run _pr_blocked_in_the_loop on

        echo "${variable}: ${output}"
        [ "${output}" = "${value}" ]
        [ ! -e "${TEST_TMP}/blocked-requests" ]
        unset "${variable%%=*}"
    done
    # an option line for another state command does not count
    export PB_UNLISTED="state invocations --ctype"
    printf 'verdict unblocked\n' > "${TEST_TMP}/blocked-replies"
    run _pr_blocked_in_the_loop on
    [ "${output}" = "rc=0 rearmed=1 pr-blocked=1" ]
}

@test "run_pr_read records the item whose pull request the tool's run read, open, and nothing for any other read" {
    local reply
    export PR_SHOW_BY_RUN=1
    _pr_fields OPEN false > "${TEST_TMP}/pr-fields"
    run _pr_read_in_the_loop off
    [[ "${output}" == *$'\nby-run=[]' ]]
    for reply in "read open -" "read closed -" "read fetch-failed -" "read fields-failed exit:3" refused; do
        {
            printf '%s\0' '{"n":5}'
            case "${reply}" in "read open "*) cat "${TEST_TMP}/pr-fields" ;; "read closed "*) _pr_fields CLOSED false ;; esac
        } > "${TEST_TMP}/pr-content"
        if [ "${reply}" = refused ]; then rm -f "${TEST_TMP}/pr-replies"; else printf '%s pr-content\n' "${reply}" > "${TEST_TMP}/pr-replies"; fi

        run _pr_read_in_the_loop on

        echo "${reply}: ${output}"
        if [ "${reply}" = "read open -" ]; then
            [[ "${output}" == *$'\nby-run=[0]' ]]
        else
            [[ "${output}" == *$'\nby-run=[]' ]]
        fi
    done
}

@test "take_run_start_up_mark hands the Blocked step over only with the pull request read and run exec listing --pr-blocked" {
    ONESHOT_RUN_REEXEC=1 ORCHESTRATOR_CMD_CHECKED=1 ORCHESTRATOR_CMD_CAPABILITIES="${BLOCKED_EXEC_CAPABILITIES}"
    _ONESHOT_RUN_CGROUP_PARENT_GIVEN=1 _ONESHOT_RUN_CGROUP_PARENT=""
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/locks"
    exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock"
    _ONESHOT_RUN_LOCKED=1 _ONESHOT_RUN_GH_ME_GIVEN=1 _ONESHOT_RUN_GH_ME=tool-login
    _ONESHOT_RUN_WORK_QUEUE_GIVEN=1 _ONESHOT_RUN_WORK_QUEUE=(ok 0 '[]' 0)

    _ONESHOT_RUN_LOOP_READ=12 _ONESHOT_RUN_LOOP_WRITE=13 ONESHOT_RUN_PR_BLOCKED=x
    take_run_start_up_mark acme 2> "${TEST_TMP}/said"
    [ ! -s "${TEST_TMP}/said" ]
    [ "${ONESHOT_RUN_PR_READ}" = 1 ]
    [ "${ONESHOT_RUN_PR_BLOCKED}" = 1 ]

    # slice 119's tool (or one listing it for check alone, or without --pr-read): not a word, no Blocked step
    local caps
    for caps in "${PR_EXEC_CAPABILITIES}" "${PR_EXEC_CAPABILITIES}run check --pr-blocked"$'\n' \
        "${LOOP_EXEC_CAPABILITIES}run exec --pr-blocked"$'\n'; do
        ORCHESTRATOR_CMD_CAPABILITIES="${caps}" ONESHOT_RUN_PR_BLOCKED=x
        take_run_start_up_mark acme 2> "${TEST_TMP}/said"
        [ ! -s "${TEST_TMP}/said" ]
        [ "${ONESHOT_RUN_LOOP}" = 1 ]
        [ "${ONESHOT_RUN_PR_BLOCKED}" = 0 ]
    done
    [ "${ONESHOT_RUN_PR_READ}" = 0 ]
    ORCHESTRATOR_CMD_CAPABILITIES="${BLOCKED_EXEC_CAPABILITIES}"

    # no loop taken, or not the re-run: no Blocked step either
    _ONESHOT_RUN_LOOP_READ="" ONESHOT_RUN_PR_BLOCKED=x
    take_run_start_up_mark acme 2> /dev/null
    [ "${ONESHOT_RUN_PR_BLOCKED}" = 0 ]
    _ONESHOT_RUN_LOOP_READ=12 ONESHOT_RUN_REEXEC=0 ONESHOT_RUN_PR_BLOCKED=x
    take_run_start_up_mark acme 2> /dev/null
    [ "${ONESHOT_RUN_PR_BLOCKED}" = 0 ]
}

@test "a tool that lists run with --pr-read but not --pr-blocked (slice 119's) is never asked, and the tick runs in bash" {
    local lacks
    for lacks in "run check --pr-blocked" "run exec --pr-blocked" $'run check --pr-blocked\nrun exec --pr-blocked'; do
        printf '%s\n' "${lacks}" > "${TEST_TMP}/lacks"
        _checked

        run --separate-stderr exec_oneshot_through_tool acme --owner acme

        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: the installed tool does not list run with --pr-blocked" ]
        [ -z "$(_run_calls)" ]
    done
}

@test "main takes a pull-request item's Blocked step through pr_blocked_for_item, its re-arm left out when the run did it" {
    local body
    body=$(declare -f main)
    grep -q '^ *pr_blocked_for_item "\$((item_index - 1))" "\${item_id}" "\${item_repo}" || capped_reset_status=\$?;\?$' <<< "${body}"
    [ "$(grep -c 'pr_blocked_for_item ' <<< "${body}")" -eq 1 ]
    [ "$(grep -c '\[ "\${_PR_BLOCKED_REARMED}" = 1 \] || clear_blocked_marker "PullRequest" "\${item_id}"' <<< "${body}")" -eq 1 ]
    [ "$(grep -c '\[ "\${_PR_BLOCKED_REARMED}" = 1 \] || reset_env_unblock_attempts "\${item_id}"' <<< "${body}")" -eq 1 ]
    # the direct path's step only: the open-PR pivot takes its own
    [ "$(grep -c 'reset_pr_invocation_counts_if_capped "\${item_id}"' <<< "${body}")" -eq 0 ]
    [ "$(grep -c 'reset_pr_invocation_counts_if_capped "\${open_pr}"' <<< "${body}")" -eq 1 ]
}

# --- the Blocked side (slice 121 of ~128) ------------------------------------------------------------------------------

# Runs main's Blocked side for pull request 5 of acme/r1, item 0 of a loop of one the tool's run drives (_in_the_loop),
# asked of the run when $1 is on: the Blocked step was the run's (_PR_BLOCKED_BY_RUN 0, or PS_BLOCKED_BY when set),
# ORCHESTRATOR_CMD is /opt/the-tool, ORCHESTRATOR_IMAGE ghcr.io/x/agent, the caps 3, 10 and 5, SESSION_BASE_DIR
# PS_SESSION or /s/sessions and ORCHESTRATOR_CMD_UNLISTED_OPTIONS PS_UNLISTED; the loop is not the run's with
# PS_NO_LOOP set, and LC_COLLATE is set without being exported with PS_UNEXPORTED set. try_auto_unblock_env_diagnosed_pr
# stands in for bash's own auto-unblock, printing "bash try <id> <repo> <json>" and returning PS_TRY_RC (1 by default),
# and mark_capped_block_for_forgiveness for its forgiveness, printing "bash forgive <type> <id> <repo>"; the answer is
# waited for PS_SECS seconds when set. Prints the side's status and ONESHOT_RUN_PR_BLOCKED_SIDE; with PS_TWICE set it
# takes the side again after, its Blocked step the run's again.
_pr_side_in_the_loop() {
    export PS_ON="$1"
    _in_the_loop 'ONESHOT_RUN_LOOP=1 ONESHOT_RUN_PR_BLOCKED_SIDE=0; [ "${PS_ON}" != on ] || ONESHOT_RUN_PR_BLOCKED_SIDE=1
        [ -z "${PS_NO_LOOP:-}" ] || ONESHOT_RUN_LOOP=0
        [ -z "${PS_UNEXPORTED:-}" ] || { LC_COLLATE=C; export -n LC_COLLATE; }
        ORCHESTRATOR_CMD=/opt/the-tool ORCHESTRATOR_IMAGE=ghcr.io/x/agent SESSION_BASE_DIR="${PS_SESSION:-/s/sessions}"
        ORCHESTRATOR_CMD_UNLISTED_OPTIONS="${PS_UNLISTED:-}" pr_json="{\"n\":5}"
        MAX_PR_ENV_AUTO_UNBLOCKS=3 MAX_PR_TOTAL_INVOCATIONS=10 MAX_PR_IDLE_INVOCATIONS=5
        try_auto_unblock_env_diagnosed_pr() { printf "bash try %s %s %s\n" "$1" "$2" "$3"; return "${PS_TRY_RC:-1}"; }
        mark_capped_block_for_forgiveness() { printf "bash forgive %s %s %s\n" "$1" "$2" "$3"; }
        [ -z "${PS_SECS:-}" ] || _RUN_PR_BLOCKED_SIDE_ANSWER_SECS="${PS_SECS}"
        if [ -n "${PS_NOTICE:-}" ]; then
            ONESHOT_RUN_PR_BLOCKED_NOTICE=1 REPO_FULL=acme/r1 _WF_CACHED_REPO=acme/r1
            [ -z "${PN_SECS:-}" ] || _RUN_PR_BLOCKED_NOTICE_ANSWER_SECS="${PN_SECS}"
            notify_discord_blocked_item() { printf "bash notify %s %s\n" "$1" "$2"; }
        fi
        run_loop_next_item 0 1 || printf "no item\n"
        for n in 1 ${PS_TWICE:+2}; do
            rc=0
            _PR_BLOCKED_BY_RUN="${PS_BLOCKED_BY-0}"
            if [ -n "${PS_SHOW_SIDE_BY:-}" ]; then
                run_pr_blocked_side 0 5 acme/r1 || rc=$?
                printf "side-by=[%s]\n" "${_PR_SIDE_BY_RUN}"
                continue
            fi
            pr_blocked_side_for_item 0 5 acme/r1 || rc=$?
            printf "rc=%s side=%s by-run=[%s]\n" "${rc}" "${ONESHOT_RUN_PR_BLOCKED_SIDE}" "${_PR_BLOCKED_BY_RUN}"
        done' 1
}

# bash's own lines for the side: try_auto_unblock_env_diagnosed_pr, then the "is blocked" line and the forgiveness
_PS_BASH_BLOCKED=$'bash try 5 acme/r1 {"n":5}\n\n→ PR #5 in acme/r1 is blocked - skipping (not counting as active work)\nbash forgive PullRequest 5 acme/r1'

@test "a Blocked side the tool's run answers gives main the status bash's own lines give" {
    local reply expected
    while IFS='|' read -r reply expected; do
        rm -f "${TEST_TMP}/loop-requests" "${TEST_TMP}/side-requests" "${TEST_TMP}/side-environ"
        printf '%s\n' "${reply}" > "${TEST_TMP}/side-replies"

        run _pr_side_in_the_loop on

        echo "${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = "${expected//\\n/$'\n'}" ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked-side 0' ]
    done << 'CASES'
side auto-unblocked|rc=4 side=1 by-run=[]
side blocked|rc=1 side=1 by-run=[]
side blocked-unmarked|bash forgive PullRequest 5 acme/r1\nrc=1 side=1 by-run=[]
CASES
    # bash's own lines give the same statuses
    run _pr_side_in_the_loop off
    [ "${output}" = "${_PS_BASH_BLOCKED}"$'\nrc=1 side=0 by-run=[0]' ]
    export PS_TRY_RC=0
    run _pr_side_in_the_loop off
    [ "${output}" = $'bash try 5 acme/r1 {"n":5}\nrc=4 side=0 by-run=[0]' ]
}

@test "a Blocked side the tool's run could not write the attempts count in dies as bash's own side dies" {
    export PS_SESSION="${TEST_TMP}/sessions"
    printf 'side died\n' > "${TEST_TMP}/side-replies"

    run _pr_side_in_the_loop on

    [ "${status}" -eq 1 ]
    [ "${output}" = $'\n'"✗ Failed to write env-unblock-attempts guard file: ${TEST_TMP}/sessions/PullRequest_5.env-unblocks" ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked-side 0' ]
}

# Nothing that changes anything ran: bash takes the side itself, for this pull request and every later one
@test "a Blocked side the tool's run refuses warns once and is bash's, and so is every later one" {
    export PS_TWICE=1
    printf 'side refused\n' > "${TEST_TMP}/side-replies"

    run _pr_side_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "${output}" = $'\n'"! The tool's run (ORCHESTRATOR_DOTNET_RUN): /opt/the-tool refused the Blocked side of PR #5; taking it and every later one in bash"$'\n'"${_PS_BASH_BLOCKED}"$'\nrc=1 side=0 by-run=[]\n'"${_PS_BASH_BLOCKED}"$'\nrc=1 side=0 by-run=[0]' ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked-side 0' ]
}

# The run may have removed the label or commented: the side is not taken again, never counted as auto-unblocked, and
# the pull request is skipped this tick (2)
@test "a Blocked side answered in a way bash's side could not give, or not in time, warns once, skips the pull request and leaves every later one to bash" {
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): /opt/the-tool gave no usable answer for the Blocked side of PR #5; skipping it this tick and taking the side in bash for later pull requests"
    local reply
    export PS_TWICE=1 PS_SECS=1
    while IFS= read -r reply; do
        rm -f "${TEST_TMP}/loop-requests"
        printf '%s\n' "${reply}" > "${TEST_TMP}/side-replies"

        run _pr_side_in_the_loop on

        echo "${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = $'\n'"${warning}"$'\nrc=2 side=0 by-run=[]\n'"${_PS_BASH_BLOCKED}"$'\nrc=1 side=0 by-run=[0]' ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked-side 0' ]
    done << 'CASES'
side unblocked
side still-blocked
side unknown
side Blocked
side auto-unblocked x
side
raw blocked-side\0auto-\0unblocked\0
raw blocked-side\0auto-unblocked
raw blocked-side\0refused
raw blocked-side\0
raw blocked\0blocked\0
raw Blocked-side\0blocked\0
raw junk\0
raw end\0
raw item\00\0
none
close
CASES
}

@test "the Blocked side asks the tool's run with main's values and the environment a command of this shell gets" {
    printf 'side blocked\n' > "${TEST_TMP}/side-replies"
    # exported names of run_pr_blocked_side's own locals: what cat read was read before them
    export PS_SESSION="${TEST_TMP}/the sessions" secs=outer kind=outer

    run _pr_side_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "$(cat "${TEST_TMP}/side-requests")" = "5|acme/r1|${TEST_TMP}/the sessions|/opt/the-tool|ghcr.io/x/agent|3|10|5|set|${PATH}|set|${HOME}|$(tr -cd '\0' < "${TEST_TMP}/side-environ" | wc -c)" ]
    tr '\0' '\n' < "${TEST_TMP}/side-environ" | grep -qx "HOME=${HOME}"
    tr '\0' '\n' < "${TEST_TMP}/side-environ" | grep -qx "secs=outer"
    tr '\0' '\n' < "${TEST_TMP}/side-environ" | grep -qx "kind=outer"
    [[ "$(tr '\0' '\n' < "${TEST_TMP}/side-environ" | tail -n 1)" == _=*/cat ]]
}

@test "the Blocked side is bash's own, with one warning, when this shell's environment cannot be read" {
    printf 'side blocked\n' > "${TEST_TMP}/side-replies"
    # shellcheck disable=SC2329 # replaces cat for run_pr_blocked_side's environment read
    cat() { [ "${1-}" != /proc/self/environ ] || return 1; command cat "$@"; }
    export -f cat

    run _pr_side_in_the_loop on

    unset -f cat
    echo "${output}"
    [ "${status}" -eq 0 ]
    [ "$(grep -c "this shell's environment could not be read for the Blocked side of PR #5; taking it and every later one in bash" <<< "${output}")" -eq 1 ]
    [ "$(grep -v "environment could not be read" <<< "${output}")" = $'\n'"${_PS_BASH_BLOCKED}"$'\nrc=1 side=0 by-run=[]' ]
    [ ! -e "${TEST_TMP}/side-requests" ]
}

@test "the Blocked side is bash's own, without a word, when it is not asked of the run" {
    local expected="${_PS_BASH_BLOCKED}"$'\nrc=1 side=0 by-run=[0]' variable value
    run _pr_side_in_the_loop off
    [ "${output}" = "${expected}" ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = "next 0" ]
    # the Blocked step not the run's (another item's, or none), an attempts or counters option an older tool would not
    # take, the loop not the run's, a locale variable set without being exported
    for variable in PS_BLOCKED_BY=1 PS_BLOCKED_BY= "PS_UNLISTED=state env-unblock-attempts --ctype" \
        "PS_UNLISTED=state invocations --collate" PS_NO_LOOP=1 PS_UNEXPORTED=1; do
        rm -f "${TEST_TMP}/loop-requests"
        value="${expected/side=0/side=1}"
        case "${variable}" in
            PS_BLOCKED_BY=1) value="${value/by-run=\[0\]/by-run=[1]}" ;;
            PS_BLOCKED_BY=) value="${value/by-run=\[0\]/by-run=[]}" ;;
            PS_UNLISTED=* | PS_UNEXPORTED=1) value="${value/by-run=\[0\]/by-run=[]}" ;;
        esac
        export "${variable?}"

        run _pr_side_in_the_loop on

        echo "${variable}: ${output}"
        [ "${output}" = "${value}" ]
        run grep -qs '^blocked-side' "${TEST_TMP}/loop-requests"
        [ "${status}" -ne 0 ]
        [ ! -e "${TEST_TMP}/side-requests" ]
        unset "${variable%%=*}"
    done
    # an option line for another state command does not count
    export PS_UNLISTED="state marker --kind"
    printf 'side blocked\n' > "${TEST_TMP}/side-replies"
    run _pr_side_in_the_loop on
    [ "${output}" = "rc=1 side=1 by-run=[]" ]
}

@test "run_pr_blocked records the item whose Blocked step the tool's run answered blocked or still-blocked, and nothing for any other answer" {
    local fields reply expected
    export PB_SHOW_BY_RUN=1 PB_SECS=1
    while IFS='|' read -r fields reply expected; do
        printf '%s\n' "${reply}" > "${TEST_TMP}/blocked-replies"
        export PB_FIELDS="${fields}"

        run _pr_blocked_in_the_loop on

        echo "${fields} ${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output##*$'\n'}" = "by-run=[${expected}]" ]
    done << 'CASES'
true|verdict blocked|0
false|verdict still-blocked|0
false|verdict unblocked|
false|verdict unknown|
false|verdict refused|
false|none|
CASES
    # bash's own step: nothing
    export PB_FIELDS=true
    run _pr_blocked_in_the_loop off
    [ "${output##*$'\n'}" = "by-run=[]" ]
}

# The record is cleared at the start of each Blocked step, so a second step for the same item index that the run does
# not answer blocked or still-blocked leaves nothing from the first behind
@test "run_pr_blocked asked twice for one item index records only what the second answer gives" {
    local second expected
    export PB_SHOW_BY_RUN=1 PB_SECS=1 PB_TWICE=1 PB_FIELDS=false
    while IFS='|' read -r second expected; do
        printf 'verdict still-blocked\n%s\n' "${second}" > "${TEST_TMP}/blocked-replies"

        run _pr_blocked_in_the_loop on

        echo "${second}: ${output}"
        [ "${status}" -eq 0 ]
        [[ "${output}" == *$'by-run=[0]\n'* ]]
        [ "${output##*$'\n'}" = "by-run=[${expected}]" ]
    done << 'CASES'
verdict still-blocked|0
verdict unblocked|
verdict unknown|
verdict refused|
none|
CASES
}

@test "take_run_start_up_mark hands the Blocked side over only with the Blocked step and run exec listing --pr-blocked-side" {
    ONESHOT_RUN_REEXEC=1 ORCHESTRATOR_CMD_CHECKED=1 ORCHESTRATOR_CMD_CAPABILITIES="${SIDE_EXEC_CAPABILITIES}"
    _ONESHOT_RUN_CGROUP_PARENT_GIVEN=1 _ONESHOT_RUN_CGROUP_PARENT=""
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/locks"
    exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock"
    _ONESHOT_RUN_LOCKED=1 _ONESHOT_RUN_GH_ME_GIVEN=1 _ONESHOT_RUN_GH_ME=tool-login
    _ONESHOT_RUN_WORK_QUEUE_GIVEN=1 _ONESHOT_RUN_WORK_QUEUE=(ok 0 '[]' 0)

    _ONESHOT_RUN_LOOP_READ=12 _ONESHOT_RUN_LOOP_WRITE=13 ONESHOT_RUN_PR_BLOCKED_SIDE=x
    take_run_start_up_mark acme 2> "${TEST_TMP}/said"
    [ ! -s "${TEST_TMP}/said" ]
    [ "${ONESHOT_RUN_PR_BLOCKED}" = 1 ]
    [ "${ONESHOT_RUN_PR_BLOCKED_SIDE}" = 1 ]

    # slice 120's tool (or one listing it for check alone, or without --pr-blocked): not a word, no Blocked side
    local caps
    for caps in "${BLOCKED_EXEC_CAPABILITIES}" "${BLOCKED_EXEC_CAPABILITIES}run check --pr-blocked-side"$'\n' \
        "${PR_EXEC_CAPABILITIES}run exec --pr-blocked-side"$'\n'; do
        ORCHESTRATOR_CMD_CAPABILITIES="${caps}" ONESHOT_RUN_PR_BLOCKED_SIDE=x
        take_run_start_up_mark acme 2> "${TEST_TMP}/said"
        [ ! -s "${TEST_TMP}/said" ]
        [ "${ONESHOT_RUN_PR_READ}" = 1 ]
        [ "${ONESHOT_RUN_PR_BLOCKED_SIDE}" = 0 ]
    done
    [ "${ONESHOT_RUN_PR_BLOCKED}" = 0 ]

    # not the re-run: no Blocked side either
    ORCHESTRATOR_CMD_CAPABILITIES="${SIDE_EXEC_CAPABILITIES}" ONESHOT_RUN_REEXEC=0 ONESHOT_RUN_PR_BLOCKED_SIDE=x
    take_run_start_up_mark acme 2> /dev/null
    [ "${ONESHOT_RUN_PR_BLOCKED_SIDE}" = 0 ]
}

@test "a tool that lists run with --pr-blocked but not --pr-blocked-side (slice 120's) is never asked, and the tick runs in bash" {
    local lacks
    for lacks in "run check --pr-blocked-side" "run exec --pr-blocked-side" $'run check --pr-blocked-side\nrun exec --pr-blocked-side'; do
        printf '%s\n' "${lacks}" > "${TEST_TMP}/lacks"
        _checked

        run --separate-stderr exec_oneshot_through_tool acme --owner acme

        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: the installed tool does not list run with --pr-blocked-side" ]
        [ -z "$(_run_calls)" ]
    done
}

@test "main takes a blocked pull-request item's Blocked side and its Discord notice through pr_blocked_side_for_item" {
    local body
    body=$(declare -f main)
    grep -q '^ *\[ "\${capped_reset_status}" -ne 1 \] || pr_blocked_side_for_item "\$((item_index - 1))" "\${item_id}" "\${item_repo}" || capped_reset_status=\$?;\?$' <<< "${body}"
    [ "$(grep -c 'pr_blocked_side_for_item ' <<< "${body}")" -eq 1 ]
    [ "$(grep -c 'if \[ "\${capped_reset_status}" -eq 4 \]; then' <<< "${body}")" -eq 1 ]
    [ "$(grep -c 'notify_discord_blocked_item "PullRequest" "\${item_id}"' <<< "${body}")" -eq 0 ]
    # the direct path's side only: the open-PR pivot keeps its own
    [ "$(grep -c 'try_auto_unblock_env_diagnosed_pr "\${item_id}"' <<< "${body}")" -eq 0 ]
    [ "$(grep -c 'mark_capped_block_for_forgiveness "PullRequest" "\${item_id}"' <<< "${body}")" -eq 0 ]
    [ "$(grep -c 'try_auto_unblock_env_diagnosed_pr "\${open_pr}"' <<< "${body}")" -eq 1 ]
}

# --- the Discord blocked notice (slice 122 of ~128) -------------------------------------------------------------------

# Runs pr_blocked_notice_for_item for pull request 5 of acme/r1, item 0 of a one-item loop whose Blocked side the run
# answered (_PR_SIDE_BY_RUN 0, PN_SIDE_BY for another), the notice handed over when $1 is "on", board discovery done for
# acme/r1 with two options, and bash's notify_discord_blocked_item standing in as one line: prints what it printed,
# its status and the switch after it, twice with PN_TWICE
_pr_notice_in_the_loop() {
    export PN_ON="$1"
    _in_the_loop 'ONESHOT_RUN_LOOP=1 ONESHOT_RUN_PR_BLOCKED_NOTICE=0; [ "${PN_ON}" != on ] || ONESHOT_RUN_PR_BLOCKED_NOTICE=1
        [ -z "${PN_NO_LOOP:-}" ] || ONESHOT_RUN_LOOP=0
        ORCHESTRATOR_CMD=/opt/the-tool SESSION_BASE_DIR="${PN_SESSION:-/s/sessions}" REPO_FULL=acme/r1
        _WF_CACHED_REPO="${PN_CACHED-acme/r1}" _WF_PROJECT_ID=P1
        _WF_OPTION_IDS=([Todo]=o1 ["AI Review"]=o2)
        [ -z "${PN_BAD_OPTION:-}" ] || _WF_OPTION_IDS[$(printf "a\037b")]=o3
        _WF_ITEM_STATUS_FETCHED[acme/r1]=1 _WF_ITEM_STATUS_OPTION_ID[acme/r1/5]=o2 _WF_ITEM_BOARD_PRESENCE[acme/r1/5]=present
        DISCORD_WEBHOOK_URL_BLOCKED_PR="http://127.0.0.1:9/hook-a http://127.0.0.1:9/hook-b"
        notify_discord_blocked_item() { printf "bash notify %s %s\n" "$1" "$2"; }
        [ -z "${PN_SECS:-}" ] || _RUN_PR_BLOCKED_NOTICE_ANSWER_SECS="${PN_SECS}"
        run_loop_next_item 0 1 || printf "no item\n"
        [ -z "${PN_IFS:-}" ] || IFS=,
        [ -z "${PN_NOCLOBBER:-}" ] || set -C
        for n in 1 ${PN_TWICE:+2}; do
            rc=0
            _PR_SIDE_BY_RUN="${PN_SIDE_BY-0}"
            pr_blocked_notice_for_item 0 5 acme/r1 || rc=$?
            printf "rc=%s notice=%s side-by-run=[%s]\n" "${rc}" "${ONESHOT_RUN_PR_BLOCKED_NOTICE}" "${_PR_SIDE_BY_RUN}"
        done' 1
}

@test "a Discord blocked notice the tool's run answers posted, skipped or unbuilt leaves the pull request Blocked, bash posting nothing" {
    local reply
    for reply in posted skipped unbuilt; do
        rm -f "${TEST_TMP}/loop-requests"
        printf 'notice %s\n' "${reply}" > "${TEST_TMP}/notice-replies"

        run _pr_notice_in_the_loop on

        echo "${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = "rc=1 notice=1 side-by-run=[]" ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked-notice 0' ]
    done
    # bash's own notice gives the same status
    run _pr_notice_in_the_loop off
    [ "${output}" = $'bash notify PullRequest 5\nrc=1 notice=0 side-by-run=[0]' ]
}

# Nothing was posted or written: bash posts the notice itself, for this pull request and every later one
@test "a Discord blocked notice the tool's run refuses warns once and is bash's, and so is every later one" {
    export PN_TWICE=1
    printf 'notice refused\n' > "${TEST_TMP}/notice-replies"

    run _pr_notice_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "${output}" = $'\n'"! The tool's run (ORCHESTRATOR_DOTNET_RUN): /opt/the-tool refused the Discord blocked notice of PR #5; posting it and every later one in bash"$'\nbash notify PullRequest 5\nrc=1 notice=0 side-by-run=[]\nbash notify PullRequest 5\nrc=1 notice=0 side-by-run=[0]' ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked-notice 0' ]
}

# The run may have posted it: it is not posted again, and the pull request is skipped this tick (2)
@test "a Discord blocked notice answered in a way bash could not give, or not in time, warns once, skips the pull request and leaves every later one to bash" {
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): /opt/the-tool gave no usable answer for the Discord blocked notice of PR #5; skipping it this tick and posting the notice in bash for later pull requests"
    local reply
    export PN_TWICE=1 PN_SECS=1
    while IFS= read -r reply; do
        rm -f "${TEST_TMP}/loop-requests"
        printf '%s\n' "${reply}" > "${TEST_TMP}/notice-replies"

        run _pr_notice_in_the_loop on

        echo "${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = $'\n'"${warning}"$'\nrc=2 notice=0 side-by-run=[]\nbash notify PullRequest 5\nrc=1 notice=0 side-by-run=[0]' ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked-notice 0' ]
    done << 'CASES'
notice failed
notice Posted
notice blocked
notice posted x
notice
raw blocked-notice\0pos\0ted\0
raw blocked-notice\0posted
raw blocked-notice\0refused
raw blocked-notice\0
raw blocked-side\0posted\0
raw Blocked-notice\0posted\0
raw junk\0
raw end\0
raw item\00\0
none
close
CASES
}

@test "the Discord blocked notice asks the tool's run with main's values, the webhook list and the environment a command of this shell gets" {
    printf 'notice posted\n' > "${TEST_TMP}/notice-replies"
    # exported names of run_pr_blocked_notice's own locals: what cat read was read before them
    export PN_SESSION="${TEST_TMP}/the sessions" secs=outer key=outer
    local -A options=([Todo]=o1 ["AI Review"]=o2)
    local name expected_options=""
    for name in "${!options[@]}"; do expected_options+="${name}"$'\x1f'"${options[${name}]}"$'\x1e'; done

    run _pr_notice_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "${output}" = "rc=1 notice=1 side-by-run=[]" ]
    [ "$(cat "${TEST_TMP}/notice-requests")" = "5|acme/r1|acme/r1|${TEST_TMP}/the sessions|/opt/the-tool|http://127.0.0.1:9/hook-a http://127.0.0.1:9/hook-b|P1|1|o2|present|2|${expected_options}|set|${PATH}|set|${HOME}|$(tr -cd '\0' < "${TEST_TMP}/notice-environ" | wc -c)" ]
    tr '\0' '\n' < "${TEST_TMP}/notice-environ" | grep -qx "HOME=${HOME}"
    tr '\0' '\n' < "${TEST_TMP}/notice-environ" | grep -qx "secs=outer"
    tr '\0' '\n' < "${TEST_TMP}/notice-environ" | grep -qx "key=outer"
    [[ "$(tr '\0' '\n' < "${TEST_TMP}/notice-environ" | tail -n 1)" == _=*/cat ]]
}

@test "the Discord blocked notice is bash's own, with one warning, when this shell's environment cannot be read" {
    printf 'notice posted\n' > "${TEST_TMP}/notice-replies"
    # shellcheck disable=SC2329 # replaces cat for run_pr_blocked_notice's environment read
    cat() {
        [ "${1-}" != /proc/self/environ ] || return 1
        command cat "$@"
    }
    export -f cat

    run _pr_notice_in_the_loop on

    unset -f cat
    echo "${output}"
    [ "${status}" -eq 0 ]
    [ "$(grep -c "this shell's environment could not be read for the Discord blocked notice of PR #5; posting it and every later one in bash" <<< "${output}")" -eq 1 ]
    [ "$(grep -v "environment could not be read" <<< "${output}")" = $'\nbash notify PullRequest 5\nrc=1 notice=0 side-by-run=[]' ]
    [ ! -e "${TEST_TMP}/notice-requests" ]
}

@test "the Discord blocked notice is bash's own, without a word, when it is not asked of the run" {
    local variable value
    printf 'notice posted\n' > "${TEST_TMP}/notice-replies"
    # the side not the run's (another item's, or none), the loop not the run's, board discovery not done for this
    # repository, an IFS that is not the default, noclobber on, a board option holding a separator
    for variable in PN_SIDE_BY=1 PN_SIDE_BY= PN_NO_LOOP=1 PN_CACHED=acme/other PN_CACHED= PN_IFS=1 PN_NOCLOBBER=1 \
        PN_BAD_OPTION=1; do
        rm -f "${TEST_TMP}/loop-requests"
        value=""
        case "${variable}" in
            PN_SIDE_BY=1) value=1 ;;
            PN_NO_LOOP=1) value=0 ;;
        esac
        export "${variable?}"

        run _pr_notice_in_the_loop on

        echo "${variable}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = $'bash notify PullRequest 5\nrc=1 notice=1 side-by-run=['"${value}"']' ]
        run grep -qs '^blocked-notice' "${TEST_TMP}/loop-requests"
        [ "${status}" -ne 0 ]
        [ ! -e "${TEST_TMP}/notice-requests" ]
        unset "${variable%%=*}"
    done
}

# Main's side through pr_blocked_side_for_item: the notice asked of the run only after the run's blocked or
# blocked-unmarked answer, bash's own side posting bash's own notice
@test "pr_blocked_side_for_item asks the run for the notice after the run's blocked or blocked-unmarked side, and bash posts it after bash's side" {
    local reply expected
    export PS_NOTICE=1
    while IFS='|' read -r reply expected; do
        rm -f "${TEST_TMP}/loop-requests" "${TEST_TMP}/notice-requests"
        printf '%s\n' "${reply}" > "${TEST_TMP}/side-replies"
        printf 'notice posted\n' > "${TEST_TMP}/notice-replies"

        run _pr_side_in_the_loop on

        echo "${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = "${expected//\\n/$'\n'}" ]
    done << 'CASES'
side auto-unblocked|rc=4 side=1 by-run=[]
side blocked|rc=1 side=1 by-run=[]
side blocked-unmarked|bash forgive PullRequest 5 acme/r1\nrc=1 side=1 by-run=[]
CASES
    [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nblocked-side 0\nblocked-notice 0' ]
    # a notice the run gives no usable answer for skips the pull request
    printf 'side blocked\n' > "${TEST_TMP}/side-replies"
    printf 'junk\n' > "${TEST_TMP}/notice-replies"
    export PN_SECS=1
    run _pr_side_in_the_loop on
    [[ "${output}" == *"gave no usable answer for the Discord blocked notice of PR #5"*$'\nrc=2 side=1 by-run=[]' ]]
    # bash's own side: bash's own notice, the run not asked
    rm -f "${TEST_TMP}/loop-requests"
    run _pr_side_in_the_loop off
    [ "${output}" = "${_PS_BASH_BLOCKED}"$'\nbash notify PullRequest 5\nrc=1 side=0 by-run=[0]' ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = "next 0" ]
}

@test "run_pr_blocked_side records the item whose Blocked side the tool's run answered blocked or blocked-unmarked, and nothing for any other answer" {
    local reply expected
    export PS_SHOW_SIDE_BY=1 PS_SECS=1
    while IFS='|' read -r reply expected; do
        printf '%s\n' "${reply}" > "${TEST_TMP}/side-replies"

        run _pr_side_in_the_loop on

        echo "${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output##*$'\n'}" = "side-by=[${expected}]" ]
    done << 'CASES'
side blocked|0
side blocked-unmarked|0
side auto-unblocked|
side refused|
none|
CASES
    # bash's own side: nothing
    run _pr_side_in_the_loop off
    [ "${output##*$'\n'}" = "side-by=[]" ]
}

@test "the pull request read, the Blocked step and the Blocked side each clear the record of the run's side" {
    local step
    for step in run_pr_read run_pr_blocked run_pr_blocked_side; do
        _PR_SIDE_BY_RUN=0 ONESHOT_RUN_LOOP=0
        "${step}" 0 5 acme/r1 || true
        [ -z "${_PR_SIDE_BY_RUN}" ]
    done
}

@test "take_run_start_up_mark hands the Discord blocked notice over only with the Blocked side and run exec listing --pr-blocked-notice" {
    ONESHOT_RUN_REEXEC=1 ORCHESTRATOR_CMD_CHECKED=1 ORCHESTRATOR_CMD_CAPABILITIES="${NOTICE_EXEC_CAPABILITIES}"
    _ONESHOT_RUN_CGROUP_PARENT_GIVEN=1 _ONESHOT_RUN_CGROUP_PARENT=""
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/locks"
    exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock"
    _ONESHOT_RUN_LOCKED=1 _ONESHOT_RUN_GH_ME_GIVEN=1 _ONESHOT_RUN_GH_ME=tool-login
    _ONESHOT_RUN_WORK_QUEUE_GIVEN=1 _ONESHOT_RUN_WORK_QUEUE=(ok 0 '[]' 0)

    _ONESHOT_RUN_LOOP_READ=12 _ONESHOT_RUN_LOOP_WRITE=13 ONESHOT_RUN_PR_BLOCKED_NOTICE=x
    take_run_start_up_mark acme 2> "${TEST_TMP}/said"
    [ ! -s "${TEST_TMP}/said" ]
    [ "${ONESHOT_RUN_PR_BLOCKED_SIDE}" = 1 ]
    [ "${ONESHOT_RUN_PR_BLOCKED_NOTICE}" = 1 ]

    # slice 121's tool (or one listing it for check alone, or without --pr-blocked-side): not a word, no notice
    local caps
    for caps in "${SIDE_EXEC_CAPABILITIES}" "${SIDE_EXEC_CAPABILITIES}run check --pr-blocked-notice"$'\n' \
        "${BLOCKED_EXEC_CAPABILITIES}run exec --pr-blocked-notice"$'\n'; do
        ORCHESTRATOR_CMD_CAPABILITIES="${caps}" ONESHOT_RUN_PR_BLOCKED_NOTICE=x
        take_run_start_up_mark acme 2> "${TEST_TMP}/said"
        [ ! -s "${TEST_TMP}/said" ]
        [ "${ONESHOT_RUN_PR_BLOCKED}" = 1 ]
        [ "${ONESHOT_RUN_PR_BLOCKED_NOTICE}" = 0 ]
    done
    [ "${ONESHOT_RUN_PR_BLOCKED_SIDE}" = 0 ]

    # not the re-run: no notice either
    ORCHESTRATOR_CMD_CAPABILITIES="${NOTICE_EXEC_CAPABILITIES}" ONESHOT_RUN_REEXEC=0 ONESHOT_RUN_PR_BLOCKED_NOTICE=x
    take_run_start_up_mark acme 2> /dev/null
    [ "${ONESHOT_RUN_PR_BLOCKED_NOTICE}" = 0 ]
}

@test "a tool that lists run with --pr-blocked-side but not --pr-blocked-notice (slice 121's) is never asked, and the tick runs in bash" {
    local lacks
    for lacks in "run check --pr-blocked-notice" "run exec --pr-blocked-notice" $'run check --pr-blocked-notice\nrun exec --pr-blocked-notice'; do
        printf '%s\n' "${lacks}" > "${TEST_TMP}/lacks"
        _checked

        run --separate-stderr exec_oneshot_through_tool acme --owner acme

        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: the installed tool does not list run with --pr-blocked-notice" ]
        [ -z "$(_run_calls)" ]
    done
}

@test "pr_blocked_side_for_item posts the notice through pr_blocked_notice_for_item after each Blocked answer, and that posts bash's own" {
    local body
    body=$(declare -f pr_blocked_side_for_item)
    [ "$(grep -c 'pr_blocked_notice_for_item "\$1" "\$2" "\$3"' <<< "${body}")" -eq 3 ]
    body=$(declare -f pr_blocked_notice_for_item)
    [ "$(grep -c 'notify_discord_blocked_item "PullRequest" "\$2"' <<< "${body}")" -eq 1 ]
}

# --- the stand-off check (slice 123 of ~132) --------------------------------------------------------------------------

# Runs pr_standoff_for_item for pull request 5 of acme/r1, item 0 of a one-item loop whose Blocked step the run
# answered unblocked (_PR_UNBLOCKED_BY_RUN 0, PO_UNBLOCKED_BY for another), the check handed over when $1 is "on", and
# bash's require_trusted_logins and pr_standoff_verdict standing in as one line each: prints what they printed, then
# the status, _PR_STANDOFF, main's trusted_logins and count_error, the switch and the record after it, twice with
# PO_TWICE
_pr_standoff_in_the_loop() {
    export PO_ON="$1"
    _in_the_loop 'ONESHOT_RUN_LOOP=1 ONESHOT_RUN_PR_STANDOFF=0; [ "${PO_ON}" != on ] || ONESHOT_RUN_PR_STANDOFF=1
        [ -z "${PO_NO_LOOP:-}" ] || ONESHOT_RUN_LOOP=0
        ORCHESTRATOR_CMD=/opt/the-tool REPO_FULL=acme/r1 OWNER=acme WHITELISTED_USERS="w1, w2" TRUSTED_APPS="x[bot]"
        _GH_ME="${PO_ME-bot}" GIT_USER_EMAIL=bot@example.com _TRUSTED_LOGINS_JSON="${PO_CACHED:-}"
        [ -z "${PO_ATTEMPTS:-}" ] || GH_COLLABORATORS_RETRY_ATTEMPTS="${PO_ATTEMPTS}"
        require_trusted_logins() { printf "bash trusted logins\n"; trusted_logins="[\"bash\"]"; }
        pr_standoff_verdict() { printf "bash verdict %s %s\n" "$1" "$2"; _PR_STANDOFF=none; }
        [ -z "${PO_SECS:-}" ] || _RUN_PR_STANDOFF_ANSWER_SECS="${PO_SECS}"
        run_loop_next_item 0 1 || printf "no item\n"
        [ -z "${PO_IFS:-}" ] || IFS=,
        [ -z "${PO_PIPEFAIL:-}" ] || set -o pipefail
        pr_json="{\"n\":5}" count_error=0
        for n in 1 ${PO_TWICE:+2}; do
            rc=0 trusted_logins="" _PR_STANDOFF=""
            _PR_UNBLOCKED_BY_RUN="${PO_UNBLOCKED_BY-0}"
            pr_standoff_for_item 0 5 acme/r1 || rc=$?
            printf "rc=%s standoff=%s logins=%s errors=%s switch=%s by-run=[%s]\n" "${rc}" "${_PR_STANDOFF}" \
                "${trusted_logins}" "${count_error}" "${ONESHOT_RUN_PR_STANDOFF}" "${_PR_UNBLOCKED_BY_RUN}"
        done' 1
}

_PO_BASH=$'bash trusted logins\nbash verdict {"n":5} ["bash"]'

@test "a stand-off check the tool's run answers gives main the verdict and the trusted logins, bash running nothing" {
    local verdict
    for verdict in human-driven assigned none authorship-unknown; do
        rm -f "${TEST_TMP}/loop-requests"
        printf 'standoff %s ["a","b"]\n' "${verdict}" > "${TEST_TMP}/standoff-replies"

        run _pr_standoff_in_the_loop on

        echo "${verdict}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = "rc=0 standoff=${verdict} logins=[\"a\",\"b\"] errors=0 switch=1 by-run=[]" ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nstandoff 0' ]
    done
    # bash's own check
    rm -f "${TEST_TMP}/loop-requests"
    run _pr_standoff_in_the_loop off
    [ "${output}" = "${_PO_BASH}"$'\nrc=0 standoff=none logins=["bash"] errors=0 switch=0 by-run=[0]' ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = "next 0" ]
}

# The run printed require_trusted_logins' warning: main counts the error, as require_trusted_logins does, and moves on
@test "trusted logins the tool's run could not read count an error and give main the status require_trusted_logins gives" {
    printf 'standoff no-trusted-logins\n' > "${TEST_TMP}/standoff-replies"

    run _pr_standoff_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "${output}" = "rc=1 standoff= logins= errors=1 switch=1 by-run=[]" ]
}

# Nothing that changed anything has run: bash runs the check itself, for this pull request and every later one
@test "a stand-off check the tool's run refuses warns once and is bash's, and so is every later one" {
    export PO_TWICE=1
    printf 'standoff refused\n' > "${TEST_TMP}/standoff-replies"

    run _pr_standoff_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "${output}" = $'\n'"! The tool's run (ORCHESTRATOR_DOTNET_RUN): /opt/the-tool refused the stand-off check of PR #5; taking it and every later one in bash"$'\n'"${_PO_BASH}"$'\nrc=0 standoff=none logins=["bash"] errors=0 switch=0 by-run=[]\n'"${_PO_BASH}"$'\nrc=0 standoff=none logins=["bash"] errors=0 switch=0 by-run=[0]' ]
    [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nstandoff 0' ]
}

# Not taken: the pull request is skipped this tick as one whose authorship cannot be told, never checked again in bash
@test "a stand-off check answered in a way bash could not give, or not in time, warns once, skips the pull request and leaves every later one to bash" {
    local warning="! The tool's run (ORCHESTRATOR_DOTNET_RUN): /opt/the-tool gave no usable answer for the stand-off check of PR #5; skipping it this tick and taking the check in bash for later pull requests"
    local reply
    export PO_TWICE=1 PO_SECS=1
    while IFS= read -r reply; do
        rm -f "${TEST_TMP}/loop-requests"
        printf '%s\n' "${reply}" > "${TEST_TMP}/standoff-replies"

        run _pr_standoff_in_the_loop on

        echo "${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = $'\n'"${warning}"$'\nrc=0 standoff=authorship-unknown logins= errors=0 switch=0 by-run=[]\n'"${_PO_BASH}"$'\nrc=0 standoff=none logins=["bash"] errors=0 switch=0 by-run=[0]' ]
        [ "$(cat "${TEST_TMP}/loop-requests")" = $'next 0\nstandoff 0' ]
    done << 'CASES'
standoff none
standoff refused ["a"]
standoff no-trusted-logins ["a"]
standoff Assigned ["a"]
standoff blocked ["a"]
standoff unknown ["a"]
raw standoff\0none\0["a"]
raw standoff\0none\0
raw standoff\0no\0ne\0["a"]\0
raw standoff\0
raw blocked\0none\0["a"]\0
raw Standoff\0none\0["a"]\0
raw junk\0
raw end\0
raw item\00\0
none
close
CASES
}

@test "the stand-off check asks the tool's run with main's values and the environment a command of this shell gets" {
    printf 'standoff none ["a"]\n' > "${TEST_TMP}/standoff-replies"
    # exported names of run_pr_standoff's own locals: what cat read was read before them
    export secs=outer logins=outer

    run _pr_standoff_in_the_loop on

    [ "${status}" -eq 0 ]
    [ "${output}" = 'rc=0 standoff=none logins=["a"] errors=0 switch=1 by-run=[]' ]
    [ "$(cat "${TEST_TMP}/standoff-requests")" = "5|acme/r1|acme/r1|acme|/opt/the-tool|${ORCHESTRATOR_CFWF_MCP_URL}|w1, w2|x[bot]|${PR_CREATOR_LOGIN}|${GH_COLLABORATORS_RETRY_ATTEMPTS}|${GH_COLLABORATORS_RETRY_DELAY_SECS}|bot|bot@example.com|set|${PATH}|set|${HOME}|$(tr -cd '\0' < "${TEST_TMP}/standoff-environ" | wc -c)" ]
    tr '\0' '\n' < "${TEST_TMP}/standoff-environ" | grep -qx "HOME=${HOME}"
    tr '\0' '\n' < "${TEST_TMP}/standoff-environ" | grep -qx "secs=outer"
    tr '\0' '\n' < "${TEST_TMP}/standoff-environ" | grep -qx "logins=outer"
    [[ "$(tr '\0' '\n' < "${TEST_TMP}/standoff-environ" | tail -n 1)" == _=*/cat ]]
}

@test "the stand-off check is bash's own, with one warning, when this shell's environment cannot be read" {
    printf 'standoff none ["a"]\n' > "${TEST_TMP}/standoff-replies"
    # shellcheck disable=SC2329 # replaces cat for run_pr_standoff's environment read
    cat() {
        [ "${1-}" != /proc/self/environ ] || return 1
        command cat "$@"
    }
    export -f cat

    run _pr_standoff_in_the_loop on

    unset -f cat
    echo "${output}"
    [ "${status}" -eq 0 ]
    [ "$(grep -c "this shell's environment could not be read for the stand-off check of PR #5; taking it and every later one in bash" <<< "${output}")" -eq 1 ]
    [ "$(grep -v "environment could not be read" <<< "${output}")" = $'\n'"${_PO_BASH}"$'\nrc=0 standoff=none logins=["bash"] errors=0 switch=0 by-run=[]' ]
    [ ! -e "${TEST_TMP}/standoff-requests" ]
}

@test "the stand-off check is bash's own, without a word, when it is not asked of the run" {
    local variable value
    printf 'standoff none ["a"]\n' > "${TEST_TMP}/standoff-replies"
    # the Blocked step not the run's unblocked answer (another item's, or none), the loop not the run's, no login
    # resolved (resolve_gh_me would retry), trusted logins cached, retries that are not plain numbers, an IFS that is
    # not the default, pipefail on
    for variable in PO_UNBLOCKED_BY=1 PO_UNBLOCKED_BY= PO_NO_LOOP=1 PO_ME= PO_CACHED='["c"]' PO_ATTEMPTS=x \
        PO_ATTEMPTS=01 PO_IFS=1 PO_PIPEFAIL=1; do
        rm -f "${TEST_TMP}/loop-requests"
        value=""
        case "${variable}" in
            PO_UNBLOCKED_BY=1) value=1 ;;
            PO_NO_LOOP=1) value=0 ;;
        esac
        export "${variable?}"

        run _pr_standoff_in_the_loop on

        echo "${variable}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output}" = "${_PO_BASH}"$'\nrc=0 standoff=none logins=["bash"] errors=0 switch=1 by-run=['"${value}"']' ]
        run grep -qs '^standoff' "${TEST_TMP}/loop-requests"
        [ "${status}" -ne 0 ]
        [ ! -e "${TEST_TMP}/standoff-requests" ]
        unset "${variable%%=*}"
    done
}

@test "run_pr_blocked records the item whose Blocked step the tool's run answered unblocked, and nothing for any other answer" {
    local reply expected
    export PB_SHOW_UNBLOCKED_BY=1 PB_SECS=1
    while IFS='|' read -r reply expected; do
        printf '%s\n' "${reply}" > "${TEST_TMP}/blocked-replies"

        run _pr_blocked_in_the_loop on

        echo "${reply}: ${output}"
        [ "${status}" -eq 0 ]
        [ "${output##*$'\n'}" = "unblocked-by=[${expected}]" ]
    done << 'CASES'
verdict unblocked|0
verdict still-blocked|
verdict unknown|
verdict refused|
none|
CASES
    run _pr_blocked_in_the_loop off
    [ "${output##*$'\n'}" = "unblocked-by=[]" ]
}

@test "the pull request read and the Blocked step each clear the record of the run's unblocked answer" {
    local step
    for step in run_pr_read run_pr_blocked; do
        _PR_UNBLOCKED_BY_RUN=0 ONESHOT_RUN_LOOP=0
        "${step}" 0 5 acme/r1 || true
        [ -z "${_PR_UNBLOCKED_BY_RUN}" ]
    done
}

@test "take_run_start_up_mark hands the stand-off check over only with the Blocked step and run exec listing --pr-standoff" {
    ONESHOT_RUN_REEXEC=1 ORCHESTRATOR_CMD_CHECKED=1 ORCHESTRATOR_CMD_CAPABILITIES="${STANDOFF_EXEC_CAPABILITIES}"
    _ONESHOT_RUN_CGROUP_PARENT_GIVEN=1 _ONESHOT_RUN_CGROUP_PARENT=""
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/locks"
    exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock"
    _ONESHOT_RUN_LOCKED=1 _ONESHOT_RUN_GH_ME_GIVEN=1 _ONESHOT_RUN_GH_ME=tool-login
    _ONESHOT_RUN_WORK_QUEUE_GIVEN=1 _ONESHOT_RUN_WORK_QUEUE=(ok 0 '[]' 0)

    _ONESHOT_RUN_LOOP_READ=12 _ONESHOT_RUN_LOOP_WRITE=13 ONESHOT_RUN_PR_STANDOFF=x
    take_run_start_up_mark acme 2> "${TEST_TMP}/said"
    [ ! -s "${TEST_TMP}/said" ]
    [ "${ONESHOT_RUN_PR_BLOCKED_NOTICE}" = 1 ]
    [ "${ONESHOT_RUN_PR_STANDOFF}" = 1 ]

    # with the Blocked step alone it is still taken: it needs only the step's unblocked answer
    ORCHESTRATOR_CMD_CAPABILITIES="${BLOCKED_EXEC_CAPABILITIES}run exec --pr-standoff"$'\n' ONESHOT_RUN_PR_STANDOFF=x
    take_run_start_up_mark acme 2> "${TEST_TMP}/said"
    [ ! -s "${TEST_TMP}/said" ]
    [ "${ONESHOT_RUN_PR_BLOCKED_SIDE}" = 0 ]
    [ "${ONESHOT_RUN_PR_STANDOFF}" = 1 ]

    # slice 122's tool (or one listing it for check alone, or without --pr-blocked): not a word, no check
    local caps
    for caps in "${NOTICE_EXEC_CAPABILITIES}" "${NOTICE_EXEC_CAPABILITIES}run check --pr-standoff"$'\n' \
        "${PR_EXEC_CAPABILITIES}run exec --pr-standoff"$'\n'; do
        ORCHESTRATOR_CMD_CAPABILITIES="${caps}" ONESHOT_RUN_PR_STANDOFF=x
        take_run_start_up_mark acme 2> "${TEST_TMP}/said"
        [ ! -s "${TEST_TMP}/said" ]
        [ "${ONESHOT_RUN_PR_READ}" = 1 ]
        [ "${ONESHOT_RUN_PR_STANDOFF}" = 0 ]
    done
    [ "${ONESHOT_RUN_PR_BLOCKED}" = 0 ]

    # not the re-run: no check either
    ORCHESTRATOR_CMD_CAPABILITIES="${STANDOFF_EXEC_CAPABILITIES}" ONESHOT_RUN_REEXEC=0 ONESHOT_RUN_PR_STANDOFF=x
    take_run_start_up_mark acme 2> /dev/null
    [ "${ONESHOT_RUN_PR_STANDOFF}" = 0 ]
}

@test "a tool that lists run with --pr-blocked-notice but not --pr-standoff (slice 122's) is never asked, and the tick runs in bash" {
    local lacks
    for lacks in "run check --pr-standoff" "run exec --pr-standoff" $'run check --pr-standoff\nrun exec --pr-standoff'; do
        printf '%s\n' "${lacks}" > "${TEST_TMP}/lacks"
        _checked

        run --separate-stderr exec_oneshot_through_tool acme --owner acme

        [ "${status}" -eq 0 ]
        [ -z "${output}" ]
        [ "${stderr}" = "! The tool's run (ORCHESTRATOR_DOTNET_RUN): running the tick in bash: the installed tool does not list run with --pr-standoff" ]
        [ -z "$(_run_calls)" ]
    done
}

@test "main takes an un-blocked pull-request item's stand-off check through pr_standoff_for_item, which runs bash's own when the run does not" {
    local body
    body=$(declare -f main)
    grep -q '^ *if ! pr_standoff_for_item "\$((item_index - 1))" "\${item_id}" "\${item_repo}"; then$' <<< "${body}"
    [ "$(grep -c 'pr_standoff_for_item ' <<< "${body}")" -eq 1 ]
    [ "$(grep -c 'pr_standoff_verdict "\${pr_json}"' <<< "${body}")" -eq 0 ]
    [ "$(grep -c 'case "\${_PR_STANDOFF}" in' <<< "${body}")" -eq 1 ]
    body=$(declare -f pr_standoff_for_item)
    [ "$(grep -c 'require_trusted_logins || return 1' <<< "${body}")" -eq 1 ]
    [ "$(grep -c 'pr_standoff_verdict "\${pr_json}" "\${trusted_logins}"' <<< "${body}")" -eq 1 ]
}
