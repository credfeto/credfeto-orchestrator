#!/usr/bin/env bats

# Pinned execution (#2253, lib/pinned-exec): a run the service unit starts re-runs oneshot from a detached worktree of
# the self-installed tool's commit when the checkout is ahead of it, and otherwise runs the checkout's own code with
# one log line naming why. Every test uses a real git checkout whose commits hold a stand-in oneshot that prints where
# it ran from, its arguments and the two variables the re-run is given, and a stub tool that prints a --version.

# shellcheck disable=SC2034  # globals set here are read by the sourced oneshot and lib/ files
# shellcheck disable=SC2016  # the bash -c programs are single-quoted on purpose
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable changes are scoped to each test on purpose

load test_helper

declare -g CHECKOUT TOOL

setup() {
    setup_isolated_env
    source_oneshot
    unset ORCHESTRATOR_PINNED_EXEC ORCHESTRATOR_PINNED_CHECKOUT ORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL
    export ORCHESTRATOR_SELF_UPDATE_MANAGED=1
    ORCHESTRATOR_CMD_FROM_ENVIRONMENT=0
    PINNED_EXEC_LOCK_WAIT_SECS=10
    CHECKOUT="${TEST_TMP}/checkout"
    setup_local_git_remote "${CHECKOUT}" > /dev/null
    ONESHOT_DIR="${CHECKOUT}"
    TOOL="${ORCHESTRATOR_CMD_INSTALL_DIR}/current/${ORCHESTRATOR_CMD_BINARY}"
}

teardown() {
    cleanup_stubs
}

# Commits a stand-in oneshot labelled $1 to the checkout, with lib/pinned-exec unless $2 is 0, and prints the commit
commit_code() {
    local label="$1" with_lib="${2:-1}"
    cat > "${CHECKOUT}/oneshot" << EOF
#!/bin/bash
printf 'ran ${label} from %s args: %s guard=%s checkout=%s\n' "\$(cd "\$(dirname "\${BASH_SOURCE[0]}")" && pwd)" "\$*" "\${ORCHESTRATOR_PINNED_EXEC:-}" "\${ORCHESTRATOR_PINNED_CHECKOUT:-}"
EOF
    chmod +x "${CHECKOUT}/oneshot"
    mkdir -p "${CHECKOUT}/lib"
    if [ "${with_lib}" = 0 ]; then
        rm -f "${CHECKOUT}/lib/pinned-exec"
    else
        printf '# shellcheck shell=bash\n' > "${CHECKOUT}/lib/pinned-exec"
    fi
    git -C "${CHECKOUT}" add -A
    git -C "${CHECKOUT}" -c commit.gpgsign=false commit -q -m "${label}"
    git -C "${CHECKOUT}" rev-parse HEAD
}

# Installs a stub self-installed tool whose --version prints $1 and exits $2 (default 0)
install_tool() {
    local version="$1" status="${2:-0}"
    mkdir -p "${TOOL%/*}"
    # shellcheck disable=SC2016  # $1 is the stub's own argument, written literally
    printf '#!/bin/bash\n[ "$1" = --version ] || exit 9\nprintf "%%s\\n" %q\nexit %s\n' "${version}" "${status}" > "${TOOL}"
    chmod +x "${TOOL}"
}

# The tool at $1 (a commit) and the checkout one commit ahead of it; prints the tool's commit
tool_one_behind() {
    local tool_commit
    tool_commit=$(commit_code v1)
    commit_code v2 > /dev/null
    install_tool "0.0.10.4223-main+${tool_commit}"
    printf '%s' "${tool_commit}"
}

pinned_worktrees() {
    git -C "${CHECKOUT}" worktree list --porcelain | grep -c "^worktree ${PINNED_EXEC_DIR}/" || true
}

# --- the re-run -------------------------------------------------------------------------------------------------------

