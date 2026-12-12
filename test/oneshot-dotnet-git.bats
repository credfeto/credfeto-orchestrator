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

@test "each lib/git query hands its query and options to ORCHESTRATOR_CMD git, and a leftover ORCHESTRATOR_DOTNET_GIT=0 changes nothing (#252)" {
    tool_stub_answer 1 "" git
    ORCHESTRATOR_DOTNET_GIT=0
    REPO_WORK_DIR=/work/repo
    LC_ALL=""
    LC_CTYPE=C.UTF-8
    LANG=C
    checkout_head_sha 2> /dev/null || true
    checkout_current_branch 2> /dev/null || true
    checkout_has_uncommitted_changes 2> /dev/null || true
    origin_branch_exists "feat/1-x" 2> /dev/null || true
    git_commits_behind /other HEAD origin/main 2> /dev/null || true
    mkdir -p "${TEST_TMP}/stale/.git"
    REPO_WORK_DIR="${TEST_TMP}/stale"
    find_stale_issue_branch 12 2> /dev/null || true
    REPO_WORK_DIR=/work/repo
    checkout_porcelain_status 2> /dev/null || true
    checkout_changed_file_count 2> /dev/null || true
    checkout_stash_head 2> /dev/null || true
    autostashes_beyond_keep a-prefix 20 2> /dev/null || true
    LC_ALL=POSIX
    autostashes_beyond_keep a-prefix 20 2> /dev/null || true
    unset LC_ALL LC_CTYPE LANG
    REPO_WORK_DIR="${TEST_TMP}/stale"
    find_stale_issue_branch 13 2> /dev/null || true
    [ "$(tool_stub_calls)" = "git head-sha --repo /work/repo
git current-branch --repo /work/repo
git uncommitted-changes --repo /work/repo
git origin-branch-exists --repo /work/repo --branch feat/1-x
git commits-behind --repo /other --ref HEAD --upstream origin/main
git stale-issue-branch --repo ${TEST_TMP}/stale --issue 12 --ctype C.UTF-8 --collate C
git porcelain-status --repo /work/repo
git changed-file-count --repo /work/repo
git stash-head --repo /work/repo
git autostashes-beyond-keep --repo /work/repo --prefix a-prefix --keep 20 --ctype C.UTF-8 --collate C
git autostashes-beyond-keep --repo /work/repo --prefix a-prefix --keep 20 --ctype POSIX --collate POSIX
git stale-issue-branch --repo ${TEST_TMP}/stale --issue 13 --ctype  --collate " ]
}

@test "the locale goes to the tool as its own --ctype and --collate arguments, empty when none is set (#252)" {
    tool_stub_answer_run 'printf "%s|" "$@"' git autostashes-beyond-keep
    REPO_WORK_DIR="/work/my repo"
    unset LC_ALL LC_CTYPE LANG
    [ "$(autostashes_beyond_keep orchestrator-autostash 3)" = "git|autostashes-beyond-keep|--repo|/work/my repo|--prefix|orchestrator-autostash|--keep|3|--ctype||--collate||" ]
    LC_CTYPE=C.UTF-8 LC_COLLATE=en_US.UTF-8
    [ "$(autostashes_beyond_keep orchestrator-autostash 3)" = "git|autostashes-beyond-keep|--repo|/work/my repo|--prefix|orchestrator-autostash|--keep|3|--ctype|C.UTF-8|--collate|en_US.UTF-8|" ]
    LANG=en_GB.UTF-8 LC_ALL=C
    [ "$(autostashes_beyond_keep orchestrator-autostash 3)" = "git|autostashes-beyond-keep|--repo|/work/my repo|--prefix|orchestrator-autostash|--keep|3|--ctype|C|--collate|C|" ]
}

@test "a query prints the tool's answer byte for byte, trailing newlines kept, and returns its status (#252)" {
    REPO_WORK_DIR=/work/repo
    local text
    tool_stub_answer 0 $'feat/1\n\n' git current-branch
    text=$(
        checkout_current_branch 2> /dev/null
        printf x
    )
    [ "${text}" = $'feat/1\n\nx' ]
    tool_stub_answer 128 "" git head-sha
    run --separate-stderr checkout_head_sha
    [ "${status}" -eq 128 ]
    [ "${output}" = "" ]
    [ "${stderr}" = "" ]
    tool_stub_answer 129 "" git origin-branch-exists
    run --separate-stderr origin_branch_exists main
    [ "${status}" -eq 129 ]
    tool_stub_answer 0 "" git uncommitted-changes
    run --separate-stderr checkout_has_uncommitted_changes
    [ "${status}" -eq 0 ]
    tool_stub_answer 1 "" git uncommitted-changes
    run --separate-stderr checkout_has_uncommitted_changes
    [ "${status}" -eq 1 ]
    tool_stub_answer 0 "3" git commits-behind
    [ "$(git_commits_behind /r HEAD origin/main)" = 3 ]
    tool_stub_answer 0 $'7\n' git changed-file-count
    text=$(
        checkout_changed_file_count
        printf x
    )
    [ "${text}" = $'7\nx' ]
    tool_stub_answer 1 "" git stash-head
    run --separate-stderr checkout_stash_head
    [ "${status}" -eq 1 ]
    [ "${stderr}" = "" ]
}

@test "the quiet queries hide the tool's stderr, as their git stderr is hidden, and the others pass it through (#252)" {
    REPO_WORK_DIR=/work/repo
    tool_stub_answer_run 'printf "tool stderr\n" >&2; printf x' git
    run --separate-stderr checkout_head_sha
    [ "${stderr}" = "" ]
    run --separate-stderr origin_branch_exists main
    [ "${stderr}" = "" ]
    run --separate-stderr git_commits_behind /r HEAD origin/main
    [ "${stderr}" = "" ]
    run --separate-stderr checkout_porcelain_status
    [ "${stderr}" = "" ]
    run --separate-stderr checkout_changed_file_count
    [ "${stderr}" = "" ]
    run --separate-stderr checkout_stash_head
    [ "${stderr}" = "" ]
    run --separate-stderr autostashes_beyond_keep orchestrator-autostash 20
    [ "${stderr}" = "" ]
    mkdir -p "${TEST_TMP}/stale/.git"
    REPO_WORK_DIR="${TEST_TMP}/stale"
    run --separate-stderr find_stale_issue_branch 12
    [ "${stderr}" = "" ]
    run --separate-stderr checkout_current_branch
    [ "${stderr}" = "tool stderr" ]
    run --separate-stderr checkout_has_uncommitted_changes
    [ "${stderr}" = "tool stderr" ]
}

@test "with no answer from ORCHESTRATOR_CMD, each query warns and returns its own failed-read result, never running git (#252)" {
    _setup_git_checkout
    make_stub git 'printf "git ran\n" >> "${TEST_TMP}/git_ran"; exit 0'
    hash -r
    mkdir -p "${TEST_TMP}/stale/.git"
    local exit_code
    for exit_code in 2 3 125 130; do
        tool_stub_answer "${exit_code}" "wrong" git
        run --separate-stderr checkout_current_branch
        [ "${status}" -eq 2 ]
        [ "${output}" = "" ]
        [[ "${stderr}" == *"$(_no_answer current-branch "${exit_code}")"* ]]
        run --separate-stderr checkout_has_uncommitted_changes
        [ "${status}" -eq 2 ]
        [[ "${stderr}" == *"$(_no_answer uncommitted-changes "${exit_code}")"* ]]
        run --separate-stderr origin_branch_exists main
        [ "${status}" -eq 2 ]
        [[ "${stderr}" == *"$(_no_answer origin-branch-exists "${exit_code}")"* ]]
        run --separate-stderr checkout_porcelain_status
        [ "${status}" -eq 2 ]
        [ "${output}" = "" ]
        [[ "${stderr}" == *"$(_no_answer porcelain-status "${exit_code}")"* ]]
        run --separate-stderr checkout_changed_file_count
        [ "${status}" -eq 1 ]
        [ "${output}" = "" ]
        [[ "${stderr}" == *"$(_no_answer changed-file-count "${exit_code}")"* ]]
        run --separate-stderr checkout_stash_head
        [ "${status}" -eq 2 ]
        [ "${output}" = "" ]
        [[ "${stderr}" == *"$(_no_answer stash-head "${exit_code}")"* ]]
        run --separate-stderr autostashes_beyond_keep orchestrator-autostash 0
        [ "${status}" -eq 1 ]
        [ "${output}" = "" ]
        [[ "${stderr}" == *"$(_no_answer autostashes-beyond-keep "${exit_code}")"* ]]
        run --separate-stderr checkout_head_sha
        [ "${status}" -eq 1 ]
        [ "${output}" = "" ]
        [[ "${stderr}" == *"$(_no_answer head-sha "${exit_code}")"* ]]
        run --separate-stderr git_commits_behind "${REPO_WORK_DIR}" HEAD origin/main
        [ "${status}" -eq 1 ]
        [ "${output}" = "" ]
        [[ "${stderr}" == *"$(_no_answer commits-behind "${exit_code}")"* ]]
        REPO_WORK_DIR="${TEST_TMP}/stale" run --separate-stderr find_stale_issue_branch 12
        [ "${status}" -eq 1 ]
        [ "${output}" = "" ]
        [[ "${stderr}" == *"$(_no_answer stale-issue-branch "${exit_code}")"* ]]
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr git_commits_behind "${REPO_WORK_DIR}" HEAD origin/main
    [ "${status}" -eq 1 ]
    [ "${output}" = "" ]
    [[ "${stderr}" == *"no-such-tool git commits-behind gave no answer (exit 127)"* ]]
    run --separate-stderr checkout_current_branch
    [ "${status}" -eq 2 ]
    [[ "${stderr}" == *"no-such-tool git current-branch gave no answer (exit 127)"* ]]
    [ ! -f "${TEST_TMP}/git_ran" ]
}

@test "find_stale_issue_branch asks nothing for a repository that was never cloned (#252)" {
    REPO_WORK_DIR="${TEST_TMP}/never-cloned"
    run find_stale_issue_branch 12
    [ "${status}" -eq 1 ]
    [ "$(tool_stub_call_count git)" = 0 ]
}

@test "ensure_repo_current skips the item (3) when the branch the checkout is on cannot be read (#252)" {
    _setup_git_checkout
    git -C "${REPO_WORK_DIR}" checkout -q -b other
    tool_stub_answer 3 "" git current-branch
    run ensure_repo_current
    [ "${status}" -eq 3 ]
    [[ "${output}" == *"$(_no_answer current-branch 3)"* ]]
    [[ "${output}" == *"Could not read which branch the checkout for org/repo is on"* ]]
    # Not taken for a detached HEAD: the checkout stays where it was
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = other ]
    # git's own failure (128) is no branch either
    tool_stub_answer 128 "" git current-branch
    run ensure_repo_current
    [ "${status}" -eq 3 ]
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = other ]
}

