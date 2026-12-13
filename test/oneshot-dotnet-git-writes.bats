#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# ORCHESTRATOR_DOTNET_GIT_WRITES (#252): on by default where ORCHESTRATOR_CMD is found; when on, the lib/git writes (those that keep the checkout
# current, the push after a non-agentic rebase, the autostash push and drop, the clones and the rules checkout's update,
# the clean after each session and the pre-check's detached checkout and restore) ask ORCHESTRATOR_CMD git to do them, take its status when it is git's own (0, 1, 128 or 129) and run their bash version,
# with a warning, when it is not. With ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN=1 as well, the tool is asked with
# --dry-run and bash always does the write; the push is a dry run too while ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN is
# anything but 0 (on by default), the clones and the pull while ORCHESTRATOR_DOTNET_GIT_CLONE_DRY_RUN is 1 (off by
# default), and the clean and the restore while ORCHESTRATOR_DOTNET_GIT_CLEAN_DRY_RUN is anything but 0 (on by
# default). test/oneshot-git-writes-parity.bats checks what both sides do.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# The lib/git reads, which the tool stub answers with its git stand-ins
_GIT_READS='head-sha | current-branch | uncommitted-changes | origin-branch-exists | porcelain-status | changed-file-count | stash-head | autostashes-beyond-keep | commits-behind | stale-issue-branch'

# The lib/state writes that always ask the tool (since slices 86 and 87 of ~108), which the tool stub makes as bash
# made them
_STATE_WRITES='save-infra-failures | save-invocations | save-env-unblock-attempts | save-rate-limit | clear-rate-limit | mark | clear | save-digest-marker | prune-session-denials | save-project-cache | save-precheck-result | save-last-diagnostic | record-pull-duration | record-preflight-failure | append-session-denials | ensure-item-dir | link-pivot-dir'

# A stand-in for the tool: appends its arguments to ${TEST_TMP}/cmd_args (one a line, then ---), writes "tool stderr"
# to stderr and exits with ${TEST_TMP}/status-<write> or ${TEST_TMP}/status (0 when neither is there). A checks call, a
# discovery read, a git read or a state read or write that always asks the tool goes to the tool stub
# (test/tool_stub.bash) instead and is not logged here.
make_git_writes_cmd_stub() {
    make_stub_multiline fake-orchestrator \
        "case \"\$1\" in checks | discovery) exec $(printf '%q' "${STUB_BIN}/orchestrator-tool-stub") \"\$@\" ;; esac" \
        "[ \"\$1\" != git ] || case \"\$2\" in ${_GIT_READS}) exec $(printf '%q' "${STUB_BIN}/orchestrator-tool-stub") \"\$@\" ;; esac" \
        "[ \"\$1\" != state ] || case \"\$2\" in infra-failures | env-unblock-attempts | invocations | marker | last-diagnostic | precheck-result | pull-duration-baseline | rate-limit | ${_STATE_WRITES}) exec $(printf '%q' "${STUB_BIN}/orchestrator-tool-stub") \"\$@\" ;; esac" \
        '{ printf "%s\n" "$@"; printf -- "---\n"; } >> "${TEST_TMP}/cmd_args"' \
        'printf "tool stderr\n" >&2' \
        'if [ -f "${TEST_TMP}/status-$2" ]; then exit "$(cat "${TEST_TMP}/status-$2")"; fi' \
        'if [ -f "${TEST_TMP}/status" ]; then exit "$(cat "${TEST_TMP}/status")"; fi' \
        'exit 0'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

# The writes the stand-in was asked for, one "<write> <options...>" line each
_asked_writes() {
    [ -f "${TEST_TMP}/cmd_args" ] || return 0
    awk '$0 == "---" { print line; line = ""; next } { line = (line == "" ? $0 : line " " $0) }' "${TEST_TMP}/cmd_args" \
        | sed 's/^git //'
}

# A real clone on main, pushed to a local origin, so the bash versions have something to change
_setup_git_checkout() {
    REPO_WORK_DIR="${TEST_TMP}/work/repo"
    OWNER=org
    REPO=repo
    REPO_FULL=org/repo
    setup_local_git_remote > /dev/null
}

# Commits a tracked file, tracked.txt, to the checkout _setup_git_checkout made, so a change to it can be reset
_commit_tracked_file() {
    printf 'one\n' > "${REPO_WORK_DIR}/tracked.txt"
    git -C "${REPO_WORK_DIR}" add tracked.txt
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit -q -m tracked
}

@test "with no ORCHESTRATOR_CMD, ORCHESTRATOR_DOTNET_GIT_WRITES falls back to off; its dry run defaults to off, the push's and the clean's own dry runs to on and the clones' to off (#252)" {
    run env -u ORCHESTRATOR_CMD -u ORCHESTRATOR_DOTNET_GIT_WRITES -u ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN \
        -u ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN -u ORCHESTRATOR_DOTNET_GIT_CLONE_DRY_RUN \
        -u ORCHESTRATOR_DOTNET_GIT_CLEAN_DRY_RUN bash -c \
        'source "'"${REPO_ROOT}"'/oneshot"; printf "%s %s %s %s %s" "${ORCHESTRATOR_DOTNET_GIT_WRITES}" \
            "${ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN}" "${ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN}" \
            "${ORCHESTRATOR_DOTNET_GIT_CLONE_DRY_RUN}" "${ORCHESTRATOR_DOTNET_GIT_CLEAN_DRY_RUN}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "0 0 1 0 1" ]
}

@test "the lib/git writes never run ORCHESTRATOR_CMD while ORCHESTRATOR_DOTNET_GIT_WRITES is off, dry run or not (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    local dry_run
    for dry_run in 0 1; do
        ORCHESTRATOR_DOTNET_GIT_WRITES=0
        ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN="${dry_run}"
        ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN="${dry_run}"
        ORCHESTRATOR_DOTNET_GIT_CLONE_DRY_RUN="${dry_run}"
        ORCHESTRATOR_DOTNET_GIT_CLEAN_DRY_RUN="${dry_run}"
        clone_repository "${TEST_TMP}/remote.git" "${TEST_TMP}/clones/${dry_run}/clone" 2> /dev/null
        [ -d "${TEST_TMP}/clones/${dry_run}/clone/.git" ]
        pull_fast_forward "${TEST_TMP}/clones/${dry_run}/clone" > /dev/null 2>&1
        checkout_branch_in "${TEST_TMP}/clones/${dry_run}/clone" main quiet
        reset_origin_remote
        [ "$(git -C "${REPO_WORK_DIR}" config remote.origin.url)" = git@github.com:org/repo.git ]
        git -C "${REPO_WORK_DIR}" remote set-url origin "${TEST_TMP}/remote.git"
        fetch_origin_prune
        fetch_origin_prune quiet
        checkout_branch main 2> /dev/null
        force_checkout_branch main quiet
        rebase_onto_origin_main > /dev/null
        rebase_onto_origin_main abort > /dev/null
        checkout_tracking_branch main > /dev/null 2>&1
        push_with_lease 2> /dev/null
        printf 'dirty\n' > "${REPO_WORK_DIR}/new.txt"
        stash_push_checkout "autostash ${dry_run}"
        drop_stash 'stash@{0}'
        printf 'built\n' > "${REPO_WORK_DIR}/out.log"
        printf '*.log\n' > "${REPO_WORK_DIR}/.git/info/exclude"
        checkout_detached "$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)"
        restore_checkout main
        [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = main ]
        [ ! -e "${REPO_WORK_DIR}/out.log" ]
        printf 'built\n' > "${REPO_WORK_DIR}/out.log"
        clean_ignored_files > /dev/null
        [ ! -e "${REPO_WORK_DIR}/out.log" ]
    done
    [ ! -f "${TEST_TMP}/cmd_args" ]
    [ -z "$(git -C "${REPO_WORK_DIR}" stash list)" ]
}

