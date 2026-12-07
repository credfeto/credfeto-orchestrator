#!/usr/bin/env bats
# shellcheck disable=SC2154  # stderr is set by run --separate-stderr

# The image's global pre-push guard (#2142): a push, forced or not, that would throw away commits the remote branch has
# is refused, whoever runs it (raw git or the git MCP's push tool, which pushes with git and its hooks).

bats_require_minimum_version 1.5.0

load test_helper

GUARD="${REPO_ROOT}/containers/base/development-full/scripts/push-keeps-remote-commits"
SHIM="${REPO_ROOT}/containers/base/development-full/git-hooks/pre-push"
DOCKERFILE="${REPO_ROOT}/containers/base/development-full/Dockerfile"

setup() {
    setup_isolated_env
    REMOTE="${TEST_TMP}/remote.git"
    WORK="${TEST_TMP}/work"
    OTHER="${TEST_TMP}/other"
    HOOKS="${TEST_TMP}/hooks"
    mkdir -p "${HOOKS}"
    # A hooks directory whose pre-push is just the guard, so the push runs it as the image's shim would.
    printf '#!/bin/bash\nexec "%s" "$@"\n' "${GUARD}" > "${HOOKS}/pre-push"
    chmod 755 "${HOOKS}/pre-push"

    git init -q --bare "${REMOTE}"
    git -C "${REMOTE}" symbolic-ref HEAD refs/heads/main
    _clone "${WORK}" "${HOOKS}"
    git -C "${WORK}" -c commit.gpgsign=false commit -q --allow-empty -m init
    git -C "${WORK}" push -q origin main
    git -C "${WORK}" checkout -q -b feat/1-x
    git -C "${WORK}" -c commit.gpgsign=false commit -q --allow-empty -m mine
    git -C "${WORK}" push -q -u origin feat/1-x
    # Someone else's clone, without the guard, to push to the branch behind this checkout's back
    _clone "${OTHER}" /dev/null
}

teardown() {
    cleanup_stubs
}

_clone() {
    git clone -q "${REMOTE}" "$1"
    git -C "$1" config user.email "test@example.com"
    git -C "$1" config user.name "Test"
    git -C "$1" config core.hooksPath "$2"
}

# Pushes a new commit to feat/1-x from the other clone and prints the remote's new head
_someone_else_pushes() {
    git -C "${OTHER}" fetch -q origin
    git -C "${OTHER}" checkout -q -B feat/1-x origin/feat/1-x
    git -C "${OTHER}" -c commit.gpgsign=false commit -q --allow-empty -m "theirs"
    git -C "${OTHER}" push -q origin feat/1-x
    git -C "${REMOTE}" rev-parse refs/heads/feat/1-x
}

@test "a force-push from a stale branch is refused and the remote keeps the other commit, even after a fetch makes the lease hold (#2142)" {
    local theirs
    theirs=$(_someone_else_pushes)
    # What the agent did: fetch (which moves origin/feat/1-x, so the lease holds), rebase its stale copy, force-push.
    git -C "${WORK}" fetch -q origin
    git -C "${WORK}" -c commit.gpgsign=false commit -q --allow-empty -m "more of mine"
    run --separate-stderr git -C "${WORK}" push --force-with-lease origin feat/1-x
    [ "${status}" -ne 0 ]
    [[ "${stderr}" == *"Push refused: feat/1-x on the remote is at ${theirs:0:12}"* ]]
    [[ "${stderr}" == *"git rebase origin/feat/1-x"* ]]
    [ "$(git -C "${REMOTE}" rev-parse refs/heads/feat/1-x)" = "${theirs}" ]
}

@test "a plain --force push from a stale branch is refused too (#2142)" {
    local theirs
    theirs=$(_someone_else_pushes)
    run --separate-stderr git -C "${WORK}" push --force origin feat/1-x
    [ "${status}" -ne 0 ]
    [[ "${stderr}" == *"Push refused"* ]]
    [ "$(git -C "${REMOTE}" rev-parse refs/heads/feat/1-x)" = "${theirs}" ]
}

@test "after rebasing onto the remote branch the force-push goes through and keeps the other commit (#2142)" {
    local theirs
    theirs=$(_someone_else_pushes)
    git -C "${WORK}" -c commit.gpgsign=false commit -q --allow-empty -m "more of mine"
    git -C "${WORK}" fetch -q origin
    git -C "${WORK}" rebase -q origin/feat/1-x
    run git -C "${WORK}" push --force-with-lease origin feat/1-x
    [ "${status}" -eq 0 ]
    git -C "${REMOTE}" merge-base --is-ancestor "${theirs}" refs/heads/feat/1-x
}

@test "a force-push after rebasing onto a moved main, with nothing new on the branch, goes through (#2142)" {
    git -C "${OTHER}" -c commit.gpgsign=false commit -q --allow-empty -m "main moves"
    git -C "${OTHER}" push -q origin main
    git -C "${WORK}" fetch -q origin
    git -C "${WORK}" rebase -q origin/main
    run git -C "${WORK}" push --force-with-lease origin feat/1-x
    [ "${status}" -eq 0 ]
    [ "$(git -C "${REMOTE}" rev-parse refs/heads/feat/1-x)" = "$(git -C "${WORK}" rev-parse HEAD)" ]
}

@test "a new branch and a branch deletion are let through (#2142)" {
    git -C "${WORK}" checkout -q -b feat/2-y
    run git -C "${WORK}" push -q origin feat/2-y
    [ "${status}" -eq 0 ]
    run git -C "${WORK}" push -q origin --delete feat/2-y
    [ "${status}" -eq 0 ]
    run git -C "${REMOTE}" rev-parse --verify -q refs/heads/feat/2-y
    [ "${status}" -ne 0 ]
}

@test "the guard refuses when the remote head is a commit it doesn't have, and reads every ref line (#2142)" {
    local head missing=0123456789abcdef0123456789abcdef01234567
    head=$(git -C "${WORK}" rev-parse HEAD)
    cd "${WORK}"
    run --separate-stderr "${GUARD}" origin "${REMOTE}" <<< "refs/heads/feat/1-x ${head} refs/heads/feat/1-x ${head}
refs/heads/feat/1-x ${head} refs/heads/other ${missing}"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"other on the remote is at 0123456789ab"* ]]
    [[ "${stderr}" != *"feat/1-x on the remote"* ]]
}

@test "the guard passes an empty ref list (#2142)" {
    cd "${WORK}"
    run "${GUARD}" origin "${REMOTE}" < /dev/null
    [ "${status}" -eq 0 ]
}

@test "the image's pre-push shim runs the guard on the refs before the pre-commit repository's hook (#2142)" {
    grep -qF '| /usr/local/bin/push-keeps-remote-commits "$@"' "${SHIM}"
    grep -qF '| exec /opt/pre-commit/src/hooks/pre-push "$@"' "${SHIM}"
    grep -qF 'COPY --chown=root:root --chmod=0755 scripts/push-keeps-remote-commits /usr/local/bin/push-keeps-remote-commits' "${DOCKERFILE}"
    grep -qF 'COPY --chown=root:root --chmod=0755 git-hooks/pre-push /opt/git-global-hooks/pre-push' "${DOCKERFILE}"
    grep -qF 'test -x /usr/local/bin/push-keeps-remote-commits' "${DOCKERFILE}"
}