@test "ensure_repo_current skips the item (3) when whether the checkout has uncommitted changes cannot be read (#252)" {
    _setup_git_checkout
    git -C "${REPO_WORK_DIR}" checkout -q -b other
    tool_stub_answer 125 "" git uncommitted-changes
    DIRTY_BRANCH=""
    local rc=0
    ensure_repo_current > "${TEST_TMP}/out" 2>&1 || rc=$?
    [ "${rc}" -eq 3 ]
    [ "${DIRTY_BRANCH}" = "" ]
    grep -qF "$(_no_answer uncommitted-changes 125)" "${TEST_TMP}/out"
    grep -qF "Could not read whether the checkout for org/repo has uncommitted changes" "${TEST_TMP}/out"
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = other ]
    # The answers the tool gives still lead where they did: 0 is dirty (1), 1 is clean (back on main)
    tool_stub_answer 0 "" git uncommitted-changes
    rc=0
    ensure_repo_current > /dev/null 2>&1 || rc=$?
    [ "${rc}" -eq 1 ]
    [ "${DIRTY_BRANCH}" = other ]
    tool_stub_answer 1 "" git uncommitted-changes
    run ensure_repo_current
    [ "${status}" -eq 0 ]
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = main ]
}

@test "checkout_item_branch says a branch is missing from origin only when the tool says so, and could not read it otherwise (#252)" {
    _setup_git_checkout
    git -C "${REPO_WORK_DIR}" checkout -q -b other
    tool_stub_answer 0 $'main\n' git current-branch
    # The tool says the checkout is on main, so no checkout is made
    checkout_item_branch main 2> /dev/null
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = other ]
    tool_stub_answer 1 "" git origin-branch-exists
    run checkout_item_branch main-copy
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"Branch 'main-copy' does not exist on origin for org/repo"* ]]
    [[ "${output}" != *"Could not read"* ]]
    local exit_code
    for exit_code in 128 3; do
        tool_stub_answer "${exit_code}" "" git origin-branch-exists
        run checkout_item_branch main-copy
        [ "${status}" -eq 1 ]
        [[ "${output}" == *"Could not read whether branch 'main-copy' exists on origin for org/repo"* ]]
        [[ "${output}" != *"does not exist"* ]]
    done
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = other ]
    [ "$(tool_stub_call_count git origin-branch-exists --repo "${REPO_WORK_DIR}" --branch main-copy)" = 3 ]
}

