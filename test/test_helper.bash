#!/usr/bin/env bash

# Shared helpers for the bats suites covering the oneshot and loop scripts.
#
# These helpers keep every test isolated and offline:
#   * a per-test temporary directory is created under BATS_TEST_TMPDIR
#   * HOME / XDG_CONFIG_HOME / XDG_PROJECTS_DIR / XDG_STATE_HOME / SESSION_BASE_DIR are redirected there
#   * external commands are replaced with deterministic PATH stubs
# Nothing here touches the real filesystem outside TEST_TMP or makes network calls.

REPO_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

# Resolved once, before any test's setup_isolated_env prepends a stub directory to PATH,
# so _finalize_stub's own house-keeping never picks up a test's stub for "mv" (e.g. a test
# stubbing mv itself to exercise a migration fallback path) - it must always install stubs
# with the real binary regardless of what the test under way is stubbing.
REAL_MV="$(command -v mv)"

# The .NET tool's stand-in (setup_tool_stub, installed by source_oneshot)
# shellcheck source=/dev/null
source "${REPO_ROOT}/test/tool_stub.bash"

# Tracks repo-tree fixture directories so teardown can remove them.
REPO_FIXTURE_DIRS=()

# Tracks stub-bin directories created in the repo tree so teardown can remove them.
STUB_BIN_DIRS=()

