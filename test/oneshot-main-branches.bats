#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# Set by set_repo_context (lib/git) through source_oneshot; declared so shellcheck, which does not follow load, sees them
declare -g OWNER REPO

# --- recover_orphaned_branch unit tests ----------------------------------------

# Regression guard for the tests below (#1169 incident): they exercise real git
# plumbing (clone/commit/push/rebase) against a local bare "remote" fixture using the
# real git binary rather than a stub. If REPO_WORK_DIR or a remote URL were ever
# misresolved for any reason, the only acceptable failure mode is the git command
# failing fast — never a real network call reaching a real remote. Confirms
# setup_isolated_env's GIT_ALLOW_PROTOCOL=file guard actually blocks a non-file
# transport before any test below is trusted to run "push origin" for real.
@test "setup_isolated_env blocks git push over ssh/https (fail-closed network guard)" {
    local scratch_repo="${TEST_TMP}/scratch-repo"
    git init -q "${scratch_repo}"
    git -C "${scratch_repo}" config core.hooksPath /dev/null
    git -C "${scratch_repo}" remote add origin "git@github.com:credfeto/credfeto-orchestrator.git"
    printf 'x\n' > "${scratch_repo}/f"
    git -C "${scratch_repo}" add f
    git -C "${scratch_repo}" -c commit.gpgsign=false -c user.email=t@example.com -c user.name=Test commit -q -m init

    run git -C "${scratch_repo}" push origin HEAD:refs/heads/should-never-reach-a-real-remote
    [ "${status}" -ne 0 ]
    [[ "${output}" == *"transport 'ssh' not allowed"* ]]
}

# Regression guard (#1185 incident): a git command run with -C (or cwd) pointed at a directory
# nested inside this real repo but WITHOUT its own .git (e.g. make_repo_fixture_dir's
# test/.fixture.XXXXXX) must never silently discover and operate on this repo's real .git by
# walking up parent directories — that let a stripped-down test session run real
# `git switch main` against the enclosing repo on every loop iteration for hours. Confirms
# setup_isolated_env's GIT_CEILING_DIRECTORIES=REPO_ROOT guard actually stops the walk.
@test "setup_isolated_env blocks git repo-discovery from escaping a fixture into the real repo" {
    local fixture_dir="${REPO_ROOT}/test/.fixture.ceiling-guard-$$"
    mkdir -p "${fixture_dir}"
    REPO_FIXTURE_DIRS+=("${fixture_dir}")

    run git -C "${fixture_dir}" rev-parse --show-toplevel
    [ "${status}" -ne 0 ]
    [[ "${output}" == *"not a git repository"* ]]
}

# Sets up a local bare "remote" and clones it into REPO_WORK_DIR so that
# recover_orphaned_branch can perform real git operations without network calls.
@test "recover_orphaned_branch returns 1 when repo directory does not exist" {
    REPO_WORK_DIR="${TEST_TMP}/nonexistent/repo"
    run recover_orphaned_branch
    [ "${status}" -eq 1 ]
}

@test "recover_orphaned_branch returns 1 when repo is on main" {
    setup_local_git_remote >/dev/null
    run recover_orphaned_branch
    [ "${status}" -eq 1 ]
}

@test "recover_orphaned_branch returns 1 when branch still exists on remote" {
    local remote_dir
    remote_dir=$(setup_local_git_remote)
    git -C "${REPO_WORK_DIR}" checkout -b feature/active >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit --allow-empty -m "work" >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" push origin feature/active >/dev/null 2>&1

    run recover_orphaned_branch
    [ "${status}" -eq 1 ]

    local current_branch
    current_branch=$(git -C "${REPO_WORK_DIR}" branch --show-current)
    [ "${current_branch}" = "feature/active" ]
}

@test "recover_orphaned_branch returns 0 and resets to main when branch is gone from remote" {
    local remote_dir
    remote_dir=$(setup_local_git_remote)
    git -C "${REPO_WORK_DIR}" checkout -b feature/merged >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit --allow-empty -m "work" >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" push origin feature/merged >/dev/null 2>&1
    git -C "${remote_dir}" branch -D feature/merged >/dev/null 2>&1

    run recover_orphaned_branch
    [ "${status}" -eq 0 ]

    local current_branch
    current_branch=$(git -C "${REPO_WORK_DIR}" branch --show-current)
    [ "${current_branch}" = "main" ]
}

@test "recover_orphaned_branch does not warn about discarded work when the tree is clean (#1281)" {
    # Regression guard: the #1281 discard-visibility warning must only fire when there is
    # actually something about to be lost — the overwhelmingly common case (a branch merged and
    # deleted, working tree clean) must stay exactly as quiet as before.
    local remote_dir
    remote_dir=$(setup_local_git_remote)
    git -C "${REPO_WORK_DIR}" checkout -b feature/clean-merged >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit --allow-empty -m "work" >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" push origin feature/clean-merged >/dev/null 2>&1
    git -C "${remote_dir}" branch -D feature/clean-merged >/dev/null 2>&1

    run recover_orphaned_branch
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"uncommitted changes"* ]]
}

@test "recover_orphaned_branch output warns about the orphaned branch name" {
    local remote_dir
    remote_dir=$(setup_local_git_remote)
    git -C "${REPO_WORK_DIR}" checkout -b feature/gone >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit --allow-empty -m "work" >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" push origin feature/gone >/dev/null 2>&1
    git -C "${remote_dir}" branch -D feature/gone >/dev/null 2>&1

    run recover_orphaned_branch
    [[ "${output}" == *"feature/gone"* ]]
    [[ "${output}" == *"no longer exists on origin"* ]]
}

@test "recover_orphaned_branch returns 0 and resets to main when branch is gone from remote and working tree has unstaged changes" {
    local remote_dir
    remote_dir=$(setup_local_git_remote)
    git -C "${REPO_WORK_DIR}" checkout -b feature/dirty >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit --allow-empty -m "work" >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" push origin feature/dirty >/dev/null 2>&1
    git -C "${remote_dir}" branch -D feature/dirty >/dev/null 2>&1
    printf 'unstaged change\n' >> "${REPO_WORK_DIR}/CHANGELOG.md"

    run recover_orphaned_branch
    [ "${status}" -eq 0 ]

    local current_branch
    current_branch=$(git -C "${REPO_WORK_DIR}" branch --show-current)
    [ "${current_branch}" = "main" ]
}

@test "recover_orphaned_branch warns before discarding uncommitted changes on an orphaned branch (#1281)" {
    # The actual silent-discard mechanism #1281 documents: checkout -f below has no dirty-tree
    # check of its own, so a session whose commit never landed (e.g. its backgrounding attempt
    # was denied and misread as still running) loses real work with no trace. This asserts the
    # trace now exists — the branch name, the reason, and the affected file are all named.
    local remote_dir
    remote_dir=$(setup_local_git_remote)
    git -C "${REPO_WORK_DIR}" checkout -b feature/dirty-warned >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit --allow-empty -m "work" >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" push origin feature/dirty-warned >/dev/null 2>&1
    git -C "${remote_dir}" branch -D feature/dirty-warned >/dev/null 2>&1
    printf 'unstaged change\n' >> "${REPO_WORK_DIR}/CHANGELOG.md"

    run recover_orphaned_branch
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"feature/dirty-warned"* ]]
    [[ "${output}" == *"uncommitted changes"* ]]
    [[ "${output}" == *"CHANGELOG.md"* ]]
}

@test "recover_orphaned_branch warns before discarding an untracked (never-added) file on an orphaned branch (#1281)" {
    local remote_dir
    remote_dir=$(setup_local_git_remote)
    git -C "${REPO_WORK_DIR}" checkout -b feature/untracked-warned >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit --allow-empty -m "work" >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" push origin feature/untracked-warned >/dev/null 2>&1
    git -C "${remote_dir}" branch -D feature/untracked-warned >/dev/null 2>&1
    printf 'new file\n' > "${REPO_WORK_DIR}/new-untracked-file.txt"

    run recover_orphaned_branch
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"uncommitted changes"* ]]
    [[ "${output}" == *"new-untracked-file.txt"* ]]
}

# --- ensure_repo_current: return to main before every item (#1909) -------------

# Real git against a local bare remote. ensure_repo_current rewrites origin to the canonical SSH
# URL before fetching, so a global insteadOf rule in the isolated HOME (clean_local_git_url_rewrites
# clears only --local rules) points that URL back at the local remote and the fetch stays offline.
setup_ensure_repo_current_remote() {
    local remote_dir
    remote_dir=$(setup_local_git_remote)
    git config --global "url.${remote_dir}.insteadOf" "git@github.com:${OWNER}/${REPO}.git"
    printf '%s\n' "${remote_dir}"
}

@test "ensure_repo_current returns a clean checkout on a branch still live on origin to main (#1909)" {
    local remote_dir
    remote_dir=$(setup_ensure_repo_current_remote)
    git -C "${REPO_WORK_DIR}" checkout -b feature/sdk-bump > /dev/null 2>&1
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit --allow-empty -m "work" > /dev/null 2>&1
    git -C "${REPO_WORK_DIR}" push origin feature/sdk-bump > /dev/null 2>&1
    advance_remote_main "${remote_dir}" 1

    run ensure_repo_current
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"left on 'feature/sdk-bump'"* ]]

    local current_branch
    current_branch=$(git -C "${REPO_WORK_DIR}" branch --show-current)
    [ "${current_branch}" = "main" ]
    [ "$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)" = "$(git -C "${REPO_WORK_DIR}" rev-parse origin/main)" ]
    # The live branch itself is untouched, locally and on origin.
    git -C "${REPO_WORK_DIR}" rev-parse --verify refs/heads/feature/sdk-bump > /dev/null
    git -C "${remote_dir}" rev-parse --verify refs/heads/feature/sdk-bump > /dev/null
}

@test "ensure_repo_current returns a clean checkout on a branch deleted from origin to main" {
    local remote_dir
    remote_dir=$(setup_ensure_repo_current_remote)
    git -C "${REPO_WORK_DIR}" checkout -b feature/merged > /dev/null 2>&1
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit --allow-empty -m "work" > /dev/null 2>&1
    git -C "${REPO_WORK_DIR}" push origin feature/merged > /dev/null 2>&1
    git -C "${remote_dir}" branch -D feature/merged > /dev/null 2>&1

    run ensure_repo_current
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"no longer exists on origin"* ]]

    local current_branch
    current_branch=$(git -C "${REPO_WORK_DIR}" branch --show-current)
    [ "${current_branch}" = "main" ]
}

@test "ensure_repo_current returns a clean detached HEAD to main" {
    setup_ensure_repo_current_remote > /dev/null
    git -C "${REPO_WORK_DIR}" checkout -q --detach HEAD > /dev/null 2>&1

    run ensure_repo_current
    [ "${status}" -eq 0 ]

    local current_branch
    current_branch=$(git -C "${REPO_WORK_DIR}" branch --show-current)
    [ "${current_branch}" = "main" ]
}