@test "each lib/git write hands its write and options to ORCHESTRATOR_CMD git when switched on (#252)" {
    make_git_writes_cmd_stub
    REPO_WORK_DIR="/work/my repo"
    OWNER=org
    REPO=repo
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN=0
    ORCHESTRATOR_DOTNET_GIT_CLEAN_DRY_RUN=0
    reset_origin_remote
    fetch_origin_prune
    fetch_origin_prune quiet
    checkout_branch "feat/1 x"
    checkout_branch main quiet
    force_checkout_branch main
    force_checkout_branch main quiet
    rebase_onto_origin_main
    rebase_onto_origin_main abort
    checkout_tracking_branch feat/2-y
    push_with_lease
    stash_push_checkout "orchestrator-autostash main 2026-01-01T00:00:00Z: dirty tree on unowned branch"
    drop_stash 'stash@{3}'
    clone_repository git@github.com:org/repo.git "/work/my clone"
    pull_fast_forward "/work/my rules"
    checkout_branch_in "/work/my rules" main
    checkout_branch_in "/work/my rules" main quiet
    clean_ignored_files
    checkout_detached 0123456789abcdef0123456789abcdef01234567
    restore_checkout "feat/1 x"
    [ "$(_asked_writes)" = "reset-origin-remote --repo /work/my repo --url git@github.com:org/repo.git
fetch-prune --repo /work/my repo
fetch-prune --repo /work/my repo --hide-errors
checkout-branch --repo /work/my repo --branch feat/1 x
checkout-branch --repo /work/my repo --branch main --hide-errors
checkout-branch --repo /work/my repo --branch main --force
checkout-branch --repo /work/my repo --branch main --force --hide-errors
rebase-onto --repo /work/my repo --upstream origin/main
rebase-onto --repo /work/my repo --upstream origin/main --abort-on-failure
checkout-tracking-branch --repo /work/my repo --branch feat/2-y --fallback main
push-with-lease --repo /work/my repo
stash-push --repo /work/my repo --message orchestrator-autostash main 2026-01-01T00:00:00Z: dirty tree on unowned branch
stash-drop --repo /work/my repo --ref stash@{3}
clone --repo /work/my clone --url git@github.com:org/repo.git
pull-ff-only --repo /work/my rules
checkout-branch --repo /work/my rules --branch main
checkout-branch --repo /work/my rules --branch main --hide-errors
clean-ignored --repo /work/my repo
checkout-detached --repo /work/my repo --commit 0123456789abcdef0123456789abcdef01234567
restore-checkout --repo /work/my repo --ref feat/1 x" ]
}

@test "a lib/git write returns the tool's own status without running git, its output passed through (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    local exit_code head
    head=$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)
    for exit_code in 0 1 128 129; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        run --separate-stderr checkout_branch no-such-branch
        [ "${status}" -eq "${exit_code}" ]
        [ "${stderr}" = "tool stderr" ]
        run --separate-stderr checkout_tracking_branch no-such-branch
        [ "${status}" -eq "${exit_code}" ]
        run --separate-stderr fetch_origin_prune
        [ "${status}" -eq "${exit_code}" ]
    done
    printf '1' > "${TEST_TMP}/status"
    run --separate-stderr reset_origin_remote
    [ "${status}" -eq 1 ]
    [ "$(git -C "${REPO_WORK_DIR}" config remote.origin.url)" = "${TEST_TMP}/remote.git" ]
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = main ]
    [ "$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)" = "${head}" ]
}

