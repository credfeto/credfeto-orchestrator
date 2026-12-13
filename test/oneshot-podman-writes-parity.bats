#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them

# Golden parity cases for the lib/podman writes in the .NET rewrite (#252): remove_container, the podman rm -f of a
# leftover, failed pre-check or timed-out agent container; pull_image, the podman pull of the agent image;
# cleanup_dangling_images, the podman image prune --force before a launch and after a session; remove_podman_secrets,
# the podman secret rm of the launch's secrets; and create_secret, the podman secret create <name> - of each, the
# secret on stdin.
# test/fixtures/podman-writes-parity.json holds, for each case, the function, its argument (the container name, the
# image or the secret's name, printf %b text, so it can hold bytes that are not UTF-8; cleanup_dangling_images takes
# none, and remove_podman_secrets takes the names in args), the secret create_secret is given on stdin (input), whether
# it is called "quiet", the podman calls it may make with what each prints and returns, and what the function printed
# (stdout and stderr, printf %b text), returned (status) and called (calls) in bash, and for create_secret what podman
# read on stdin (stdin, printf %b text). podman is the stand-in of
# test/fixtures/podman-parity.json: no real container or image is touched. dry_run is the line the tool logs for a case
# it answers when asked with --dry-run. This file checks the shell function against the fixture, and
# Credfeto.Orchestrator.Podman.Tests (src/) runs the tool's write with the same stand-in and checks it against the same
# file. A case marked "refuses" is one the tool must refuse, so bash does it.
# Since slice 89 of ~109 pull_image and create_secret have no bash version: they always ask the tool (_podman_tool_did),
# so their cases (recorded from the bash they had before) run through ORCHESTRATOR_PARITY_CMD in every test, and are
# left out of the switched-off test when it is not set. A "refuses" case of theirs now returns 1 with a warning, podman
# never called and the secret never read. The regenerate test needs a tree from before slice 89, where they still
# have their bash (_podman_writes_have_pull_bash).
#
# To regenerate the recorded results after a change to the cases, run the last test with PODMAN_WRITES_PARITY_REGENERATE
# set to the file to write; it keeps the fixture's cases and records what the shell prints, returns and calls.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

PODMAN_WRITES_FIXTURE="${BATS_TEST_DIRNAME}/fixtures/podman-writes-parity.json"
PODMAN_STUB_FIXTURE="${BATS_TEST_DIRNAME}/fixtures/podman-parity.json"

# Prints field $2 (a jq path) of case $1
_podman_writes_case() {
    jq -j --argjson i "$1" ".cases[\$i]$2" "${PODMAN_WRITES_FIXTURE}"
}

# Writes the podman stand-in over the podman stub in STUB_BIN
_podman_writes_parity_stub() {
    jq -j '.stub' "${PODMAN_STUB_FIXTURE}" > "${STUB_BIN}/podman"
    chmod +x "${STUB_BIN}/podman"
}

# Scripts case $2's podman responses into the empty directory $1, as the stand-in reads them
_podman_writes_parity_responses() {
    local dir="$1" index="$2" count response arg
    count=$(_podman_writes_case "${index}" '.podman | length')
    for ((response = 0; response < count; response++)); do
        : > "${dir}/response-${response}.args"
        while IFS= read -r -d '' arg; do
            printf '%b\0' "${arg}" >> "${dir}/response-${response}.args"
        done < <(jq -j --argjson i "${index}" --argjson r "${response}" \
            '.cases[$i].podman[$r].args[] | "\(.)\u0000"' "${PODMAN_WRITES_FIXTURE}")
        _podman_writes_case "${index}" ".podman[${response}].stdout" > "${dir}/response-${response}.stdout"
        _podman_writes_case "${index}" ".podman[${response}].stderr" > "${dir}/response-${response}.stderr"
        _podman_writes_case "${index}" ".podman[${response}].status" > "${dir}/response-${response}.status"
    done
}