@test "ensure_repo_current still returns 1 and keeps a dirty checkout on its live branch (#1909)" {
    setup_ensure_repo_current_remote > /dev/null
    git -C "${REPO_WORK_DIR}" checkout -b feature/in-progress > /dev/null 2>&1
    printf 'tracked\n' > "${REPO_WORK_DIR}/work.txt"
    git -C "${REPO_WORK_DIR}" add work.txt > /dev/null 2>&1
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit -m "work" > /dev/null 2>&1
    git -C "${REPO_WORK_DIR}" push origin feature/in-progress > /dev/null 2>&1
    printf 'unfinished\n' >> "${REPO_WORK_DIR}/work.txt"

    DIRTY_BRANCH=""
    local rc=0
    ensure_repo_current || rc=$?
    [ "${rc}" -eq 1 ]
    [ "${DIRTY_BRANCH}" = "feature/in-progress" ]

    local current_branch
    current_branch=$(git -C "${REPO_WORK_DIR}" branch --show-current)
    [ "${current_branch}" = "feature/in-progress" ]
    [ "$(grep -c unfinished "${REPO_WORK_DIR}/work.txt")" -eq 1 ]
}

@test "ensure_repo_current still rebases a checkout already on main onto origin/main" {
    local remote_dir
    remote_dir=$(setup_ensure_repo_current_remote)
    advance_remote_main "${remote_dir}" 2

    run ensure_repo_current
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"returning to main"* ]]

    local current_branch
    current_branch=$(git -C "${REPO_WORK_DIR}" branch --show-current)
    [ "${current_branch}" = "main" ]
    [ "$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)" = "$(git -C "${REPO_WORK_DIR}" rev-parse origin/main)" ]
    [ "$(git -C "${REPO_WORK_DIR}" rev-list --count HEAD)" -eq 3 ]
}

@test "ensure_repo_current returns 3, not a die, when main cannot be rebased onto origin/main (#1914)" {
    local remote_dir other
    remote_dir=$(setup_ensure_repo_current_remote)
    printf 'local\n' > "${REPO_WORK_DIR}/clash.txt"
    git -C "${REPO_WORK_DIR}" add clash.txt > /dev/null 2>&1
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit -m "local" > /dev/null 2>&1
    other="${TEST_TMP}/other-clone"
    git clone -q "${remote_dir}" "${other}"
    printf 'remote\n' > "${other}/clash.txt"
    git -C "${other}" add clash.txt > /dev/null 2>&1
    git -C "${other}" -c user.email=t@example.com -c user.name=T -c commit.gpgsign=false -c core.hooksPath=/dev/null commit -m "remote" > /dev/null 2>&1
    git -C "${other}" push -q origin main > /dev/null 2>&1

    run ensure_repo_current
    [ "${status}" -eq 3 ]
    [[ "${output}" == *"Failed to rebase main with origin/main"* ]]
    # The interrupted rebase is aborted, so the next tick starts from a usable checkout.
    [ ! -d "$(git -C "${REPO_WORK_DIR}" rev-parse --absolute-git-dir)/rebase-merge" ]
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = "main" ]
}

# --- checkout_item_branch / dirty_branch_belongs_to_item (#1914) ----------------

# Pushes branch (one commit ahead of main) to remote_dir from an independent clone, so the
# checkout under test only sees it on origin once it fetches.
push_remote_branch() {
    local remote_dir="$1" branch="$2" clone_dir="${TEST_TMP}/branch-clone-${RANDOM}"
    git clone -q "${remote_dir}" "${clone_dir}"
    git -C "${clone_dir}" checkout -q -b "${branch}"
    git -C "${clone_dir}" -c user.email=t@example.com -c user.name=T -c commit.gpgsign=false -c core.hooksPath=/dev/null \
        commit -q --allow-empty -m "work on ${branch}"
    git -C "${clone_dir}" push -q origin "${branch}" > /dev/null 2>&1
}

@test "checkout_item_branch puts a clean checkout on a PR's head branch, tracking origin (#1914)" {
    local remote_dir
    remote_dir=$(setup_ensure_repo_current_remote)
    push_remote_branch "${remote_dir}" feature/sdk-bump
    ensure_repo_current > /dev/null 2>&1

    run checkout_item_branch feature/sdk-bump
    [ "${status}" -eq 0 ]
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = "feature/sdk-bump" ]
    [ "$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)" = "$(git -C "${REPO_WORK_DIR}" rev-parse origin/feature/sdk-bump)" ]
    [ "$(git -C "${REPO_WORK_DIR}" rev-parse --abbrev-ref 'feature/sdk-bump@{upstream}')" = "origin/feature/sdk-bump" ]
}

@test "checkout_item_branch resets a stale local copy of the head branch to origin's (#1914)" {
    local remote_dir
    remote_dir=$(setup_ensure_repo_current_remote)
    # A local branch of the same name left behind at main's old tip by an earlier session.
    git -C "${REPO_WORK_DIR}" branch feature/sdk-bump > /dev/null 2>&1
    push_remote_branch "${remote_dir}" feature/sdk-bump
    ensure_repo_current > /dev/null 2>&1
    [ "$(git -C "${REPO_WORK_DIR}" rev-parse feature/sdk-bump)" != "$(git -C "${REPO_WORK_DIR}" rev-parse origin/feature/sdk-bump)" ]

    run checkout_item_branch feature/sdk-bump
    [ "${status}" -eq 0 ]
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = "feature/sdk-bump" ]
    [ "$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)" = "$(git -C "${REPO_WORK_DIR}" rev-parse origin/feature/sdk-bump)" ]
}

@test "checkout_item_branch fails, leaving the checkout on main, when the head branch is not on origin (#1914)" {
    setup_ensure_repo_current_remote > /dev/null
    ensure_repo_current > /dev/null 2>&1

    run checkout_item_branch feature/gone
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"Branch 'feature/gone' does not exist on origin"* ]]
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = "main" ]
}

@test "checkout_item_branch leaves an Issue's checkout on main (#1914)" {
    setup_ensure_repo_current_remote > /dev/null
    ensure_repo_current > /dev/null 2>&1

    run checkout_item_branch main
    [ "${status}" -eq 0 ]
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = "main" ]
}

@test "checkout_head_sha prints the commit the checkout is on (#1914)" {
    setup_ensure_repo_current_remote > /dev/null
    run checkout_head_sha
    [ "${status}" -eq 0 ]
    [ "${output}" = "$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)" ]
}

@test "dirty_branch_belongs_to_item matches a PR only on its own head branch (#1914)" {
    dirty_branch_belongs_to_item PullRequest 5 feature/sdk-bump feature/sdk-bump
    run dirty_branch_belongs_to_item PullRequest 5 feature/other feature/sdk-bump
    [ "${status}" -eq 1 ]
    run dirty_branch_belongs_to_item PullRequest 5 main feature/sdk-bump
    [ "${status}" -eq 1 ]
    run dirty_branch_belongs_to_item PullRequest 5 "" feature/sdk-bump
    [ "${status}" -eq 1 ]
}

@test "dirty_branch_belongs_to_item matches an Issue on main or on a branch named for it (#1914)" {
    dirty_branch_belongs_to_item Issue 42 main ""
    dirty_branch_belongs_to_item Issue 42 fix/42-sdk ""
    run dirty_branch_belongs_to_item Issue 42 fix/420-other ""
    [ "${status}" -eq 1 ]
    run dirty_branch_belongs_to_item Issue 42 feature/sdk-bump ""
    [ "${status}" -eq 1 ]
    # A detached HEAD belongs to no item.
    run dirty_branch_belongs_to_item Issue 42 "" ""
    [ "${status}" -eq 1 ]
}

# --- autostash_dirty_checkout / dirty_branch_owned_by_queued_item (#1917) -------

# Leaves REPO_WORK_DIR on branch, live on origin, with an uncommitted change to a tracked file:
# the state ensure_repo_current reports as a dirty checkout.
make_dirty_branch_checkout() {
    local remote_dir="$1" branch="$2"
    push_remote_branch "${remote_dir}" "${branch}"
    ensure_repo_current > /dev/null 2>&1
    git -C "${REPO_WORK_DIR}" checkout -q -B "${branch}" --track "origin/${branch}" > /dev/null 2>&1
    printf 'tracked\n' > "${REPO_WORK_DIR}/work.txt"
    git -C "${REPO_WORK_DIR}" add work.txt > /dev/null 2>&1
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit -q -m "work" > /dev/null 2>&1
    printf 'unfinished\n' >> "${REPO_WORK_DIR}/work.txt"
}

@test "autostash_dirty_checkout stashes a dirty checkout on a branch no item owns, and the checkout then returns to main (#1917)" {
    local remote_dir rc=0 subject_regex
    remote_dir=$(setup_ensure_repo_current_remote)
    make_dirty_branch_checkout "${remote_dir}" feature/abandoned
    DIRTY_BRANCH=""
    ensure_repo_current > /dev/null 2>&1 || rc=$?
    [ "${rc}" -eq 1 ]
    [ "${DIRTY_BRANCH}" = "feature/abandoned" ]

    run autostash_dirty_checkout "${DIRTY_BRANCH}"
    [ "${status}" -eq 0 ]
    [ "$(grep -cF "Stashed 1 uncommitted file(s) on 'feature/abandoned', which no queued item owns, for ${REPO_FULL} as stash@{0}" <<< "${output}")" -eq 1 ]
    subject_regex='^On feature/abandoned: orchestrator-autostash feature/abandoned [0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z: dirty tree on unowned branch$'
    [[ "$(git -C "${REPO_WORK_DIR}" stash list --format='%gs')" =~ ${subject_regex} ]]
    [ -z "$(git -C "${REPO_WORK_DIR}" status --porcelain --untracked-files=all)" ]
    # Nothing is dropped: the change is kept in the stash.
    [ "$(git -C "${REPO_WORK_DIR}" stash show -p 'stash@{0}' | grep -c '^+unfinished')" -eq 1 ]

    # The normal branch switch for the next item now goes ahead.
    ensure_repo_current > /dev/null 2>&1
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = "main" ]
}

@test "autostash_dirty_checkout includes untracked files in the stash (#1917)" {
    local remote_dir
    remote_dir=$(setup_ensure_repo_current_remote)
    make_dirty_branch_checkout "${remote_dir}" feature/abandoned
    printf 'new\n' > "${REPO_WORK_DIR}/untracked.txt"

    run autostash_dirty_checkout feature/abandoned
    [ "${status}" -eq 0 ]
    [ "$(grep -cF "Stashed 2 uncommitted file(s) on 'feature/abandoned'" <<< "${output}")" -eq 1 ]
    [ ! -e "${REPO_WORK_DIR}/untracked.txt" ]
    [ "$(git -C "${REPO_WORK_DIR}" show 'stash@{0}^3:untracked.txt')" = "new" ]
}