@test "a lib/git write runs in bash, with a warning, when ORCHESTRATOR_CMD refuses, fails or is missing (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    git -C "${REPO_WORK_DIR}" checkout -q -b feat/1-x
    git -C "${REPO_WORK_DIR}" push -q origin feat/1-x
    git -C "${REPO_WORK_DIR}" checkout -q main
    local exit_code
    for exit_code in 2 3 125 130 143; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        run --separate-stderr checkout_branch feat/1-x
        [ "${status}" -eq 0 ]
        [[ "${stderr}" == *"fake-orchestrator git checkout-branch failed (exit ${exit_code}); running git in bash instead"* ]]
        [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = feat/1-x ]
        run --separate-stderr force_checkout_branch main quiet
        [ "${status}" -eq 0 ]
        [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = main ]
        run --separate-stderr checkout_branch no-such-branch
        [ "${status}" -eq 1 ]
        [[ "${stderr}" == *"pathspec 'no-such-branch' did not match"* ]]
    done
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr reset_origin_remote
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"no-such-tool git reset-origin-remote failed (exit 127); running git in bash instead"* ]]
    [ "$(git -C "${REPO_WORK_DIR}" config remote.origin.url)" = git@github.com:org/repo.git ]
}

@test "a dry run asks the tool with --dry-run, then bash does the write, warning when the dry run failed (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN=1
    run --separate-stderr reset_origin_remote
    [ "${status}" -eq 0 ]
    [ "${stderr}" = "tool stderr" ]
    [ "$(git -C "${REPO_WORK_DIR}" config remote.origin.url)" = git@github.com:org/repo.git ]
    [ "$(_asked_writes)" = "reset-origin-remote --repo ${REPO_WORK_DIR} --url git@github.com:org/repo.git --dry-run" ]
    git -C "${REPO_WORK_DIR}" remote set-url origin "${TEST_TMP}/remote.git"
    printf '3' > "${TEST_TMP}/status"
    run --separate-stderr checkout_branch no-such-branch
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"fake-orchestrator git checkout-branch --dry-run failed (exit 3); running git in bash"* ]]
    [[ "${stderr}" == *"pathspec 'no-such-branch' did not match"* ]]
    printf '0' > "${TEST_TMP}/status"
    run --separate-stderr rebase_onto_origin_main abort
    [ "${status}" -eq 0 ]
    [[ "${stderr}" != *"failed"* ]]
    [[ "${output}" == *"is up to date"* ]]
}

@test "the checkout writes ask the tool only for commands its capability list names (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    ORCHESTRATOR_CMD_CHECKED=1
    ORCHESTRATOR_CMD_CAPABILITIES=$'\n''git head-sha'$'\n'
    run --separate-stderr checkout_branch main
    [ "${status}" -eq 0 ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
}

