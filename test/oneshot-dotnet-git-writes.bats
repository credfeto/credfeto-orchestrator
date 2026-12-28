#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# The lib/git writes (#252). The ones the shell still makes (the pre-check's detached checkout and restore) always ask ORCHESTRATOR_CMD git (_git_tool_did): no switch,
# no capability check, no dry run and no bash version; since slice 127 of 128 the writes of the Work block (the
# checkout kept current, the autostash, the clones, the rules update and the push after a non-agentic rebase) are the
# tool's own run work-prepare and work-ready steps, tested in C#. They take the tool's status when it is git's own (0,
# 1, 128 or 129); on any other exit they warn that the write was not done and return 1, running no git, and every
# caller fails closed.
# the shell parity tests (deleted) checked what both sides do.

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
# discovery read, a run step, a git read or a state read or write that always asks the tool goes to the tool stub
# (test/tool_stub.bash) instead and is not logged here.
make_git_writes_cmd_stub() {
    make_stub_multiline fake-orchestrator \
        "case \"\$1\" in checks | discovery) exec $(printf '%q' "${STUB_BIN}/orchestrator-tool-stub") \"\$@\" ;; esac" \
        "case \"\$1 \$2\" in 'run issue-path' | 'run pr-path' | 'run work-'*) exec $(printf '%q' "${STUB_BIN}/orchestrator-tool-stub") \"\$@\" ;; esac" \
        "[ \"\$1\" != git ] || case \"\$2\" in ${_GIT_READS}) exec $(printf '%q' "${STUB_BIN}/orchestrator-tool-stub") \"\$@\" ;; esac" \
        "[ \"\$1\" != state ] || case \"\$2\" in infra-failures | env-unblock-attempts | invocations | marker | runaway-backstop | session-outcome | last-diagnostic | precheck-result | pull-duration-baseline | rate-limit | ${_STATE_WRITES}) exec $(printf '%q' "${STUB_BIN}/orchestrator-tool-stub") \"\$@\" ;; esac" \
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

# Calls every shell function that always asks the tool, once each with every option it passes, in the order
# _always_asked_lines lists them, ignoring their status (stderr to ${TEST_TMP}/always.stderr)
_call_always_asked_writes() {
    {
        checkout_detached 0123456789abcdef0123456789abcdef01234567
        restore_checkout "feat/1 x"
    } 2> "${TEST_TMP}/always.stderr" || true
}

# What _call_always_asked_writes asks of the tool, for REPO_WORK_DIR "/work/my repo"
_always_asked_lines() {
    printf '%s\n' "checkout-detached --repo /work/my repo --commit 0123456789abcdef0123456789abcdef01234567" \
        "restore-checkout --repo /work/my repo --ref feat/1 x"
}

# The warning _git_tool_did gives when the tool gives no answer: ORCHESTRATOR_CMD, command $1, exit $2, the write $3
_not_done() {
    printf '%s git %s failed (exit %s); %s not done' "${ORCHESTRATOR_CMD}" "$1" "$2" "$3"
}

# Logs every git the shell runs from now on to ${TEST_TMP}/git_calls, one line of arguments a call, and runs the real
# git, so a test can tell that bash ran no git itself
_log_git_calls() {
    local real_git
    real_git=$(command -v git)
    make_stub_multiline git "printf '%s\n' \"\$*\" >> $(printf '%q' "${TEST_TMP}/git_calls")" \
        "exec $(printf '%q' "${real_git}") \"\$@\""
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

@test "the git writes' switch and its dry run are gone, as are the clones', the push's and the clean's own dry runs (#252)" {
    local writes="ORCHESTRATOR_DOTNET_""GIT_WRITES" writes_dry_run="ORCHESTRATOR_DOTNET_""GIT_WRITES_DRY_RUN"
    local clone_dry_run="ORCHESTRATOR_DOTNET_GIT_CLONE_""DRY_RUN" push_dry_run="ORCHESTRATOR_DOTNET_GIT_PUSH_""DRY_RUN"
    local clean_dry_run="ORCHESTRATOR_DOTNET_GIT_CLEAN_""DRY_RUN"
    run env -u ORCHESTRATOR_CMD -u "${writes}" -u "${writes_dry_run}" \
        -u "${push_dry_run}" -u "${clone_dry_run}" -u "${clean_dry_run}" \
        N1="${writes}" N2="${writes_dry_run}" N3="${push_dry_run}" N4="${clone_dry_run}" N5="${clean_dry_run}" bash -c \
        'source "'"${REPO_ROOT}"'/oneshot"; printf "%s %s %s %s %s" "${!N1-unset}" "${!N2-unset}" "${!N3-unset}" \
            "${!N4-unset}" "${!N5-unset}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unset unset unset unset unset" ]
}
@test "the git writes ask ORCHESTRATOR_CMD git the same, never with --dry-run, whatever leftover switch and dry run settings say (#252)" {
    make_git_writes_cmd_stub
    REPO_WORK_DIR="/work/my repo"
    OWNER=org
    REPO=repo
    local writes dry_run
    for writes in 0 1; do
        for dry_run in 0 1 yes; do
            rm -f "${TEST_TMP}/cmd_args"
            printf -v "ORCHESTRATOR_DOTNET_""GIT_WRITES" '%s' "${writes}"
            printf -v "ORCHESTRATOR_DOTNET_""GIT_WRITES_DRY_RUN" '%s' "${dry_run}"
            printf -v "ORCHESTRATOR_DOTNET_GIT_CLONE_""DRY_RUN" '%s' 1
            printf -v "ORCHESTRATOR_DOTNET_GIT_PUSH_""DRY_RUN" '%s' "${dry_run}"
            printf -v "ORCHESTRATOR_DOTNET_GIT_CLEAN_""DRY_RUN" '%s' "${dry_run}"
            _call_always_asked_writes
            [ "$(_asked_writes)" = "$(_always_asked_lines)" ]
            [ "$(cat "${TEST_TMP}/always.stderr")" = "$(_always_asked_lines | sed 's/.*/tool stderr/')" ]
        done
    done
}

@test "the git writes ask the tool whatever its capability list names (#252)" {
    make_git_writes_cmd_stub
    REPO_WORK_DIR="/work/my repo"
    OWNER=org
    REPO=repo
    ORCHESTRATOR_CMD_CHECKED=1
    ORCHESTRATOR_CMD_CAPABILITIES=$'\n''git head-sha'$'\n'
    _call_always_asked_writes
    [ "$(_asked_writes)" = "$(_always_asked_lines)" ]
}
@test "checkout_detached and restore_checkout return the tool's own status without running git (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    local exit_code head
    head=$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)
    _commit_tracked_file
    printf '*.log\n' > "${REPO_WORK_DIR}/.git/info/exclude"
    printf 'built\n' > "${REPO_WORK_DIR}/out.log"
    printf 'changed\n' >> "${REPO_WORK_DIR}/tracked.txt"
    for exit_code in 0 1 128 129; do
        printf '%s' "${exit_code}" > "${TEST_TMP}/status"
        run --separate-stderr checkout_detached "${head}"
        [ "${status}" -eq "${exit_code}" ]
        run --separate-stderr restore_checkout no-such-branch
        [ "${status}" -eq "${exit_code}" ]
    done
    [ -f "${REPO_WORK_DIR}/out.log" ]
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = main ]
    [ -n "$(git -C "${REPO_WORK_DIR}" status --porcelain --untracked-files=no)" ]
}