@test "autostash_dirty_checkout stashes a dirty detached HEAD, and the checkout then returns to main (#1917)" {
    local rc=0 subject_regex
    setup_ensure_repo_current_remote > /dev/null
    printf 'tracked\n' > "${REPO_WORK_DIR}/work.txt"
    git -C "${REPO_WORK_DIR}" add work.txt > /dev/null 2>&1
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit -q -m "work" > /dev/null 2>&1
    git -C "${REPO_WORK_DIR}" checkout -q --detach HEAD > /dev/null 2>&1
    printf 'unfinished\n' >> "${REPO_WORK_DIR}/work.txt"
    DIRTY_BRANCH="unset"
    ensure_repo_current > /dev/null 2>&1 || rc=$?
    [ "${rc}" -eq 1 ]
    [ -z "${DIRTY_BRANCH}" ]

    run autostash_dirty_checkout "${DIRTY_BRANCH}"
    [ "${status}" -eq 0 ]
    [ "$(grep -cF "Stashed 1 uncommitted file(s) on 'a detached HEAD', which no queued item owns" <<< "${output}")" -eq 1 ]
    subject_regex='^On \(no branch\): orchestrator-autostash detached [0-9T:-]+Z: dirty tree on unowned branch$'
    [[ "$(git -C "${REPO_WORK_DIR}" stash list --format='%gs')" =~ ${subject_regex} ]]

    ensure_repo_current > /dev/null 2>&1
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = "main" ]
}

@test "autostash_dirty_checkout returns 1 when the stash fails (#1917)" {
    setup_ensure_repo_current_remote > /dev/null
    printf 'dirty\n' > "${REPO_WORK_DIR}/dirty.txt"
    stash_push_checkout() { return 1; }

    run autostash_dirty_checkout feature/abandoned
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"Failed to stash the uncommitted changes on 'feature/abandoned'"* ]]
    [[ "${output}" != *"Stashed"* ]]
}

@test "autostash_dirty_checkout returns 1 before stashing when the checkout's stash cannot be read (#1917, #252)" {
    REPO_WORK_DIR="${TEST_TMP}/not-a-repo"
    mkdir -p "${REPO_WORK_DIR}"

    run autostash_dirty_checkout feature/abandoned
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"Could not read the stash of the checkout for ${REPO_FULL}, so the uncommitted changes on 'feature/abandoned' are not stashed"* ]]
    [[ "${output}" != *"Stashed"* ]]
}

@test "autostash_dirty_checkout keeps the newest AUTOSTASH_KEEP autostashes and never touches other stashes (#1917)" {
    AUTOSTASH_KEEP=2
    setup_ensure_repo_current_remote > /dev/null
    printf 'tracked\n' > "${REPO_WORK_DIR}/work.txt"
    git -C "${REPO_WORK_DIR}" add work.txt > /dev/null 2>&1
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit -q -m "work" > /dev/null 2>&1
    local name
    for name in own a1 other a2 a3; do
        printf '%s\n' "${name}" >> "${REPO_WORK_DIR}/work.txt"
        case "${name}" in
            own) git -C "${REPO_WORK_DIR}" stash push -q -m "a person's own work" ;;
            other) git -C "${REPO_WORK_DIR}" stash push -q -m "orchestrator-autostash-lookalike, not an autostash" ;;
            # Autostashes left by earlier runs, more than the limit allows.
            *) git -C "${REPO_WORK_DIR}" stash push -q -m "orchestrator-autostash ${name} 2026-01-01T00:00:00Z: dirty tree on unowned branch" ;;
        esac
    done
    printf 'a4\n' >> "${REPO_WORK_DIR}/work.txt"

    # Newest first: a4, a3, a2, other, a1, own. a2 and a1 are beyond the newest two.
    run autostash_dirty_checkout a4
    [ "${status}" -eq 0 ]
    [ "$(grep -c "Dropped old autostash" <<< "${output}")" -eq 2 ]
    [[ "${output}" == *"Dropped old autostash stash@{4} for ${REPO_FULL} (keeping the newest 2): orchestrator-autostash a1 "* ]]
    [[ "${output}" == *"Dropped old autostash stash@{2} for ${REPO_FULL} (keeping the newest 2): orchestrator-autostash a2 "* ]]
    local remaining
    remaining=$(git -C "${REPO_WORK_DIR}" stash list --format='%gs' | sed 's/^On [^:]*: //' | cut -d' ' -f1-2)
    [ "${remaining}" = "$(printf '%s\n' 'orchestrator-autostash a4' 'orchestrator-autostash a3' 'orchestrator-autostash-lookalike, not' "a person's")" ]
}

@test "dirty_branch_owned_by_queued_item finds a queued Issue that owns main or its own branch, leaving out the current item (#1917)" {
    local queue='[{"id":5,"itemType":"PullRequest","repository":"org/repo"},{"id":42,"itemType":"Issue","repository":"org/repo"},{"id":43,"itemType":"Issue","repository":"org/other"}]'
    tool_stub_answer 0 "" github open-prs

    run dirty_branch_owned_by_queued_item "${queue}" org/repo fix/42-sdk PullRequest 5
    [ "${status}" -eq 0 ]
    [ "${output}" = "Issue #42" ]
    run dirty_branch_owned_by_queued_item "${queue}" org/repo main PullRequest 5
    [ "${status}" -eq 0 ]
    [ "${output}" = "Issue #42" ]
    # An Issue queued in another repository owns nothing here.
    run dirty_branch_owned_by_queued_item "${queue}" org/repo fix/43-other PullRequest 5
    [ "${status}" -eq 1 ]
    # The current item itself is left out.
    run dirty_branch_owned_by_queued_item "${queue}" org/repo fix/42-sdk Issue 42
    [ "${status}" -eq 1 ]
}

@test "dirty_branch_owned_by_queued_item finds a queued PR by its head branch (#1917)" {
    local queue='[{"id":5,"itemType":"PullRequest","repository":"org/repo"},{"id":6,"itemType":"PullRequest","repository":"org/repo"}]'
    tool_stub_answer 0 6 github open-prs --repo org/repo --head feature/other

    run dirty_branch_owned_by_queued_item "${queue}" org/repo feature/other PullRequest 5
    [ "${status}" -eq 0 ]
    [ "${output}" = "PullRequest #6" ]
    [ "$(tool_stub_calls | grep '^github ')" = "github open-prs --repo org/repo --head feature/other" ]

    # An open PR on the branch that is not in the queue owns nothing.
    tool_stub_answer 0 9 github open-prs
    run dirty_branch_owned_by_queued_item "${queue}" org/repo feature/other PullRequest 5
    [ "${status}" -eq 1 ]
}

@test "dirty_branch_owned_by_queued_item finds no owner for a detached HEAD, and returns 2 when the PR lookup fails (#1917)" {
    local queue='[{"id":5,"itemType":"PullRequest","repository":"org/repo"},{"id":6,"itemType":"PullRequest","repository":"org/repo"}]'
    tool_stub_answer 1 "" github open-prs

    run dirty_branch_owned_by_queued_item "${queue}" org/repo "" PullRequest 5
    [ "${status}" -eq 1 ]
    run dirty_branch_owned_by_queued_item "${queue}" org/repo feature/other PullRequest 5
    [ "${status}" -eq 2 ]
    [[ "${output}" == *"Could not list the open PRs on 'feature/other' in org/repo"* ]]
    # With no other PR queued in the repository there is nothing to look up.
    run dirty_branch_owned_by_queued_item '[{"id":5,"itemType":"PullRequest","repository":"org/repo"}]' org/repo feature/other PullRequest 5
    [ "${status}" -eq 1 ]
}

@test "dirty_branch_owned_by_queued_item does not count a queued Issue whose open PR on the branch is Blocked (#2053)" {
    tool_stub_answer 0 "" predicate labels-include-blocked
    local queue='[{"id":5,"itemType":"PullRequest","repository":"org/repo"},{"id":42,"itemType":"Issue","repository":"org/repo"}]'
    tool_stub_answer 0 77 github open-prs --repo org/repo --head fix/42-sdk
    make_stub gh 'case "$*" in *"pr view 77"*) printf "{\"labels\":[{\"name\":\"Blocked\"}]}" ;; esac'

    run dirty_branch_owned_by_queued_item "${queue}" org/repo fix/42-sdk PullRequest 5
    [ "${status}" -eq 1 ]
    [ "${output}" = "" ]
}

@test "dirty_branch_owned_by_queued_item still counts a queued Issue whose open PR on the branch is not Blocked (#2053)" {
    local queue='[{"id":5,"itemType":"PullRequest","repository":"org/repo"},{"id":42,"itemType":"Issue","repository":"org/repo"}]'
    tool_stub_answer 0 77 github open-prs --repo org/repo --head fix/42-sdk
    make_stub gh 'case "$*" in *"pr view 77"*) printf "{\"labels\":[{\"name\":\"AI-Work\"}]}" ;; esac'

    run dirty_branch_owned_by_queued_item "${queue}" org/repo fix/42-sdk PullRequest 5
    [ "${status}" -eq 0 ]
    [ "${output}" = "Issue #42" ]
}

@test "dirty_branch_owned_by_queued_item does not count a queued PR that is on hold in the feed (#2053)" {
    tool_stub_answer 0 6 github open-prs --repo org/repo --head feature/other

    run dirty_branch_owned_by_queued_item '[{"id":5,"itemType":"PullRequest","repository":"org/repo"},{"id":6,"itemType":"PullRequest","repository":"org/repo","isOnHold":true}]' org/repo feature/other PullRequest 5
    [ "${status}" -eq 1 ]
    # The same PR, not on hold, still owns it, with no label lookup.
    run dirty_branch_owned_by_queued_item '[{"id":5,"itemType":"PullRequest","repository":"org/repo"},{"id":6,"itemType":"PullRequest","repository":"org/repo","isOnHold":false}]' org/repo feature/other PullRequest 5
    [ "${status}" -eq 0 ]
    [ "${output}" = "PullRequest #6" ]
}

@test "dirty_branch_owned_by_queued_item returns 2 when a candidate owner's labels cannot be read (#2053)" {
    local queue='[{"id":5,"itemType":"PullRequest","repository":"org/repo"},{"id":42,"itemType":"Issue","repository":"org/repo"}]'
    tool_stub_answer 0 77 github open-prs --repo org/repo --head fix/42-sdk
    make_stub gh 'case "$*" in *"pr view 77"*) exit 1 ;; esac'
    GH_ITEM_FETCH_RETRY_ATTEMPTS=1

    run dirty_branch_owned_by_queued_item "${queue}" org/repo fix/42-sdk PullRequest 5
    [ "${status}" -eq 2 ]
    [[ "${output}" == *"Could not read the labels of PR #77 in org/repo"* ]]
}

# --- git_commits_behind unit tests (#1298) --------------------------------------

@test "git_commits_behind reports 0 when ref and upstream are the same commit" {
    # setup_local_git_remote's own push already updates REPO_WORK_DIR's origin/main tracking ref
    # locally — no separate fetch needed to observe it.
    setup_local_git_remote >/dev/null

    run git_commits_behind "${REPO_WORK_DIR}" HEAD origin/main
    [ "${status}" -eq 0 ]
    [ "${output}" = "0" ]
}

@test "git_commits_behind reports the count when origin/main has advanced" {
    local remote_dir
    remote_dir=$(setup_local_git_remote)

    # Advance the remote via a second, independent clone — REPO_WORK_DIR (the one under test)
    # must NOT itself merge these commits, only fetch, so its own HEAD stays behind.
    advance_remote_main "${remote_dir}" 2

    git -C "${REPO_WORK_DIR}" fetch -q origin

    run git_commits_behind "${REPO_WORK_DIR}" HEAD origin/main
    [ "${status}" -eq 0 ]
    [ "${output}" = "2" ]
}