@test "ensure_repo_current, checkout_item_branch, recover_orphaned_branch and try_nonagentic_rebase hand their writes to the tool when switched on (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN=0
    git -C "${REPO_WORK_DIR}" checkout -q -b feat/1-x
    git -C "${REPO_WORK_DIR}" push -q origin feat/1-x
    run ensure_repo_current
    [ "${status}" -eq 0 ]
    local repo="${REPO_WORK_DIR}"
    [ "$(_asked_writes)" = "reset-origin-remote --repo ${repo} --url git@github.com:org/repo.git
fetch-prune --repo ${repo}
checkout-branch --repo ${repo} --branch main
rebase-onto --repo ${repo} --upstream origin/main --abort-on-failure" ]
    rm "${TEST_TMP}/cmd_args"
    run checkout_item_branch feat/1-x
    [ "${status}" -eq 0 ]
    run checkout_item_branch main
    [ "${status}" -eq 0 ]
    [ "$(_asked_writes)" = "checkout-tracking-branch --repo ${repo} --branch feat/1-x --fallback main
checkout-branch --repo ${repo} --branch main" ]
    rm "${TEST_TMP}/cmd_args"
    git -C "${REPO_WORK_DIR}" checkout -q -b gone/2
    run recover_orphaned_branch
    [ "${status}" -eq 0 ]
    [ "$(_asked_writes)" = "fetch-prune --repo ${repo} --hide-errors
checkout-branch --repo ${repo} --branch main --force
rebase-onto --repo ${repo} --upstream origin/main" ]
    rm "${TEST_TMP}/cmd_args"
    printf '%s' 0 > "${TEST_TMP}/status"
    run try_nonagentic_rebase gone/2
    [ "${status}" -eq 0 ]
    [ "$(_asked_writes)" = "reset-origin-remote --repo ${repo} --url git@github.com:org/repo.git
checkout-branch --repo ${repo} --branch gone/2
rebase-onto --repo ${repo} --upstream origin/main --abort-on-failure
push-with-lease --repo ${repo}
checkout-branch --repo ${repo} --branch main --hide-errors" ]
}

@test "try_nonagentic_rebase returns 1 and goes back to main when the tool's push fails (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN=0
    printf '1' > "${TEST_TMP}/status-push-with-lease"
    run try_nonagentic_rebase feat/1-x
    [ "${status}" -eq 1 ]
    [ "$(_asked_writes | tail -2)" = "push-with-lease --repo ${REPO_WORK_DIR}
checkout-branch --repo ${REPO_WORK_DIR} --branch main --hide-errors" ]
}

@test "push_with_lease, stash_push_checkout and drop_stash return the tool's own status without running git (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN=0
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit -q --allow-empty -m local
    local exit_code head
    head=$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)
    printf 'dirty\n' > "${REPO_WORK_DIR}/new.txt"
    for exit_code in 0 1 128 129; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        run --separate-stderr push_with_lease
        [ "${status}" -eq "${exit_code}" ]
        [ "${stderr}" = "tool stderr" ]
        run --separate-stderr stash_push_checkout message
        [ "${status}" -eq "${exit_code}" ]
        run --separate-stderr drop_stash 'stash@{0}'
        [ "${status}" -eq "${exit_code}" ]
    done
    [ "$(git -C "${TEST_TMP}/remote.git" rev-parse main)" != "${head}" ]
    [ -f "${REPO_WORK_DIR}/new.txt" ]
    [ -z "$(git -C "${REPO_WORK_DIR}" stash list)" ]
}

@test "push_with_lease, stash_push_checkout and drop_stash run in bash, with a warning, when the tool does not do them (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN=0
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit -q --allow-empty -m local
    printf '3' > "${TEST_TMP}/status"
    run --separate-stderr push_with_lease
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"fake-orchestrator git push-with-lease failed (exit 3); running git in bash instead"* ]]
    [ "$(git -C "${TEST_TMP}/remote.git" rev-parse main)" = "$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)" ]
    printf 'dirty\n' > "${REPO_WORK_DIR}/new.txt"
    printf '125' > "${TEST_TMP}/status"
    run --separate-stderr stash_push_checkout "kept by bash"
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"fake-orchestrator git stash-push failed (exit 125); running git in bash instead"* ]]
    [ "${output}" = "" ]
    [ ! -f "${REPO_WORK_DIR}/new.txt" ]
    [ "$(git -C "${REPO_WORK_DIR}" stash list --format=%gs)" = "On main: kept by bash" ]
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr drop_stash 'stash@{0}'
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"no-such-tool git stash-drop failed (exit 127); running git in bash instead"* ]]
    [ -z "$(git -C "${REPO_WORK_DIR}" stash list)" ]
    run --separate-stderr drop_stash 'stash@{0}'
    [ "${status}" -ne 0 ]
    [ "${output}" = "" ]
}

@test "a dry run of push_with_lease, stash_push_checkout and drop_stash logs through the tool, then bash does the write (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN=1
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit -q --allow-empty -m local
    run --separate-stderr push_with_lease
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == "tool stderr"* ]]
    [ "$(git -C "${TEST_TMP}/remote.git" rev-parse main)" = "$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)" ]
    printf 'dirty\n' > "${REPO_WORK_DIR}/new.txt"
    run --separate-stderr stash_push_checkout "dry run"
    [ "${status}" -eq 0 ]
    [ "$(git -C "${REPO_WORK_DIR}" stash list --format=%gs)" = "On main: dry run" ]
    printf '3' > "${TEST_TMP}/status"
    run --separate-stderr drop_stash 'stash@{0}'
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"fake-orchestrator git stash-drop --dry-run failed (exit 3); running git in bash"* ]]
    [ -z "$(git -C "${REPO_WORK_DIR}" stash list)" ]
    [ "$(_asked_writes)" = "push-with-lease --repo ${REPO_WORK_DIR} --dry-run
stash-push --repo ${REPO_WORK_DIR} --message dry run --dry-run
stash-drop --repo ${REPO_WORK_DIR} --ref stash@{0} --dry-run" ]
}