# Runs case $2's lib/podman function with the stand-in answering from directory $1 (emptied first), the case's name
# decoded from printf %b text. Prints the function's output, then a dot and its status; its stderr goes to $3, and the
# stand-in logs the podman calls to $1/calls.
_podman_writes_parity_call() {
    local dir="$1" index="$2" stderr_file="$3" function arg mode input name
    local -a names=()
    function=$(_podman_writes_case "${index}" '.function')
    case "${function}" in
        remove_container | pull_image | cleanup_dangling_images | remove_podman_secrets | create_secret) ;;
        *) return 1 ;;
    esac
    if [ "${function}" = remove_podman_secrets ]; then
        while IFS= read -r -d '' name; do
            printf -v name '%b' "${name}"
            names+=("${name}")
        done < <(jq -j --argjson i "${index}" '.cases[$i].args[] | "\(.)\u0000"' "${PODMAN_WRITES_FIXTURE}")
    fi
    input=$(_podman_writes_case "${index}" '.input // ""')
    mode=$(_podman_writes_case "${index}" '.mode')
    arg=$(
        printf '%b' "$(_podman_writes_case "${index}" '.arg')"
        printf x
    )
    arg=${arg%x}
    rm -rf "${dir}"
    mkdir -p "${dir}"
    _podman_writes_parity_responses "${dir}" "${index}"
    (
        export PODMAN_PARITY_DIR="${dir}"
        if [ "${function}" = cleanup_dangling_images ]; then
            cleanup_dangling_images
        elif [ "${function}" = remove_podman_secrets ]; then
            remove_podman_secrets "${names[@]}"
        elif [ "${function}" = create_secret ]; then
            printf '%b' "${input}" | create_secret "${arg}"
        elif [ -n "${mode}" ]; then
            "${function}" "${arg}" "${mode}"
        else
            "${function}" "${arg}"
        fi
        printf '.%s' "$?"
    ) 2> "${stderr_file}"
}

# Prints stdin as printf %b text: printable ASCII as itself (a backslash doubled), \n, \r and \t, and any other byte
# as \xHH, so a recorded output can hold bytes that are not UTF-8
_podman_writes_parity_escape() {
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

# Prints, as printf %b text, what the stand-in's podman secret create calls read on stdin in directory $1
_podman_writes_parity_stdin() {
    if [ -f "$1/stdin" ]; then
        _podman_writes_parity_escape < "$1/stdin"
    fi
}

# Prints the podman calls the stand-in logged in directory $1 as one compact JSON array of argument arrays
_podman_writes_parity_calls() {
    if [ ! -f "$1/calls" ]; then
        printf '[]'
        return 0
    fi
    jq -R -c 'rtrimstr("\u001f") | split("\u001f")' "$1/calls" | jq -s -c '.'
}

# Whether pull_image and create_secret still have their bash version (a tree from before slice 89 of ~109, where
# pull_image tests the writes switch): only such a tree can regenerate the fixture or run them switched off without
# the tool
_podman_writes_have_pull_bash() {
    declare -f pull_image | grep -q ORCHESTRATOR_DOTNET_PODMAN_WRITES
}

# Whether function $1 always asks the tool on this tree (pull_image and create_secret since slice 89 of ~109)
_podman_writes_tool_only() {
    case "$1" in
        pull_image | create_secret) ! _podman_writes_have_pull_bash ;;
        *) return 1 ;;
    esac
}

# The tool command function $1 asks for
_podman_writes_tool_command() {
    case "$1" in
        pull_image) printf 'pull-image' ;;
        create_secret) printf 'create-secret' ;;
        remove_container) printf 'remove-container' ;;
        cleanup_dangling_images) printf 'prune-images' ;;
        remove_podman_secrets) printf 'remove-secrets' ;;
    esac
}

