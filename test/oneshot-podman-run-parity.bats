#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them

# Golden parity cases for the container run in the .NET rewrite (#252): run_container_with_timeout, the
# timeout --kill-after=<grace> <duration> podman run of the agent session (run_claude_fresh) and of the pre-commit
# pre-check (run_precommit_precheck).
# test/fixtures/podman-run-parity.json holds, for each case, the duration and the grace (AGENT_CONTAINER_KILL_AFTER),
# whether stdout and stderr go to one file, PODMAN_RUN_ARGS, the image and the command's arguments (printf %b text, so
# they can hold bytes that are not UTF-8; repeat appends one long argument), what the podman stand-in (stub) prints,
# does and returns, and what bash's run returned (status), left in the files (stdout, stderr), gave podman as arguments
# (argv_sha256) and as stdin (stdin). The real timeout runs; podman is the stand-in, so no container runs. dry_run is
# the line the tool logs for a case it answers when asked with --dry-run. This file checks the shell function against
# the fixture, and Credfeto.Orchestrator.Podman.Tests (src/) runs the tool's run-container with the same stand-in and
# checks it against the same file. A case marked "refuses" is one the tool must refuse, so bash runs it. A case marked
# timeout_dependent is compared with the recorded results only where timeout --version prints the version they were
# recorded with (a CI runner's timeout may be another build).
#
# To regenerate the recorded results after a change to the cases, run the last test with PODMAN_RUN_PARITY_REGENERATE
# set to the file to write; it keeps the fixture's cases and records what the shell function returns and leaves.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

PODMAN_RUN_FIXTURE="${BATS_TEST_DIRNAME}/fixtures/podman-run-parity.json"

# Prints field $2 (a jq path) of case $1
_podman_run_case() {
    jq -j --argjson i "$1" ".cases[\$i]$2" "${PODMAN_RUN_FIXTURE}"
}

# Writes the podman stand-in over the podman stub in STUB_BIN
_podman_run_parity_stub() {
    jq -j '.stub' "${PODMAN_RUN_FIXTURE}" > "${STUB_BIN}/podman"
    chmod +x "${STUB_BIN}/podman"
}