@test "push_with_lease is a dry run when either dry run setting is on, the stash writes only with ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    local writes_dry_run push_dry_run push_flag stash_flag head
    for writes_dry_run in 0 1; do
        for push_dry_run in 0 1; do
            rm -f "${TEST_TMP}/cmd_args"
            ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN="${writes_dry_run}"
            ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN="${push_dry_run}"
            push_flag=""
            stash_flag=""
            if [ "${writes_dry_run}" = 1 ] || [ "${push_dry_run}" = 1 ]; then
                push_flag=" --dry-run"
            fi
            if [ "${writes_dry_run}" = 1 ]; then
                stash_flag=" --dry-run"
            fi
            git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit -q --allow-empty -m "local ${writes_dry_run} ${push_dry_run}"
            head=$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)
            run --separate-stderr push_with_lease
            [ "${status}" -eq 0 ]
            if [ -n "${push_flag}" ]; then
                # the tool only logged the push, and bash pushed
                [ "$(git -C "${TEST_TMP}/remote.git" rev-parse main)" = "${head}" ]
            else
                # the tool (the stand-in) pushed, so git did not
                [ "$(git -C "${TEST_TMP}/remote.git" rev-parse main)" != "${head}" ]
            fi
            printf 'dirty\n' > "${REPO_WORK_DIR}/new.txt"
            run --separate-stderr stash_push_checkout "combination ${writes_dry_run} ${push_dry_run}"
            [ "${status}" -eq 0 ]
            run --separate-stderr drop_stash 'stash@{0}'
            rm -f "${REPO_WORK_DIR}/new.txt"
            [ "$(_asked_writes)" = "push-with-lease --repo ${REPO_WORK_DIR}${push_flag}
stash-push --repo ${REPO_WORK_DIR} --message combination ${writes_dry_run} ${push_dry_run}${stash_flag}
stash-drop --repo ${REPO_WORK_DIR} --ref stash@{0}${stash_flag}" ]
        done
    done
    [ -z "$(git -C "${REPO_WORK_DIR}" stash list)" ]
}

@test "push_with_lease stays a dry run unless ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN is exactly 0 (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN=0
    local value
    for value in 1 yes ''; do
        ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN="${value}"
        push_with_lease 2> /dev/null
    done
    unset ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN
    push_with_lease 2> /dev/null
    [ "$(_asked_writes)" = "push-with-lease --repo ${REPO_WORK_DIR} --dry-run
push-with-lease --repo ${REPO_WORK_DIR} --dry-run
push-with-lease --repo ${REPO_WORK_DIR} --dry-run
push-with-lease --repo ${REPO_WORK_DIR} --dry-run" ]
}

@test "autostash_dirty_checkout and prune_autostashes hand their stash writes to the tool when switched on (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    AUTOSTASH_MESSAGE_PREFIX=orchestrator-autostash
    AUTOSTASH_KEEP=1
    local i
    for i in 1 2 3; do
        printf '%s\n' "${i}" > "${REPO_WORK_DIR}/file-${i}.txt"
        git -C "${REPO_WORK_DIR}" stash push -q --include-untracked -m "orchestrator-autostash main ${i}: old"
    done
    printf 'dirty\n' > "${REPO_WORK_DIR}/new.txt"
    printf '1' > "${TEST_TMP}/status-stash-push"
    run --separate-stderr autostash_dirty_checkout main
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"Failed to stash the uncommitted changes on 'main' for org/repo"* ]]
    [[ "$(_asked_writes)" =~ ^"stash-push --repo ${REPO_WORK_DIR} --message orchestrator-autostash main "[0-9TZ:-]+": dirty tree on unowned branch"$ ]]
    rm "${TEST_TMP}/cmd_args"
    run --separate-stderr prune_autostashes
    [ "${status}" -eq 0 ]
    [ "$(_asked_writes)" = "stash-drop --repo ${REPO_WORK_DIR} --ref stash@{2}
stash-drop --repo ${REPO_WORK_DIR} --ref stash@{1}" ]
    [[ "${stderr}" == *"Dropped old autostash stash@{2} for org/repo (keeping the newest 1): orchestrator-autostash main 1: old"* ]]
    [ "$(git -C "${REPO_WORK_DIR}" stash list | wc -l)" -eq 3 ]
    printf '1' > "${TEST_TMP}/status-stash-drop"
    run --separate-stderr prune_autostashes
    [[ "${stderr}" == *"Failed to drop old autostash stash@{2} for org/repo: orchestrator-autostash main 1: old"* ]]
}