@test "git_commits_behind returns 1 with no output when upstream does not exist (a fetch has never succeeded)" {
    local clone="${TEST_TMP}/behind-clone-no-remote"
    git init -q "${clone}"

    run git_commits_behind "${clone}" HEAD origin/main
    [ "${status}" -ne 0 ]
    [ -z "${output}" ]
}

@test "git_commits_behind returns 1 with no output when repo_dir does not exist" {
    run git_commits_behind "${TEST_TMP}/behind-nonexistent" HEAD origin/main
    [ "${status}" -ne 0 ]
    [ -z "${output}" ]
}

# --- find_stale_issue_branch unit tests (#1262) ---------------------------------

@test "find_stale_issue_branch returns 1 when repo directory does not exist" {
    REPO_WORK_DIR="${TEST_TMP}/nonexistent/repo"
    run find_stale_issue_branch 439
    [ "${status}" -eq 1 ]
}

@test "find_stale_issue_branch returns 1 when no branch matches the issue" {
    setup_local_git_remote >/dev/null
    run find_stale_issue_branch 439
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
}

@test "find_stale_issue_branch finds a <type>/<issue>-<slug> branch ahead of main" {
    setup_local_git_remote >/dev/null
    git -C "${REPO_WORK_DIR}" checkout -b chore/439-pin-actions >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit --allow-empty -m "placeholder changelog" >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" push origin chore/439-pin-actions >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" checkout main >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" fetch origin >/dev/null 2>&1

    run find_stale_issue_branch 439
    [ "${status}" -eq 0 ]
    [ "${output}" = "chore/439-pin-actions" ]
}

@test "find_stale_issue_branch does not match a branch whose issue number only shares a prefix (#1262)" {
    setup_local_git_remote >/dev/null
    git -C "${REPO_WORK_DIR}" checkout -b chore/4390-unrelated >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit --allow-empty -m "work" >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" push origin chore/4390-unrelated >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" checkout main >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" fetch origin >/dev/null 2>&1

    run find_stale_issue_branch 439
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
}

@test "find_stale_issue_branch ignores a matching branch with no commits ahead of main" {
    setup_local_git_remote >/dev/null
    git -C "${REPO_WORK_DIR}" checkout -b chore/439-noop >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" push origin chore/439-noop >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" checkout main >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" fetch origin >/dev/null 2>&1

    run find_stale_issue_branch 439
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
}

@test "find_stale_issue_branch matches a bare <type>/<issue> branch with no slug, per the shared issue_branch_regex convention (#1262 review)" {
    setup_local_git_remote >/dev/null
    git -C "${REPO_WORK_DIR}" checkout -b chore/439 >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit --allow-empty -m "work" >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" push origin chore/439 >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" checkout main >/dev/null 2>&1
    git -C "${REPO_WORK_DIR}" fetch origin >/dev/null 2>&1

    run find_stale_issue_branch 439
    [ "${status}" -eq 0 ]
    [ "${output}" = "chore/439" ]
}

# --- issue_branch_regex unit tests (#1262 review) -------------------------------

@test "issue_branch_regex matches <type>/<issue>-<slug> and a bare <type>/<issue>" {
    local pattern
    pattern=$(issue_branch_regex 439)
    [[ "chore/439-pin-actions" =~ ${pattern} ]]
    [[ "chore/439" =~ ${pattern} ]]
}

@test "issue_branch_regex does not match a longer issue number sharing a prefix" {
    local pattern
    pattern=$(issue_branch_regex 439)
    [[ ! "chore/4390-unrelated" =~ ${pattern} ]]
    [[ ! "chore/1439-unrelated" =~ ${pattern} ]]
}

# --- main() integration: orphaned-branch fingerprint bypass --------------------

@test "main re-runs issue with matching fingerprint when recover_orphaned_branch detects orphaned branch" {
    setup_main_mocks
    recover_orphaned_branch() { return 0; }

    fetch_all_priorities() {
        printf '[{"id":42,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() {
        printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'
    }
    issue_json_has_blocked_label() { return 1; }
    fingerprint_issue_json()      { printf 'same-fp\n'; }
    load_issue_fingerprint()      { printf 'same-fp\n'; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"orphaned branch"* ]]
    [[ "${output}" == *"Found actionable Issue #42"* ]]
}

@test "main still skips issue with matching fingerprint when branch is not orphaned" {
    setup_main_mocks
    recover_orphaned_branch() { return 1; }
    stub_plan_already_self_heal_marked

    fetch_all_priorities() {
        printf '[{"id":42,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() {
        printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'
    }
    issue_json_has_blocked_label() { return 1; }
    fingerprint_issue_json()      { printf 'same-fp\n'; }
    load_issue_fingerprint()      { printf 'same-fp\n'; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #42 in org/repo unchanged — skipping"* ]]
    [[ "${output}" != *"Found actionable Issue #42"* ]]
}

# --- main() integration: stalled Issue branch bypass (#1262) -------------------

@test "main re-runs issue with matching fingerprint when resolve_resumable_issue_branch finds a resumable branch (#1262)" {
    setup_main_mocks
    recover_orphaned_branch() { return 1; }
    resolve_resumable_issue_branch() { printf 'chore/42-fix\n'; return 0; }

    fetch_all_priorities() {
        printf '[{"id":42,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() {
        printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'
    }
    issue_json_has_blocked_label() { return 1; }
    fingerprint_issue_json()      { printf 'same-fp\n'; }
    load_issue_fingerprint()      { printf 'same-fp\n'; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"branch 'chore/42-fix' has commits ahead of main and no open PR — resuming stalled work"* ]]
    [[ "${output}" == *"Found actionable Issue #42"* ]]
}