# Writes into directory $1 a wrapper that logs the command each call asks for (its second argument) to $1/asked and
# runs ORCHESTRATOR_PARITY_CMD with every argument, stdin, stdout and stderr as given, and prints its path
_podman_writes_counting_cmd() {
    local wrapper="$1/counting-orchestrator-cmd"
    {
        printf '#!/usr/bin/env bash\n'
        printf 'asked=%q\n' "$1/asked"
        printf 'parity_cmd=%q\n' "${ORCHESTRATOR_PARITY_CMD}"
        cat << 'WRAPPER'
printf '%s\n' "${2:-}" >> "${asked}"
exec "${parity_cmd}" "$@"
WRAPPER
    } > "${wrapper}"
    chmod +x "${wrapper}"
    : > "$1/asked"
    printf '%s' "${wrapper}"
}

# Whether the tool is asked with --dry-run for a case of function $1 as the caller has set the dry-run settings (as
# _podman_tool_wrote decides): every write with ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN=1, the removal while
# ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN is anything but 0, the prune while
# ORCHESTRATOR_DOTNET_PODMAN_PRUNE_DRY_RUN is anything but 0, the secret removal while
# ORCHESTRATOR_DOTNET_PODMAN_SECRET_REMOVE_DRY_RUN is anything but 0, and the pull and the secret's creation only with
# the area's dry run (since slice 89 of ~109 never: they always run live)
_podman_writes_parity_is_dry() {
    _podman_writes_tool_only "$1" && return 1
    [ "${ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN}" = 1 ] && return 0
    case "$1" in
        remove_container) [ "${ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN}" != 0 ] ;;
        cleanup_dangling_images) [ "${ORCHESTRATOR_DOTNET_PODMAN_PRUNE_DRY_RUN}" != 0 ] ;;
        remove_podman_secrets) [ "${ORCHESTRATOR_DOTNET_PODMAN_SECRET_REMOVE_DRY_RUN}" != 0 ] ;;
        *) return 1 ;;
    esac
}