# Creates an isolated environment and exports the variables the scripts read.
# Call this from setup() before sourcing a script under test.
setup_isolated_env() {
    TEST_TMP="$(mktemp -d "${BATS_TEST_TMPDIR}/oneshot.XXXXXX")"
    export TEST_TMP

    export HOME="${TEST_TMP}/home"
    export XDG_CONFIG_HOME="${TEST_TMP}/config"
    export XDG_PROJECTS_DIR="${TEST_TMP}/projects"
    export XDG_STATE_HOME="${TEST_TMP}/state"
    export SESSION_BASE_DIR="${TEST_TMP}/sessions"

    # Stub bin must live inside the repo tree so that stub scripts are executable;
    # the system temp directory (/tmp) may be mounted noexec in sandboxed environments.
    STUB_BIN="$(mktemp -d "${REPO_ROOT}/test/.stub.XXXXXX")"
    export STUB_BIN
    STUB_BIN_DIRS+=("${STUB_BIN}")
    mkdir -p "${HOME}" "${XDG_CONFIG_HOME}" "${XDG_PROJECTS_DIR}" "${XDG_STATE_HOME}" "${SESSION_BASE_DIR}"

    # Put the stub directory first so any stubs we create take precedence.
    export PATH="${STUB_BIN}:${PATH}"

    # Fail-closed network guard: several tests exercise real git plumbing (clone/fetch/
    # push/rebase) against a local bare "remote" fixture under TEST_TMP, using the real
    # git binary rather than a stub, because the behaviour under test is git's own
    # plumbing rather than oneshot's use of it. If a test's isolation of REPO_WORK_DIR
    # or a remote URL is ever wrong for any reason (a bug in the test itself, environment
    # leakage between tests, etc.), the only thing that should happen is the git command
    # failing fast - never a real network call reaching a real remote. Restricting the
    # allowed transport to "file" makes every ssh://, https://, or git:// operation fail
    # immediately at the transport layer, regardless of what host or URL was requested.
    export GIT_ALLOW_PROTOCOL=file

    # Fail-closed local-escape guard: make_repo_fixture_dir creates fixtures nested INSIDE
    # this real repo's working tree (under test/.fixture.XXXXXX), with no .git of their own.
    # Without this, a git command run with -C pointed at such a fixture (or with cwd inside
    # one) doesn't fail — git's normal repository-discovery walks up parent directories until
    # it finds a .git, silently escapes the fixture, and finds THIS repo's real .git, so the
    # command operates on the real repo instead of erroring "not a git repository" as intended
    # (confirmed incident, #1185 review: a test-only script bug left a loop iteration running
    # `git switch main` against this exact fixture pattern, which silently checked out this
    # real repo's main branch every 5 minutes for hours). GIT_CEILING_DIRECTORIES stops git's
    # upward search AT (and excluding) REPO_ROOT, so any git command inside a fixture that
    # lacks its own .git fails fast instead of discovering the enclosing real repo. Does not
    # affect fixtures that `git init`/`git clone` their own nested repo (e.g.
    # setup_local_git_remote) — git finds their own .git before ever reaching the ceiling.
    export GIT_CEILING_DIRECTORIES="${REPO_ROOT}"

    # Unset host-level env vars that leak from the container/agent environment
    # and change script behaviour in ways the tests do not expect.
    unset GIT_USER_NAME GIT_USER_EMAIL GIT_SIGNING_KEY PR_CREATOR_LOGIN
    # When the suite runs from a git pre-commit hook, git exports GIT_INDEX_FILE (as the
    # RELATIVE path .git/index) and GIT_DIR/GIT_WORK_TREE for the real repository; any real git
    # command inside a fixture then resolves them against the fixture and fails.
    unset GIT_DIR GIT_WORK_TREE GIT_INDEX_FILE GIT_PREFIX
    # HOME above isolates the global gitconfig, but /etc/gitconfig still applies: on this host
    # it sets core.hooksPath, so every git commit in a fixture would otherwise run the host's
    # shared hooks instead of the fixture's own .git/hooks.
    export GIT_CONFIG_NOSYSTEM=1
    unset GH_HOST GH_ENTERPRISE_TOKEN GH_TOKEN KB_MCP_TOKEN
    unset CLAUDECODE CLAUDE_CODE_OAUTH_TOKEN ORCHESTRATOR_IMAGE
    unset DISCORD_WEBHOOK_URL
    unset DISCORD_WEBHOOK_URL_BLOCKED DISCORD_WEBHOOK_URL_AWAITING_APPROVAL DISCORD_WEBHOOK_URL_PERMISSIONS DISCORD_WEBHOOK_URL_SLOW_PULL
    unset SSH_AUTH_SOCK
    # Prevent the host gpg-agent's runtime socket from leaking into tests that
    # exercise add_gpg_podman_args — a live socket at $XDG_RUNTIME_DIR/gnupg/
    # S.gpg-agent.extra would bypass the "socket absent" code path and fail the
    # isolation test.  Tests that need this path set it explicitly.
    unset XDG_RUNTIME_DIR
    # Without this, entrypoint.sh's own "${XDG_CACHE_HOME:-$HOME/.cache}" fallback (#1380)
    # honours a real host XDG_CACHE_HOME (commonly set on a dev machine) instead of the
    # isolated HOME above, writing the orchestrator cache outside TEST_TMP entirely:
    # confirmed to actually create files under the real $HOME/.cache/orchestrator/ before
    # this unset was added.
    unset XDG_CACHE_HOME
    # The GitHub health gate (lib/github-health) reads githubstatus.com at the start of every
    # main() run. Point it at a local "no incidents" fixture so no test reaches the network and
    # every main() test sees a healthy GitHub unless it says otherwise.
    printf '%s' '{"incidents":[]}' >"${TEST_TMP}/github-status-healthy.json"
    export GITHUB_STATUS_URL="file://${TEST_TMP}/github-status-healthy.json"
}

# Sources the oneshot script so its functions are defined without running main.
# Calls set_repo_context with the canonical test repo so tests that reference
# REPO_FULL / REPO_WORK_DIR / RULES_DIR get consistent values, then overrides
# SESSION_BASE_DIR to point into the isolated test directory.
source_oneshot() {
    # shellcheck source=/dev/null
    source "${REPO_ROOT}/oneshot"
    set_repo_context "credfeto/credfeto-orchestrator"
    SESSION_BASE_DIR="${TEST_TMP}/sessions"
    export CLAUDE_STATE_DIR="${SESSION_BASE_DIR}/claude"
    export ORCHESTRATOR_CACHE_DIR="${SESSION_BASE_DIR}/orchestrator-cache"
    setup_tool_stub
}

