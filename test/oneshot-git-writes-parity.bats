#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them

# Golden parity cases for the lib/git writes the .NET rewrite runs itself (#252, ORCHESTRATOR_DOTNET_GIT_WRITES).
# test/fixtures/git-writes-parity.json holds a scenario script that builds throwaway repositories (an origin, and clones
# behind it, diverged from it, conflicting with it, dirty, detached, on a branch origin deleted, with url rewrites and
# extra URLs, with a broken origin, with a rewritten branch, with no upstream, with stashes, with ignored files, left
# detached by a pre-check; a directory that is not a repository, an empty directory and a file), and for each case the
# lib/git function, its REPO_WORK_DIR and arguments (@ROOT@ in one standing for the copy's directory), and what the
# function prints on stdout and stderr, returns, and leaves behind (the state script's view of the checkout, with its
# ignored files, the origin's refs and whether the checkout's directory is there). Each case runs on a fresh copy of
# the scenario, always at the same path. This file checks the shell functions against the fixture, and
# Credfeto.Orchestrator.Git.Tests (src/) runs the tool's writes over the same repositories and checks them against the
# same file. A case marked "refuses" is one the tool must
# refuse without changing anything, so bash does it. git's messages change between git versions, so what a case
# prints is only held against the fixture where git is the version it was recorded with (git_version), and the stderr
# of a case marked stderr_varies (mkdir's message) never is; the status and the state are held against it everywhere.
#
# To regenerate the fixture after a change to its scenario or cases, run the last test with
# GIT_WRITES_PARITY_REGENERATE set to the file to write; it keeps everything but the recorded results.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

GIT_WRITES_FIXTURE="${BATS_TEST_DIRNAME}/fixtures/git-writes-parity.json"

# Runs a script ($2) with the fixture's environment, from directory $1
_git_writes_env_run() {
    local dir="$1" script="$2" name
    (
        while IFS= read -r name; do
            unset "${name}"
        done < <(jq -r '.unset[]' "${GIT_WRITES_FIXTURE}")
        while IFS= read -r -d '' name; do
            export "${name?}"
        done < <(jq -j '.environment | to_entries[] | "\(.key)=\(.value)\u0000"' "${GIT_WRITES_FIXTURE}")
        cd "${dir}" || exit 1
        eval "${script}"
    )
}

# Builds each scenario's repositories under $1/<scenario>, the copies every case starts from
_git_writes_build() {
    local root="$1" prelude name setup
    prelude=$(jq -r '.prelude' "${GIT_WRITES_FIXTURE}")
    while IFS= read -r name; do
        setup=$(jq -r --arg n "${name}" '.scenarios[] | select(.name == $n) | .setup' "${GIT_WRITES_FIXTURE}")
        mkdir -p "${root}/${name}"
        _git_writes_env_run "${root}/${name}" "set -e
${prelude}
${setup}" > /dev/null 2>&1 || return 1
    done < <(jq -r '.scenarios[].name' "${GIT_WRITES_FIXTURE}")
}

# Replaces every copy of $2 in the file $1 with @ROOT@, in place
_git_writes_placeholder() {
    local file="$1" dir="$2" text
    text=$(
        cat "${file}"
        printf x
    )
    text=${text%x}
    printf '%s' "${text//"${dir}"/@ROOT@}" > "${file}"
}