@test "main still skips issue when resolve_resumable_issue_branch finds no resumable branch (already covered by a PR or no candidate) (#1262)" {
    setup_main_mocks
    recover_orphaned_branch() { return 1; }
    resolve_resumable_issue_branch() { return 1; }
    stub_plan_already_self_heal_marked

    fetch_all_priorities() {
        printf '[{"id":42,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() {
        printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'
    }
    issue_json_has_blocked_label() { return 1; }
    fingerprint_issue_json()      { printf 'same-fp\n'; }
    load_issue_fingerprint()      { printf 'same-fp\n'; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #42 in org/repo unchanged — skipping"* ]]
    [[ "${output}" != *"Found actionable Issue #42"* ]]
}

# --- main() integration: pre-plan Issue idle-retry (#1427) --------------------

@test "main re-invokes an Issue with no plan ever posted and matching fingerprint, within the idle budget (#1427)" {
    setup_main_mocks
    recover_orphaned_branch() { return 1; }
    resolve_resumable_issue_branch() { return 1; }

    fetch_all_priorities() {
        printf '[{"id":42,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() {
        printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'
    }
    issue_json_has_blocked_label() { return 1; }
    fingerprint_issue_json()      { printf 'same-fp\n'; }
    load_issue_fingerprint()      { printf 'same-fp\n'; }
    invoke_claude() { printf 'called\n' >> "${TEST_TMP}/claude_log"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [ -f "${TEST_TMP}/claude_log" ]
    [[ "${output}" == *"fingerprint unchanged with no plan ever posted, re-invoking to plan"* ]]
    [[ "${output}" == *"Found actionable Issue #42"* ]]
    # Idle counter bumped from 0 to 1 for this re-poke.
    [ "$(cat "${SESSION_BASE_DIR}/Issue_42.invocations")" = "1 1" ]
}

@test "main blocks an Issue once the idle budget is exhausted with no plan ever posted (#1427)" {
    setup_main_mocks
    recover_orphaned_branch() { return 1; }
    resolve_resumable_issue_branch() { return 1; }

    fetch_all_priorities() {
        printf '[{"id":42,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() {
        printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'
    }
    issue_json_has_blocked_label() { return 1; }
    fingerprint_issue_json()      { printf 'same-fp\n'; }
    load_issue_fingerprint()      { printf 'same-fp\n'; }
    save_issue_invocation_counts 42 4 "${MAX_ISSUE_IDLE_INVOCATIONS}"
    export GH_CALL_LOG="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "${GH_CALL_LOG}"; case "$*" in *"--json labels"*) printf "true\n" ;; *"--json number"*) printf "[]\n" ;; esac; exit 0'
    invoke_claude() { printf 'called\n' >> "${TEST_TMP}/claude_log"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [ ! -f "${TEST_TMP}/claude_log" ]
    [[ "${output}" == *"idle budget exhausted with no plan ever posted, blocking"* ]]
    grep -q "issue comment 42 --repo org/repo --body This issue was re-invoked" "${GH_CALL_LOG}"
    grep -q 'Blocked' "${GH_CALL_LOG}"
}

# --- main() integration: plan-approved Issue idle-retry (#1264) ---------------

@test "main re-invokes a plan-approved Issue with matching fingerprint and no resumable branch, within the idle budget (#1264)" {
    setup_main_mocks
    recover_orphaned_branch() { return 1; }
    resolve_resumable_issue_branch() { return 1; }
    issue_plan_approved() { printf 'true'; }
    issue_plan_approved_or_later() { printf 'true'; }

    fetch_all_priorities() {
        printf '[{"id":42,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() {
        printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'
    }
    issue_json_has_blocked_label() { return 1; }
    fingerprint_issue_json()      { printf 'same-fp\n'; }
    load_issue_fingerprint()      { printf 'same-fp\n'; }
    invoke_claude() { printf 'called\n' >> "${TEST_TMP}/claude_log"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [ -f "${TEST_TMP}/claude_log" ]
    [[ "${output}" == *"fingerprint unchanged but plan approved — re-invoking to check progress"* ]]
    [[ "${output}" == *"Found actionable Issue #42"* ]]
    # Idle counter bumped from 0 to 1 for this re-poke.
    [ "$(cat "${SESSION_BASE_DIR}/Issue_42.invocations")" = "1 1" ]
}

@test "main blocks a plan-approved Issue once the idle budget is exhausted with no progress (#1264)" {
    setup_main_mocks
    recover_orphaned_branch() { return 1; }
    resolve_resumable_issue_branch() { return 1; }
    issue_plan_approved() { printf 'true'; }
    issue_plan_approved_or_later() { printf 'true'; }

    fetch_all_priorities() {
        printf '[{"id":42,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() {
        printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'
    }
    issue_json_has_blocked_label() { return 1; }
    fingerprint_issue_json()      { printf 'same-fp\n'; }
    load_issue_fingerprint()      { printf 'same-fp\n'; }
    save_issue_invocation_counts 42 4 "${MAX_ISSUE_IDLE_INVOCATIONS}"
    export GH_CALL_LOG="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "${GH_CALL_LOG}"; case "$*" in *"--json labels"*) printf "true\n" ;; *"--json number"*) printf "[]\n" ;; esac; exit 0'
    invoke_claude() { printf 'called\n' >> "${TEST_TMP}/claude_log"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [ ! -f "${TEST_TMP}/claude_log" ]
    [[ "${output}" == *"idle budget exhausted with plan approved but no progress — blocking"* ]]
    grep -q "issue comment 42 --repo org/repo --body This issue's plan is approved" "${GH_CALL_LOG}"
    grep -q 'Blocked' "${GH_CALL_LOG}"
}

@test "main works an Issue that has no PR of its own, with no repo-wide slot deferral (#1517)" {
    # The one-active-branch-or-PR rule is per user, so there is no check that any open PR in the
    # repo defers the Issue: only the orchestrator's own PRs (find_open_nonblocked_pr_for_repo,
    # empty here) and a PR that owns this Issue and is human-driven (find_human_taken_over_pr_for_issue,
    # none here) stop it being worked. That an unrelated PR is ignored by those two is covered by
    # their own tests above.
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":1310,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() {
        printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'
    }
    issue_json_has_blocked_label() { return 1; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Found actionable Issue #1310"* ]]
    [[ "${output}" != *"active-branch/PR slot occupied"* ]]
    [[ "${output}" != *"repo-active"* ]]
}

@test "main reports an Issue whose linked PR a human is developing as human-driven, not repo-active (#1517)" {
    # The credfeto-dotnet-repo-tools case: Issue #317's PR #318 was opened by the PR create bot
    # and has only the owner's commits, so find_human_taken_over_pr_for_issue returns it. The
    # Issue is skipped for that one reason, under the one label.
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":317,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() {
        printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'
    }
    issue_json_has_blocked_label() { return 1; }
    find_human_taken_over_pr_for_issue() { printf '318'; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #317 in org/repo: PR #318 is being developed by a human — standing off"* ]]
    [[ "${output}" == *"human-driven: 1"* ]]
    [[ "${output}" == *"repo-active: 0"* ]]
    [[ "${output}" != *"active-branch/PR slot occupied"* ]]
}

# --- main() integration: self-heal a plan posted without Blocked (#1286) ----

@test "main self-heals an Issue whose plan was posted but Blocked was never applied" {
    setup_main_mocks
    recover_orphaned_branch() { return 1; }
    resolve_resumable_issue_branch() { return 1; }

    fetch_all_priorities() {
        printf '[{"id":42,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() {
        # shellcheck disable=SC2016
        printf '%s\n' '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[{"author":{"login":"testuser"},"body":"## Implementation Plan\n### Open questions\nNone, ready to proceed pending approval."}],"assignees":[],"milestone":null}'
    }
    issue_json_has_blocked_label() { return 1; }
    fingerprint_issue_json()      { printf 'same-fp\n'; }
    load_issue_fingerprint()      { printf 'same-fp\n'; }
    export GH_CALL_LOG="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "${GH_CALL_LOG}"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    invoke_claude() { printf 'called\n' >> "${TEST_TMP}/claude_log"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [ ! -f "${TEST_TMP}/claude_log" ]
    [[ "${output}" == *"plan posted but never marked Blocked — self-healing"* ]]
    grep -q "issue comment 42 --repo org/repo" "${GH_CALL_LOG}"
    grep -q 'add-label Blocked' "${GH_CALL_LOG}"
    [ -f "${SESSION_BASE_DIR}/Issue_42.plan-block" ]
}

@test "main does not re-block an Issue whose plan-block marker is already set and Blocked has since been cleared by a human (#1115 regression guard)" {
    setup_main_mocks
    recover_orphaned_branch() { return 1; }
    resolve_resumable_issue_branch() { return 1; }
    mkdir -p "${SESSION_BASE_DIR}"
    touch "${SESSION_BASE_DIR}/Issue_42.plan-block"

    fetch_all_priorities() {
        printf '[{"id":42,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() {
        # shellcheck disable=SC2016
        printf '%s\n' '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[{"author":{"login":"testuser"},"body":"## Implementation Plan\n### Open questions\nNone, ready to proceed pending approval."}],"assignees":[],"milestone":null}'
    }
    issue_json_has_blocked_label() { return 1; }
    fingerprint_issue_json()      { printf 'same-fp\n'; }
    load_issue_fingerprint()      { printf 'same-fp\n'; }
    export GH_CALL_LOG="${TEST_TMP}/gh_calls"
    touch "${GH_CALL_LOG}"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "${GH_CALL_LOG}"; exit 0'
    invoke_claude() { printf 'called\n' >> "${TEST_TMP}/claude_log"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [ ! -f "${TEST_TMP}/claude_log" ]
    [[ "${output}" == *"Issue #42 in org/repo unchanged — skipping"* ]]
    [[ "${output}" != *"self-healing"* ]]
    run grep -q 'add-label Blocked' "${GH_CALL_LOG}"
    [ "${status}" -ne 0 ]
}

@test "main clears a stale plan-block marker once the Issue's plan becomes approved (#1286)" {
    setup_main_mocks
    recover_orphaned_branch() { return 1; }
    resolve_resumable_issue_branch() { return 1; }
    issue_plan_approved() { printf 'true'; }
    issue_plan_approved_or_later() { printf 'true'; }
    mkdir -p "${SESSION_BASE_DIR}"
    touch "${SESSION_BASE_DIR}/Issue_42.plan-block"

    fetch_all_priorities() {
        printf '[{"id":42,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() {
        printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'
    }
    issue_json_has_blocked_label() { return 1; }
    fingerprint_issue_json()      { printf 'same-fp\n'; }
    load_issue_fingerprint()      { printf 'same-fp\n'; }
    invoke_claude() { printf 'called\n' >> "${TEST_TMP}/claude_log"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [ -f "${TEST_TMP}/claude_log" ]
    [ ! -f "${SESSION_BASE_DIR}/Issue_42.plan-block" ]
}

@test "main clears a stale plan-block marker for a card that has already progressed past Approved (#1321)" {
    # Regression coverage: the marker must clear once the plan is genuinely approved even when
    # the board has since moved on to a later column, so the exact-match issue_plan_approved
    # (which reads false here) must NOT be what gates this — only issue_plan_approved_or_later.
    setup_main_mocks
    recover_orphaned_branch() { return 1; }
    resolve_resumable_issue_branch() { return 1; }
    issue_plan_approved() { printf 'false'; }
    issue_plan_approved_or_later() { printf 'true'; }
    mkdir -p "${SESSION_BASE_DIR}"
    touch "${SESSION_BASE_DIR}/Issue_42.plan-block"

    fetch_all_priorities() {
        printf '[{"id":42,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() {
        printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'
    }
    issue_json_has_blocked_label() { return 1; }
    fingerprint_issue_json()      { printf 'same-fp\n'; }
    load_issue_fingerprint()      { printf 'same-fp\n'; }
    invoke_claude() { printf 'called\n' >> "${TEST_TMP}/claude_log"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [ ! -f "${SESSION_BASE_DIR}/Issue_42.plan-block" ]
}

@test "main threads a resumable stale branch into the generated CLAUDE.md even when the Issue's own fingerprint changed (#1262 review)" {
    # The fingerprint-unchanged skip-decision only runs when the fingerprint matched the saved
    # one. A session that changed the Issue (e.g. posted a comment) after pushing a branch and
    # dying must still surface the existing branch to the freshly-invoked agent via the
    # work-block recomputation, or it would risk creating a duplicate branch.
    setup_main_mocks
    recover_orphaned_branch() { return 1; }
    resolve_resumable_issue_branch() { printf 'chore/42-fix\n'; return 0; }

    # Captures the 7th positional argument specifically (not just "$*"): build_issue_claude_md's
    # signature is (item_id, ai_instructions, repo_path, plan_approved, trusted_logins,
    # dirty_branch, stale_branch), so this pins that the branch landed in its own dedicated
    # stale_branch slot, distinct from dirty_branch (arg 6) — a swapped-argument regression at
    # the call site would go undetected by a substring-anywhere check on the full argument list.
    local captured_arg7="${TEST_TMP}/build-issue-claude-md-arg7"
    build_issue_claude_md() { printf '%s\n' "$7" > "${captured_arg7}"; printf 'mock-issue-claude-md\n'; }

    fetch_all_priorities() {
        printf '[{"id":42,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() {
        printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'
    }
    issue_json_has_blocked_label() { return 1; }
    fingerprint_issue_json()      { printf 'new-fp\n'; }
    load_issue_fingerprint()      { printf 'old-fp\n'; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Found actionable Issue #42"* ]]
    [ -f "${captured_arg7}" ]
    [ "$(cat "${captured_arg7}")" = "chore/42-fix" ]
}

@test "main threads background_stall=true into the generated CLAUDE.md when the previous session stalled (#1326/#1335)" {
    setup_main_mocks
    recover_orphaned_branch() { return 1; }
    resolve_resumable_issue_branch() { return 1; }

    local captured_arg8="${TEST_TMP}/build-issue-claude-md-arg8"
    build_issue_claude_md() { printf '%s\n' "$8" > "${captured_arg8}"; printf 'mock-issue-claude-md\n'; }

    mkdir -p "${SESSION_BASE_DIR}"
    touch "${SESSION_BASE_DIR}/Issue_42.background-stall"

    fetch_all_priorities() {
        printf '[{"id":42,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() {
        printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'
    }
    issue_json_has_blocked_label() { return 1; }
    fingerprint_issue_json()      { printf 'new-fp\n'; }
    load_issue_fingerprint()      { printf ''; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Found actionable Issue #42"* ]]
    [ -f "${captured_arg8}" ]
    [ "$(cat "${captured_arg8}")" = "true" ]
}

@test "main threads background_stall=false into the generated CLAUDE.md when no marker exists (#1326/#1335)" {
    setup_main_mocks
    recover_orphaned_branch() { return 1; }
    resolve_resumable_issue_branch() { return 1; }

    local captured_arg8="${TEST_TMP}/build-issue-claude-md-arg8-false"
    build_issue_claude_md() { printf '%s\n' "$8" > "${captured_arg8}"; printf 'mock-issue-claude-md\n'; }

    fetch_all_priorities() {
        printf '[{"id":42,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() {
        printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'
    }
    issue_json_has_blocked_label() { return 1; }
    fingerprint_issue_json()      { printf 'new-fp\n'; }
    load_issue_fingerprint()      { printf ''; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Found actionable Issue #42"* ]]
    [ -f "${captured_arg8}" ]
    [ "$(cat "${captured_arg8}")" = "false" ]
}

@test "main does not skip a board-approved Issue whose own fields are otherwise unchanged (#1204)" {
    # Reproduces credfeto-nuget-proxy#99: the issue's own GitHub fields (title/body/state/labels/
    # comments/assignees/milestone) are identical to what was last cached, but the Workflow board
    # now says Approved. This bug is invisible if fingerprint_issue_json/compute_issue_fingerprint
    # are mocked away (as setup_main_mocks does by default), since the whole point is what the
    # REAL functions do with board-approval status — so restore them here.
    setup_main_mocks
    # shellcheck source=/dev/null
    source "${REPO_ROOT}/lib/fingerprints"
    # compute_issue_fingerprint (called post-invocation) keys _WF_APPROVED_ITEMS off REPO_FULL,
    # which set_repo_context normally keeps in sync with item_repo per iteration; restore that
    # instead of the blanket no-op set_repo_context() setup_main_mocks stubs in.
    set_repo_context() { REPO_FULL="$1"; }

    # Named to avoid colliding with main()'s own "local issue_json" — bash's dynamic scoping
    # means a stub referencing a same-named test-body variable would see main()'s (still-empty)
    # local instead of this one once main() declares its locals.
    local fixture_issue_json='{"title":"T","body":"B","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}'
    fetch_all_priorities() {
        printf '%s\n' '[{"id":42,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '%s\n' "${fixture_issue_json}"; }
    issue_json_has_blocked_label() { return 1; }
    recover_orphaned_branch() { return 1; }

    # Fingerprint cached BEFORE the plan was approved on the board (own fields identical).
    local stale_fp
    stale_fp=$(fingerprint_issue_json "${fixture_issue_json}" '["credfeto"]' "false")
    load_issue_fingerprint() { printf '%s\n' "${stale_fp}"; }

    # Board now says Approved.
    _WF_PROJECT_ID="PVT_test"
    fetch_board_approved_items() { _WF_APPROVED_ITEMS["org/repo/42"]=1; }
    # issue_plan_approved_or_later is unrelated to what this test exercises (the exact-match
    # fetch_board_approved_items path feeding the fingerprint) — stub it directly so it doesn't
    # fall through to a real, unstubbed gh api graphql call now that oneshot calls it
    # unconditionally for every Issue (#1321 review).
    issue_plan_approved_or_later() { printf 'true'; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"Issue #42 in org/repo unchanged"* ]]
    [[ "${output}" == *"Found actionable Issue #42"* ]]
}

@test "main re-invokes on board approval, then the fingerprint stabilises and the idle budget takes over (#1204, #1264)" {
    setup_main_mocks
    # shellcheck source=/dev/null
    source "${REPO_ROOT}/lib/fingerprints"
    # See the previous test for why this override is needed (REPO_FULL must track item_repo).
    set_repo_context() { REPO_FULL="$1"; }

    # Named to avoid colliding with main()'s own "local issue_json" (bash dynamic scoping).
    local fixture_issue_json='{"title":"T","body":"B","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}'
    fetch_all_priorities() {
        printf '%s\n' '[{"id":42,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '%s\n' "${fixture_issue_json}"; }
    issue_json_has_blocked_label() { return 1; }
    recover_orphaned_branch() { return 1; }

    _WF_PROJECT_ID="PVT_test"
    fetch_board_approved_items() { _WF_APPROVED_ITEMS["org/repo/42"]=1; }
    # See the previous test for why this is stubbed directly (#1321 review).
    issue_plan_approved_or_later() { printf 'true'; }

    # Pre-existing on-disk fingerprint, as if cached before the plan was approved. Real
    # save_issue_fingerprint/load_issue_fingerprint (via the re-source above) so state genuinely
    # persists across the two ticks below, the same as it would across two real oneshot runs.
    local stale_fp
    stale_fp=$(fingerprint_issue_json "${fixture_issue_json}" '["credfeto"]' "false")
    save_issue_fingerprint 42 "${stale_fp}"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Found actionable Issue #42"* ]]
    # The post-invocation save must have recorded plan_approved=true, or the fingerprint would
    # keep looking "changed" every tick instead of stabilising.
    local saved_fp
    saved_fp=$(load_issue_fingerprint 42)
    [ "${saved_fp}" != "${stale_fp}" ]

    # The fingerprint itself has now stabilised (matches on the next tick) — but since the plan
    # is approved, this no longer means silence forever: it means the idle-invocation budget
    # takes over instead (#1264), re-poking a bounded number of times rather than looping
    # infinitely or going permanently quiet.
    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"fingerprint unchanged but plan approved — re-invoking to check progress"* ]]
}

# --- human-driven PR stand-off integration (#1131) -----------------------------

@test "main skips the whole repository when its Workflow board could not be converted, and still works another repository (#1519)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":164,"itemType":"Issue","repository":"org/broken","priority":1,"status":"Open","isOnHold":false},{"id":165,"itemType":"Issue","repository":"org/broken","priority":2,"status":"Open","isOnHold":false},{"id":200,"itemType":"Issue","repository":"org/fine","priority":3,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    # setup_main_mocks stubs set_repo_context, so the repository is read from main's own loop
    # variable item_repo rather than REPO_FULL.
    discover_or_create_workflow_project() {
        _WF_CONVERSION_FAILED=""
        # shellcheck disable=SC2154  # item_repo is main's loop variable, seen here by dynamic scope
        [ "${item_repo}" != "org/broken" ] || _WF_CONVERSION_FAILED="1"
    }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"Found actionable Issue #164"* ]]
    [[ "${output}" != *"Found actionable Issue #165"* ]]
    [[ "${output}" == *"Found actionable Issue #200"* ]]
}

@test "main stands off an issue whose PR a human has taken over (#1131)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":164,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    find_human_taken_over_pr_for_issue() { printf '167'; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #164 in org/repo: PR #167 is being developed by a human — standing off"* ]]
    [[ "${output}" != *"Found actionable"* ]]
    [[ "${output}" == *"human-driven: 1"* ]]
}

@test "main still works another issue in the same repo after a human-driven stand-off (#1131)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":164,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":200,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    find_human_taken_over_pr_for_issue() {
        if [ "$1" = "164" ]; then
            printf '167'
            return 0
        fi
        return 1
    }

    run main
    [ "${status}" -eq 0 ]
    # Issue #164 is stood off, but the repo is NOT marked active...
    [[ "${output}" == *"Issue #164 in org/repo: PR #167 is being developed by a human — standing off"* ]]
    [[ "${output}" != *"repo already has active work"* ]]
    # ...so issue #200 in the same repo is still worked.
    [[ "${output}" == *"Found actionable Issue #200 in org/repo"* ]]
}

@test "main skips the item (not the run) when the human-takeover check fails transiently (#1131)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":164,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    find_human_taken_over_pr_for_issue() { return 2; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to check for a human-driven PR for Issue #164 in org/repo"* ]]
    [[ "${output}" != *"Found actionable"* ]]
    [[ "${output}" == *"errors: 1"* ]]
}

@test "main stands off a human-driven PR from the priorities feed without marking the repo active (#1131)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":10,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]\n'
    }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}\n'; }
    pr_json_has_blocked_label() { return 1; }
    pr_is_human_driven()        { return 0; }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 0; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo is being developed by a human — standing off"* ]]
    # The repo is NOT marked active: issue #10 reaches its own evaluation (blocked path)
    # instead of being skipped with "repo already has active work".
    [[ "${output}" != *"repo already has active work"* ]]
    [[ "${output}" == *"Issue #10 in org/repo is blocked — skipping"* ]]
    [[ "${output}" == *"human-driven: 1"* ]]
}

@test "main marks the repo active when the human-driven check fails, so issues stay serialized (#1134)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":10,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]\n'
    }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}\n'; }
    pr_json_has_blocked_label() { return 1; }
    pr_is_human_driven()        { return 2; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to determine commit authorship for PR #5 in org/repo"* ]]
    # The unknown-status PR must still serialize the repo — issue #10 is skipped as active.
    [[ "${output}" == *"Skipping Issue #10 in org/repo — repo already has active work"* ]]
}

