#!/usr/bin/env bats

# self-update (#2253): the service unit's self-update follows the commit the self-installed tool was built from, falls
# back to origin/main (with a log line naming why) when there is none to follow, and never moves the checkout
# backwards. Every test runs the real script against real git repositories and a stub tool that prints a --version.

load test_helper

SELF_UPDATE="${REPO_ROOT}/self-update"

setup() {
    setup_isolated_env
    unset ORCHESTRATOR_CMD ORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL
    CHECKOUT="${TEST_TMP}/checkout"
    REMOTE=$(setup_local_git_remote "${CHECKOUT}")
    TOOL="${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd"
}

teardown() {
    cleanup_stubs
}

# Pushes `count` new commits to the remote's main from a separate clone and prints their SHAs, oldest first
push_commits() {
    local count="$1" clone="${TEST_TMP}/pusher" i
    [ -d "${clone}" ] || {
        git clone -q "${REMOTE}" "${clone}"
        git -C "${clone}" config core.hooksPath /dev/null
    }
    git -C "${clone}" pull -q --ff-only origin main
    for ((i = 1; i <= count; i++)); do
        git -C "${clone}" -c commit.gpgsign=false -c user.email=t@example.com -c user.name=Test \
            commit -q --allow-empty -m "remote ${i}"
        git -C "${clone}" rev-parse HEAD
    done
    git -C "${clone}" push -q origin main
}

# Installs a stub self-installed tool whose --version prints $1 (and exits $2, default 0)
install_tool() {
    local version="$1" status="${2:-0}"
    mkdir -p "${TOOL%/*}"
    # shellcheck disable=SC2016  # $1 is the stub's own argument, written literally
    printf '#!/bin/bash\n[ "$1" = --version ] || exit 9\nprintf "%%s\\n" %q\nexit %s\n' "${version}" "${status}" > "${TOOL}"
    chmod +x "${TOOL}"
}

head_of() {
    git -C "${CHECKOUT}" rev-parse HEAD
}

# Three new commits on origin/main, fetched; prints them oldest first
three_remote_commits() {
    push_commits 3
    git -C "${CHECKOUT}" fetch -q origin
}

@test "self-update fast-forwards to the installed tool's commit, not the tip of origin/main, when main is ahead of it" {
    local commits
    mapfile -t commits < <(three_remote_commits)
    install_tool "0.0.10.4223-main+${commits[0]}"

    run "${SELF_UPDATE}" "${CHECKOUT}"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"self-update: fast-forwarding to the installed tool's commit ${commits[0]} (origin/main is 2 commit(s) ahead of it)"* ]]
    [ "$(head_of)" = "${commits[0]}" ]
}

@test "self-update fast-forwards to a newer tool's commit once it is installed" {
    local commits
    mapfile -t commits < <(three_remote_commits)
    install_tool "0.0.10.1-main+${commits[0]}"
    run "${SELF_UPDATE}" "${CHECKOUT}"
    [ "$(head_of)" = "${commits[0]}" ]

    install_tool "0.0.10.2-main+${commits[1]}"
    run "${SELF_UPDATE}" "${CHECKOUT}"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"fast-forwarding to the installed tool's commit ${commits[1]} (origin/main is 1 commit(s) ahead of it)"* ]]
    [ "$(head_of)" = "${commits[1]}" ]
}

@test "self-update merges nothing when HEAD is already at the installed tool's commit" {
    local commits
    mapfile -t commits < <(three_remote_commits)
    git -C "${CHECKOUT}" merge -q --ff-only "${commits[1]}"
    install_tool "0.0.10.1-main+${commits[1]}"

    run "${SELF_UPDATE}" "${CHECKOUT}"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"self-update: HEAD already contains the installed tool's commit ${commits[1]}: nothing to merge"* ]]
    [ "$(head_of)" = "${commits[1]}" ]
}

@test "self-update never moves the checkout backwards when HEAD is past the installed tool's commit" {
    local commits
    mapfile -t commits < <(three_remote_commits)
    git -C "${CHECKOUT}" merge -q --ff-only origin/main
    install_tool "0.0.10.1-main+${commits[0]}"

    run "${SELF_UPDATE}" "${CHECKOUT}"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"HEAD already contains the installed tool's commit ${commits[0]}: nothing to merge"* ]]
    [ "$(head_of)" = "${commits[2]}" ]
}