# Runs case $3 on a fresh copy of its scenario from the templates under $1, at $2/<scenario>, as the caller has set the
# switches, leaving in $4.stdout, $4.stderr, $4.status and $4.state what the function printed, returned and left
# behind, each with the copy's directory written as @ROOT@
_git_writes_call() {
    local templates="$1" run="$2" index="$3" out="$4" function scenario repo dir arg
    local -a args=()
    function=$(jq -r --argjson i "${index}" '.cases[$i].function' "${GIT_WRITES_FIXTURE}")
    scenario=$(jq -r --argjson i "${index}" '.cases[$i].scenario' "${GIT_WRITES_FIXTURE}")
    repo=$(jq -r --argjson i "${index}" '.cases[$i].repo' "${GIT_WRITES_FIXTURE}")
    dir="${run}/${scenario}"
    while IFS= read -r -d '' arg; do
        args+=("${arg//@ROOT@/${dir}}")
    done < <(jq -j --argjson i "${index}" '.cases[$i].args[] | "\(.)\u0000"' "${GIT_WRITES_FIXTURE}")
    case "${function}" in
        reset_origin_remote | fetch_origin_prune | checkout_branch | force_checkout_branch) ;;
        rebase_onto_origin_main | checkout_tracking_branch) ;;
        push_with_lease | stash_push_checkout | drop_stash) ;;
        clone_repository | pull_fast_forward | checkout_branch_in) ;;
        clean_ignored_files | checkout_detached | restore_checkout) ;;
        *) return 1 ;;
    esac
    rm -rf "${run}"
    mkdir -p "${run}"
    cp -a "${templates}/${scenario}" "${dir}"
    OWNER=$(jq -r '.owner' "${GIT_WRITES_FIXTURE}")
    REPO=$(jq -r '.repo' "${GIT_WRITES_FIXTURE}")
    REPO_FULL="${OWNER}/${REPO}"
    REPO_WORK_DIR="${dir}/${repo}"
    # git's not-a-repository message names the mount point it stopped at unless a ceiling stops it first
    export GIT_CEILING_DIRECTORIES="${dir}"
    # bats runs tests with errexit on, and oneshot never does: a failing git step must not end the function early
    # shellcheck disable=SC2016  # expanded by the eval in _git_writes_env_run's subshell
    _git_writes_env_run "${dir}" 'set +e; "${function}" "${args[@]}"; printf "%s" "$?" > "${out}.status"' \
        > "${out}.stdout" 2> "${out}.stderr"
    # shellcheck disable=SC2016  # expanded by the eval in _git_writes_env_run's subshell
    _git_writes_env_run "${dir}" 'state_script=$(jq -r ".state" "${GIT_WRITES_FIXTURE}"); bash -c "${state_script}" state "${REPO_WORK_DIR}" || true' \
        > "${out}.state" 2> /dev/null
    _git_writes_placeholder "${out}.stdout" "${dir}"
    _git_writes_placeholder "${out}.stderr" "${dir}"
    _git_writes_placeholder "${out}.state" "${dir}"
}

# Prints the lines of the file $1 that are not the tool's dry-run log, so a dry run's stderr can be held against bash's
_git_writes_without_dry_run_log() {
    grep -v '^credfeto-orchestrator: git: dry run: ' "$1" || true
}

# Prints a line naming the case ($1, $2) and the field ($3) when the file $4 differs from the file $5, and fails
_git_writes_differs() {
    cmp -s "$4" "$5" && return 1
    printf 'case %d (%s): %s [%s], expected [%s]\n' "$1" "$2" "$3" "$(cat "$4")" "$(cat "$5")"
}