# Prints stdin as printf %b text: printable ASCII as itself (a backslash doubled), \n, \r and \t, and any other byte
# as \xHH, so a recorded output can hold bytes that are not UTF-8
_podman_run_parity_escape() {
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

# Reads the printf %b texts jq prints for path $2 of case $1 (one per element) into the array named $3
_podman_run_parity_array() {
    local -n into="$3"
    local text decoded
    into=()
    while IFS= read -r -d $'\x1f' text; do
        printf -v decoded '%b' "${text}"
        into+=("${decoded}")
    done < <(jq -j --argjson i "$1" ".cases[\$i]$2[] | \"\\(.)\\u001f\"" "${PODMAN_RUN_FIXTURE}")
}

# Runs case $2's run_container_with_timeout with the stand-in in directory $1 (emptied first), leaving the files in
# $1/out and $1/err ($1/out alone when the case shares one file), the function's own stderr in $3 and its status in
# $1/status
_podman_run_parity_call() {
    local dir="$1" index="$2" stderr_file="$3" duration image same err text times unit
    local -a run_args=() args=()
    rm -rf "${dir}"
    mkdir -p "${dir}/stand-in"
    _podman_run_case "${index}" '.podman.stdout' > "${dir}/stand-in/stdout"
    _podman_run_case "${index}" '.podman.stderr' > "${dir}/stand-in/stderr"
    _podman_run_case "${index}" '.podman.status' > "${dir}/stand-in/status"
    _podman_run_case "${index}" '.podman.behaviour' > "${dir}/stand-in/behaviour"
    _podman_run_parity_array "${index}" '.run_args' run_args
    _podman_run_parity_array "${index}" '.args' args
    if [ "$(_podman_run_case "${index}" '.repeat != null')" = true ]; then
        unit=$(_podman_run_case "${index}" '.repeat.text')
        times=$(_podman_run_case "${index}" '.repeat.times')
        printf -v text "%${times}s" ""
        args+=("${text// /${unit}}")
    fi
    printf -v image '%b' "$(_podman_run_case "${index}" '.image')"
    duration=$(_podman_run_case "${index}" '.duration')
    same=$(_podman_run_case "${index}" '.same_file')
    err="${dir}/err"
    if [ "${same}" = true ]; then
        err="${dir}/out"
    fi
    : > "${dir}/out"
    : > "${err}"
    (
        export PODMAN_RUN_PARITY_DIR="${dir}/stand-in"
        PODMAN_RUN_ARGS=("${run_args[@]}")
        AGENT_CONTAINER_KILL_AFTER=$(_podman_run_case "${index}" '.kill_after')
        set +e
        run_container_with_timeout "${duration}" "${dir}/out" "${err}" "${image}" "${args[@]+"${args[@]}"}"
        printf '%s' "$?" > "${dir}/status"
    ) 2> "${stderr_file}"
}

# Prints what case $2 left in directory $1 as one compact JSON object, the recorded results' shape
_podman_run_parity_results() {
    local dir="$1" index="$2" stderr="" sha="" stdin=""
    if [ "$(_podman_run_case "${index}" '.same_file')" != true ]; then
        stderr=$(_podman_run_parity_escape < "${dir}/err")
    fi
    if [ -f "${dir}/stand-in/argv" ]; then
        sha=$(sha256sum < "${dir}/stand-in/argv")
        sha=${sha%% *}
    fi
    if [ -f "${dir}/stand-in/stdin" ]; then
        stdin=$(cat "${dir}/stand-in/stdin")
    fi
    jq -n -c --argjson status "$(cat "${dir}/status")" \
        --arg stdout "$(_podman_run_parity_escape < "${dir}/out")" --arg stderr "${stderr}" \
        --arg argv_sha256 "${sha}" --arg stdin "${stdin}" \
        '{status: $status, stdout: $stdout, stderr: $stderr, argv_sha256: $argv_sha256, stdin: $stdin}'
}

# Runs every case, as the caller has set the switches, and prints one line for each that differs from the fixture. $2
# says what the tool is to do: "off" (switched off: the function prints nothing of its own but bash's report of a job
# that ended on a signal), "live" (the tool runs
# exactly the "answers" cases, printing nothing of its own; a "refuses" case warns and bash runs it) or "dry" (an
# "answers" case logs its dry_run line, a "refuses" case warns that the dry run failed; bash then runs both). The run's
# results must be those recorded in every mode.
_check_podman_run_parity_cases() {
    local root="$1" mode="$2" count index name tool results expected own same_version recorded_version
    local failures=0
    count=$(jq '.cases | length' "${PODMAN_RUN_FIXTURE}")
    [ "${count}" -gt 0 ] || return 1
    _podman_run_parity_stub
    recorded_version=$(jq -r '.timeout_version' "${PODMAN_RUN_FIXTURE}")
    same_version=false
    if [ "$(timeout --version | head -n 1)" = "${recorded_version}" ]; then
        same_version=true
    fi
    for ((index = 0; index < count; index++)); do
        name=$(_podman_run_case "${index}" '.name')
        tool=$(_podman_run_case "${index}" '.tool')
        LC_ALL=C.UTF-8 _podman_run_parity_call "${root}/case" "${index}" "${root}/stderr"
        results=$(_podman_run_parity_results "${root}/case" "${index}")
        expected=$(jq -c --argjson i "${index}" \
            '.cases[$i] | {status, stdout, stderr, argv_sha256, stdin}' "${PODMAN_RUN_FIXTURE}")
        if [ "${same_version}" = true ] || [ "$(_podman_run_case "${index}" '.timeout_dependent // false')" != true ]; then
            if [ "${results}" != "${expected}" ]; then
                printf 'case %d (%s): left %s, expected %s\n' "${index}" "${name}" "${results}" "${expected}"
                failures=$((failures + 1))
            fi
        fi
        # bash reports a foreground job that ended on a signal ("lib/podman: line N: <pid> Killed ..."), as it always
        # has around the run; the tool exits with timeout's status instead, so bash has nothing to report there
        own=$(grep -Ev 'lib/podman: line [0-9]+: +[0-9]+ ' "${root}/stderr" | _podman_run_parity_escape)
        case "${mode}:${tool}" in
            off:* | live:answers)
                if [ -n "${own}" ]; then
                    printf 'case %d (%s): printed [%s] of its own\n' "${index}" "${name}" "${own}"
                    failures=$((failures + 1))
                fi
                ;;
            live:refuses)
                if ! grep -q 'run-container failed (exit 3); running podman in bash instead' "${root}/stderr"; then
                    printf 'case %d (%s): the tool did not refuse it: [%s]\n' "${index}" "${name}" "${own}"
                    failures=$((failures + 1))
                fi
                ;;
            dry:answers)
                if [ "${own}" != "$(_podman_run_case "${index}" '.dry_run' | _podman_run_parity_escape)\\n" ]; then
                    printf 'case %d (%s): logged [%s], expected [%s]\n' "${index}" "${name}" "${own}" \
                        "$(_podman_run_case "${index}" '.dry_run')"
                    failures=$((failures + 1))
                fi
                ;;
            dry:refuses)
                if ! grep -q -- '--dry-run failed (exit 3); running podman in bash' "${root}/stderr"; then
                    printf 'case %d (%s): the tool did not refuse the dry run: [%s]\n' "${index}" "${name}" "${own}"
                    failures=$((failures + 1))
                fi
                ;;
        esac
    done
    [ "${failures}" -eq 0 ]
}

