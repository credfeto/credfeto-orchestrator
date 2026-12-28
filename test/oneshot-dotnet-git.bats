#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# The read-only lib/git queries (#252) always ask ORCHESTRATOR_CMD git (no switch and no git fallback since slice 79 of
# ~100): they take its answer when it gives one (exit 0, 1, 128 or 129) and, when it does not, warn and return their
# own "no answer" result, which each caller treats as a read that failed. These tests cover only that wiring, against
# the tool stub (test/tool_stub.bash); what each query answers is tested in C# (GitParityTests,
# test/fixtures/git-parity.json).

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# Stashes a change to the checkout's file.txt with the message $1
_stash_with() {
    printf '%s\n' "$1" >> "${REPO_WORK_DIR}/file.txt"
    git -C "${REPO_WORK_DIR}" add file.txt
    git -C "${REPO_WORK_DIR}" stash push -q -m "$1"
}

# A real clone on main, pushed to a local origin, which the tool stub's git stand-ins read. ensure_repo_current
# rewrites origin to the canonical SSH URL before fetching, so a global insteadOf rule points it back at the local
# remote and the fetch stays offline.
_setup_git_checkout() {
    REPO_WORK_DIR="${TEST_TMP}/work/repo"
    OWNER=org
    REPO=repo
    REPO_FULL=org/repo
    local remote_dir
    remote_dir=$(setup_local_git_remote)
    git config --global "url.${remote_dir}.insteadOf" "git@github.com:${OWNER}/${REPO}.git"
}

# The warning _git_tool_answers gives for query $1 and exit status $2
_no_answer() {
    printf '%s git %s gave no answer (exit %s)' "${ORCHESTRATOR_CMD}" "$1" "$2"
}

@test "oneshot has no ORCHESTRATOR_DOTNET_GIT switch, and nothing in oneshot or lib/ reads one (#252)" {
    run env -u ORCHESTRATOR_CMD ORCHESTRATOR_DOTNET_GIT=0 bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s" "${ORCHESTRATOR_DOTNET_GIT}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "0" ]
    run env -u ORCHESTRATOR_DOTNET_GIT -u ORCHESTRATOR_CMD bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s" "${ORCHESTRATOR_DOTNET_GIT-unset}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unset" ]
    run grep -rnw 'ORCHESTRATOR_DOTNET_GIT' "${REPO_ROOT}/oneshot" "${REPO_ROOT}/lib"
    [ "${status}" -eq 1 ]
}
