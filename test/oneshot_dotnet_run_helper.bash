#!/usr/bin/env bash
# shellcheck shell=bash
# shellcheck disable=SC2329  # functions here are invoked by the test files that load this helper
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set here are read by the test files that load this helper and by the sourced oneshot
# shellcheck disable=SC2016  # stand-in binary bodies are expanded when they run, not here

# The stand-in tool, its capability lists, setup and teardown, and the loop's side of the tool's run (_loop_serve,
# _in_the_loop) for the tick through the tool's run (#252): shared by oneshot-dotnet-run.bats and
# oneshot-dotnet-run-pr.bats, which split when the file outgrew its size limit. See oneshot-dotnet-run.bats' header.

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
# and the one that has it take the rest of the direct pull-request path of one it answered none for (slice 124)
PR_REST_OPTIONS=(pr-rest)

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
RUN_CAPABILITIES="$(_run_capabilities "check exec" "${START_UP_OPTIONS[@]}" "${GITHUB_STEP_OPTIONS[@]}" "${QUEUE_OPTIONS[@]}" "${CHILD_OPTIONS[@]}" "${LOOP_OPTIONS[@]}" "${PR_OPTIONS[@]}" "${PR_BLOCKED_OPTIONS[@]}" "${PR_BLOCKED_SIDE_OPTIONS[@]}" "${PR_BLOCKED_NOTICE_OPTIONS[@]}" "${PR_STANDOFF_OPTIONS[@]}" "${PR_REST_OPTIONS[@]}" issue-path)"$'\n'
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
# and with --pr-rest (slice 124), which it reads with --pr-standoff
REST_EXEC_CAPABILITIES="${STANDOFF_EXEC_CAPABILITIES}run exec --pr-rest"$'\n'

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
# "standoff <v> [<logins>]", "raw <printf format>", "close" or "none"; refused without it. The rest of the pull-request
# path (slice 124 of ~128) likewise: its thirty-seven values and the count to $1/rest-requests, the entries to
# $1/rest-environ, answered with $1/rest-replies' lines in turn: "rest <verdict> <detail, - for none> <file under $1, -
# for no descriptor>" (the file held open, its descriptor the answer's), "raw <printf format>", "close" or "none";
# refused without it. An Issue's path (slice 125 of 128) likewise: its fifteen values (the count the last) to
# $1/issue-requests, answered with $1/issue-replies' lines in turn ("raw <printf format>", "close" or "none"); refused
# without it.
_loop_serve() {
    local t="$1" items="$2" to from child given=0 kind index reply status=0 asked=0 held="" value count n
    local verdict reason file prefix handed part="" kept="" blocked_asked=0 side_asked=0 notice_asked=0 me="${BASHPID}"
    local standoff_asked=0 logins rest_asked=0 rest_held="" detail issue_asked=0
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
        elif [ "${kind}" = rest ]; then
            values=()
            for ((n = 0; n < 37; n++)); do
                IFS= read -r -d '' -u "${from}" value
                values+=("${value}")
            done
            IFS= read -r -d '' -u "${from}" count
            (IFS='|' && printf '%s|%s\n' "${values[*]}" "${count}") >> "${t}/rest-requests"
            for ((n = 0; n < count; n++)); do
                IFS= read -r -d '' -u "${from}" value
                printf '%s\0' "${value}" >> "${t}/rest-environ"
            done
            rest_asked=$((rest_asked + 1))
            reply="raw rest\\0refused\\0\\0\\0"
            [ ! -e "${t}/rest-replies" ] || reply=$(sed -n "${rest_asked}p" "${t}/rest-replies")
            if [[ "${reply}" == "rest "* ]]; then
                read -r _ verdict detail file <<< "${reply}"
                [ "${detail}" != - ] || detail=""
                handed=""
                if [ "${file}" != - ]; then
                    [ -z "${rest_held}" ] || exec {rest_held}<&-
                    exec {rest_held}< "${t}/${file}"
                    handed="${rest_held}"
                fi
            fi
        elif [ "${kind}" = issue ]; then
            values=()
            for ((n = 0; n < 15; n++)); do
                IFS= read -r -d '' -u "${from}" value
                values+=("${value}")
            done
            (IFS='|' && printf '%s\n' "${values[*]}") >> "${t}/issue-requests"
            issue_asked=$((issue_asked + 1))
            reply="raw issue\\0refused\\0\\0\\060\\0\\0\\0"
            [ ! -e "${t}/issue-replies" ] || reply=$(sed -n "${issue_asked}p" "${t}/issue-replies")
        elif [ -e "${t}/loop-replies" ]; then
            reply=$(sed -n "$((given + 1))p" "${t}/loop-replies")
        elif [ "${given}" -lt "${items}" ]; then
            reply="item ${given}"
        else
            reply=end
        fi
        [ "${kind}" = pr ] || [ "${kind}" = blocked ] || [ "${kind}" = blocked-side ] || [ "${kind}" = blocked-notice ] \
            || [ "${kind}" = standoff ] || [ "${kind}" = rest ] || [ "${kind}" = issue ] || given=$((given + 1))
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
            "rest "*) printf 'rest\0%s\0%s\0%s\0' "${verdict}" "${detail}" "${handed}" >&"${to}" ;;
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
        printf '            case "$1" in --start-up | --child | --loop | --pr-read | --pr-blocked | --pr-blocked-side | --pr-blocked-notice | --pr-standoff | --pr-rest | --issue-path) shift; continue ;; --oneshot) o="$2" ;; --oneshot-dir) d="$2" ;; --state-dir) s="$2" ;; --owner) w="$2" ;; esac\n'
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

# Runs bash -c $1 as _loop_serve's child over $2 items (0 without it), this oneshot sourced first (an answer waited for
# LOOP_SECS seconds when set) and the mark taken as the re-run takes it (the parent, this test, is the tool's run):
# prints what the script prints, stderr merged
_in_the_loop() {
    _loop_serve "${TEST_TMP}" "${2:-0}" bash -c 'source "$1"; _RUN_LOOP_ANSWER_SECS="${LOOP_SECS:-30}"
        ORCHESTRATOR_RUN_EXEC="${PPID}"; take_run_exec_mark; eval "$2"' \
        bash "${REPO_ROOT}/oneshot" "$1" 2>&1
}