# Creates a legacy ~/.orchestrator/myorg/myrepo directory with a single fingerprint file, for
# migrate_legacy_orchestrator_state tests (#52).
seed_legacy_orchestrator_dir() {
    local content="${1:-session-data}"
    mkdir -p "${HOME}/.orchestrator/myorg/myrepo"
    printf '%s' "${content}" > "${HOME}/.orchestrator/myorg/myrepo/Issue_1.fingerprint"
}

# Sources the loop script so its functions are defined without running main.
source_loop() {
    # shellcheck source=/dev/null
    source "${REPO_ROOT}/loop"
}

# Sources lib/core and the lib/systemd-units library it depends on.
source_systemd_units() {
    # shellcheck source=/dev/null
    source "${REPO_ROOT}/lib/core"
    # shellcheck source=/dev/null
    source "${REPO_ROOT}/lib/systemd-units"
}

# Sources the teardown-owner script so its functions are defined without running main.
source_teardown_owner() {
    # shellcheck source=/dev/null
    source "${REPO_ROOT}/teardown-owner"
}

# Sources the install-claude-hooks script so its functions are defined without running main.
source_install_claude_hooks() {
    # shellcheck source=/dev/null
    source "${REPO_ROOT}/install-claude-hooks"
}

# Sources the setup-owner script so its functions are defined without running main.
source_setup_owner() {
    # shellcheck source=/dev/null
    source "${REPO_ROOT}/setup-owner"
}

# Sources the create-project script so its functions are defined without running main.
source_create_project() {
    # shellcheck source=/dev/null
    source "${REPO_ROOT}/create-project"
}

# Creates a unique fixture directory inside the repository tree and assigns its path
# to the variable named REPO_FIXTURE_DIR. The loop script checks `[ -x oneshot ]`;
# some sandboxes do not honour the execute bit for files created under the system temp
# directory, so loop subprocess fixtures must live inside the repo tree. The directory
# is registered for teardown removal. It assigns rather than prints so the registration
# is not lost to a command-substitution subshell.
# Also copies lib/ alongside, since any top-level script staged into the fixture (loop,
# create-project, setup-owner) sources it and must find it at the same relative path it
# uses in the real repo (resolved via BASH_SOURCE/$0, not a fixed path).
make_repo_fixture_dir() {
    REPO_FIXTURE_DIR="$(mktemp -d "${REPO_ROOT}/test/.fixture.XXXXXX")"
    REPO_FIXTURE_DIRS+=("${REPO_FIXTURE_DIR}")
    cp -R "${REPO_ROOT}/lib" "${REPO_FIXTURE_DIR}/lib"
}

# Removes any repo-tree fixture directories created during the test.
cleanup_repo_fixtures() {
    local dir
    for dir in "${REPO_FIXTURE_DIRS[@]}"; do
        [ -n "${dir}" ] && rm -rf "${dir}"
    done
    REPO_FIXTURE_DIRS=()
}

# Removes stub-bin directories created in the repo tree during the test.
cleanup_stubs() {
    local dir
    for dir in "${STUB_BIN_DIRS[@]}"; do
        [ -n "${dir}" ] && rm -rf "${dir}"
    done
    STUB_BIN_DIRS=()
}

# Makes a just-written stub temp file executable, then renames it onto its final
# "${name}" path in STUB_BIN. mv within the same directory (so the same filesystem)
# is atomic, so a concurrent PATH lookup for this name - e.g. from a parallel bats
# job under load - either finds no file yet or the complete, already-executable
# one, never a partial or not-yet-executable write in progress. Writing content
# directly to the final name and chmod-ing it afterwards (the previous approach)
# left exactly that window open and was the suspected cause of an intermittent
# stub-exec failure under parallel test runs.
_finalize_stub() {
    local name="$1" tmp="$2"
    chmod +x "${tmp}"
    "${REAL_MV}" "${tmp}" "${STUB_BIN}/${name}"
    # bash's command hash table would otherwise keep resolving "${name}" to whatever
    # it last resolved to (e.g. the real binary) for the rest of the test, silently
    # ignoring the stub just written to STUB_BIN. Clear the cache so the next lookup
    # of any command re-searches PATH and picks up this stub.
    hash -r
}

