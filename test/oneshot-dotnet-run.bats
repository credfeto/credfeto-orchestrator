#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stand-in binary bodies are expanded when they run, not here

# The tick through the tool's run (slice 109 of ~117 of #252, lib/pinned-exec): with ORCHESTRATOR_DOTNET_RUN=1,
# exec_oneshot_through_tool hands the tick to the self-installed tool's `run exec --start-up`, which runs the start-up
# checks (slice 110 of ~119: the required tools, the .env read, the version line; slice 111: the stale-checkout check
# and its Discord notice; slice 112 of ~120: validate_config, the signing key check, preload_ssh_keys; slice 113:
# the cgroup leaf and the disk-space guard, handing back the cgroup parent; slice 114 of ~122: the run lock on
# descriptor 9 and the daily digest, handing back ORCHESTRATOR_RUN_LOCKED=1) and then the same oneshot again,
# and the re-run (take_run_exec_mark, take_run_start_up_mark) skips what the first pass and the tool did. Every way it
# cannot hand over runs the tick in bash as with the switch off. The stand-in tool here logs each call to
# ${TEST_TMP}/calls, answers --capabilities with this checkout's list less ${TEST_TMP}/lacks, `run check` with
# ${TEST_TMP}/check-answer and the status in ${TEST_TMP}/check-status, and `run exec` by recording its arguments and
# environment mark (or, with ${TEST_TMP}/exec-back present, by asking itself the start-up checks' config commands,
# printing the version line, taking the run lock as main does (not with ${TEST_TMP}/not-locked, nor with
# ${TEST_TMP}/left-to-bash, which hands back ORCHESTRATOR_RUN_LOCKED=0; the digest it leaves out: nothing is due) and running the oneshot it names with an empty ORCHESTRATOR_RUN_CGROUP_PARENT and
# ORCHESTRATOR_RUN_LOCKED=1 (neither with ${TEST_TMP}/no-cgroup-parent), as the real tool does when every check
# passes outside a system service). `state digest-due` answers nothing due.
# `config required-tools` answers nothing (all found), `config env` with ${TEST_TMP}/env-answer (nothing without it:
# no .env; each call's environment marks are logged to ${TEST_TMP}/env-env), `git commits-behind` with
# ${TEST_TMP}/behind (no answer without it), `config validate` nothing (valid) and `config disk-space` 20 GiB, enough.
# With ORCHESTRATOR_PARITY_CMD set, one test runs the real tool's run and config commands instead.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

CAPABILITIES_FILE="${BATS_TEST_DIRNAME}/../src/Credfeto.Orchestrator.Install/capabilities.txt"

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
        printf 'printf "%%s\\n" "$*" >> "${t}/calls"\n'
        printf 'case "$1 ${2:-}" in\n'
        printf '    "--capabilities ") grep -vxF -f "${t}/lacks" %q; exit 0 ;;\n' "${CAPABILITIES_FILE}"
        printf '    "run check")\n'
        printf '        [ ! -e "${t}/unrunnable-after-check" ] || chmod -x "$0"\n'
        printf '        cat "${t}/check-answer"; exit "$(cat "${t}/check-status")" ;;\n'
        printf '    "run exec")\n'
        printf '        printf "mark=%%s\\n" "${ORCHESTRATOR_RUN_EXEC-unset}" >> "${t}/exec-env"\n'
        printf '        shift 2; o=""; d=""; s=""; w=""\n'
        printf '        while [ "$1" != -- ]; do\n'
        printf '            case "$1" in --start-up) shift; continue ;; --oneshot) o="$2" ;; --oneshot-dir) d="$2" ;; --state-dir) s="$2" ;; --owner) w="$2" ;; esac\n'
        printf '            shift 2\n'
        printf '        done\n'
        printf '        shift\n'
        printf '        [ -e "${t}/exec-back" ] || { printf "exec %%s\\n" "${o}"; exit 0; }\n'
        printf '        "$0" config required-tools; "$0" config env\n'
        printf '        printf "\\n→ oneshot version: %%s\\n" "$(git -C "${d}" rev-parse --short HEAD 2> /dev/null || printf unknown)"\n'
        printf '        "$0" config validate --from-run; "$0" config disk-space --from-run > /dev/null\n'
        printf '        [ ! -e "${t}/no-cgroup-parent" ] || exec "${o}" "$@"\n'
        cat << 'STAND_IN'
        if [ -e "${t}/left-to-bash" ]; then
            export ORCHESTRATOR_RUN_LOCKED=0
        elif [ ! -e "${t}/not-locked" ]; then
            mkdir -p "${s}/locks" || { printf '\n✗ Failed to create lock directory at %s\n' "${s}/locks" >&2; exit 1; }
            exec 9> "${s}/locks/${w:-_global}.lock"
            flock --exclusive --nonblock 9 || { printf "\n→ Another oneshot instance is already running for '%s' — exiting cleanly\n" "${w:-global}"; exit 0; }
            export ORCHESTRATOR_RUN_LOCKED=1
        fi