@test "exec_pinned_oneshot re-runs oneshot from a worktree of the tool's commit when the checkout is ahead of it" {
    local c1
    c1=$(tool_one_behind)

    run exec_pinned_oneshot --owner acme
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"ran v1 from ${PINNED_EXEC_DIR}/${c1} args: --owner acme guard=${c1} checkout=${CHECKOUT}"* ]]
    [[ "${output}" == *"Pinned execution: running the installed tool's commit ${c1} from ${PINNED_EXEC_DIR}/${c1}; this checkout is 1 commit(s) ahead of it"* ]]
    [ "$(git -C "${PINNED_EXEC_DIR}/${c1}" rev-parse HEAD)" = "${c1}" ]
    # The checkout is not moved
    [ "$(git -C "${CHECKOUT}" log -1 --format=%s)" = "v2" ]
    [ -f "${PINNED_EXEC_DIR}/${c1}.since" ]
    [ -f "${PINNED_EXEC_DIR}/${c1}.used" ]
}

@test "exec_pinned_oneshot passes no arguments when main had none" {
    local c1
    c1=$(tool_one_behind)

    run exec_pinned_oneshot
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"ran v1 from ${PINNED_EXEC_DIR}/${c1} args:  guard=${c1}"* ]]
}

@test "main re-runs from the pinned worktree with its own arguments, before anything else it does" {
    local c1
    c1=$(tool_one_behind)
    # Anything after the re-run point would show up as these
    # shellcheck disable=SC2329  # called by main
    apply_dotnet_test_bed_defaults() { printf 'test-bed defaults ran\n'; }
    # shellcheck disable=SC2329  # called by main
    load_env_config() { printf 'env loaded\n'; }

    run main --owner acme
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"ran v1 from ${PINNED_EXEC_DIR}/${c1} args: --owner acme guard=${c1} checkout=${CHECKOUT}"* ]]
    [[ "${output}" != *"test-bed defaults ran"* ]]
    [[ "${output}" != *"env loaded"* ]]
}

@test "exec_pinned_oneshot reuses the worktree while the tool's commit is unchanged" {
    local c1 since
    c1=$(tool_one_behind)
    run exec_pinned_oneshot
    [ "${status}" -eq 0 ]
    since=$(cat "${PINNED_EXEC_DIR}/${c1}.since")
    : > "${PINNED_EXEC_DIR}/${c1}/kept-marker"
    touch -d '2 hours ago' "${PINNED_EXEC_DIR}/${c1}.used"

    run exec_pinned_oneshot
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"ran v1 from ${PINNED_EXEC_DIR}/${c1}"* ]]
    [ -f "${PINNED_EXEC_DIR}/${c1}/kept-marker" ]
    [ "$(cat "${PINNED_EXEC_DIR}/${c1}.since")" = "${since}" ]
    # Marked used again
    [ -z "$(find "${PINNED_EXEC_DIR}/${c1}.used" -mmin +60)" ]
    [ "$(pinned_worktrees)" -eq 1 ]
}

@test "exec_pinned_oneshot creates a broken worktree again" {
    local c1
    c1=$(tool_one_behind)
    run exec_pinned_oneshot
    rm "${PINNED_EXEC_DIR}/${c1}/oneshot"

    run exec_pinned_oneshot
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"ran v1 from ${PINNED_EXEC_DIR}/${c1}"* ]]
    [ "$(pinned_worktrees)" -eq 1 ]
}

@test "exec_pinned_oneshot creates a half-made worktree (no .since stamp) again" {
    local c1
    c1=$(tool_one_behind)
    mkdir -p "${PINNED_EXEC_DIR}/${c1}"
    : > "${PINNED_EXEC_DIR}/${c1}/leftover"

    run exec_pinned_oneshot
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"ran v1 from ${PINNED_EXEC_DIR}/${c1}"* ]]
    [ ! -e "${PINNED_EXEC_DIR}/${c1}/leftover" ]
}

