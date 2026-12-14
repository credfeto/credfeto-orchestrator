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
# refuse without changing anything. git's messages change between git versions, so what a case prints is only held
# against the fixture where git is the version it was recorded with (git_version), and the stderr of a case marked
# stderr_varies (mkdir's message) never is; the status and the state are held against it everywhere.
#
# Since slice 90 of ~109 the ten writes the tool did live everywhere (the functions in GIT_WRITES_TOOL_ONLY) have no
# bash version: they always ask the tool. Their cases keep what the bash printed, returned and left before that, and
# run only through the tool given as ORCHESTRATOR_PARITY_CMD (left out without it, as in CI), asked exactly once: an
# "answers" case must print, return and leave what the fixture records, and a "refuses" case must return 1, change
# nothing, print nothing on stdout and warn that the write was not done.
#
# To regenerate the fixture after a change to its scenario or cases, run the last test with
# GIT_WRITES_PARITY_REGENERATE set to the file to write, on a tree from before slice 90 of ~109 (whose lib/git still
# has the ten writes' bash); it keeps everything but the recorded results.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

GIT_WRITES_FIXTURE="${BATS_TEST_DIRNAME}/fixtures/git-writes-parity.json"

# The lib/git functions whose writes always ask the tool since slice 90 of ~109, with no bash version left
GIT_WRITES_TOOL_ONLY=" reset_origin_remote fetch_origin_prune checkout_branch force_checkout_branch checkout_branch_in \
rebase_onto_origin_main checkout_tracking_branch stash_push_checkout drop_stash clone_repository pull_fast_forward \
checkout_detached "

# Succeeds on a tree whose lib/git still runs the ten writes in bash (before slice 90 of ~109): only the later tree has
# _git_tool_did, the helper they all ask the tool through
_git_writes_have_ten_bash() {
    ! declare -F _git_tool_did > /dev/null
}

# Succeeds when the lib/git function $1 has no bash version on this tree, so its cases run only through the tool
_git_writes_tool_only() {
    [[ "${GIT_WRITES_TOOL_ONLY}" == *" $1 "* ]] && ! _git_writes_have_ten_bash
}

# Prints the tool command the lib/git function $1 asks for
_git_writes_command() {
    case "$1" in
        reset_origin_remote) printf 'reset-origin-remote' ;;
        fetch_origin_prune) printf 'fetch-prune' ;;
        checkout_branch | force_checkout_branch | checkout_branch_in) printf 'checkout-branch' ;;
        rebase_onto_origin_main) printf 'rebase-onto' ;;
        checkout_tracking_branch) printf 'checkout-tracking-branch' ;;
        stash_push_checkout) printf 'stash-push' ;;
        drop_stash) printf 'stash-drop' ;;
        clone_repository) printf 'clone' ;;
        pull_fast_forward) printf 'pull-ff-only' ;;
        checkout_detached) printf 'checkout-detached' ;;
    esac
}

# On a tree where the ten writes have no bash version, with ORCHESTRATOR_PARITY_CMD set, writes a wrapper of it
# (GIT_WRITES_COUNTING_CMD) that adds "<verb> <command>" for each call to the file GIT_WRITES_CALLS and runs the tool,
# for the tool-only cases to run through. The wrapper writes no temp file.
_git_writes_counting_setup() {
    GIT_WRITES_COUNTING_CMD=""
    GIT_WRITES_CALLS=""
    if _git_writes_have_ten_bash || [ -z "${ORCHESTRATOR_PARITY_CMD:-}" ]; then
        return 0
    fi
    GIT_WRITES_CALLS="${BATS_TEST_TMPDIR}/tool-calls"
    GIT_WRITES_COUNTING_CMD="${BATS_TEST_TMPDIR}/counting-tool"
    # shellcheck disable=SC2016  # $1, $2 and $@ belong to the wrapper
    printf '#!/bin/bash\nprintf '"'"'%%s %%s\\n'"'"' "${1-}" "${2-}" >> %q\nexec %q "$@"\n' \
        "${GIT_WRITES_CALLS}" "${ORCHESTRATOR_PARITY_CMD}" > "${GIT_WRITES_COUNTING_CMD}"
    chmod +x "${GIT_WRITES_COUNTING_CMD}"
    : > "${GIT_WRITES_CALLS}"
}