# Writes an executable PATH stub named "$1" whose body is the remaining arguments,
# in the per-test stub directory that is first on PATH. Use this for commands invoked
# as subprocesses. For commands that the test must inspect or vary per call — or that
# the host environment resolves regardless of PATH — override the matching shell
# function directly in the test instead.
# Example: make_stub gh 'echo "{}"'
make_stub() {
    local name="$1"
    shift
    local tmp="${STUB_BIN}/.${name}.$$_${RANDOM}${RANDOM}"
    {
        printf '#!/usr/bin/env bash\n'
        printf '%s\n' "$*"
    } > "${tmp}"
    _finalize_stub "${name}" "${tmp}"
}

# Writes an executable PATH stub named "$1" whose body consists of each subsequent
# argument as a separate line. Use when the stub body requires multiple statements
# that make_stub cannot express as a single joined string.
# Example: make_stub_multiline claude 'line_one' 'line_two'
make_stub_multiline() {
    local name="$1"
    shift
    local tmp="${STUB_BIN}/.${name}.$$_${RANDOM}${RANDOM}"
    {
        printf '#!/usr/bin/env bash\n'
        local line
        for line; do
            printf '%s\n' "${line}"
        done
    } > "${tmp}"
    _finalize_stub "${name}" "${tmp}"
}

# Builds a Claude Code PreToolUse hook payload JSON string for the given Bash command.
# run_in_background is omitted from tool_input entirely unless explicitly passed as $2,
# mirroring a Bash tool call that never set it - only enforce-background-for-long-running-commands
# actually reads that field, but every hook is fed the same payload shape. Shared by run_hook
# below and enforce-git-policy.bats's own local override (which also needs a dir argument).
hook_payload() {
    local command="$1" run_in_background="${2:-}"
    if [ -n "${run_in_background}" ]; then
        jq -n --arg cmd "$command" --argjson bg "$run_in_background" '{tool_input: {command: $cmd, run_in_background: $bg}}'
    else
        jq -n --arg cmd "$command" '{tool_input: {command: $cmd}}'
    fi
}

# Pipes a Claude Code PreToolUse hook payload for the given Bash command into
# the hook script at $HOOK (a *.bats file under test must set that variable
# before calling this). status 0 = allowed, 2 = blocked (matches every
# PreToolUse hook's own contract).
run_hook() {
    local command="$1" run_in_background="${2:-}"
    local payload
    payload=$(hook_payload "$command" "$run_in_background")
    run bash -c 'printf "%s" "$1" | "$2"' _ "$payload" "$HOOK"
}

# Same as run_hook, but with cwd set to dir first (default TEST_TMP, which
# always sits under BATS_TEST_TMPDIR and never inside this checkout's own git
# tree) - for hooks whose decision depends on the working directory
# (enforce-git-policy's auto-correct, enforce-allowed-dirs' relative-path
# resolution). Invokes the hook via bash rather than directly so a copy placed
# under BATS_TEST_TMPDIR (which may be a noexec mount) still runs. Note the
# argument order differs from run_hook: (command, dir, run_in_background)
# here versus (command, run_in_background).
run_hook_in_dir() {
    local command="$1" dir="${2:-$TEST_TMP}" run_in_background="${3:-}"
    local payload
    payload=$(hook_payload "$command" "$run_in_background")
    run bash -c 'cd "$3" && printf "%s" "$1" | bash "$2"' _ "$payload" "$HOOK" "${dir}"
}

# Builds a PATH directory under STUB_BIN holding only the named tools (plus cat, which reads the
# payload) and prints it, so a hook run with that PATH finds every tool except the ones left out.
path_with_only() {
    local dir tool
    dir="${STUB_BIN}/only-$(IFS=-; printf '%s' "$*")"
    mkdir -p "${dir}"
    for tool in cat "$@"; do
        ln -sf "$(command -v "${tool}")" "${dir}/${tool}"
    done
    printf '%s' "${dir}"
}