@test "exec_pinned_oneshot moves on to a newer tool's commit" {
    local c1 c2
    c1=$(commit_code v1)
    c2=$(commit_code v2)
    commit_code v3 > /dev/null
    install_tool "0.0.10.1-main+${c1}"
    run exec_pinned_oneshot
    [[ "${output}" == *"ran v1 from ${PINNED_EXEC_DIR}/${c1}"* ]]

    install_tool "0.0.10.2-main+${c2}"
    run exec_pinned_oneshot
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"ran v2 from ${PINNED_EXEC_DIR}/${c2} args:  guard=${c2}"* ]]
    [[ "${output}" == *"this checkout is 1 commit(s) ahead of it"* ]]
    # The old one may still be running a sibling unit's tick, so it stays until it ages out
    [ -d "${PINNED_EXEC_DIR}/${c1}" ]
    [ "$(pinned_worktrees)" -eq 2 ]
}

# --- the re-run guard -------------------------------------------------------------------------------------------------

@test "exec_pinned_oneshot never re-runs a re-run (ORCHESTRATOR_PINNED_EXEC set)" {
    tool_one_behind > /dev/null
    export ORCHESTRATOR_PINNED_EXEC=0123456789abcdef0123456789abcdef01234567

    run exec_pinned_oneshot --owner acme
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ ! -e "${PINNED_EXEC_DIR}" ]
}

@test "exec_pinned_oneshot does nothing, saying nothing, in a run the service unit did not start" {
    tool_one_behind > /dev/null
    unset ORCHESTRATOR_SELF_UPDATE_MANAGED

    run exec_pinned_oneshot --owner acme
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ ! -e "${PINNED_EXEC_DIR}" ]
}

# --- fallbacks: the checkout's own code runs, with one line naming why ------------------------------------------------

# Runs exec_pinned_oneshot and checks it returned without re-running and logged reason $1
expect_checkout_code() {
    run exec_pinned_oneshot --owner acme
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"ran v"* ]]
    [[ "${output}" == *"Pinned execution: running this checkout's code: $1"* ]]
}

@test "the checkout's code runs when ORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL is 0 in the environment" {
    tool_one_behind > /dev/null
    export ORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL=0
    expect_checkout_code "ORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL is 0"
}

@test "the checkout's code runs when ORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL is 0 in .env" {
    tool_one_behind > /dev/null
    mkdir -p "${XDG_CONFIG_HOME}/orchestrator"
    printf 'GH_TOKEN=x\nORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL="0"\r\n' > "${XDG_CONFIG_HOME}/orchestrator/.env"
    expect_checkout_code "ORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL is 0"
    # Reading the setting has none of load_env_config's side effects
    [ -z "${GH_TOKEN:-}" ]
}

@test "ORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL in .env wins over the environment, as load_env_config's settings do" {
    local c1
    c1=$(tool_one_behind)
    export ORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL=0
    mkdir -p "${XDG_CONFIG_HOME}/orchestrator"
    printf "ORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL='1'\n" > "${XDG_CONFIG_HOME}/orchestrator/.env"

    run exec_pinned_oneshot
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"ran v1 from ${PINNED_EXEC_DIR}/${c1}"* ]]
}

@test "the tool is followed when ORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL is anything but 0" {
    local c1
    c1=$(tool_one_behind)
    export ORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL=1

    run exec_pinned_oneshot
    [[ "${output}" == *"ran v1 from ${PINNED_EXEC_DIR}/${c1}"* ]]
}

@test "the checkout's code runs when the environment sets ORCHESTRATOR_CMD" {
    tool_one_behind > /dev/null
    ORCHESTRATOR_CMD_FROM_ENVIRONMENT=1
    expect_checkout_code "ORCHESTRATOR_CMD is set by the environment, so the self-installed tool is not the one that runs"
}

@test "the checkout's code runs when no tool is installed" {
    commit_code v1 > /dev/null
    expect_checkout_code "no self-installed tool at ${TOOL}"
}

@test "the checkout's code runs when the installed tool is not executable" {
    tool_one_behind > /dev/null
    chmod -x "${TOOL}"
    expect_checkout_code "no self-installed tool at ${TOOL}"
}

@test "the checkout's code runs when the tool's --version fails" {
    local c1
    c1=$(tool_one_behind)
    install_tool "0.0.10.1-main+${c1}" 3
    expect_checkout_code "the self-installed tool's --version names no commit"
}