@test "self-update merges origin/main when ORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL is 0" {
    local commits
    mapfile -t commits < <(three_remote_commits)
    install_tool "0.0.10.1-main+${commits[0]}"

    ORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL=0 run "${SELF_UPDATE}" "${CHECKOUT}"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"self-update: merging origin/main: ORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL is 0"* ]]
    [ "$(head_of)" = "${commits[2]}" ]
}

@test "self-update follows the tool when ORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL is anything but 0" {
    local commits
    mapfile -t commits < <(three_remote_commits)
    install_tool "0.0.10.1-main+${commits[0]}"

    ORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL=1 run "${SELF_UPDATE}" "${CHECKOUT}"
    [ "${status}" -eq 0 ]
    [ "$(head_of)" = "${commits[0]}" ]
}

@test "self-update merges origin/main when the environment sets ORCHESTRATOR_CMD" {
    local commits
    mapfile -t commits < <(three_remote_commits)
    install_tool "0.0.10.1-main+${commits[0]}"

    ORCHESTRATOR_CMD="${TOOL}" run "${SELF_UPDATE}" "${CHECKOUT}"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"self-update: merging origin/main: ORCHESTRATOR_CMD is set by the environment"* ]]
    [ "$(head_of)" = "${commits[2]}" ]
}

@test "self-update merges origin/main when no tool is installed" {
    local commits
    mapfile -t commits < <(three_remote_commits)

    run "${SELF_UPDATE}" "${CHECKOUT}"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"self-update: merging origin/main: no self-installed tool at ${TOOL}"* ]]
    [ "$(head_of)" = "${commits[2]}" ]
}

@test "self-update merges origin/main when the installed tool is not executable" {
    local commits
    mapfile -t commits < <(three_remote_commits)
    install_tool "0.0.10.1-main+${commits[0]}"
    chmod -x "${TOOL}"

    run "${SELF_UPDATE}" "${CHECKOUT}"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"merging origin/main: no self-installed tool at ${TOOL}"* ]]
    [ "$(head_of)" = "${commits[2]}" ]
}

@test "self-update finds the tool under HOME/.local/state when XDG_STATE_HOME is unset" {
    local commits
    mapfile -t commits < <(three_remote_commits)
    local home_tool="${HOME}/.local/state/orchestrator/bin/current/Credfeto.Orchestrator.Cmd"
    install_tool "0.0.10.1-main+${commits[0]}"
    mkdir -p "${home_tool%/*}"
    mv "${TOOL}" "${home_tool}"

    run env -u XDG_STATE_HOME "${SELF_UPDATE}" "${CHECKOUT}"
    [ "${status}" -eq 0 ]
    [ "$(head_of)" = "${commits[0]}" ]
}

@test "self-update merges origin/main when the tool's --version names no commit" {
    local commits
    mapfile -t commits < <(three_remote_commits)
    install_tool "1.0.0"

    run "${SELF_UPDATE}" "${CHECKOUT}"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"self-update: merging origin/main: the self-installed tool's --version names no commit"* ]]
    [ "$(head_of)" = "${commits[2]}" ]
}

@test "self-update merges origin/main when the tool's --version has a short or extra-text commit" {
    local commits
    mapfile -t commits < <(three_remote_commits)

    install_tool "0.0.10.1-main+${commits[0]:0:12}"
    run "${SELF_UPDATE}" "${CHECKOUT}"
    [[ "${output}" == *"--version names no commit"* ]]

    install_tool "0.0.10.1-main+${commits[0]} extra"
    run "${SELF_UPDATE}" "${CHECKOUT}"
    [[ "${output}" == *"--version names no commit"* ]]
    [ "$(head_of)" = "${commits[2]}" ]
}

@test "self-update merges origin/main when the tool's --version fails" {
    local commits
    mapfile -t commits < <(three_remote_commits)
    install_tool "0.0.10.1-main+${commits[0]}" 1

    run "${SELF_UPDATE}" "${CHECKOUT}"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"merging origin/main: the self-installed tool's --version names no commit"* ]]
    [ "$(head_of)" = "${commits[2]}" ]
}

@test "self-update merges origin/main when the tool's commit is not in the checkout" {
    local commits missing="0123456789abcdef0123456789abcdef01234567"
    mapfile -t commits < <(three_remote_commits)
    install_tool "0.0.10.1-main+${missing}"

    run "${SELF_UPDATE}" "${CHECKOUT}"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"self-update: merging origin/main: the installed tool's commit ${missing} is not in this checkout"* ]]
    [ "$(head_of)" = "${commits[2]}" ]
}