# Pipes the raw hook payload $1 into the hook at $HOOK with PATH set to only $2 (typically a
# path_with_only directory), from directory $3 (default the current one), so a test can show the
# hook fails closed when a tool it needs is missing. The hook runs through bash, resolved before
# PATH is narrowed, so the narrowed PATH need not hold bash and a noexec copy still runs.
run_hook_payload_with_path() {
    run bash -c 'cd "$4" && printf "%s" "$1" | PATH="$2" "$(command -v bash)" "$3"' _ "$1" "$2" "${HOOK}" "${3:-${PWD}}"
}

# bats' run assigns these; declared here so shellcheck, which does not see run, knows them.
declare -g status output

# The two denial classes a blocking claude-hook prints (#1538), checked after run_hook,
# run_hook_in_dir or any other `run` of a hook: outright (stop and report the message
# verbatim, never reach the same outcome another way) or fix-and-retry (retry only in the
# form the reason names). test/claude-hooks-denial-classes.bats pins the same wording in
# every hook's block() and block_retry().
assert_outright_block() {
    [ "${status}" -eq 2 ]
    [[ "${output}" == 'Blocked outright (command did not run - stop and report this message verbatim, do not wait for it; do not reach the same outcome by another tool, language, container or file rewrite): '* ]]
}

assert_retry_block() {
    [ "${status}" -eq 2 ]
    [[ "${output}" == 'Blocked (command did not run - fix and retry only in the exact form this message names, do not wait for it): '* ]]
}

# Runs the script under test (a *.bats file must set $SCRIPT before calling
# this) with cwd set to $1.
run_script() {
    # SCRIPT is assigned by the calling *.bats file, not this file - shellcheck
    # flags it as a possible misspelling of make_stub's local "script" var.
    # shellcheck disable=SC2153
    run bash -c 'cd "$1" && "$2"' _ "$1" "${SCRIPT}"
}

# Sets up a local bare "remote" and clones it into clone_dir (defaults to REPO_WORK_DIR) so tests
# can perform real git operations without network calls. Outputs the bare remote's path on stdout.
setup_local_git_remote() {
    local clone_dir="${1:-${REPO_WORK_DIR}}"
    local remote_dir="${TEST_TMP}/remote.git"
    git init --bare "${remote_dir}" >/dev/null 2>&1
    git -C "${remote_dir}" symbolic-ref HEAD refs/heads/main >/dev/null 2>&1

    mkdir -p "$(dirname "${clone_dir}")"
    git clone "${remote_dir}" "${clone_dir}" >/dev/null 2>&1
    git -C "${clone_dir}" config user.email "test@example.com"
    git -C "${clone_dir}" config user.name "Test"
    git -C "${clone_dir}" config core.hooksPath /dev/null
    git -C "${clone_dir}" -c commit.gpgsign=false commit --allow-empty -m "init" >/dev/null 2>&1
    git -C "${clone_dir}" push origin main >/dev/null 2>&1

    printf '%s\n' "${remote_dir}"
}

# Advances remote_dir's main branch by pushing `commits` empty commits from a fresh, independent
# clone under TEST_TMP — used to simulate "origin/main moved on without this checkout" scenarios
# (e.g. a stale/behind checkout) without touching whichever clone is actually under test.
advance_remote_main() {
    local remote_dir="$1" commits="${2:-1}"
    local clone_dir="${TEST_TMP}/advance-remote-clone"
    git clone -q "${remote_dir}" "${clone_dir}"
    git -C "${clone_dir}" config user.email "test@example.com"
    git -C "${clone_dir}" config user.name "Test"
    git -C "${clone_dir}" config core.hooksPath /dev/null
    local i=1
    while [ "${i}" -le "${commits}" ]; do
        git -C "${clone_dir}" -c commit.gpgsign=false commit --allow-empty -m "advance ${i}" >/dev/null 2>&1
        i=$((i + 1))
    done
    git -C "${clone_dir}" push -q origin main >/dev/null 2>&1
}