@test "the checkout's code runs when the tool's --version hangs" {
    local c1
    c1=$(tool_one_behind)
    printf '#!/bin/bash\nsleep 30\n' > "${TOOL}"
    PINNED_EXEC_VERSION_TIMEOUT_SECS=1
    expect_checkout_code "the self-installed tool's --version names no commit"
}

@test "the checkout's code runs when the tool's --version names no commit" {
    tool_one_behind > /dev/null
    install_tool "0.0.10.1-main"
    expect_checkout_code "the self-installed tool's --version names no commit"
}

@test "pinned_exec_tool_commit reads only a whole 40-character lower-case commit at the end of one line" {
    local c=476dc6262232a085ed0ce4716ea47c01f083fdc9
    install_tool "0.0.10.4223-main+${c}"
    run pinned_exec_tool_commit "${TOOL}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "${c}" ]

    local bad
    for bad in "0.0.10.4223-main+${c:0:39}" "0.0.10.4223-main+${c^^}" "0.0.10.4223-main+${c}x" "+${c}" \
        "0.0.10.4223-main+${c} trailing" $'first line\n0.0.10.4223-main+'"${c}"; do
        install_tool "${bad}"
        run pinned_exec_tool_commit "${TOOL}"
        if [ "${status}" -ne 1 ] || [ -n "${output}" ]; then
            printf 'accepted: %q -> %s\n' "${bad}" "${output}" >&2
            return 1
        fi
    done
}

@test "the checkout's code runs, with nothing re-run, when the checkout is at the tool's commit" {
    local c1
    c1=$(commit_code v1)
    install_tool "0.0.10.1-main+${c1}"
    expect_checkout_code "this checkout is at the installed tool's commit ${c1}"
    [ ! -e "${PINNED_EXEC_DIR}/${c1}" ]
}

@test "the checkout's code runs when the tool's commit is not in the checkout" {
    commit_code v1 > /dev/null
    install_tool "0.0.10.1-pull-9-merge+0123456789abcdef0123456789abcdef01234567"
    expect_checkout_code "the installed tool's commit 0123456789abcdef0123456789abcdef01234567 is not in this checkout"
}

@test "the checkout's code runs when the tool's commit is not an ancestor of the checkout's HEAD" {
    local side
    commit_code v1 > /dev/null
    git -C "${CHECKOUT}" checkout -q -b side
    side=$(commit_code side)
    git -C "${CHECKOUT}" checkout -q main
    commit_code v2 > /dev/null
    install_tool "0.0.10.1-main+${side}"
    expect_checkout_code "the installed tool's commit ${side} is not an ancestor of this checkout's HEAD"
}

@test "the checkout's code runs, and never moves back, when the tool's commit is ahead of the checkout" {
    local c1 c2
    c1=$(commit_code v1)
    c2=$(commit_code v2)
    git -C "${CHECKOUT}" reset -q --hard "${c1}"
    install_tool "0.0.10.2-main+${c2}"
    expect_checkout_code "the installed tool's commit ${c2} is not an ancestor of this checkout's HEAD"
}

@test "the checkout's code runs when the tool's commit predates pinned execution (no lib/pinned-exec)" {
    local old
    old=$(commit_code old 0)
    commit_code v2 > /dev/null
    install_tool "0.0.10.1-main+${old}"
    expect_checkout_code "the installed tool's commit ${old} predates pinned execution"
    [ ! -e "${PINNED_EXEC_DIR}/${old}" ]
}

@test "the checkout's code runs when the checkout's HEAD cannot be read" {
    tool_one_behind > /dev/null
    ONESHOT_DIR="${TEST_TMP}/not-a-repo"
    mkdir -p "${ONESHOT_DIR}"
    expect_checkout_code "this checkout's HEAD cannot be read"
}

@test "the checkout's code runs, with a warning, when the pinned directory cannot be created" {
    local c1
    c1=$(tool_one_behind)
    mkdir -p "${PINNED_EXEC_DIR%/*}"
    : > "${PINNED_EXEC_DIR}"
    expect_checkout_code "the worktree for the installed tool's commit ${c1} could not be made ready at ${PINNED_EXEC_DIR}/${c1}"
}