@test "try_nonagentic_rebase returns to main through the tool when its branch checkout fails (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    printf '1' > "${TEST_TMP}/status-checkout-branch"
    run try_nonagentic_rebase feat/9-z
    [ "${status}" -eq 1 ]
    [ "$(_asked_writes)" = "reset-origin-remote --repo ${REPO_WORK_DIR} --url git@github.com:org/repo.git
checkout-branch --repo ${REPO_WORK_DIR} --branch feat/9-z
checkout-branch --repo ${REPO_WORK_DIR} --branch main --hide-errors" ]
}

@test "clone_repository and pull_fast_forward return the tool's own status without running git (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    advance_remote_main "${TEST_TMP}/remote.git"
    local exit_code head
    head=$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)
    for exit_code in 0 1 128 129; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        run --separate-stderr clone_repository "${TEST_TMP}/remote.git" "${TEST_TMP}/new/clone"
        [ "${status}" -eq "${exit_code}" ]
        [ "${stderr}" = "tool stderr" ]
        run --separate-stderr pull_fast_forward "${REPO_WORK_DIR}"
        [ "${status}" -eq "${exit_code}" ]
    done
    [ ! -e "${TEST_TMP}/new" ]
    [ "$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)" = "${head}" ]
}

@test "clone_repository and pull_fast_forward run in bash, with a warning, when the tool does not do them (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    advance_remote_main "${TEST_TMP}/remote.git"
    local exit_code
    for exit_code in 2 3 125 130; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        run --separate-stderr clone_repository "${TEST_TMP}/remote.git" "${TEST_TMP}/new/${exit_code}/clone"
        [ "${status}" -eq 0 ]
        [[ "${stderr}" == *"fake-orchestrator git clone failed (exit ${exit_code}); running git in bash instead"* ]]
        [ "$(git -C "${TEST_TMP}/new/${exit_code}/clone" rev-parse HEAD)" = "$(git -C "${TEST_TMP}/remote.git" rev-parse main)" ]
    done
    run --separate-stderr pull_fast_forward "${REPO_WORK_DIR}"
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"fake-orchestrator git pull-ff-only failed (exit 130); running git in bash instead"* ]]
    [ "$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)" = "$(git -C "${TEST_TMP}/remote.git" rev-parse main)" ]
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    printf 'not a directory\n' > "${TEST_TMP}/afile"
    run --separate-stderr clone_repository "${TEST_TMP}/remote.git" "${TEST_TMP}/afile/clone"
    [ "${status}" -eq 2 ]
    [[ "${stderr}" == *"no-such-tool git clone failed (exit 127); running git in bash instead"* ]]
    [[ "${stderr}" == *"mkdir: "* ]]
    run --separate-stderr clone_repository "${TEST_TMP}/missing.git" "${TEST_TMP}/new/missing"
    [ "${status}" -eq 128 ]
    [ ! -e "${TEST_TMP}/new/missing" ]
}

@test "the clones and the pull are dry runs when either ORCHESTRATOR_DOTNET_GIT_CLONE_DRY_RUN or the writes' dry run is on, the checkout only with the writes' (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    local writes_dry_run clone_dry_run clone_flag checkout_flag target
    for writes_dry_run in 0 1; do
        for clone_dry_run in 0 1 yes; do
            rm -f "${TEST_TMP}/cmd_args"
            ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN="${writes_dry_run}"
            ORCHESTRATOR_DOTNET_GIT_CLONE_DRY_RUN="${clone_dry_run}"
            target="${TEST_TMP}/dry/${writes_dry_run}-${clone_dry_run}/clone"
            clone_flag=""
            checkout_flag=""
            if [ "${writes_dry_run}" = 1 ] || [ "${clone_dry_run}" = 1 ]; then
                clone_flag=" --dry-run"
            fi
            if [ "${writes_dry_run}" = 1 ]; then
                checkout_flag=" --dry-run"
            fi
            run --separate-stderr clone_repository "${TEST_TMP}/remote.git" "${target}"
            [ "${status}" -eq 0 ]
            if [ -n "${clone_flag}" ]; then
                # the tool only logged the clone, and bash cloned
                [ -d "${target}/.git" ]
            else
                # the tool (the stand-in) cloned, so git did not
                [ ! -e "${target}" ]
            fi
            run --separate-stderr pull_fast_forward "${REPO_WORK_DIR}"
            [ "${status}" -eq 0 ]
            run --separate-stderr checkout_branch_in "${REPO_WORK_DIR}" main
            [ "${status}" -eq 0 ]
            [ "$(_asked_writes)" = "clone --repo ${target} --url ${TEST_TMP}/remote.git${clone_flag}
pull-ff-only --repo ${REPO_WORK_DIR}${clone_flag}
checkout-branch --repo ${REPO_WORK_DIR} --branch main${checkout_flag}" ]
        done
    done
}