STAND_IN
        printf '        ORCHESTRATOR_RUN_CGROUP_PARENT="" exec "${o}" "$@" ;;\n'
        printf '    "config required-tools") exit 0 ;;\n'
        printf '    "config env")\n'
        printf '        printf "mark=%%s cgroup=%%s locked=%%s\\n" "${ORCHESTRATOR_RUN_EXEC-unset}" "${ORCHESTRATOR_RUN_CGROUP_PARENT-unset}" "${ORCHESTRATOR_RUN_LOCKED-unset}" >> "${t}/env-env"\n'
        printf '        cat "${t}/env-answer" 2> /dev/null; exit 0 ;;\n'
        printf '    "git commits-behind") [ -e "${t}/behind" ] || exit 9; cat "${t}/behind"; exit 0 ;;\n'
        printf '    "config validate") exit 0 ;;\n'
        printf '    "config disk-space") printf "20971520\\n"; exit 0 ;;\n'
        printf '    "state digest-due") exit 0 ;;\n'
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

@test "the switch is off by default, for the test bed too" {
    run env -u ORCHESTRATOR_DOTNET_RUN -u ORCHESTRATOR_DOTNET_TESTBED_OWNERS bash -c 'source "'"${REPO_ROOT}"'/oneshot"
        apply_dotnet_test_bed_defaults funfair-tech > /dev/null 2>&1
        printf "%s" "${ORCHESTRATOR_DOTNET_RUN}"'

    [ "${status}" -eq 0 ]
    [ "${output}" = 0 ]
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
    [ "${BASH_REMATCH[3]}" = "--start-up --command ${ORCHESTRATOR_CMD} --env-file ${XDG_CONFIG_HOME}/orchestrator/.env --oneshot-dir ${ONESHOT_DIR} --checkout-dir ${ORCHESTRATOR_CHECKOUT_DIR} --user $(id -un) --state-dir ${ORCHESTRATOR_STATE_DIR} --config-dir ${XDG_CONFIG_HOME} --work ${WORK} --retention-days 30 --owner acme --path ${PATH} --home ${HOME}" ]
    [ "$(cat "${TEST_TMP}/exec-env")" = "mark=$$" ]
}