@test "the checkout's code runs, with a warning, when the worktree cannot be added" {
    local c1
    c1=$(tool_one_behind)
    # A stand-in git that refuses only `worktree add`
    local real_git
    real_git=$(command -v git)
    make_stub git "for a; do [ \"\$a\" = add ] && exit 128; done; exec $(printf '%q' "${real_git}") \"\$@\""
    expect_checkout_code "the worktree for the installed tool's commit ${c1} could not be made ready at ${PINNED_EXEC_DIR}/${c1}"
}

@test "the checkout's code runs, with a warning, when the tool's commit has no executable oneshot" {
    local c1
    c1=$(commit_code v1)
    chmod -x "${CHECKOUT}/oneshot"
    git -C "${CHECKOUT}" add -A
    git -C "${CHECKOUT}" -c commit.gpgsign=false commit -q -m "not executable"
    c1=$(git -C "${CHECKOUT}" rev-parse HEAD)
    commit_code v2 > /dev/null
    install_tool "0.0.10.1-main+${c1}"
    expect_checkout_code "the worktree for the installed tool's commit ${c1} could not be made ready"
}

@test "the checkout's code runs, with a warning, when a sibling unit holds the pinned directory's lock too long" {
    local c1 pid
    c1=$(tool_one_behind)
    mkdir -p "${PINNED_EXEC_DIR}"
    (
        exec 7> "${PINNED_EXEC_DIR}/.lock"
        flock 7
        : > "${TEST_TMP}/held"
        sleep 5
    ) > /dev/null 2>&1 &
    pid=$!
    timeout 10 bash -c "until [ -e '${TEST_TMP}/held' ]; do sleep 0.1; done"
    PINNED_EXEC_LOCK_WAIT_SECS=1
    expect_checkout_code "the worktree for the installed tool's commit ${c1} could not be made ready"
    kill "${pid}" 2> /dev/null || true
}

@test "the checkout's code runs, with a warning, when the pinned oneshot cannot be run" {
    local c1
    c1=$(tool_one_behind)
    # Ready as far as the lock step knows, but nothing there, so the exec cannot replace this test's shell
    # shellcheck disable=SC2329  # called by exec_pinned_oneshot
    _pinned_exec_locked() { return 0; }
    # bats runs tests under errexit, and bash ends a shell whose exec fails under errexit whatever execfail says;
    # oneshot does not use errexit
    set +e
    exec_pinned_oneshot > "${TEST_TMP}/out" 2>&1
    set -e
    grep -qF "Pinned execution: running this checkout's code: ${PINNED_EXEC_DIR}/${c1}/oneshot could not be run" "${TEST_TMP}/out"
    # execfail is put back as it was
    if shopt -q execfail; then
        return 1
    fi
}

# --- sibling units sharing the checkout -------------------------------------------------------------------------------

@test "concurrent runs sharing the checkout all re-run from one worktree, created once" {
    local c1 i
    c1=$(tool_one_behind)
    for i in 1 2 3 4 5 6; do
        (exec_pinned_oneshot --owner "o${i}") > "${TEST_TMP}/run.${i}" 2>&1 &
    done
    wait
    for i in 1 2 3 4 5 6; do
        if ! grep -q "ran v1 from ${PINNED_EXEC_DIR}/${c1} args: --owner o${i} guard=${c1}" "${TEST_TMP}/run.${i}"; then
            cat "${TEST_TMP}/run.${i}" >&2
            return 1
        fi
    done
    [ "$(pinned_worktrees)" -eq 1 ]
    [ "$(git -C "${PINNED_EXEC_DIR}/${c1}" rev-parse HEAD)" = "${c1}" ]
}

# --- pruning ----------------------------------------------------------------------------------------------------------