@test "ensure_rules_current and ensure_repo_current hand their clones, checkout and pull to the tool when switched on (#252)" {
    make_git_writes_cmd_stub
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    RULES_DIR="${TEST_TMP}/work/org/repo/rules"
    REPO_WORK_DIR="${TEST_TMP}/work/org/repo/repo"
    OWNER=org
    REPO=repo
    REPO_FULL=org/repo
    run ensure_rules_current
    [ "${status}" -eq 0 ]
    run ensure_repo_current
    [ "${status}" -eq 0 ]
    mkdir -p "${RULES_DIR}/.git"
    run ensure_rules_current
    [ "${status}" -eq 0 ]
    [ "$(_asked_writes)" = "clone --repo ${RULES_DIR} --url git@github.com:credfeto/cs-template.git
clone --repo ${REPO_WORK_DIR} --url git@github.com:org/repo.git
checkout-branch --repo ${RULES_DIR} --branch main
pull-ff-only --repo ${RULES_DIR}" ]
    rm "${TEST_TMP}/cmd_args"
    printf '1' > "${TEST_TMP}/status-pull-ff-only"
    run ensure_rules_current
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"Failed to update cs-template at ${RULES_DIR}"* ]]
    printf '1' > "${TEST_TMP}/status-checkout-branch"
    run ensure_rules_current
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"Failed to switch cs-template to main at ${RULES_DIR}"* ]]
    rm -r "${RULES_DIR}"
    printf '128' > "${TEST_TMP}/status-clone"
    run ensure_rules_current
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"Failed to clone cs-template to ${RULES_DIR}"* ]]
    run ensure_repo_current
    [ "${status}" -ne 0 ]
    [[ "${output}" == *"Failed to clone org/repo to ${REPO_WORK_DIR}"* ]]
}

@test "ensure_rules_current and ensure_repo_current still say when the parent directory cannot be made, the tool refusing (#252)" {
    make_git_writes_cmd_stub
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    printf 'not a directory\n' > "${TEST_TMP}/afile"
    RULES_DIR="${TEST_TMP}/afile/rules"
    REPO_WORK_DIR="${TEST_TMP}/afile/repo"
    OWNER=org
    REPO=repo
    REPO_FULL=org/repo
    printf '3' > "${TEST_TMP}/status-clone"
    run ensure_rules_current
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"fake-orchestrator git clone failed (exit 3); running git in bash instead"* ]]
    [[ "${output}" == *"Failed to create parent directory for ${RULES_DIR}"* ]]
    run ensure_repo_current
    [ "${status}" -ne 0 ]
    [[ "${output}" == *"Failed to create parent directory for ${REPO_WORK_DIR}"* ]]
}

@test "clean_ignored_files, checkout_detached and restore_checkout return the tool's own status without running git (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    ORCHESTRATOR_DOTNET_GIT_CLEAN_DRY_RUN=0
    local exit_code head
    head=$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)
    _commit_tracked_file
    printf '*.log\n' > "${REPO_WORK_DIR}/.git/info/exclude"
    printf 'built\n' > "${REPO_WORK_DIR}/out.log"
    printf 'changed\n' >> "${REPO_WORK_DIR}/tracked.txt"
    for exit_code in 0 1 128 129; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        run --separate-stderr clean_ignored_files
        [ "${status}" -eq "${exit_code}" ]
        [ "${stderr}" = "tool stderr" ]
        run --separate-stderr checkout_detached "${head}"
        [ "${status}" -eq "${exit_code}" ]
        run --separate-stderr restore_checkout no-such-branch
        [ "${status}" -eq "${exit_code}" ]
    done
    [ -f "${REPO_WORK_DIR}/out.log" ]
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = main ]
    [ -n "$(git -C "${REPO_WORK_DIR}" status --porcelain --untracked-files=no)" ]
}

@test "clean_ignored_files, checkout_detached and restore_checkout run in bash, with a warning, when the tool does not do them (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    ORCHESTRATOR_DOTNET_GIT_CLEAN_DRY_RUN=0
    local head
    _commit_tracked_file
    head=$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)
    printf '*.log\n' > "${REPO_WORK_DIR}/.git/info/exclude"
    printf 'built\n' > "${REPO_WORK_DIR}/out.log"
    printf '3' > "${TEST_TMP}/status"
    run --separate-stderr clean_ignored_files
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"fake-orchestrator git clean-ignored failed (exit 3); running git in bash instead"* ]]
    [ "${output}" = "Removing out.log" ]
    [ ! -e "${REPO_WORK_DIR}/out.log" ]
    printf '125' > "${TEST_TMP}/status"
    run --separate-stderr checkout_detached "${head}"
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"fake-orchestrator git checkout-detached failed (exit 125); running git in bash instead"* ]]
    [ -z "$(git -C "${REPO_WORK_DIR}" branch --show-current)" ]
    run --separate-stderr checkout_detached no-such-commit
    [ "${status}" -ne 0 ]
    [[ "${stderr}" != *"no-such-commit"* ]]
    printf 'built\n' > "${REPO_WORK_DIR}/out.log"
    printf 'changed\n' >> "${REPO_WORK_DIR}/tracked.txt"
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr restore_checkout main
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"no-such-tool git restore-checkout failed (exit 127); running git in bash instead"* ]]
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = main ]
    [ ! -e "${REPO_WORK_DIR}/out.log" ]
    [ -z "$(git -C "${REPO_WORK_DIR}" status --porcelain)" ]
    run --separate-stderr restore_checkout no-such-branch
    [ "${status}" -eq 1 ]
    [[ "${stderr}" != *"no-such-branch"* ]]
}