# Prints how many of the fixture's cases are of functions with no bash version on this tree
_git_writes_tool_only_count() {
    local function count=0
    while IFS= read -r function; do
        if _git_writes_tool_only "${function}"; then
            count=$((count + 1))
        fi
    done < <(jq -r '.cases[].function' "${GIT_WRITES_FIXTURE}")
    printf '%d' "${count}"
}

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
# behind, each with the copy's directory written as @ROOT@. A function with no bash version on this tree runs through
# GIT_WRITES_COUNTING_CMD (its calls in GIT_WRITES_CALLS, emptied first), and $4.before has the state it started from.
_git_writes_call() {
    local templates="$1" run="$2" index="$3" out="$4" function scenario repo dir arg tool_only=0 before
    local ORCHESTRATOR_CMD="${ORCHESTRATOR_CMD-}"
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
    if _git_writes_tool_only "${function}"; then
        tool_only=1
        ORCHESTRATOR_CMD="${GIT_WRITES_COUNTING_CMD}"
        : > "${GIT_WRITES_CALLS}"
        # shellcheck disable=SC2016  # expanded by the eval in _git_writes_env_run's subshell
        before='state_script=$(jq -r ".state" "${GIT_WRITES_FIXTURE}"); '
        # shellcheck disable=SC2016  # expanded by the eval in _git_writes_env_run's subshell
        before+='bash -c "${state_script}" state "${REPO_WORK_DIR}" || true'
        _git_writes_env_run "${dir}" "${before}" > "${out}.before" 2> /dev/null
        _git_writes_placeholder "${out}.before" "${dir}"
    fi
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
    [ "${tool_only}" = 1 ] || rm -f "${out}.before"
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

# Checks case $1 ($2, labelled $3) of the lib/git function $4 with no bash version on this tree, run through the
# counting wrapper into $5.*, and prints one line for each thing that differs: the tool must have been asked exactly
# once, for the function's command. An "answers" case must return and leave what the fixture records, print it too
# where git is the version the fixture was recorded with ($7 = 1) when switched off, print what the switched-off run
# did ($6.stdout, $6.stderr, which a switched-off run writes) when switched on, and not warn. A "refuses" case must
# return 1, leave the state it started from, print nothing on stdout and warn that the write was not done.
_check_git_writes_tool_case() {
    local index="$1" name="$2" tool="$3" function="$4" out="$5" ref="$6" same_git="$7" command field failed=0
    command=$(_git_writes_command "${function}")
    if [ "$(cat "${GIT_WRITES_CALLS}")" != "git ${command}" ]; then
        printf 'case %d (%s): the tool was asked [%s], not once for git %s\n' "${index}" "${name}" \
            "$(tr '\n' ';' < "${GIT_WRITES_CALLS}")" "${command}"
        failed=1
    fi
    if [ "${tool}" = refuses ]; then
        if [ "$(cat "${out}.status")" != 1 ]; then
            printf 'case %d (%s): a refused write returned %s, not 1\n' "${index}" "${name}" "$(cat "${out}.status")"
            failed=1
        fi
        if _git_writes_differs "${index}" "${name}" "state after a refused write" "${out}.state" "${out}.before"; then
            failed=1
        fi
        if [ -s "${out}.stdout" ]; then
            printf 'case %d (%s): a refused write printed [%s]\n' "${index}" "${name}" "$(cat "${out}.stdout")"
            failed=1
        fi
        if ! grep -q "git ${command} failed (exit 3); .* not done\$" "${out}.stderr"; then
            printf 'case %d (%s): a refused write did not warn: [%s]\n' "${index}" "${name}" "$(cat "${out}.stderr")"
            failed=1
        fi
        return "${failed}"
    fi
    for field in status state stdout stderr; do
        jq -j --argjson i "${index}" --arg f "${field}" '.cases[$i][$f] | tostring' "${GIT_WRITES_FIXTURE}" \
            > "${out}.expected"
        if [[ "${field}" == std* ]] && { [ "${same_git}" != 1 ] || [ "${ORCHESTRATOR_DOTNET_GIT_WRITES}" = 1 ]; }; then
            continue
        fi
        if [ "${field}" = stderr ] && [ "$(jq -r --argjson i "${index}" '.cases[$i].stderr_varies // false' \
            "${GIT_WRITES_FIXTURE}")" = true ]; then
            continue
        fi
        if _git_writes_differs "${index}" "${name}" "${field}" "${out}.${field}" "${out}.expected"; then
            failed=1
        fi
    done
    if grep -q ' failed (exit [0-9]*); .* not done$' "${out}.stderr"; then
        printf 'case %d (%s): the tool gave no answer: [%s]\n' "${index}" "${name}" "$(cat "${out}.stderr")"
        failed=1
    fi
    if [ "${ORCHESTRATOR_DOTNET_GIT_WRITES}" != 1 ]; then
        cp "${out}.stdout" "${ref}.stdout"
        cp "${out}.stderr" "${ref}.stderr"
        return "${failed}"
    fi
    for field in stdout stderr; do
        if _git_writes_differs "${index}" "${name}" "${field}" "${out}.${field}" "${ref}.${field}"; then
            failed=1
        fi
    done
    return "${failed}"
}

# Runs every case, as the caller has set ORCHESTRATOR_DOTNET_GIT_WRITES (and _DRY_RUN), and prints one line for each
# whose status or state differs from the fixture, or whose stdout or stderr differs from the fixture's (where git is
# the version the fixture was recorded with) when switched off, and from the switched-off run's ($3/ref-<case>, which
# a switched-off run writes) when switched on. Switched on, it also checks that the tool did exactly the "answers"
# cases (lib/git warns when bash does it instead), and in a dry run that the tool logged at least one git command and
# that what is left after its log is bash's own stderr. The cases of a function with no bash version on this tree run
# through ORCHESTRATOR_PARITY_CMD (_check_git_writes_tool_case), live in every pass, and are left out without it.
_check_git_writes_cases() {
    local templates="$1" run="$2" refs="$3" count index name tool out ref failures=0 warned field same_git=0 function
    count=$(jq '.cases | length' "${GIT_WRITES_FIXTURE}")
    [ "${count}" -gt 0 ] || return 1
    _git_writes_counting_setup
    if [ "$(git --version)" = "$(jq -r '.git_version' "${GIT_WRITES_FIXTURE}")" ]; then
        same_git=1
    fi
    mkdir -p "${refs}"
    for ((index = 0; index < count; index++)); do
        name=$(jq -r --argjson i "${index}" '.cases[$i].name' "${GIT_WRITES_FIXTURE}")
        tool=$(jq -r --argjson i "${index}" '.cases[$i].tool' "${GIT_WRITES_FIXTURE}")
        out="${BATS_TEST_TMPDIR}/case-${index}"
        ref="${refs}/ref-${index}"
        function=$(jq -r --argjson i "${index}" '.cases[$i].function' "${GIT_WRITES_FIXTURE}")
        if _git_writes_tool_only "${function}"; then
            [ -n "${GIT_WRITES_COUNTING_CMD}" ] || continue
            _git_writes_call "${templates}" "${run}" "${index}" "${out}" || return 1
            if ! _check_git_writes_tool_case "${index}" "${name}" "${tool}" "${function}" "${out}" "${ref}" \
                "${same_git}"; then
                failures=$((failures + 1))
            fi
            continue
        fi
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
        if [ "${ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN}" = 1 ] \
            || { [ "${function}" = push_with_lease ] && [ "${ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN}" != 0 ]; } \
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
    if [ -z "${ORCHESTRATOR_PARITY_CMD:-}" ] && ! _git_writes_have_ten_bash; then
        printf '# %d cases of the writes with no bash version left out: ORCHESTRATOR_PARITY_CMD is not set\n' \
            "$(_git_writes_tool_only_count)" >&3
    fi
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
# (ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN, its default), with only the clean and the restore in dry run
# (ORCHESTRATOR_DOTNET_GIT_CLEAN_DRY_RUN, its default), and then in dry run, where the tool changes nothing and bash
# does every write it still has a bash version of; the writes with none are done by the tool, live, in every pass.
# Skipped when it is not set, as in CI, which has no tool on PATH.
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
# the file to write. Only a tree from before slice 90 of ~109 has the bash every case records.
@test "regenerate the git writes parity fixture when GIT_WRITES_PARITY_REGENERATE is set (#252)" {
    [ -n "${GIT_WRITES_PARITY_REGENERATE:-}" ] || skip "GIT_WRITES_PARITY_REGENERATE is not set"
    _git_writes_have_ten_bash || skip "the ten writes have no bash on this tree: regenerate on one before slice 90"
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