@test "self-update merges origin/main when the tool's commit is not on origin/main" {
    local commits side clone="${TEST_TMP}/side"
    mapfile -t commits < <(three_remote_commits)
    git clone -q "${REMOTE}" "${clone}"
    git -C "${clone}" config core.hooksPath /dev/null
    git -C "${clone}" checkout -q -b feat/x
    git -C "${clone}" -c commit.gpgsign=false -c user.email=t@example.com -c user.name=Test \
        commit -q --allow-empty -m side
    side=$(git -C "${clone}" rev-parse HEAD)
    git -C "${clone}" push -q origin feat/x
    git -C "${CHECKOUT}" fetch -q origin
    install_tool "0.0.10.1-feat-x+${side}"

    run "${SELF_UPDATE}" "${CHECKOUT}"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"self-update: merging origin/main: the installed tool's commit ${side} is not on origin/main"* ]]
    [ "$(head_of)" = "${commits[2]}" ]
}

@test "self-update --print-target prints the tool's commit and moves nothing" {
    local commits before
    mapfile -t commits < <(three_remote_commits)
    install_tool "0.0.10.1-main+${commits[1]}"
    before=$(head_of)

    run "${SELF_UPDATE}" --print-target "${CHECKOUT}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "${commits[1]}" ]
    [ "$(head_of)" = "${before}" ]
}

@test "self-update --print-target prints the tool's commit when HEAD is already past it" {
    local commits
    mapfile -t commits < <(three_remote_commits)
    git -C "${CHECKOUT}" merge -q --ff-only origin/main
    install_tool "0.0.10.1-main+${commits[0]}"

    run "${SELF_UPDATE}" --print-target "${CHECKOUT}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "${commits[0]}" ]
}

@test "self-update --print-target prints origin/main on a fallback" {
    three_remote_commits > /dev/null

    run "${SELF_UPDATE}" --print-target "${CHECKOUT}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "origin/main" ]
}

@test "self-update refuses a missing checkout argument or an extra one with a usage line and exit 2" {
    run "${SELF_UPDATE}"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *"Usage: self-update [--print-target] <repo-dir>"* ]]

    run "${SELF_UPDATE}" --print-target
    [ "${status}" -eq 2 ]

    run "${SELF_UPDATE}" "${CHECKOUT}" extra
    [ "${status}" -eq 2 ]
}

@test "self-update retries the merge to the tool's commit after clearing a stale nested lock (#1298)" {
    local commits
    mapfile -t commits < <(three_remote_commits)
    install_tool "0.0.10.1-main+${commits[0]}"
    touch -d '-10 minutes' "${CHECKOUT}/.git/refs/heads/main.lock"

    run "${SELF_UPDATE}" "${CHECKOUT}"
    [ "${status}" -eq 0 ]
    [ ! -f "${CHECKOUT}/.git/refs/heads/main.lock" ]
    [ "$(head_of)" = "${commits[0]}" ]
}

@test "self-update leaves a fresh lock alone and fails, so a sibling unit's merge is not raced (#1298)" {
    local commits before
    mapfile -t commits < <(three_remote_commits)
    install_tool "0.0.10.1-main+${commits[0]}"
    touch "${CHECKOUT}/.git/refs/heads/main.lock"
    before=$(head_of)

    run "${SELF_UPDATE}" "${CHECKOUT}"
    [ "${status}" -ne 0 ]
    [ -f "${CHECKOUT}/.git/refs/heads/main.lock" ]
    [ "$(head_of)" = "${before}" ]
}

@test "self-update's tool path is lib/globals' installed binary" {
    local expected
    expected=$(
        export BASEDIR="${REPO_ROOT}" ONESHOT_DIR="${REPO_ROOT}"
        # shellcheck source=lib/globals disable=SC1091
        source "${REPO_ROOT}/lib/globals"
        printf '%s' "${ORCHESTRATOR_CMD_INSTALL_DIR}/current/${ORCHESTRATOR_CMD_BINARY}"
    )
    # shellcheck source=self-update disable=SC1091
    source "${SELF_UPDATE}"
    [ "$(self_update_tool_path)" = "${expected}" ]
    [ "${expected}" = "${TOOL}" ]
}

@test "self-update sourced defines its functions without running main" {
    # shellcheck source=self-update disable=SC1091
    run bash -c 'source "$1" && declare -F self_update_resolve self_update_merge main > /dev/null && printf ok' _ "${SELF_UPDATE}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "ok" ]
}