@test "the container run returns and leaves what the fixture records for every podman run parity case (#252)" {
    local root="${BATS_TEST_TMPDIR}/root"
    mkdir -p "${root}"
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=0
    run _check_podman_run_parity_cases "${root}" off
    if [ "${status}" -ne 0 ]; then
        printf '%s\n' "${output}"
    fi
    [ "${status}" -eq 0 ]
}

# The end-to-end check the plan asks for before each phase's PR: the same cases through the freshly built tool, given
# as ORCHESTRATOR_PARITY_CMD (for example a wrapper running the Release build of src/Credfeto.Orchestrator.Cmd), live,
# with the run's former own dry-run setting left at 1, which changes nothing since slice 93 of ~109, and in the area's
# dry run. Skipped when it is not set, as in CI, which has no tool on PATH.
@test "every podman run parity case returns and leaves the same through ORCHESTRATOR_CMD when switched on (#252)" {
    [ -n "${ORCHESTRATOR_PARITY_CMD:-}" ] || skip "ORCHESTRATOR_PARITY_CMD is not set"
    local root="${BATS_TEST_TMPDIR}/root" pass mode
    mkdir -p "${root}"
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=1
    ORCHESTRATOR_CMD="${ORCHESTRATOR_PARITY_CMD}"
    local leftover_value
    for pass in "0 0 live" "0 1 live" "1 0 dry"; do
        read -r ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN leftover_value mode <<< "${pass}"
        printf -v "ORCHESTRATOR_DOTNET_PODMAN_RUN_""DRY_RUN" '%s' "${leftover_value}"
        run _check_podman_run_parity_cases "${root}" "${mode}"
        if [ "${status}" -ne 0 ]; then
            printf '%s: %s\n' "${pass}" "${output}"
        fi
        [ "${status}" -eq 0 ]
    done
}

@test "the podman run parity fixture covers each outcome, answered and refused (#252)" {
    local count
    for count in \
        '[.cases[] | select(.tool == "answers")] | length' \
        '[.cases[] | select(.tool == "refuses")] | length' \
        '[.cases[] | select(.same_file)] | length' \
        '[.cases[] | select(.status == 124)] | length' \
        '[.cases[] | select(.status == 137)] | length' \
        '[.cases[] | select(.status > 128 and .status != 137)] | length' \
        '[.cases[] | select(.repeat != null)] | length'; do
        [ "$(jq "${count}" "${PODMAN_RUN_FIXTURE}")" -gt 0 ]
    done
    [ "$(jq '[.cases[] | select(.status == null or .stdout == null or .stderr == null or .argv_sha256 == null)] | length' \
        "${PODMAN_RUN_FIXTURE}")" -eq 0 ]
    [ "$(jq '[.cases[] | select(.tool == "answers" and (.dry_run | type) != "string")] | length' \
        "${PODMAN_RUN_FIXTURE}")" -eq 0 ]
    [ "$(jq '[.cases[] | select(.argv_sha256 != "" and .stdin != "/dev/null")] | length' \
        "${PODMAN_RUN_FIXTURE}")" -eq 0 ]
    [ -n "$(jq -r '.timeout_version' "${PODMAN_RUN_FIXTURE}")" ]
}

# Rewrites the fixture's recorded results from the shell function: PODMAN_RUN_PARITY_REGENERATE names the file to
# write.
@test "regenerate the podman run parity fixture when PODMAN_RUN_PARITY_REGENERATE is set (#252)" {
    [ -n "${PODMAN_RUN_PARITY_REGENERATE:-}" ] || skip "PODMAN_RUN_PARITY_REGENERATE is not set"
    local root="${BATS_TEST_TMPDIR}/root" count index results="${BATS_TEST_TMPDIR}/results"
    mkdir -p "${root}"
    _podman_run_parity_stub
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=0
    count=$(jq '.cases | length' "${PODMAN_RUN_FIXTURE}")
    : > "${results}"
    for ((index = 0; index < count; index++)); do
        LC_ALL=C.UTF-8 _podman_run_parity_call "${root}/case" "${index}" "${root}/stderr"
        _podman_run_parity_results "${root}/case" "${index}" >> "${results}"
    done
    jq --slurpfile r "${results}" --arg version "$(timeout --version | head -n 1)" \
        '.timeout_version = $version | .cases |= [to_entries[] | .value + $r[.key]]' "${PODMAN_RUN_FIXTURE}" \
        > "${PODMAN_RUN_PARITY_REGENERATE}"
}