@test "main tags a human-driven PR for investigation when its issue is no longer open (#1134)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":164,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"CLOSED","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    find_human_taken_over_pr_for_issue() { printf '167'; }
    tag_pr_closed_issue() { printf 'TAGGED pr=%s issue=%s\n' "$1" "$2"; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #164 in org/repo is closed but human-driven PR #167 is still open — tagging for investigation"* ]]
    [[ "${output}" == *"TAGGED pr=167 issue=164"* ]]
    [[ "${output}" == *"Issue #164 in org/repo is no longer open — skipping"* ]]
    # One-time check: the marker must exist so later ticks pay no API cost and post no repeat comment.
    [ -f "${SESSION_BASE_DIR}/Issue_164.closed-takeover-checked" ]
}

@test "main clears the closed-takeover marker when the issue is observed open again (#1134)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":164,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    mkdir -p "${SESSION_BASE_DIR}"
    touch "${SESSION_BASE_DIR}/Issue_164.closed-takeover-checked"

    run main
    [ "${status}" -eq 0 ]
    # Reopened issue re-arms the one-time check for the next closure.
    [ ! -f "${SESSION_BASE_DIR}/Issue_164.closed-takeover-checked" ]
}

@test "main does not write the closed-takeover marker when tagging fails completely (#1134)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":164,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"CLOSED","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    find_human_taken_over_pr_for_issue() { printf '167'; }
    tag_pr_closed_issue() { return 1; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to tag PR #167"* ]]
    # Marker unwritten — the tagging retries next tick instead of being lost forever.
    [ ! -f "${SESSION_BASE_DIR}/Issue_164.closed-takeover-checked" ]
}

# --- main() assignee standoff (#1142) -----------------------------------------

@test "main stands off an issue assigned only to a human (#1142)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[{"login":"alice"}],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    _GH_ME="testuser"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #10 in org/repo is assigned to another user — standing off"* ]]
    [[ "${output}" != *"Found actionable"* ]]
    [[ "${output}" == *"human-driven: 1"* ]]
}

@test "main processes an issue assigned to the bot (#1142)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[{"login":"testuser"}],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    _GH_ME="testuser"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"assigned to another user"* ]]
    [[ "${output}" == *"Found actionable Issue #10"* ]]
}

@test "main processes an unassigned issue (#1142)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    _GH_ME="testuser"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"assigned to another user"* ]]
    [[ "${output}" == *"Found actionable Issue #10"* ]]
}

@test "main processes an issue assigned to both the bot and a human (#1142)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[{"login":"alice"},{"login":"testuser"}],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    _GH_ME="testuser"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"assigned to another user"* ]]
    [[ "${output}" == *"Found actionable Issue #10"* ]]
}

@test "main stands off a PR assigned only to a human (#1142)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":10,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]\n'
    }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"assignees":[{"login":"alice"}]}\n'; }
    pr_json_has_blocked_label() { return 1; }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 0; }
    _GH_ME="testuser"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo is assigned to another user — standing off"* ]]
    # The repo is NOT marked active: issue #10 reaches its own evaluation (blocked path)
    [[ "${output}" != *"repo already has active work"* ]]
    [[ "${output}" == *"Issue #10 in org/repo is blocked — skipping"* ]]
    [[ "${output}" == *"human-driven: 1"* ]]
}

@test "main processes a PR assigned to the bot (#1142)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"assignees":[{"login":"testuser"}]}\n'; }
    pr_json_has_blocked_label() { return 1; }
    _GH_ME="testuser"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"assigned to another user"* ]]
    [[ "${output}" == *"Found actionable PullRequest #5"* ]]
}

@test "main processes an unassigned PR (#1142)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"assignees":[]}\n'; }
    pr_json_has_blocked_label() { return 1; }
    _GH_ME="testuser"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"assigned to another user"* ]]
    [[ "${output}" == *"Found actionable PullRequest #5"* ]]
}

@test "main processes a PR assigned to both the bot and a human (#1142)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"assignees":[{"login":"alice"},{"login":"testuser"}]}\n'; }
    pr_json_has_blocked_label() { return 1; }
    _GH_ME="testuser"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"assigned to another user"* ]]
    [[ "${output}" == *"Found actionable PullRequest #5"* ]]
}