# Runs every case, as the caller has set the switches, and prints one line for each whose output, status, stderr or
# podman calls differ from the fixture. $2 says what the tool is to do: "off" (switched off: stderr as recorded) or
# "on", where each case is "live" or "dry" as the dry-run settings make it (_podman_writes_parity_is_dry). Live, the
# tool must do exactly the "answers" cases, with stderr as recorded; in a dry run it only logs: for an "answers" case
# its dry_run line comes first, then the stderr bash left, and a "refuses" case warns that the dry run failed.
# podman's calls, and what podman read on stdin, must be those recorded in every mode: the tool refuses before it calls
# podman (and before anything reads stdin), and a dry run calls none.
# A case of a function that always asks the tool (_podman_writes_tool_only) is "did" in both modes: it runs through
# ORCHESTRATOR_PARITY_CMD (skipped when that is not set), which must be asked exactly once; an "answers" case prints,
# returns and calls as recorded, with stderr as recorded, and a "refuses" case returns 1, prints nothing on stdout,
# warns that the tool failed with exit 3 and the write was not done, and calls no podman, which reads no secret.
_check_podman_writes_parity_cases() {
    local root="$1" mode="$2" count index name tool result expected expected_status expected_stderr stderr calls
    local failures=0 warned kind function command asked_before asked counting="" skipped=0 expected_calls expected_stdin
    count=$(jq '.cases | length' "${PODMAN_WRITES_FIXTURE}")
    [ "${count}" -gt 0 ] || return 1
    _podman_writes_parity_stub
    if [ -n "${ORCHESTRATOR_PARITY_CMD:-}" ]; then
        mkdir -p "${root}/counting"
        counting=$(_podman_writes_counting_cmd "${root}/counting")
        if [ "${mode}" = on ]; then
            ORCHESTRATOR_CMD="${counting}"
        fi
    fi
    for ((index = 0; index < count; index++)); do
        name=$(_podman_writes_case "${index}" '.name')
        tool=$(_podman_writes_case "${index}" '.tool')
        function=$(_podman_writes_case "${index}" '.function')
        kind="${mode}"
        if _podman_writes_tool_only "${function}"; then
            kind=did
            if [ -z "${counting}" ]; then
                skipped=$((skipped + 1))
                continue
            fi
        elif [ "${mode}" = on ]; then
            kind=live
            if _podman_writes_parity_is_dry "${function}"; then
                kind=dry
            fi
        fi
        expected=$(
            printf '%b' "$(_podman_writes_case "${index}" '.stdout')"
            printf x
        )
        expected_status=$(_podman_writes_case "${index}" '.status')
        expected_stderr=$(_podman_writes_case "${index}" '.stderr')
        if [ "${kind}" = did ] && [ "${tool}" = refuses ]; then
            expected=x
            expected_status=1
        fi
        asked_before=0
        if [ -n "${counting}" ]; then
            asked_before=$(wc -l < "${root}/counting/asked")
        fi
        if [ "${kind}" = did ]; then
            result=$(ORCHESTRATOR_CMD="${counting}" \
                _podman_writes_parity_call "${root}/case" "${index}" "${root}/stderr")
        else
            result=$(_podman_writes_parity_call "${root}/case" "${index}" "${root}/stderr")
        fi
        if [ "${kind}" = did ]; then
            command=$(_podman_writes_tool_command "${function}")
            asked=$(tail -n +"$((asked_before + 1))" "${root}/counting/asked")
            if [ "${asked}" != "${command}" ]; then
                printf 'case %d (%s): the tool was asked [%s], expected %s once\n' "${index}" "${name}" "${asked}" \
                    "${command}"
                failures=$((failures + 1))
            fi
        fi
        if [ "${result%.*}x" != "${expected}" ] || [ "${result##*.}" != "${expected_status}" ]; then
            printf 'case %d (%s): printed [%s] status %s, expected [%s] status %s\n' "${index}" "${name}" \
                "$(printf '%s' "${result%.*}" | _podman_writes_parity_escape)" "${result##*.}" \
                "$(_podman_writes_case "${index}" '.stdout')" "${expected_status}"
            failures=$((failures + 1))
        fi
        stderr=$(_podman_writes_parity_escape < "${root}/stderr")
        case "${kind}" in
            did)
                if [ "${tool}" = answers ] && [ "${stderr}" != "${expected_stderr}" ]; then
                    printf 'case %d (%s): stderr [%s], expected [%s]\n' "${index}" "${name}" "${stderr}" \
                        "${expected_stderr}"
                    failures=$((failures + 1))
                elif [ "${tool}" = refuses ] \
                    && ! grep -q -- "podman ${command} failed (exit 3); .* not done\$" "${root}/stderr"; then
                    printf 'case %d (%s): no warning that the tool refused it, stderr [%s]\n' "${index}" "${name}" \
                        "${stderr}"
                    failures=$((failures + 1))
                fi
                ;;
            live)
                warned=answers
                if grep -q 'running podman in bash instead' "${root}/stderr"; then
                    warned=refuses
                fi
                if [ "${warned}" != "${tool}" ]; then
                    printf 'case %d (%s): the tool %s it, not %s\n' "${index}" "${name}" "${warned}" "${tool}"
                    failures=$((failures + 1))
                fi
                if [ "${warned}" = answers ] && [ "${stderr}" != "${expected_stderr}" ]; then
                    printf 'case %d (%s): stderr [%s], expected [%s]\n' "${index}" "${name}" "${stderr}" \
                        "${expected_stderr}"
                    failures=$((failures + 1))
                fi
                ;;
            dry)
                if [ "${tool}" = answers ]; then
                    expected_stderr="$(_podman_writes_case "${index}" '.dry_run' | _podman_writes_parity_escape)\\n${expected_stderr}"
                    if [ "${stderr}" != "${expected_stderr}" ]; then
                        printf 'case %d (%s): stderr [%s], expected [%s]\n' "${index}" "${name}" "${stderr}" \
                            "${expected_stderr}"
                        failures=$((failures + 1))
                    fi
                elif ! grep -q -- '--dry-run failed (exit 3); running podman in bash' "${root}/stderr"; then
                    printf 'case %d (%s): the tool did not refuse the dry run\n' "${index}" "${name}"
                    failures=$((failures + 1))
                fi
                ;;
            *)
                if [ "${stderr}" != "${expected_stderr}" ]; then
                    printf 'case %d (%s): stderr [%s], expected [%s]\n' "${index}" "${name}" "${stderr}" \
                        "${expected_stderr}"
                    failures=$((failures + 1))
                fi
                ;;
        esac
        expected_calls=$(_podman_writes_case "${index}" '.calls | tojson')
        expected_stdin=$(_podman_writes_case "${index}" '.stdin // ""')
        if [ "${kind}" = did ] && [ "${tool}" = refuses ]; then
            expected_calls='[]'
            expected_stdin=""
        fi
        calls=$(_podman_writes_parity_calls "${root}/case")
        if [ "${calls}" != "${expected_calls}" ]; then
            printf 'case %d (%s): called podman %s, expected %s\n' "${index}" "${name}" "${calls}" "${expected_calls}"
            failures=$((failures + 1))
        fi
        if [ "$(_podman_writes_parity_stdin "${root}/case")" != "${expected_stdin}" ]; then
            printf 'case %d (%s): podman read [%s] on stdin, expected [%s]\n' "${index}" "${name}" \
                "$(_podman_writes_parity_stdin "${root}/case")" "${expected_stdin}"
            failures=$((failures + 1))
        fi
    done
    if [ "${skipped}" -gt 0 ]; then
        printf '# %d pull_image/create_secret cases left out: ORCHESTRATOR_PARITY_CMD is not set\n' "${skipped}" >&3
    fi
    [ "${failures}" -eq 0 ]
}