@test "a worktree no run has used for PINNED_EXEC_PRUNE_AFTER_MINUTES is removed, the one in use is kept" {
    local c1 c2
    c1=$(commit_code v1)
    c2=$(commit_code v2)
    commit_code v3 > /dev/null
    install_tool "0.0.10.1-main+${c1}"
    run exec_pinned_oneshot
    install_tool "0.0.10.2-main+${c2}"
    touch -d '7 hours ago' "${PINNED_EXEC_DIR}/${c1}.used"

    run exec_pinned_oneshot
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Pinned execution: removed the unused worktree ${PINNED_EXEC_DIR}/${c1}"* ]]
    [[ "${output}" == *"ran v2 from ${PINNED_EXEC_DIR}/${c2}"* ]]
    [ ! -e "${PINNED_EXEC_DIR}/${c1}" ]
    [ ! -e "${PINNED_EXEC_DIR}/${c1}.used" ]
    [ ! -e "${PINNED_EXEC_DIR}/${c1}.since" ]
    [ "$(pinned_worktrees)" -eq 1 ]
    # git's own record of the removed worktree is gone too
    [[ "$(git -C "${CHECKOUT}" worktree list)" != *"${c1}"* ]]
}

@test "a worktree used recently by a sibling unit is kept" {
    local c1 c2
    c1=$(commit_code v1)
    c2=$(commit_code v2)
    commit_code v3 > /dev/null
    install_tool "0.0.10.1-main+${c1}"
    run exec_pinned_oneshot
    install_tool "0.0.10.2-main+${c2}"
    touch -d '2 hours ago' "${PINNED_EXEC_DIR}/${c1}.used"

    run exec_pinned_oneshot
    [ "${status}" -eq 0 ]
    [ -d "${PINNED_EXEC_DIR}/${c1}" ]
    [ "$(pinned_worktrees)" -eq 2 ]
}

@test "aged worktrees are pruned on a tick that runs the checkout's code too" {
    local c1
    c1=$(tool_one_behind)
    run exec_pinned_oneshot
    touch -d '7 hours ago' "${PINNED_EXEC_DIR}/${c1}.used"
    # The tool has caught up with the checkout
    install_tool "0.0.10.2-main+$(git -C "${CHECKOUT}" rev-parse HEAD)"

    run exec_pinned_oneshot
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"running this checkout's code: this checkout is at the installed tool's commit"* ]]
    [ ! -e "${PINNED_EXEC_DIR}/${c1}" ]
    [ "$(pinned_worktrees)" -eq 0 ]
}

@test "a half-made worktree left long ago is pruned by its own age; other names are left alone" {
    local c1 stray=fedcba9876543210fedcba9876543210fedcba98
    c1=$(tool_one_behind)
    mkdir -p "${PINNED_EXEC_DIR}/${stray}" "${PINNED_EXEC_DIR}/not-a-commit"
    touch -d '7 hours ago' "${PINNED_EXEC_DIR}/${stray}" "${PINNED_EXEC_DIR}/not-a-commit"

    run exec_pinned_oneshot
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"ran v1 from ${PINNED_EXEC_DIR}/${c1}"* ]]
    [ ! -e "${PINNED_EXEC_DIR}/${stray}" ]
    [ -d "${PINNED_EXEC_DIR}/not-a-commit" ]
}

@test "a worktree removed by hand is forgotten by git when the next one is pruned" {
    local c1 c2
    c1=$(commit_code v1)
    c2=$(commit_code v2)
    commit_code v3 > /dev/null
    install_tool "0.0.10.1-main+${c1}"
    run exec_pinned_oneshot
    install_tool "0.0.10.2-main+${c2}"
    # Its stamp is old, but a person deleted it and left git's record
    rm -rf "${PINNED_EXEC_DIR:?}/${c1}"
    mkdir "${PINNED_EXEC_DIR}/${c1}"
    touch -d '7 hours ago' "${PINNED_EXEC_DIR}/${c1}.used"

    run exec_pinned_oneshot
    [ "${status}" -eq 0 ]
    [ ! -e "${PINNED_EXEC_DIR}/${c1}" ]
    [[ "$(git -C "${CHECKOUT}" worktree list)" != *"${c1}"* ]]
}