# Runs every case, as the caller has set ORCHESTRATOR_DOTNET_GIT_WRITES (and _DRY_RUN), and prints one line for each
# whose status or state differs from the fixture, or whose stdout or stderr differs from the fixture's (where git is
# the version the fixture was recorded with) when switched off, and from the switched-off run's ($3/ref-<case>, which
# a switched-off run writes) when switched on. Switched on, it also checks that the tool did exactly the "answers"
# cases (lib/git warns when bash does it instead), and in a dry run that the tool logged at least one git command and
# that what is left after its log is bash's own stderr.
_check_git_writes_cases() {
    local templates="$1" run="$2" refs="$3" count index name tool out ref failures=0 warned field same_git=0 function
    count=$(jq '.cases | length' "${GIT_WRITES_FIXTURE}")
    [ "${count}" -gt 0 ] || return 1
    if [ "$(git --version)" = "$(jq -r '.git_version' "${GIT_WRITES_FIXTURE}")" ]; then
        same_git=1
    fi
    mkdir -p "${refs}"
    for ((index = 0; index < count; index++)); do
        name=$(jq -r --argjson i "${index}" '.cases[$i].name' "${GIT_WRITES_FIXTURE}")
        tool=$(jq -r --argjson i "${index}" '.cases[$i].tool' "${GIT_WRITES_FIXTURE}")
        out="${BATS_TEST_TMPDIR}/case-${index}"
        ref="${refs}/ref-${index}"
        _git_writes_call "${templates}" "${run}" "${index}" "${out}" || return 1
        for field in status state stdout stderr; do
            jq -j --argjson i "${index}" --arg f "${field}" '.cases[$i][$f] | tostring' "${GIT_WRITES_FIXTURE}" > "${out}.expected"
            if [[ "${field}" == std* ]] && { [ "${same_git}" != 1 ] || [ "${ORCHESTRATOR_DOTNET_GIT_WRITES}" = 1 ]; }; then
                continue
            fi
            # another program's message (mkdir's) differs between its implementations, whatever git's version
            if [ "${field}" = stderr ] \
                && [ "$(jq -r --argjson i "${index}" '.cases[$i].stderr_varies // false' "${GIT_WRITES_FIXTURE}")" = true ]; then
                continue
            fi
            if _git_writes_differs "${index}" "${name}" "${field}" "${out}.${field}" "${out}.expected"; then
                failures=$((failures + 1))
            fi
        done
        if [ "${ORCHESTRATOR_DOTNET_GIT_WRITES}" != 1 ]; then
            cp "${out}.stdout" "${ref}.stdout"
            cp "${out}.stderr" "${ref}.stderr"
            continue
        fi
        if _git_writes_differs "${index}" "${name}" stdout "${out}.stdout" "${ref}.stdout"; then
            failures=$((failures + 1))
        fi
        warned=answers
        if grep -q 'running git in bash' "${out}.stderr"; then
            warned=refuses
        fi
        if [ "${warned}" != "${tool}" ]; then
            printf 'case %d (%s): the tool %s it, not %s\n' "${index}" "${name}" "${warned}" "${tool}"
            failures=$((failures + 1))
        fi
        [ "${warned}" = answers ] || continue
        function=$(jq -r --argjson i "${index}" '.cases[$i].function' "${GIT_WRITES_FIXTURE}")
        if [ "${ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN}" = 1 ] \
            || { [ "${function}" = push_with_lease ] && [ "${ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN}" != 0 ]; } \
            || { [ "${ORCHESTRATOR_DOTNET_GIT_CLONE_DRY_RUN}" = 1 ] \
                && { [ "${function}" = clone_repository ] || [ "${function}" = pull_fast_forward ]; }; } \
            || { [ "${ORCHESTRATOR_DOTNET_GIT_CLEAN_DRY_RUN}" != 0 ] \
                && { [ "${function}" = clean_ignored_files ] || [ "${function}" = restore_checkout ]; }; }; then
            if ! grep -q '^credfeto-orchestrator: git: dry run: git ' "${out}.stderr"; then
                printf 'case %d (%s): the dry run logged no git command\n' "${index}" "${name}"
                failures=$((failures + 1))
            fi
            _git_writes_without_dry_run_log "${out}.stderr" > "${out}.bash-stderr"
            mv "${out}.bash-stderr" "${out}.stderr"
        fi
        if _git_writes_differs "${index}" "${name}" stderr "${out}.stderr" "${ref}.stderr"; then
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

@test "the lib/git writes print, return and leave what the fixture records for every git writes parity case (#252)" {
    local templates="${BATS_TEST_TMPDIR}/templates"
    _git_writes_build "${templates}"
    ORCHESTRATOR_DOTNET_GIT_WRITES=0
    run _check_git_writes_cases "${templates}" "${BATS_TEST_TMPDIR}/run" "${BATS_TEST_TMPDIR}/refs"
    if [ "${status}" -ne 0 ]; then
        printf '%s\n' "${output}"
    fi
    [ "${status}" -eq 0 ]
}

# The end-to-end check the plan asks for before each phase's PR: the same cases through the freshly built tool, given
# as ORCHESTRATOR_PARITY_CMD (for example a wrapper running the Release build of src/Credfeto.Orchestrator.Cmd), with
# what it prints compared with the switched-off run's, then again with only the push in dry run
# (ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN, its default), with only the clones and the pull in dry run
# (ORCHESTRATOR_DOTNET_GIT_CLONE_DRY_RUN), with only the clean and the restore in dry run
# (ORCHESTRATOR_DOTNET_GIT_CLEAN_DRY_RUN, its default), and then in dry run, where the tool changes nothing and bash
# does every write. Skipped when it is not set, as in CI, which has no tool on PATH.
@test "every git writes parity case prints, returns and leaves the same through ORCHESTRATOR_CMD when switched on (#252)" {
    [ -n "${ORCHESTRATOR_PARITY_CMD:-}" ] || skip "ORCHESTRATOR_PARITY_CMD is not set"
    local templates="${BATS_TEST_TMPDIR}/templates"
    _git_writes_build "${templates}"
    ORCHESTRATOR_DOTNET_GIT_WRITES=0
    run _check_git_writes_cases "${templates}" "${BATS_TEST_TMPDIR}/run" "${BATS_TEST_TMPDIR}/refs"
    [ "${status}" -eq 0 ]
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN=0
    ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN=0
    ORCHESTRATOR_DOTNET_GIT_CLONE_DRY_RUN=0
    ORCHESTRATOR_DOTNET_GIT_CLEAN_DRY_RUN=0
    ORCHESTRATOR_CMD="${ORCHESTRATOR_PARITY_CMD}"
    run _check_git_writes_cases "${templates}" "${BATS_TEST_TMPDIR}/run" "${BATS_TEST_TMPDIR}/refs"
    if [ "${status}" -ne 0 ]; then
        printf '%s\n' "${output}"
    fi
    [ "${status}" -eq 0 ]
    ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN=1
    run _check_git_writes_cases "${templates}" "${BATS_TEST_TMPDIR}/run" "${BATS_TEST_TMPDIR}/refs"
    if [ "${status}" -ne 0 ]; then
        printf '%s\n' "${output}"
    fi
    [ "${status}" -eq 0 ]
    ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN=0
    ORCHESTRATOR_DOTNET_GIT_CLONE_DRY_RUN=1
    run _check_git_writes_cases "${templates}" "${BATS_TEST_TMPDIR}/run" "${BATS_TEST_TMPDIR}/refs"
    if [ "${status}" -ne 0 ]; then
        printf '%s\n' "${output}"
    fi
    [ "${status}" -eq 0 ]
    ORCHESTRATOR_DOTNET_GIT_CLONE_DRY_RUN=0
    ORCHESTRATOR_DOTNET_GIT_CLEAN_DRY_RUN=1
    run _check_git_writes_cases "${templates}" "${BATS_TEST_TMPDIR}/run" "${BATS_TEST_TMPDIR}/refs"
    if [ "${status}" -ne 0 ]; then
        printf '%s\n' "${output}"
    fi
    [ "${status}" -eq 0 ]
    ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN=1
    run _check_git_writes_cases "${templates}" "${BATS_TEST_TMPDIR}/run" "${BATS_TEST_TMPDIR}/refs"
    if [ "${status}" -ne 0 ]; then
        printf '%s\n' "${output}"
    fi
    [ "${status}" -eq 0 ]
}

@test "the git writes parity fixture covers every lib/git write the tool does, with a refused case (#252)" {
    local function
    for function in reset_origin_remote fetch_origin_prune checkout_branch force_checkout_branch \
        rebase_onto_origin_main checkout_tracking_branch push_with_lease stash_push_checkout drop_stash \
        clone_repository pull_fast_forward checkout_branch_in clean_ignored_files checkout_detached \
        restore_checkout; do
        [ "$(jq --arg f "${function}" '[.cases[] | select(.function == $f and .tool == "answers")] | length' "${GIT_WRITES_FIXTURE}")" -gt 0 ]
    done
    [ "$(jq '[.cases[] | select(.tool == "refuses")] | length' "${GIT_WRITES_FIXTURE}")" -gt 0 ]
    [ "$(jq '[.cases[] | select(.stdout == null or .stderr == null or .status == null or .state == null)] | length' "${GIT_WRITES_FIXTURE}")" -eq 0 ]
}

# Rewrites the fixture's recorded results and git_version from the shell functions: GIT_WRITES_PARITY_REGENERATE names
# the file to write.
@test "regenerate the git writes parity fixture when GIT_WRITES_PARITY_REGENERATE is set (#252)" {
    [ -n "${GIT_WRITES_PARITY_REGENERATE:-}" ] || skip "GIT_WRITES_PARITY_REGENERATE is not set"
    local templates="${BATS_TEST_TMPDIR}/templates" count index out results="${BATS_TEST_TMPDIR}/results"
    _git_writes_build "${templates}"
    ORCHESTRATOR_DOTNET_GIT_WRITES=0
    count=$(jq '.cases | length' "${GIT_WRITES_FIXTURE}")
    : > "${results}"
    for ((index = 0; index < count; index++)); do
        out="${BATS_TEST_TMPDIR}/case-${index}"
        _git_writes_call "${templates}" "${BATS_TEST_TMPDIR}/run" "${index}" "${out}"
        jq -n -c --rawfile stdout "${out}.stdout" --rawfile stderr "${out}.stderr" --rawfile state "${out}.state" \
            --argjson status "$(cat "${out}.status")" \
            '{stdout: $stdout, stderr: $stderr, status: $status, state: $state}' >> "${results}"
    done
    jq -a --indent 2 --slurpfile r "${results}" --arg version "$(git --version)" \
        '.git_version = $version | .cases |= [to_entries[] | .value + $r[.key]]' "${GIT_WRITES_FIXTURE}" \
        > "${GIT_WRITES_PARITY_REGENERATE}"
}