@test "recover_orphaned_branch discards an orphaned branch only when the tool says origin lacks it, listing its porcelain status first (#252)" {
    _setup_git_checkout
    git -C "${REPO_WORK_DIR}" checkout -q -b gone
    printf 'dirty\n' > "${REPO_WORK_DIR}/dirty.txt"
    tool_stub_answer 1 "" git origin-branch-exists
    tool_stub_answer 0 $' M from-the-tool.txt\n\n' git porcelain-status
    run recover_orphaned_branch
    [ "${status}" -eq 0 ]
    [[ "${output}" == *$'Files affected:\n M from-the-tool.txt'* ]]
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = main ]
}

@test "recover_orphaned_branch leaves the checkout alone when origin's branch cannot be read, git's 128 included (#252)" {
    _setup_git_checkout
    git -C "${REPO_WORK_DIR}" checkout -q -b gone
    printf 'dirty\n' > "${REPO_WORK_DIR}/dirty.txt"
    local exit_code
    for exit_code in 128 129 2 3 125; do
        tool_stub_answer "${exit_code}" "" git origin-branch-exists
        run recover_orphaned_branch
        [ "${status}" -eq 1 ]
        [[ "${output}" == *"Could not read whether branch 'gone' for org/repo still exists on origin"* ]]
        [[ "${output}" != *"returning to main"* ]]
        [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = gone ]
        [ -f "${REPO_WORK_DIR}/dirty.txt" ]
    done
    [ "$(tool_stub_call_count git porcelain-status)" = 0 ]
    # A branch origin has is no orphan
    tool_stub_answer 0 "" git origin-branch-exists
    run recover_orphaned_branch
    [ "${status}" -eq 1 ]
    [ "${output}" = "" ]
}