# --- the gap between the checkout and the running code ----------------------------------------------------------------

@test "a commit pinned for longer than PINNED_EXEC_STALE_WARN_MINUTES is warned about each tick" {
    local c1
    c1=$(tool_one_behind)
    run exec_pinned_oneshot
    printf '%s\n' "$(($(date +%s) - 7 * 3600))" > "${PINNED_EXEC_DIR}/${c1}.since"

    run exec_pinned_oneshot
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Pinned execution: the running code has been held at the installed tool's commit ${c1} for 42"?" minute(s) while this checkout is 1 commit(s) ahead: check that -main packages are still being published and self-installed"* ]]
    [[ "${output}" == *"ran v1 from ${PINNED_EXEC_DIR}/${c1}"* ]]
}

@test "a commit pinned only recently is not warned about" {
    local c1
    c1=$(tool_one_behind)
    run exec_pinned_oneshot
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"has been held"* ]]
}

@test "PINNED_EXEC_STALE_WARN_MINUTES and PINNED_EXEC_PRUNE_AFTER_MINUTES take positive whole numbers only" {
    run bash -c 'BASEDIR=/x; PINNED_EXEC_STALE_WARN_MINUTES=30 PINNED_EXEC_PRUNE_AFTER_MINUTES=abc; source "$1"; printf "%s %s" "${PINNED_EXEC_STALE_WARN_MINUTES}" "${PINNED_EXEC_PRUNE_AFTER_MINUTES}"' _ "${REPO_ROOT}/lib/globals"
    [ "${status}" -eq 0 ]
    [ "${output}" = "30 360" ]
}

# --- what a pinned re-run reads from where (lib/globals) --------------------------------------------------------------

@test "a pinned re-run takes the checkout from ORCHESTRATOR_PINNED_CHECKOUT, and secret-files.local from there" {
    mkdir -p "${TEST_TMP}/the-checkout"
    run env ORCHESTRATOR_PINNED_EXEC=0123456789abcdef0123456789abcdef01234567 \
        ORCHESTRATOR_PINNED_CHECKOUT="${TEST_TMP}/the-checkout" \
        bash -c 'ONESHOT_DIR=/pinned; BASEDIR=/pinned; source "$1"; printf "%s|%s|%s" "${ORCHESTRATOR_CHECKOUT_DIR}" "${SECRET_FILES_DIR}" "${SECRET_FILES_LOCAL_DIR}"' _ "${REPO_ROOT}/lib/globals"
    [ "${status}" -eq 0 ]
    local hooks=containers/base/development-full/claude-hooks
    [ "${output}" = "${TEST_TMP}/the-checkout|/pinned/${hooks}|${TEST_TMP}/the-checkout/${hooks}" ]
}

@test "an ordinary run is its own checkout" {
    run env -u ORCHESTRATOR_PINNED_EXEC -u ORCHESTRATOR_PINNED_CHECKOUT \
        bash -c 'ONESHOT_DIR=/co; BASEDIR=/co; source "$1"; printf "%s|%s" "${ORCHESTRATOR_CHECKOUT_DIR}" "${SECRET_FILES_LOCAL_DIR}"' _ "${REPO_ROOT}/lib/globals"
    [ "${status}" -eq 0 ]
    [ "${output}" = "/co|/co/containers/base/development-full/claude-hooks" ]
}

@test "a re-run whose ORCHESTRATOR_PINNED_CHECKOUT is missing is its own checkout" {
    run env ORCHESTRATOR_PINNED_EXEC=0123456789abcdef0123456789abcdef01234567 \
        ORCHESTRATOR_PINNED_CHECKOUT="${TEST_TMP}/gone" \
        bash -c 'ONESHOT_DIR=/pinned; BASEDIR=/pinned; source "$1"; printf "%s" "${ORCHESTRATOR_CHECKOUT_DIR}"' _ "${REPO_ROOT}/lib/globals"
    [ "${status}" -eq 0 ]
    [ "${output}" = "/pinned" ]
}