# Switched off. pull_image and create_secret have no switch since slice 89 of ~109: on such a tree their cases run
# through ORCHESTRATOR_PARITY_CMD when it is set and are left out when it is not.
@test "each podman write prints, returns and calls what the fixture records for every podman writes parity case (#252)" {
    local root="${BATS_TEST_TMPDIR}/root"
    mkdir -p "${root}"
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=0
    run _check_podman_writes_parity_cases "${root}" off
    if [ "${status}" -ne 0 ]; then
        printf '%s\n' "${output}"
    fi
    [ "${status}" -eq 0 ]
}

# The end-to-end check the plan asks for before each phase's PR: the same cases through the freshly built tool, given
# as ORCHESTRATOR_PARITY_CMD (for example a wrapper running the Release build of src/Credfeto.Orchestrator.Cmd), live,
# in the area's dry run and in each write's own dry run (the passes set the area's, the removal's, the prune's and the
# secret removal's dry runs, in that order). Skipped when it is not set, as in CI, which has no tool on
# PATH. Since slice 89 of ~109 the pull and the secret's creation run live in every pass.
@test "every podman writes parity case prints, returns and calls the same through ORCHESTRATOR_CMD when switched on (#252)" {
    [ -n "${ORCHESTRATOR_PARITY_CMD:-}" ] || skip "ORCHESTRATOR_PARITY_CMD is not set"
    local root="${BATS_TEST_TMPDIR}/root" pass
    mkdir -p "${root}"
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=1
    ORCHESTRATOR_CMD="${ORCHESTRATOR_PARITY_CMD}"
    for pass in "0 0 0 0" "0 1 0 0" "0 0 1 0" "0 0 0 1" "0 1 1 1" "1 0 0 0"; do
        read -r ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN \
            ORCHESTRATOR_DOTNET_PODMAN_PRUNE_DRY_RUN ORCHESTRATOR_DOTNET_PODMAN_SECRET_REMOVE_DRY_RUN <<< "${pass}"
        run _check_podman_writes_parity_cases "${root}" on
        if [ "${status}" -ne 0 ]; then
            printf '%s: %s\n' "${pass}" "${output}"
        fi
        [ "${status}" -eq 0 ]
    done
}