# Runs main once over a single feed PR in org/repo with the given head branch, labels JSON,
# assignees JSON, isCrossRepository value (false by default) and trusted logins JSON (the default
# mock's ["credfeto"] by default).
main_assigned_pr() {
    PR_HEAD="$1" PR_LABELS="$2" PR_ASSIGNEES="$3" PR_CROSS="${4:-false}" PR_TRUSTED="${5:-[\"credfeto\"]}"
    setup_main_mocks
    get_trusted_logins() { printf '%s\n' "${PR_TRUSTED}"; }
    fetch_all_priorities() {
        printf '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":%s,"headRefName":"%s","headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"isCrossRepository":%s,"assignees":%s}\n' "${PR_LABELS}" "${PR_HEAD}" "${PR_CROSS}" "${PR_ASSIGNEES}"; }
    pr_json_has_blocked_label() { return 1; }
    _GH_ME="testuser"
    run main
}

@test "main processes a dependency PR whose assignees are all trusted maintainers, in any case, as its own (#1977)" {
    local head assignees
    for head in "depends/update-foo/1.2.3" "dependabot/nuget/foo-1.2.3"; do
        for assignees in '[{"login":"credfeto"}]' '[{"login":"CREDFETO"}]' '[{"login":"credfeto"},{"login":"alice"}]'; do
            main_assigned_pr "${head}" '[{"name":"auto-pr"}]' "${assignees}" false '["credfeto","alice"]'
            [ "${status}" -eq 0 ]
            [[ "${output}" != *"assigned to another user"* ]]
            [[ "${output}" == *"Found actionable PullRequest #5"* ]]
        done
    done
}

@test "main stands off a dependency PR assigned to a user who is not trusted (#1977)" {
    main_assigned_pr "depends/update-foo/1.2.3" '[{"name":"auto-pr"}]' '[{"login":"mallory"}]'
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo is assigned to another user — standing off"* ]]
    [[ "${output}" != *"Found actionable"* ]]
    [[ "${output}" == *"human-driven: 1"* ]]
}

@test "main stands off a dependency PR assigned to a trusted maintainer and an untrusted user, or to the PR create bot (#1977)" {
    main_assigned_pr "dependabot/npm_and_yarn/foo-1.2.3" '[]' '[{"login":"credfeto"},{"login":"mallory"}]'
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo is assigned to another user — standing off"* ]]
    [[ "${output}" != *"Found actionable"* ]]

    main_assigned_pr "dependabot/npm_and_yarn/foo-1.2.3" '[]' '[{"login":"prpixie"}]' false '["credfeto","prpixie"]'
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo is assigned to another user — standing off"* ]]
}

@test "main stands off a dependencies-labelled PR or a fork's depends/ PR assigned to anyone else, a trusted maintainer included (#1977)" {
    main_assigned_pr "chore/update-pins" '[{"name":"npm dependencies"}]' '[{"login":"mallory"}]'
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo is assigned to another user — standing off"* ]]
    [[ "${output}" != *"Found actionable"* ]]

    main_assigned_pr "chore/update-pins" '[{"name":"npm dependencies"}]' '[{"login":"credfeto"}]'
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo is assigned to another user — standing off"* ]]

    main_assigned_pr "depends/update-foo/1.2.3" '[]' '[{"login":"credfeto"}]' true
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo is assigned to another user — standing off"* ]]
}

@test "main still stands off a feature PR assigned only to a trusted maintainer (#1977)" {
    main_assigned_pr "feat/1977-x" '[]' '[{"login":"credfeto"}]'
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo is assigned to another user — standing off"* ]]
}

@test "main marks the repo active when a feed PR's state fetch fails, keeping issues serialized (#1134)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":10,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]\n'
    }
    fetch_pr_json() { return 1; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to fetch state for PR #5 in org/repo"* ]]
    [[ "${output}" == *"Skipping Issue #10 in org/repo — repo already has active work"* ]]
}

@test "main does not repeat the closed-issue takeover check once the marker exists (#1134)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":164,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"CLOSED","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    find_human_taken_over_pr_for_issue() { printf '167'; }
    tag_pr_closed_issue() { printf 'TAGGED pr=%s issue=%s\n' "$1" "$2"; }
    mkdir -p "${SESSION_BASE_DIR}"
    touch "${SESSION_BASE_DIR}/Issue_164.closed-takeover-checked"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"TAGGED"* ]]
    [[ "${output}" == *"Issue #164 in org/repo is no longer open — skipping"* ]]
}

# --- main startup GPG key check -----------------------------------------------

@test "main dies at startup when GIT_SIGNING_KEY is set but absent from the keyring" {
    check_required_tools() { return 0; }
    make_stub gpg 'exit 1'
    mkdir -p "${XDG_CONFIG_HOME}/orchestrator" "${XDG_CONFIG_HOME}/gh"
    printf 'GIT_USER_NAME=Test User\nGIT_USER_EMAIL=test@example.com\nGIT_SIGNING_KEY=ABCD1234\n' \
        > "${XDG_CONFIG_HOME}/orchestrator/.env"
    printf 'github.com:\n' > "${XDG_CONFIG_HOME}/gh/hosts.yml"
    run main
    [ "${status}" -ne 0 ]
    [[ "${output}" == *"not found in the GPG keyring"* ]]
}

@test "main does not check the keyring when GIT_SIGNING_KEY is absent from .env" {
    make_stub gpg 'exit 1'
    mkdir -p "${XDG_CONFIG_HOME}/orchestrator"
    printf 'DISCORD_WEBHOOK=https://example.com/hook\n' > "${XDG_CONFIG_HOME}/orchestrator/.env"
    # Should not reach the gpg check — verify it doesn't die due to gpg failure
    make_stub gh 'printf "{\"items\":[]}\n"'
    make_stub curl 'exit 0'
    make_stub flock 'shift; shift; exec "$@"'
    run main 2>/dev/null
    # As long as it doesn't die with a GPG error message, the check was skipped
    [[ "${output}" != *"not found in the GPG keyring"* ]]
}

# --- main: disk space check ---------------------------------------------------

@test "main exits cleanly without launching work when disk space is low" {
    setup_main_mocks
    check_disk_space() { return 1; }
    fetch_all_priorities() {
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    local claude_log="${TEST_TMP}/claude_log"
    invoke_claude() { printf 'called\n' >> "${claude_log}"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Insufficient disk space"* ]]
    [ ! -f "${claude_log}" ]
}

@test "main notifies Discord when disk space is low" {
    setup_main_mocks
    check_disk_space() { return 1; }
    fetch_all_priorities() {
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    local discord_log="${TEST_TMP}/discord_log"
    notify_discord_low_disk_space() { printf 'notified\n' >> "${discord_log}"; }

    run main
    [ "${status}" -eq 0 ]
    [ -f "${discord_log}" ]
}

@test "main proceeds normally when disk space is sufficient" {
    setup_main_mocks
    check_disk_space() { return 0; }
    fetch_all_priorities() {
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 0; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"Insufficient disk space"* ]]
}

# --- main: self-update staleness check (#1298) --------------------------------

@test "main refuses to run and notifies Discord when systemd-invoked and the checkout is behind origin/main" {
    setup_main_mocks
    export ORCHESTRATOR_SELF_UPDATE_MANAGED="1"
    git_commits_behind() { printf '3'; return 0; }
    fetch_all_priorities() {
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    local discord_log="${TEST_TMP}/discord_log"
    notify_discord_self_update_stale() { printf 'notified\n' >> "${discord_log}"; }
    local claude_log="${TEST_TMP}/claude_log"
    invoke_claude() { printf 'called\n' >> "${claude_log}"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"3 commit(s) behind origin/main"* ]]
    [ -f "${discord_log}" ]
    [ ! -f "${claude_log}" ]
}

@test "main does not refuse to run when ORCHESTRATOR_SELF_UPDATE_MANAGED is unset, even when the checkout is behind origin/main (#1298 review — loop/manual invocation must not be gated by the systemd-only policy)" {
    setup_main_mocks
    # ORCHESTRATOR_SELF_UPDATE_MANAGED deliberately left unset by setup_main_mocks — this is
    # loop's or a manual invocation's shape, neither of which lib/systemd-units' ExecStartPre ran
    # ahead of. Deliberately NOT testing this via systemd's generic INVOCATION_ID: a manual shell
    # descended from an unrelated systemd --user session would have that set too, which is
    # exactly the false-positive this variable exists to avoid (#1298 review).
    git_commits_behind() { printf '3'; return 0; }
    fetch_all_priorities() {
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    local discord_log="${TEST_TMP}/discord_log"
    notify_discord_self_update_stale() { printf 'notified\n' >> "${discord_log}"; }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 0; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"behind origin/main"* ]]
    [ ! -f "${discord_log}" ]
}

@test "main proceeds normally when systemd-invoked and the checkout is up to date with origin/main" {
    setup_main_mocks
    export ORCHESTRATOR_SELF_UPDATE_MANAGED="1"
    git_commits_behind() { printf '0'; return 0; }
    fetch_all_priorities() {
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 0; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"behind origin/main"* ]]
}

@test "main proceeds normally when systemd-invoked and git_commits_behind is inconclusive (e.g. origin/main does not exist yet)" {
    setup_main_mocks
    export ORCHESTRATOR_SELF_UPDATE_MANAGED="1"
    git_commits_behind() { return 1; }
    fetch_all_priorities() {
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 0; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"behind origin/main"* ]]
}

# --- main: self-update staleness check against the installed tool's commit (#2253) -----------------------------------

_GATE_TOOL_COMMIT="0123456789abcdef0123456789abcdef01234567"

@test "main does not report a stale self-update when the checkout is held at the installed tool's commit behind origin/main (#2253)" {
    setup_main_mocks
    export ORCHESTRATOR_SELF_UPDATE_MANAGED="1"
    self_update_target() { printf '%s' "${_GATE_TOOL_COMMIT}"; }
    git_commits_behind() {
        if [ "$3" = "origin/main" ]; then printf '4'; else printf '0'; fi
        return 0
    }
    fetch_all_priorities() {
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    local discord_log="${TEST_TMP}/discord_log"
    notify_discord_self_update_stale() { printf 'notified\n' >> "${discord_log}"; }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 0; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"commit(s) behind"* ]]
    [ ! -f "${discord_log}" ]
}

@test "main refuses to run and reports the count behind origin/main when the checkout is behind the installed tool's commit (#2253)" {
    setup_main_mocks
    export ORCHESTRATOR_SELF_UPDATE_MANAGED="1"
    self_update_target() { printf '%s' "${_GATE_TOOL_COMMIT}"; }
    git_commits_behind() {
        if [ "$3" = "origin/main" ]; then printf '5'; else printf '2'; fi
        return 0
    }
    fetch_all_priorities() {
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    local discord_log="${TEST_TMP}/discord_log"
    notify_discord_self_update_stale() { printf '%s\n' "$3" >> "${discord_log}"; }
    local claude_log="${TEST_TMP}/claude_log"
    invoke_claude() {
        printf 'called\n' >> "${claude_log}"
        printf '12345678-1234-1234-1234-123456789abc\n'
    }

    run main
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"2 commit(s) behind the installed tool's commit ${_GATE_TOOL_COMMIT} (5 behind origin/main)"* ]]
    [ "$(cat "${discord_log}")" = "5" ]
    [ ! -f "${claude_log}" ]
}