@test "the signal sets and open-files limit passed are what a command this shell runs is given" {
    _checked

    run --separate-stderr bash -c 'trap "" PIPE USR1; ulimit -Sn 777; source "'"${REPO_ROOT}"'/oneshot"
        ORCHESTRATOR_CMD="'"${ORCHESTRATOR_CMD}"'"; ORCHESTRATOR_CMD_CHECKED=1
        ORCHESTRATOR_CMD_CAPABILITIES=$'"'"'\nrun check\nrun check --config-dir\nrun check --retention-days\nrun check --start-up\nrun check --state-dir\nrun check --work\nrun exec\nrun exec --config-dir\nrun exec --retention-days\nrun exec --start-up\nrun exec --state-dir\nrun exec --work\n'"'"'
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

@test "the retention period is SESSION_DENIALS_RETENTION_DAYS, which the daily digest prunes by" {
    _checked
    SESSION_DENIALS_RETENTION_DAYS=7
    run exec_oneshot_through_tool ""
    [[ "$(_run_calls | sed -n 1p)" == *" --work ${WORK} --retention-days 7 --path "* ]]
}

@test "WORK is passed as the disk-space guard reads it, even when empty" {
    local line
    _checked
    WORK="${TEST_TMP}/the work"
    run exec_oneshot_through_tool ""
    line=$(_run_calls | sed -n 1p)
    [[ "${line}" == *" --config-dir ${XDG_CONFIG_HOME} --work ${TEST_TMP}/the work --retention-days 30 --path "* ]]

    _checked
    WORK=""
    run exec_oneshot_through_tool ""
    line=$(_run_calls | sed -n 1p)
    [[ "${line}" == *" --config-dir ${XDG_CONFIG_HOME} --work  --retention-days 30 --path "* ]]
}

@test "the config directory is validate_config's: XDG_CONFIG_HOME, else HOME's .config" {
    local line
    _checked
    XDG_CONFIG_HOME="${TEST_TMP}/the config"
    run exec_oneshot_through_tool ""
    line=$(_run_calls | sed -n 1p)
    [[ "${line}" == *" --state-dir ${ORCHESTRATOR_STATE_DIR} --config-dir ${TEST_TMP}/the config --work ${WORK} --retention-days 30 --path "* ]]

    _checked
    unset XDG_CONFIG_HOME
    run exec_oneshot_through_tool ""
    line=$(_run_calls | sed -n 1p)
    [[ "${line}" == *" --state-dir ${ORCHESTRATOR_STATE_DIR} --config-dir ${HOME}/.config --work ${WORK} --retention-days 30 --path "* ]]
}

@test "the state directory is always passed, the owner only when main has one, and neither after --" {
    local line
    _checked
    ORCHESTRATOR_STATE_DIR="${TEST_TMP}/the state"

    run exec_oneshot_through_tool "" --x
    line=$(_run_calls | sed -n 1p)
    [[ "${line}" == *" --user $(id -un) --state-dir ${ORCHESTRATOR_STATE_DIR} --config-dir ${XDG_CONFIG_HOME} --work ${WORK} --retention-days 30 --path "* ]]
    [[ "${line}" != *" --owner "* ]]
    [[ "${line}" == *" -- --x" ]]

    _checked
    run exec_oneshot_through_tool "a.b-c" --owner a.b-c
    line=$(_run_calls | sed -n 1p)
    [[ "${line}" == *" --state-dir ${ORCHESTRATOR_STATE_DIR} --config-dir ${XDG_CONFIG_HOME} --work ${WORK} --retention-days 30 --owner a.b-c --path "*" -- --owner a.b-c" ]]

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
    [[ "${line}" == *" --user $(id -un) --state-dir ${ORCHESTRATOR_STATE_DIR} --config-dir ${XDG_CONFIG_HOME} --work ${WORK} --retention-days 30 --path ${PATH} --home ${HOME} --ssh-auth-sock ${SSH_AUTH_SOCK} --" ]]

    _checked
    SSH_AUTH_SOCK=""
    run bash -c 'unset HOME; source "'"${REPO_ROOT}"'/oneshot"
        ORCHESTRATOR_CMD="'"${ORCHESTRATOR_CMD}"'"; ORCHESTRATOR_CMD_CHECKED=1
        ORCHESTRATOR_CMD_CAPABILITIES=$'"'"'\nrun check\nrun check --config-dir\nrun check --retention-days\nrun check --start-up\nrun check --state-dir\nrun check --work\nrun exec\nrun exec --config-dir\nrun exec --retention-days\nrun exec --start-up\nrun exec --state-dir\nrun exec --work\n'"'"'
        ORCHESTRATOR_DOTNET_RUN=1 XDG_CONFIG_HOME=/x
        exec_oneshot_through_tool ""'
    line=$(_run_calls | sed -n 1p)
    [[ "${line}" == *" --env-file /x/orchestrator/.env "* ]]
    [[ "${line}" == *" --path ${PATH} --" ]]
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
        ORCHESTRATOR_CMD_CAPABILITIES=$'"'"'\nrun check\nrun check --config-dir\nrun check --retention-days\nrun check --start-up\nrun check --state-dir\nrun check --work\nrun exec\nrun exec --config-dir\nrun exec --retention-days\nrun exec --start-up\nrun exec --state-dir\nrun exec --work\n'"'"'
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

@test "take_run_exec_mark marks a re-run only for this process's PID, and always removes the mark" {
    local mark expected
    for mark in "$$" "1" "" "$$ " "x$$" unset; do
        if [ "${mark}" = unset ]; then
            unset ORCHESTRATOR_RUN_EXEC
        else
            export ORCHESTRATOR_RUN_EXEC="${mark}"
        fi
        expected=0
        [ "${mark}" != "$$" ] || expected=1

        take_run_exec_mark

        [ "${ONESHOT_RUN_REEXEC}" = "${expected}" ]
        [ -z "${ORCHESTRATOR_RUN_EXEC+set}" ]
        [ "$(env | grep -c '^ORCHESTRATOR_RUN_EXEC=')" = 0 ]
    done
}

@test "take_run_exec_mark takes the tool's cgroup parent only in a re-run, and removes it only there" {
    local mark parent
    for mark in "$$" "1" unset; do
        for parent in "/system.slice/o.service" "" $'/a\nb' unset; do
            if [ "${mark}" = unset ]; then unset ORCHESTRATOR_RUN_EXEC; else export ORCHESTRATOR_RUN_EXEC="${mark}"; fi
            if [ "${parent}" = unset ]; then
                unset ORCHESTRATOR_RUN_CGROUP_PARENT
            else
                export ORCHESTRATOR_RUN_CGROUP_PARENT="${parent}"
            fi
            _ONESHOT_RUN_CGROUP_PARENT=stale _ONESHOT_RUN_CGROUP_PARENT_GIVEN=stale

            take_run_exec_mark

            if [ "${mark}" = "$$" ]; then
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
    for mark in "$$" "1" unset; do
        for locked in 1 "" 0 " 1" "1 " 2 unset; do
            if [ "${mark}" = unset ]; then unset ORCHESTRATOR_RUN_EXEC; else export ORCHESTRATOR_RUN_EXEC="${mark}"; fi
            if [ "${locked}" = unset ]; then unset ORCHESTRATOR_RUN_LOCKED; else export ORCHESTRATOR_RUN_LOCKED="${locked}"; fi
            _ONESHOT_RUN_LOCKED=stale

            take_run_exec_mark

            if [ "${mark}" = "$$" ]; then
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
    ORCHESTRATOR_CMD_CAPABILITIES=$'\nrun exec --start-up\nrun exec --state-dir\nrun exec --config-dir\nrun exec --work\nrun exec --retention-days\n'
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/locks"
    exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/_global.lock"
    _ONESHOT_RUN_LOCKED=1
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
    ORCHESTRATOR_CMD_CAPABILITIES=$'\nrun exec --start-up\nrun exec --state-dir\nrun exec --config-dir\nrun exec --work\nrun exec --retention-days\n'
    _ONESHOT_RUN_CGROUP_PARENT_GIVEN=1 _ONESHOT_RUN_CGROUP_PARENT=""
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
    ORCHESTRATOR_CMD_CAPABILITIES=$'\nrun exec --start-up\nrun exec --state-dir\nrun exec --config-dir\nrun exec --work\nrun exec --retention-days\n'
    _ONESHOT_RUN_CGROUP_PARENT_GIVEN=0 _ONESHOT_RUN_CGROUP_PARENT=""
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/locks"
    exec 9> "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock"

    take_run_start_up_mark acme 2> "${TEST_TMP}/said"

    [ "${ONESHOT_RUN_LOCK_DONE}" = 0 ]
    [ "$(cat "${TEST_TMP}/said")" = $'\n'"! The tool's run (ORCHESTRATOR_DOTNET_RUN): ${ORCHESTRATOR_CMD} gave no cgroup parent; setting up the cgroup leaf and checking the disk space in bash" ]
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
    # mkdir's own line, whose wording is the host's mkdir's, comes before the run's
    [[ "${output}" == *$'\n'*"${ORCHESTRATOR_STATE_DIR}/locks"*$'\n'*"Failed to create lock directory at ${ORCHESTRATOR_STATE_DIR}/locks" ]]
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
# which the stand-in gives no answer, so the run dies there
_oneshot_to_the_health_gate() {
    mkdir -p "${ORCHESTRATOR_STATE_DIR}"
    [ -x "${STUB_BIN}/cut" ] || _pin_the_cgroup
    env -u ORCHESTRATOR_CMD -u ORCHESTRATOR_RUN_EXEC -u SSH_AUTH_SOCK -u ORCHESTRATOR_SELF_UPDATE_MANAGED \
        -u ORCHESTRATOR_RUN_CGROUP_PARENT -u ORCHESTRATOR_RUN_LOCKED ORCHESTRATOR_DOTNET_RUN="$1" \
        ORCHESTRATOR_CMD_VERSION=9.9.9-main "${REPO_ROOT}/oneshot" --owner acme 2>&1
}

@test "a whole run past the lock: the re-run neither takes the lock nor runs the daily digest the tool's run did" {
    touch "${TEST_TMP}/exec-back"

    run _oneshot_to_the_health_gate 0
    local off_status="${status}" off_output="${output}"
    [ "${off_status}" -eq 1 ]
    [[ "${off_output}" == *"Could not check GitHub's status: "*" discovery github-gate gave no answer" ]]
    [ "$(grep -c '^state digest-due --state-dir '"${ORCHESTRATOR_STATE_DIR}"' --owner acme ' "${TEST_TMP}/calls")" -eq 1 ]
    [ -d "${ORCHESTRATOR_STATE_DIR}/locks" ]
    rm -rf "${TEST_TMP}/calls" "${TEST_TMP}/env-env" "${ORCHESTRATOR_STATE_DIR:?}/locks"

    run _oneshot_to_the_health_gate 1

    [ "${status}" -eq "${off_status}" ]
    [ "${output}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd runs this tick's oneshot again"$'\n'"${off_output}" ]
    [ -e "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock" ]
    [ "$(grep -c '^state ' "${TEST_TMP}/calls")" -eq 0 ]
    [ "$(grep -c '^discovery github-gate ' "${TEST_TMP}/calls")" -eq 1 ]
    [ "$(grep -c '^config env$' "${TEST_TMP}/calls")" -eq 2 ]
    # the re-run's load_env_config: neither the mark, the cgroup parent nor the lock mark reaches what the re-run starts
    [ "$(tail -n 1 "${TEST_TMP}/env-env")" = "mark=unset cgroup=unset locked=unset" ]
}

@test "a whole run whose lock another run holds stops in the tool's run as in bash: the line, status 0, no digest" {
    touch "${TEST_TMP}/exec-back"
    # held only on descriptor 9, the run lock: the self-install's lock (8) is free
    make_stub flock '[ "$*" != "--exclusive --nonblock 9" ] || exit 1'

    run _oneshot_to_the_health_gate 0
    local off_output="${output}"
    [ "${status}" -eq 0 ]
    [[ "${off_output}" == *$'\n'"→ Another oneshot instance is already running for 'acme' — exiting cleanly" ]]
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
}

@test "a re-run the tool left the lock to takes it and runs the daily digest itself, saying nothing more" {
    touch "${TEST_TMP}/exec-back" "${TEST_TMP}/left-to-bash"

    run _oneshot_to_the_health_gate 0
    local off_status="${status}" off_output="${output}"
    rm -rf "${TEST_TMP}/calls" "${ORCHESTRATOR_STATE_DIR:?}/locks"

    run _oneshot_to_the_health_gate 1

    [ "${status}" -eq "${off_status}" ]
    [ "${output}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd runs this tick's oneshot again"$'\n'"${off_output}" ]
    [ "$(grep -c '^state digest-due ' "${TEST_TMP}/calls")" -eq 1 ]
    [ -e "${ORCHESTRATOR_STATE_DIR}/locks/acme.lock" ]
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

@test "a whole run through the real tool's run gives the switched-off run's output and status (ORCHESTRATOR_PARITY_CMD)" {
    [ -n "${ORCHESTRATOR_PARITY_CMD:-}" ] || skip "ORCHESTRATOR_PARITY_CMD is not set"
    local stand_in="${STUB_BIN}/tool-9.9.9-main/Credfeto.Orchestrator.Cmd"
    mv "${stand_in}" "${stand_in}.stand-in"
    printf '#!/usr/bin/env bash\ncase "$1" in run | config | state) printf "%%s\\n" "$*" >> %q/calls; exec %q "$@" ;; esac\nexec %q "$@"\n' \
        "${TEST_TMP}" "${ORCHESTRATOR_PARITY_CMD}" "${stand_in}.stand-in" > "${stand_in}"
    chmod +x "${stand_in}"
    # the real tool's required-tools check looks for gh on PATH: a host without one gets a stand-in that always fails
    command -v gh > /dev/null || { printf '#!/bin/sh\nexit 1\n' > "${STUB_BIN}/gh" && chmod +x "${STUB_BIN}/gh"; }
    # and its config checks read the files (and ask gpg for the signing key) the stand-in only pretends are there
    mkdir -p "${XDG_CONFIG_HOME}/orchestrator/tokens" "${XDG_CONFIG_HOME}/gh"
    printf 'GIT_USER_NAME=Bot\nGIT_USER_EMAIL=bot@example.com\nGIT_SIGNING_KEY=ABCDEF\n' > "${XDG_CONFIG_HOME}/orchestrator/.env"
    printf 'github.com:\n    user: bot\n' > "${XDG_CONFIG_HOME}/gh/hosts.yml"
    printf 'token\n' > "${XDG_CONFIG_HOME}/orchestrator/tokens/acme"
    chmod 600 "${XDG_CONFIG_HOME}/orchestrator/tokens/acme"
    printf '#!/bin/sh\nexit 0\n' > "${STUB_BIN}/gpg"
    chmod +x "${STUB_BIN}/gpg"

    run _oneshot_to_the_lock 0
    local off_status="${status}" off_output="${output}"
    [[ "${off_output}" == *"Failed to create lock directory at ${ORCHESTRATOR_STATE_DIR}/locks" ]]
    rm -f "${TEST_TMP}/calls" "${TEST_TMP}/env-env"

    run _oneshot_to_the_lock 1

    [ "${status}" -eq "${off_status}" ]
    [ "${status}" -ne 0 ]
    [ "${output}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd runs this tick's oneshot again"$'\n'"${off_output}" ]
    [ "$(grep -c '^run exec ' "${TEST_TMP}/calls")" -eq 1 ]

    # past the lock and the daily digest, to the health gate: the tool's run takes the lock and runs the digest (the
    # owner's directory goes too, so the marker the first digest moved does not make the second one a no-op)
    rm -rf "${TEST_TMP}/calls" "${ORCHESTRATOR_STATE_DIR:?}/locks" "${ORCHESTRATOR_STATE_DIR:?}/acme"
    run _oneshot_to_the_health_gate 0
    off_status="${status}" off_output="${output}"
    [ "$(grep -c '^state digest-due ' "${TEST_TMP}/calls")" -eq 1 ]
    [ -e "${ORCHESTRATOR_STATE_DIR}/acme/last-digest-sent" ]
    rm -rf "${TEST_TMP}/calls" "${ORCHESTRATOR_STATE_DIR:?}/locks" "${ORCHESTRATOR_STATE_DIR:?}/acme"

    run _oneshot_to_the_health_gate 1

    [ "${status}" -eq "${off_status}" ]
    [ "${output}" = $'\n'"→ The tool's run (ORCHESTRATOR_DOTNET_RUN): ${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd runs this tick's oneshot again"$'\n'"${off_output}" ]
    [ "$(grep -c '^state ' "${TEST_TMP}/calls")" -eq 0 ]
}