@test "recover_orphaned_branch leaves the checkout alone when its uncommitted changes cannot be listed (#252)" {
    _setup_git_checkout
    git -C "${REPO_WORK_DIR}" checkout -q -b gone
    printf 'dirty\n' > "${REPO_WORK_DIR}/dirty.txt"
    tool_stub_answer 1 "" git origin-branch-exists
    local exit_code
    for exit_code in 128 3; do
        tool_stub_answer "${exit_code}" "" git porcelain-status
        run recover_orphaned_branch
        [ "${status}" -eq 1 ]
        [[ "${output}" == *"Could not list the uncommitted changes on orphaned branch 'gone' for org/repo"* ]]
        [[ "${output}" != *"returning to main"* ]]
        [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = gone ]
        [ -f "${REPO_WORK_DIR}/dirty.txt" ]
    done
}

@test "autostash_dirty_checkout reports the tool's file count, or an unknown number when it gives none (#252)" {
    _setup_git_checkout
    printf 'new\n' > "${REPO_WORK_DIR}/new.txt"
    tool_stub_answer 0 $'7\n' git changed-file-count
    run autostash_dirty_checkout main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Stashed 7 uncommitted file(s) on 'main'"* ]]
    [ -z "$(git -C "${REPO_WORK_DIR}" status --porcelain)" ]
    printf 'again\n' > "${REPO_WORK_DIR}/new.txt"
    tool_stub_answer 3 "" git changed-file-count
    run autostash_dirty_checkout main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Stashed an unknown number of uncommitted file(s) on 'main'"* ]]
    [ "$(git -C "${REPO_WORK_DIR}" stash list | wc -l)" -eq 2 ]
}