@test "main measures the stale self-update against origin/main when self_update_target gives origin/main (#2253)" {
    setup_main_mocks
    export ORCHESTRATOR_SELF_UPDATE_MANAGED="1"
    self_update_target() { printf 'origin/main'; }
    local behind_log="${TEST_TMP}/behind_log"
    git_commits_behind() {
        printf '%s\n' "$3" >> "${behind_log}"
        printf '3'
        return 0
    }
    fetch_all_priorities() {
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    notify_discord_self_update_stale() { :; }

    run main
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"3 commit(s) behind origin/main — the self-update step did not converge"* ]]
    [ "$(cat "${behind_log}")" = "origin/main" ]
}

@test "main does not ask for the self-update target when ORCHESTRATOR_SELF_UPDATE_MANAGED is unset (#2253)" {
    setup_main_mocks
    local target_log="${TEST_TMP}/target_log"
    self_update_target() {
        printf 'asked\n' >> "${target_log}"
        printf 'origin/main'
    }
    git_commits_behind() {
        printf '3'
        return 0
    }
    fetch_all_priorities() {
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 0; }

    run main
    [ "${status}" -eq 0 ]
    [ ! -f "${target_log}" ]
}

# --- self_update_target (lib/git, #2253) ------------------------------------------------------------------------------

# Points SELF_UPDATE_SCRIPT at a stub whose body is $1, and which logs the ORCHESTRATOR_CMD it saw
_stub_self_update_script() {
    SELF_UPDATE_SCRIPT="${TEST_TMP}/self-update-stub"
    # shellcheck disable=SC2016  # the stub's own expansion, written literally
    printf '#!/bin/bash\nprintf "%%s\\n" "${ORCHESTRATOR_CMD:-unset}" > "%s/script-env"\n%s\n' "${TEST_TMP}" "$1" \
        > "${SELF_UPDATE_SCRIPT}"
    chmod +x "${SELF_UPDATE_SCRIPT}"
}

@test "self_update_target prints the commit the self-update script prints with --print-target" {
    # shellcheck disable=SC2016  # the stub's own $1, written literally
    _stub_self_update_script '[ "$1" = --print-target ] || exit 9; printf "%s\n" 0123456789abcdef0123456789abcdef01234567'
    run self_update_target "${TEST_TMP}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "0123456789abcdef0123456789abcdef01234567" ]
}

@test "self_update_target gives origin/main when the script fails, prints something else, or is missing" {
    _stub_self_update_script 'exit 1'
    run self_update_target "${TEST_TMP}"
    [ "${output}" = "origin/main" ]

    _stub_self_update_script 'printf "HEAD\n"'
    run self_update_target "${TEST_TMP}"
    [ "${output}" = "origin/main" ]

    _stub_self_update_script 'printf "0123456789abcdef\n"'
    run self_update_target "${TEST_TMP}"
    [ "${output}" = "origin/main" ]

    SELF_UPDATE_SCRIPT="${TEST_TMP}/no-such-script"
    run self_update_target "${TEST_TMP}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "origin/main" ]
}

@test "self_update_target hides the ORCHESTRATOR_CMD lib/globals picked from the script, but passes one the environment set" {
    _stub_self_update_script 'printf "origin/main\n"'
    export ORCHESTRATOR_CMD="${TEST_TMP}/some-tool"

    ORCHESTRATOR_CMD_FROM_ENVIRONMENT=0
    self_update_target "${TEST_TMP}" > /dev/null
    [ "$(cat "${TEST_TMP}/script-env")" = "unset" ]

    ORCHESTRATOR_CMD_FROM_ENVIRONMENT=1
    self_update_target "${TEST_TMP}" > /dev/null
    [ "$(cat "${TEST_TMP}/script-env")" = "${TEST_TMP}/some-tool" ]
}

@test "self_update_target runs this checkout's self-update script, which names the installed tool's commit" {
    local repo="${TEST_TMP}/target-repo" remote commit tool="${XDG_STATE_HOME}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd"
    remote=$(setup_local_git_remote "${repo}")
    advance_remote_main "${remote}" 2
    git -C "${repo}" fetch -q origin
    commit=$(git -C "${repo}" rev-parse origin/main~1)
    mkdir -p "${tool%/*}"
    printf '#!/bin/bash\nprintf "%%s\\n" "0.0.10.1-main+%s"\n' "${commit}" > "${tool}"
    chmod +x "${tool}"
    [ "${SELF_UPDATE_SCRIPT}" = "${REPO_ROOT}/self-update" ]
    ORCHESTRATOR_CMD_FROM_ENVIRONMENT=0

    run self_update_target "${repo}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "${commit}" ]
}

# --- force_push_keeps_remote_commits / try_nonagentic_rebase (#2142) --------------------------------------------------

# A checkout with feat/1-x pushed and tracking origin, and someone else's later commit pushed to it from another clone,
# so the checkout's copy of the branch is stale. Prints the remote's new head.
_setup_stale_pr_branch() {
    local remote_dir="$1" other="${TEST_TMP}/other-clone"
    git -C "${REPO_WORK_DIR}" checkout -q -b feat/1-x
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit -q --allow-empty -m mine
    git -C "${REPO_WORK_DIR}" push -q -u origin feat/1-x
    git -C "${REPO_WORK_DIR}" checkout -q main
    git clone -q "${remote_dir}" "${other}"
    git -C "${other}" config core.hooksPath /dev/null
    git -C "${other}" checkout -q feat/1-x
    git -C "${other}" -c commit.gpgsign=false -c user.email=t@example.com -c user.name=Test \
        commit -q --allow-empty -m theirs
    git -C "${other}" push -q origin feat/1-x
    git -C "${remote_dir}" rev-parse refs/heads/feat/1-x
}

@test "try_nonagentic_rebase won't force-push a stale local branch over commits pushed to it since, and leaves origin as it was (#2142)" {
    local remote_dir theirs
    remote_dir=$(setup_ensure_repo_current_remote)
    theirs=$(_setup_stale_pr_branch "${remote_dir}")
    advance_remote_main "${remote_dir}" 1
    git -C "${REPO_WORK_DIR}" fetch -q origin

    run try_nonagentic_rebase feat/1-x
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"Not force-pushing 'feat/1-x'"*"would throw them away"* ]]
    [ "$(git -C "${remote_dir}" rev-parse refs/heads/feat/1-x)" = "${theirs}" ]
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = main ]
}

@test "try_nonagentic_rebase force-pushes the rebased branch when origin's head is already part of it (#2142)" {
    local remote_dir
    remote_dir=$(setup_ensure_repo_current_remote)
    git -C "${REPO_WORK_DIR}" checkout -q -b feat/1-x
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit -q --allow-empty -m mine
    git -C "${REPO_WORK_DIR}" push -q -u origin feat/1-x
    git -C "${REPO_WORK_DIR}" checkout -q main
    advance_remote_main "${remote_dir}" 1
    git -C "${REPO_WORK_DIR}" fetch -q origin

    run try_nonagentic_rebase feat/1-x
    [ "${status}" -eq 0 ]
    git -C "${remote_dir}" merge-base --is-ancestor refs/heads/main refs/heads/feat/1-x
}

@test "force_push_keeps_remote_commits passes a branch origin doesn't have and refuses when origin can't be read (#2142)" {
    setup_ensure_repo_current_remote > /dev/null
    git -C "${REPO_WORK_DIR}" checkout -q -b feat/2-new
    run force_push_keeps_remote_commits feat/2-new
    [ "${status}" -eq 0 ]
    git -C "${REPO_WORK_DIR}" config remote.origin.url "${TEST_TMP}/no-such-remote.git"
    run force_push_keeps_remote_commits feat/2-new
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"Could not read 'feat/2-new' on origin"* ]]
}

# --- main() fails closed on reads it cannot make (#252, slice 72 of ~95) ----------------------------------------------

@test "main skips an item whose gate cannot be decided, counting an error (#252)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    item_gate() { _ITEM_GATE=""; }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Could not check Issue #10 in org/repo from the priorities API — skipping this item"* ]]
    [[ "${output}" != *"Found actionable"* ]]
    [[ "${output}" == *"errors: 1"* ]]
}

@test "main skips an issue whose state cannot be read rather than treat it as closed (#252)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    issue_field() { return 1; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to read the state of Issue #10 in org/repo — skipping this item for now"* ]]
    [[ "${output}" != *"Found actionable"* ]]
    [[ "${output}" != *"closed"* ]]
    [[ "${output}" == *"errors: 1"* ]]
}

@test "main skips an issue whose assignees cannot be read (#252)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    issue_assigned_to_another() { return 2; }
    _GH_ME="testuser"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to read the assignees of Issue #10 in org/repo — skipping this item for now"* ]]
    [[ "${output}" != *"Found actionable"* ]]
    [[ "${output}" == *"errors: 1"* ]]
}

@test "main skips a PR whose assignees cannot be read, and the rest of its repository (#252)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":10,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]\n'
    }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"assignees":[]}\n'; }
    pr_json_has_blocked_label() { return 1; }
    pr_json_assigned_to_another() { return 2; }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    _GH_ME="testuser"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to read the assignees of PR #5 in org/repo — skipping this item for now"* ]]
    [[ "${output}" != *"Found actionable"* ]]
    [[ "${output}" == *"errors: 1"* ]]
}

@test "main skips an Issue whose fields the tool cannot read, never taking it for a closed one (#252)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    tool_stub_answer 3 "" discovery issue-fields

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to read the fields of Issue #10 in org/repo — skipping this item for now"* ]]
    [[ "${output}" != *"Found actionable"* ]]
    [[ "${output}" != *"no longer open"* ]]
    [[ "${output}" == *"errors: 1"* ]]
}

@test "main skips an Issue's open PR whose fields the tool cannot read, and the rest of its repository, without tagging anything (#252)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":11,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]\n'
    }
    find_open_nonblocked_pr_for_repo() { printf '5'; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"assignees":[]}\n'; }
    tag_pr_closed_issue() { printf 'TAGGED %s\n' "$*"; }
    tool_stub_answer 3 "" discovery pr-fields
    tool_stub_answer 3 "" discovery pr-fields-for

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to read the fields of PR #5 in org/repo — skipping this item for now"* ]]
    [[ "${output}" != *"TAGGED"* ]]
    [[ "${output}" != *"Found actionable"* ]]
    [[ "${output}" != *"Issue #11"*"switching to PR workflow"* ]]
}

@test "main skips a PR whose fields the tool cannot read, and the rest of its repository (#252)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":10,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]\n'
    }
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"assignees":[]}\n'; }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    tool_stub_answer 3 "" discovery pr-fields
    tool_stub_answer 3 "" discovery pr-fields-for

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to read the fields of PR #5 in org/repo — skipping this item for now"* ]]
    [[ "${output}" != *"Found actionable"* ]]
    [[ "${output}" == *"errors: 1"* ]]
}