@test "checkout_detached and restore_checkout warn and return 1, running no git, when the tool does not do them (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    local head
    _commit_tracked_file
    head=$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)
    printf '*.log\n' > "${REPO_WORK_DIR}/.git/info/exclude"
    printf 'built\n' > "${REPO_WORK_DIR}/out.log"
    _log_git_calls
    printf '125' > "${TEST_TMP}/status"
    run --separate-stderr checkout_detached "${head}"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"$(_not_done checkout-detached 125 "the detached checkout")" ]]
    [ ! -e "${TEST_TMP}/git_calls" ]
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = main ]
    git -C "${REPO_WORK_DIR}" checkout -q --detach "${head}"
    rm -f "${TEST_TMP}/git_calls"
    printf 'changed\n' >> "${REPO_WORK_DIR}/tracked.txt"
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr restore_checkout main
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"$(_not_done restore-checkout 127 "the restore")" ]]
    [[ "${stderr}" != *"running git in bash"* ]]
    [ ! -e "${TEST_TMP}/git_calls" ]
    [ -z "$(git -C "${REPO_WORK_DIR}" branch --show-current)" ]
    [ -f "${REPO_WORK_DIR}/out.log" ]
    [ -n "$(git -C "${REPO_WORK_DIR}" status --porcelain --untracked-files=no)" ]
}
@test "ensure_precheck_result checks out and restores the clone through the tool, flags a restore that fails, and runs no pre-check when the checkout gets no answer (#252)" {
    make_git_writes_cmd_stub
    _setup_git_checkout
    SESSION_BASE_DIR="${TEST_TMP}/session"
    PRECHECK_TIMEOUT_MINUTES=20
    # shellcheck disable=SC2329  # called by ensure_precheck_result, until the stand-in below replaces it
    run_precommit_precheck() { PRECHECK_STATUS=pass; }
    local head
    head=$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)
    ensure_precheck_result "PullRequest_7" "${head}" PullRequest 7 2> /dev/null
    [ "${PRECHECK_STATUS}" = pass ]
    [ "${PRECHECK_RESTORE_FAILED}" = 0 ]
    [ "$(_asked_writes)" = "checkout-detached --repo ${REPO_WORK_DIR} --commit ${head}
restore-checkout --repo ${REPO_WORK_DIR} --ref main" ]
    rm "${TEST_TMP}/cmd_args"
    printf '1' > "${TEST_TMP}/status-restore-checkout"
    ensure_precheck_result "PullRequest_8" "${head}" PullRequest 8 2> "${TEST_TMP}/stderr"
    grep -q "Failed to return org/repo to main after the pre-check" "${TEST_TMP}/stderr"
    [ "${PRECHECK_RESTORE_FAILED}" = 1 ]
    rm "${TEST_TMP}/cmd_args"
    printf '125' > "${TEST_TMP}/status-restore-checkout"
    ensure_precheck_result "PullRequest_11" "${head}" PullRequest 11 2> "${TEST_TMP}/stderr"
    grep -q "$(_not_done restore-checkout 125 "the restore")" "${TEST_TMP}/stderr"
    [ "${PRECHECK_RESTORE_FAILED}" = 1 ]
    rm "${TEST_TMP}/cmd_args" "${TEST_TMP}/status-restore-checkout"
    printf '1' > "${TEST_TMP}/status-checkout-detached"
    ensure_precheck_result "PullRequest_9" "${head}" PullRequest 9 2> /dev/null
    [ "${PRECHECK_RESTORE_FAILED}" = 0 ]
    [ "${PRECHECK_STATUS}" = error ]
    [ "${PRECHECK_ERROR}" = "commit ${head} could not be checked out" ]
    [ "$(_asked_writes)" = "checkout-detached --repo ${REPO_WORK_DIR} --commit ${head}" ]
    rm "${TEST_TMP}/cmd_args"
    printf '125' > "${TEST_TMP}/status-checkout-detached"
    run_precommit_precheck() {
        PRECHECK_STATUS=pass
        : > "${TEST_TMP}/precheck-ran"
    }
    ensure_precheck_result "PullRequest_10" "${head}" PullRequest 10 2> /dev/null
    [ "${PRECHECK_STATUS}" = error ]
    [ "${PRECHECK_ERROR}" = "commit ${head} could not be checked out" ]
    [ ! -e "${TEST_TMP}/precheck-ran" ]
    [ "$(_asked_writes)" = "checkout-detached --repo ${REPO_WORK_DIR} --commit ${head}" ]
}