@test "autostash_dirty_checkout stashes nothing when the stash head before it cannot be read (#252)" {
    _setup_git_checkout
    printf 'new\n' > "${REPO_WORK_DIR}/new.txt"
    local exit_code
    for exit_code in 128 2 125; do
        tool_stub_answer "${exit_code}" "" git stash-head
        run autostash_dirty_checkout main
        [ "${status}" -eq 1 ]
        [[ "${output}" == *"Could not read the stash of the checkout for org/repo, so the uncommitted changes on 'main' are not stashed"* ]]
        [ -f "${REPO_WORK_DIR}/new.txt" ]
        [ -z "$(git -C "${REPO_WORK_DIR}" stash list)" ]
    done
}

@test "prune_autostashes drops what the tool lists, in the tool's order, and nothing when it gives no answer (#252)" {
    _setup_git_checkout
    local i
    for i in 1 2 3; do
        _stash_with "orchestrator-autostash main ${i}: dirty tree on unowned branch"
    done
    AUTOSTASH_KEEP=7
    tool_stub_answer 3 "" git autostashes-beyond-keep
    run prune_autostashes
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"$(_no_answer autostashes-beyond-keep 3)"* ]]
    [[ "${output}" != *"Dropped"* ]]
    [ "$(git -C "${REPO_WORK_DIR}" stash list | wc -l)" -eq 3 ]
    tool_stub_answer 0 $'stash@{2}\tOn main: from the tool a\nstash@{1}\tOn main: from the tool b\n' git autostashes-beyond-keep
    run prune_autostashes
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Dropped old autostash stash@{2} for org/repo (keeping the newest 7): from the tool a"* ]]
    [[ "${output}" == *"Dropped old autostash stash@{1} for org/repo (keeping the newest 7): from the tool b"* ]]
    [ "$(git -C "${REPO_WORK_DIR}" stash list --format=%gs)" = "On main: orchestrator-autostash main 3: dirty tree on unowned branch" ]
    [ "$(tool_stub_call_count git autostashes-beyond-keep --repo "${REPO_WORK_DIR}" --prefix orchestrator-autostash --keep 7)" = 2 ]
}

@test "the tool stub's git stand-ins answer from a real checkout as the queries did in bash (#252)" {
    _setup_git_checkout
    [ "$(checkout_current_branch)" = main ]
    run checkout_has_uncommitted_changes
    [ "${status}" -eq 1 ]
    origin_branch_exists main
    run origin_branch_exists no-such-branch
    [ "${status}" -eq 1 ]
    [ "$(checkout_head_sha)" = "$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)" ]
    [ "$(git_commits_behind "${REPO_WORK_DIR}" HEAD origin/main)" = 0 ]
    run find_stale_issue_branch 12
    [ "${status}" -eq 1 ]
    git -C "${REPO_WORK_DIR}" checkout -q -b fix/12-thing
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit -q --allow-empty -m work
    git -C "${REPO_WORK_DIR}" push -q origin fix/12-thing 2> /dev/null
    [ "$(find_stale_issue_branch 12)" = fix/12-thing ]
    git -C "${REPO_WORK_DIR}" checkout -q main
    printf 'new\n' > "${REPO_WORK_DIR}/new.txt"
    [ "$(checkout_porcelain_status)" = "?? new.txt" ]
    [ "$(checkout_changed_file_count)" = 1 ]
    run checkout_stash_head
    [ "${status}" -eq 1 ]
    _stash_with "orchestrator-autostash main old: dirty tree on unowned branch"
    _stash_with "orchestrator-autostash main new: dirty tree on unowned branch"
    [ "$(checkout_stash_head)" = "$(git -C "${REPO_WORK_DIR}" rev-parse refs/stash)" ]
    [ "$(autostashes_beyond_keep orchestrator-autostash 1)" = $'stash@{1}\tOn main: orchestrator-autostash main old: dirty tree on unowned branch' ]
}