@test "the clean and the restore are dry runs unless ORCHESTRATOR_DOTNET_GIT_CLEAN_DRY_RUN is exactly 0, the detached checkout only with the writes' (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    local writes_dry_run clean_dry_run clean_flag checkout_flag head
    head=$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)
    printf '*.log\n' > "${REPO_WORK_DIR}/.git/info/exclude"
    for writes_dry_run in 0 1; do
        for clean_dry_run in 0 1 yes ''; do
            rm -f "${TEST_TMP}/cmd_args"
            ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN="${writes_dry_run}"
            ORCHESTRATOR_DOTNET_GIT_CLEAN_DRY_RUN="${clean_dry_run}"
            clean_flag=""
            checkout_flag=""
            if [ "${writes_dry_run}" = 1 ] || [ "${clean_dry_run}" != 0 ]; then
                clean_flag=" --dry-run"
            fi
            if [ "${writes_dry_run}" = 1 ]; then
                checkout_flag=" --dry-run"
            fi
            printf 'built\n' > "${REPO_WORK_DIR}/out.log"
            run --separate-stderr clean_ignored_files
            [ "${status}" -eq 0 ]
            if [ -n "${clean_flag}" ]; then
                # the tool only logged the clean, and bash cleaned
                [ ! -e "${REPO_WORK_DIR}/out.log" ]
            else
                # the tool (the stand-in) cleaned, so git did not
                [ -f "${REPO_WORK_DIR}/out.log" ]
            fi
            run --separate-stderr checkout_detached "${head}"
            [ "${status}" -eq 0 ]
            run --separate-stderr restore_checkout main
            [ "${status}" -eq 0 ]
            [ "$(_asked_writes)" = "clean-ignored --repo ${REPO_WORK_DIR}${clean_flag}
checkout-detached --repo ${REPO_WORK_DIR} --commit ${head}${checkout_flag}
restore-checkout --repo ${REPO_WORK_DIR} --ref main${clean_flag}" ]
            git -C "${REPO_WORK_DIR}" checkout -q main
        done
    done
}

@test "ensure_precheck_result checks out and restores the clone through the tool when switched on (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    ORCHESTRATOR_DOTNET_GIT_CLEAN_DRY_RUN=0
    SESSION_BASE_DIR="${TEST_TMP}/session"
    PRECHECK_TIMEOUT_MINUTES=20
    run_precommit_precheck() { PRECHECK_STATUS=pass; }
    local head
    head=$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)
    ensure_precheck_result "PullRequest_7" "${head}" PullRequest 7 2> /dev/null
    [ "${PRECHECK_STATUS}" = pass ]
    [ "$(_asked_writes)" = "checkout-detached --repo ${REPO_WORK_DIR} --commit ${head}
restore-checkout --repo ${REPO_WORK_DIR} --ref main" ]
    rm "${TEST_TMP}/cmd_args"
    printf '1' > "${TEST_TMP}/status-restore-checkout"
    ensure_precheck_result "PullRequest_8" "${head}" PullRequest 8 2> "${TEST_TMP}/stderr"
    grep -q "Failed to return org/repo to main after the pre-check" "${TEST_TMP}/stderr"
    rm "${TEST_TMP}/cmd_args"
    printf '1' > "${TEST_TMP}/status-checkout-detached"
    ensure_precheck_result "PullRequest_9" "${head}" PullRequest 9 2> /dev/null
    [ "${PRECHECK_STATUS}" = error ]
    [ "${PRECHECK_ERROR}" = "commit ${head} could not be checked out" ]
    [ "$(_asked_writes)" = "checkout-detached --repo ${REPO_WORK_DIR} --commit ${head}" ]
}

@test "main hands the clean after a session to the tool when switched on (#252)" {
    setup_main_mocks
    make_git_writes_cmd_stub
    ORCHESTRATOR_DOTNET_GIT_WRITES=1
    ORCHESTRATOR_DOTNET_GIT_CLEAN_DRY_RUN=0
    fetch_all_priorities() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    local git_log="${TEST_TMP}/git_calls"
    make_stub_multiline git "printf '%s\n' \"\$*\" >> \"${git_log}\"" 'exit 0'
    run main
    [ "${status}" -eq 0 ]
    [ "$(_asked_writes)" = "clean-ignored --repo ${REPO_WORK_DIR}" ]
    run grep -q "clean -fdX" "${git_log}"
    [ "${status}" -ne 0 ]
}