@test "the podman writes parity fixture covers each write, answered and refused where it can refuse (#252)" {
    local function mode tool
    for function in "remove_container " "remove_container quiet" "pull_image " "cleanup_dangling_images " \
        "remove_podman_secrets " "create_secret "; do
        read -r function mode <<< "${function}"
        for tool in answers refuses; do
            [ "${function}" = cleanup_dangling_images ] && [ "${tool}" = refuses ] && continue
            [ "$(jq --arg f "${function}" --arg m "${mode}" --arg t "${tool}" \
                '[.cases[] | select(.function == $f and .mode == $m and .tool == $t)] | length' \
                "${PODMAN_WRITES_FIXTURE}")" -gt 0 ]
        done
    done
    [ "$(jq '[.cases[] | select(.function == "cleanup_dangling_images" and .tool != "answers")] | length' \
        "${PODMAN_WRITES_FIXTURE}")" -eq 0 ]
    [ "$(jq '[.cases[] | select(.stdout == null or .stderr == null or .status == null or .calls == null)] | length' \
        "${PODMAN_WRITES_FIXTURE}")" -eq 0 ]
    [ "$(jq '[.cases[] | select(.tool == "answers" and (.dry_run | type) != "string")] | length' \
        "${PODMAN_WRITES_FIXTURE}")" -eq 0 ]
    [ "$(jq '[.cases[] | select(.function == "remove_podman_secrets" and ((.args | type) != "array" or .args == []))] | length' \
        "${PODMAN_WRITES_FIXTURE}")" -eq 0 ]
    [ "$(jq '[.cases[] | select(.function == "create_secret" and ((.input | type) != "string" or (.stdin | type) != "string"))] | length' \
        "${PODMAN_WRITES_FIXTURE}")" -eq 0 ]
}

# Rewrites the fixture's recorded results from the shell function: PODMAN_WRITES_PARITY_REGENERATE names the file to
# write. It needs a tree from before slice 89 of ~109, where pull_image and create_secret still run podman in bash.
@test "regenerate the podman writes parity fixture when PODMAN_WRITES_PARITY_REGENERATE is set (#252)" {
    [ -n "${PODMAN_WRITES_PARITY_REGENERATE:-}" ] || skip "PODMAN_WRITES_PARITY_REGENERATE is not set"
    _podman_writes_have_pull_bash || skip "pull_image and create_secret have no bash version since slice 89 of ~109"
    local root="${BATS_TEST_TMPDIR}/root" count index result results="${BATS_TEST_TMPDIR}/results"
    mkdir -p "${root}"
    _podman_writes_parity_stub
    ORCHESTRATOR_DOTNET_PODMAN_WRITES=0
    count=$(jq '.cases | length' "${PODMAN_WRITES_FIXTURE}")
    : > "${results}"
    for ((index = 0; index < count; index++)); do
        result=$(LC_ALL=C.UTF-8 _podman_writes_parity_call "${root}/case" "${index}" "${root}/stderr")
        jq -n -c --arg stdout "$(printf '%s' "${result%.*}" | _podman_writes_parity_escape)" \
            --arg stderr "$(_podman_writes_parity_escape < "${root}/stderr")" --argjson status "${result##*.}" \
            --argjson calls "$(_podman_writes_parity_calls "${root}/case")" \
            --arg function "$(_podman_writes_case "${index}" '.function')" \
            --arg stdin "$(_podman_writes_parity_stdin "${root}/case")" \
            '{stdout: $stdout, stderr: $stderr, status: $status, calls: $calls}
                + if $function == "create_secret" then {stdin: $stdin} else {} end' >> "${results}"
    done
    jq --slurpfile r "${results}" '.cases |= [to_entries[] | .value + $r[.key]]' "${PODMAN_WRITES_FIXTURE}" \
        > "${PODMAN_WRITES_PARITY_REGENERATE}"
}
