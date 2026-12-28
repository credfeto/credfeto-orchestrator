#!/bin/bash
# Agent entrypoint: validates required environment variables, configures
# git identity from env vars, then delegates to claude with all arguments verbatim.
# The prompt is expected on stdin (piped in by the orchestrator tool's session run).

set -euo pipefail

die()  { printf '\n\033[31m✗\033[0m %s\n' "$*" >&2; exit 1; }
warn() { printf '\n\033[33m!\033[0m %s\n' "$*" >&2; }
info() { printf '\n\033[32m→\033[0m %s\n' "$*" >&2; }

# The container starts as root (the tool passes --user 0:0) only for this stage. The GitHub
# and kb tokens are root-only files under /run/secrets, so the root-owned token broker is
# started here to hold them, then this script runs itself again as developer with setpriv,
# which keeps the same PID: claude ends up as this PID, which the broker uses to recognise
# Claude Code's own MCP header helpers. Nothing the agent runs can read the token files, the
# broker's environment or its memory. --no-new-privs and the emptied capability sets mean the
# developer stage can never regain root.
# TOKEN_BROKER_SOCKET overrides the socket path (used by tests).
start_token_broker_and_drop_root() {
    local socket="${TOKEN_BROKER_SOCKET:-/run/token-broker/socket}" broker_pid attempt
    TOKEN_BROKER_CLAUDE_PID="$$" token-broker serve </dev/null >&2 &
    broker_pid=$!
    for attempt in $(seq 1 50); do
        [ -S "${socket}" ] && break
        kill -0 "${broker_pid}" 2>/dev/null || die "The token broker exited before creating ${socket}"
        [ "${attempt}" -eq 50 ] && die "The token broker did not create ${socket} within 5 seconds"
        sleep 0.1
    done
    unset GH_TOKEN GH_ENTERPRISE_TOKEN KB_MCP_TOKEN
    export HOME=/home/developer USER=developer LOGNAME=developer
    exec setpriv --reuid=developer --regid=developer --init-groups --no-new-privs \
        --bounding-set=-all --inh-caps=-all -- "$0" "$@"
}

[ "$(id -u)" -eq 0 ] && start_token_broker_and_drop_root "$@"

# Log the git SHA baked into each image layer at build time. Logged before the
# required-env-var checks so provenance is visible even when required vars are missing.
info "Image layer provenance (git SHA of orchestrator commit used for each build):"
info "  development-tools:   ${IMAGE_SHA_DEVELOPMENT_TOOLS:-unknown}"
info "  development-node:    ${IMAGE_SHA_DEVELOPMENT_NODE:-unknown}"
info "  development-python:  ${IMAGE_SHA_DEVELOPMENT_PYTHON:-unknown}"
info "  development-full:    ${IMAGE_SHA_DEVELOPMENT_FULL:-unknown}"
info "  development-agent:   ${IMAGE_SHA_DEVELOPMENT_AGENT:-unknown}"

# WORK_ITEM_URL is set by the orchestrator tool's session run when it knows which
# Issue/PR this invocation is working on. It's optional so this entrypoint stays
# compatible with older invocations and with manual/local runs that don't set it - omit the
# line entirely rather than printing a confusing "unknown".
[ -n "${WORK_ITEM_URL:-}" ] && info "Working on: ${WORK_ITEM_URL}"

# The pre-commit pre-check (ORCHESTRATOR_PRECHECK=1, below) runs no model and makes no commit,
# so the tool gives it no Claude token, signing key or GPG agent, and nothing here may need them.
is_precheck() { [ "${ORCHESTRATOR_PRECHECK:-}" = "1" ]; }

is_precheck || [ -n "${CLAUDE_CODE_OAUTH_TOKEN:-}" ] || die "CLAUDE_CODE_OAUTH_TOKEN is required but not set"
[ -n "${GIT_USER_NAME:-}" ]           || die "GIT_USER_NAME is required but not set"
[ -n "${GIT_USER_EMAIL:-}" ]          || die "GIT_USER_EMAIL is required but not set"
is_precheck || [ -n "${GIT_SIGNING_KEY:-}" ] || die "GIT_SIGNING_KEY is required but not set"

# Check that the pre-commit rules checkout at /workspace/rules is up-to-date.
# Compares the SHA recorded in /workspace/rules/.env against the published SHA.
# Skipped silently when the .env is absent, curl unavailable, or remote unreachable.
# A mismatch only warns: the published SHA can move between the host-side rules sync
# and the next agent run, and a slightly stale lint set is cheaper than every agent
# run failing until the host catches up.
# WORKSPACE_RULES_ENV overrides the .env path (used by tests).
verify_hooks_fresh() {
    local env_file="${WORKSPACE_RULES_ENV:-/workspace/rules/.env}"
    [ -f "${env_file}" ] || return 0
    command -v curl >/dev/null 2>&1 || return 0

    local installed_sha
    installed_sha=$(grep '^SHA=' "${env_file}" 2>/dev/null | head -1 | cut -d= -f2- | tr -d '[:space:]') || true
    [ -n "${installed_sha}" ] || return 0

    local remote_sha
    remote_sha=$(curl -sf --connect-timeout 3 --max-time 5 \
        "https://pre-commit.markridgwell.com/sha.txt" 2>/dev/null \
        | head -1 | tr -d '[:space:]') || true
    grep -qE '^[0-9a-fA-F]{7,40}$' <<<"${remote_sha}" 2>/dev/null \
        || remote_sha=""

    [ -n "${remote_sha}" ] || return 0

    # Either side may be an abbreviated SHA, so compare only the common prefix.
    local compare_length="${#installed_sha}"
    if [ "${#remote_sha}" -lt "${compare_length}" ]; then
        compare_length="${#remote_sha}"
    fi
    if [ "${compare_length}" -lt 7 ]; then
        compare_length=7
    fi

    local installed_prefix="${installed_sha:0:${compare_length}}"
    local remote_prefix="${remote_sha:0:${compare_length}}"

    if [ "${installed_prefix,,}" != "${remote_prefix,,}" ]; then
        warn "Pre-commit rules checkout is stale (installed: ${installed_sha}, latest: ${remote_sha}) - continuing with the installed rules; update /workspace/rules to pick up the latest"
    fi
    return 0
}

verify_gpg_signing() {
    timeout 30 gpg-connect-agent /bye >/dev/null 2>&1 \
        || die "gpg-agent is not responding (or timed out after 30s) - run 'gpgconf --launch gpg-agent' on the host"
    gpg --batch --no-tty --list-secret-keys "${GIT_SIGNING_KEY}" >/dev/null 2>&1 \
        || die "Signing key ${GIT_SIGNING_KEY} not found in GPG keyring - import it with 'gpg --import'"
    # Herestring, not a `printf 'test' | ...` pipe: avoids a SIGPIPE/pipefail race under
    # CPU contention - see verify_ssh_signing below for the full explanation.
    timeout 30 gpg --batch --no-tty --armor --detach-sign \
        --default-key "${GIT_SIGNING_KEY}" --output - <<< 'test' >/dev/null 2>&1 \
        || die "GPG signing test failed (or timed out after 30s) - ensure key ${GIT_SIGNING_KEY} is unlocked and the agent is accessible"
}

verify_ssh_signing() {
    [ -n "${SSH_AUTH_SOCK:-}" ] \
        || die "SSH_AUTH_SOCK is not set - SSH agent forwarding is required"
    [ -S "${SSH_AUTH_SOCK}" ] \
        || die "SSH agent socket ${SSH_AUTH_SOCK} does not exist - check SSH agent forwarding"

    local ssh_status=0
    timeout 10 ssh-add -l >/dev/null 2>&1 || ssh_status=$?
    case "${ssh_status}" in
        0) ;;
        1) die "SSH agent has no keys loaded - run 'ssh-add' on the host before starting the container" ;;
        *) die "SSH agent at ${SSH_AUTH_SOCK} is not responding (or timed out after 10s; ssh-add -l exited ${ssh_status})" ;;
    esac

    local pubkey
    pubkey=$(ssh-add -L 2>/dev/null | head -1)
    [ -n "${pubkey}" ] || die "SSH agent returned no public keys"

    # Keep ssh-keygen's own stderr for the die message: a bare "signing test
    # failed" hid an intermittent exec failure of the test suite's stub for
    # hours (#1392); the reason is always more useful than the summary.
    #
    # Feed the signing input via a herestring, not a `printf 'test' | ssh-keygen ...`
    # pipe: with `set -o pipefail` above, if ssh-keygen exits before the pipe writer's
    # small write is scheduled - readily reproducible under CPU contention, and equally
    # possible for a real ssh-keygen that fails fast on a bad key - the writer dies of
    # SIGPIPE and pipefail reports *that* exit status (141, no stderr) instead of
    # ssh-keygen's own, turning this die message into a red herring. A herestring has
    # bash write the content to a real temp file up front, so there is no pipe and
    # nothing to race regardless of when or whether ssh-keygen reads it.
    local sign_err sign_status=0
    sign_err=$(ssh-keygen -Y sign -f <(printf '%s\n' "${pubkey}") -n git - <<< 'test' 2>&1 >/dev/null) || sign_status=$?
    [ "${sign_status}" -eq 0 ] \
        || die "SSH signing test failed (ssh-keygen exited ${sign_status}: ${sign_err:-no output}) - ensure the loaded SSH key supports signing"

    # BatchMode=yes disables any interactive prompt (host-key confirmation, password);
    # ConnectTimeout/ServerAliveInterval/ServerAliveCountMax bound both a dropped SYN
    # (previously ~127s per retry with no cap) and a stalled established connection
    # (previously only the ~2h TCP keepalive - longer than AGENT_TIMEOUT, #1099).
    local github_auth ssh_rc=0
    github_auth=$(ssh -o BatchMode=yes -o ConnectTimeout=10 -o ServerAliveInterval=15 \
        -o ServerAliveCountMax=3 -nT git@github.com 2>&1) || ssh_rc=$?
    if grep -q 'successfully authenticated' <<<"${github_auth}"; then
        return 0
    fi
    # GitHub always responds even on a rejected key (never silence) - the response text
    # itself, not the exit code, is what distinguishes "reached GitHub, key rejected"
    # from "never reached GitHub at all" (both can share ssh's generic exit 255).
    # Checked separately from "permission denied" below (review finding on #1099): an
    # agent offering many keys can hit GitHub's max-auth-attempts limit and disconnect
    # with this message before ever presenting the right key, which is a distinct
    # problem (too many identities offered) from that key being genuinely unregistered.
    if grep -qi 'too many authentication failures' <<<"${github_auth}"; then
        die "SSH agent offered too many keys to GitHub before trying the right one (exceeds GitHub's auth-attempt limit) - reduce the keys loaded in the agent, or use 'IdentitiesOnly=yes' with an explicit IdentityFile: ${github_auth}"
    fi
    if grep -qiE 'permission denied|denied \(publickey\)' <<<"${github_auth}"; then
        die "SSH key is not authorized to access GitHub - this can also be a GitHub Git Operations outage, when GitHub refuses git over SSH for keys that are fine: check https://www.githubstatus.com before re-registering the public key at https://github.com/settings/keys"
    fi
    # Deliberately no specific cause claimed here (e.g. "network failure") - this branch
    # also covers non-network failures such as host-key verification, and the raw ssh
    # output above already carries whatever detail there is (review finding on #1099).
    die "SSH to git@github.com failed (exit ${ssh_rc}): ${github_auth}"
}

# GitHub's host key is baked into the system-wide known_hosts at image build time
# (containers/agent/Dockerfile), which ssh checks automatically alongside the
# per-user file - the normal case here is a same-process no-op with no network call.
# SYSTEM_KNOWN_HOSTS overrides the system-wide path (used by tests).
# The runtime ssh-keyscan below is only a fallback for an image built before that
# change, or a system file that has somehow gone missing.
ensure_github_known_hosts() {
    local system_known_hosts="${SYSTEM_KNOWN_HOSTS:-/etc/ssh/ssh_known_hosts}"
    grep -qsF 'github.com' "${system_known_hosts}" && return 0

    local known_hosts="${HOME}/.ssh/known_hosts"
    if grep -qsF 'github.com' "${known_hosts}"; then
        return 0
    fi
    mkdir -p "${HOME}/.ssh"
    chmod 700 "${HOME}/.ssh"
    local scanned
    scanned=$(timeout 10 ssh-keyscan github.com 2>/dev/null) || true
    [ -n "${scanned}" ] \
        || die "ssh-keyscan for github.com returned no output - cannot verify its host key, refusing to proceed with no known_hosts entry (the baked system-wide known_hosts is also missing one - is this an outdated image?)"
    printf '%s\n' "${scanned}" >> "${known_hosts}"
    chmod 600 "${known_hosts}"
}

# Fail fast if the workspace repo has any remote URL that is not SSH (git@github.com:).
# The orchestrator tool resets the URL to SSH before every container launch, so a non-SSH URL
# here means something has gone wrong upstream.
# WORKSPACE_REPO_DIR overrides the repo path (used by tests).
verify_repo_ssh_remotes() {
    local repo_dir="${WORKSPACE_REPO_DIR:-/workspace/repo}"
    [ -d "${repo_dir}/.git" ] || return 0

    # Read raw stored values from .git/config only (--local), not the insteadOf/pushInsteadOf
    # resolved URLs that `git remote -v` returns. System-level pushInsteadOf rules can rewrite
    # a correct git@github.com: fetch URL to something else in the push-URL display even though
    # the stored value is correct - causing a false-positive failure here.
    local non_ssh_remotes
    non_ssh_remotes=$({
        git -C "${repo_dir}" config --local --get-all remote.origin.url 2>/dev/null
        git -C "${repo_dir}" config --local --get-all remote.origin.pushurl 2>/dev/null
    } | sort -u | grep -v '^git@github\.com:' || true)

    [ -z "${non_ssh_remotes}" ] && return 0

    printf '\n✗ Workspace repo has remote URL(s) not using git@github.com: SSH format:\n' >&2
    printf '%s\n' "${non_ssh_remotes}" >&2
    die "Reset with: git -C ${repo_dir} remote set-url origin git@github.com:<owner>/<repo>.git"
}

# Ensure that the user's git config does not contain any [url insteadOf] or
# [url pushInsteadOf] rules. These are only allowed in the system /etc/gitconfig.
# WORKSPACE_REPO_DIR overrides the repo path (used by tests).
verify_no_user_insteadof() {
    local repo_dir="${WORKSPACE_REPO_DIR:-/workspace/repo}"
    [ -d "${repo_dir}/.git" ] || return 0

    local violations
    violations=$(git -C "${repo_dir}" config --list --show-origin \
        | grep -iE '\.(insteadof|pushinsteadof)=' \
        | grep -v '^file:/etc/gitconfig' \
        || true)

    [ -z "${violations}" ] && return 0

    printf '\n✗ Forbidden [url "..." insteadOf] or [url "..." pushInsteadOf] rules found in user git config:\n' >&2
    printf '%s\n' "${violations}" >&2
    die "These rules are only allowed in the system /etc/gitconfig. Remove them from your local or global git config."
}

# Workspace trust is what actually gates whether Claude Code auto-loads and acts on a
# project's own .claude/settings(.local).json and .mcp.json - including hooks (e.g.
# SessionStart, PreToolUse) and MCP server definitions that execute arbitrary commands.
# --permission-mode dontAsk (#1331) does not grant this either; it only governs whether
# Claude asks for approval on a tool call once it is already running. Pre-accepting trust below
# for the repo checkout is safe ONLY because any such config it carries is verified
# below to be byte-identical to the human-reviewed version already merged to
# origin/main - some repos legitimately commit a .claude/settings.json (e.g. a
# permissions.allow linter allowlist) and that must not be treated as untrusted
# (#1133). A file that differs from origin/main, or does not exist there at all, is
# unreviewed content that could have been introduced or modified by an untrusted PR
# branch and would auto-run the instant trust is granted with no confirmation from
# Claude itself - refuse to proceed rather than silently trust it.
# Comparison is via git blob SHA (git hash-object on the working-tree file vs. git
# rev-parse on the origin/main tree entry), not `$(cat ...)` - bash command substitution
# silently strips embedded NUL bytes and would treat two files differing only by a NUL
# as identical; hash-object reads raw bytes and cannot be fooled that way (#1133 review).
# WORKSPACE_REPO_DIR overrides the repo path (used by tests).
verify_no_repo_claude_config() {
    local repo_dir="${WORKSPACE_REPO_DIR:-/workspace/repo}"
    local f rel_path local_sha main_sha local_mode main_entry main_mode
    for f in "${repo_dir}/.claude/settings.json" "${repo_dir}/.claude/settings.local.json" "${repo_dir}/.mcp.json"; do
        # -L must come before -e: -e follows the link, so a dangling symlink would otherwise
        # be skipped as absent and later resolved by Claude Code to whatever it then points at.
        if [ -L "${f}" ]; then
            die "Repo checkout contains ${f} as a symbolic link - refusing to grant workspace trust (its target is outside the reviewed origin/main content and may change after this check)"
        fi
        [ -e "${f}" ] || continue
        [ -f "${f}" ] || die "Repo checkout contains ${f} that is not a regular file - refusing to grant workspace trust"
        rel_path="${f#"${repo_dir}"/}"
        local_sha=$(git -C "${repo_dir}" hash-object "${f}" 2>/dev/null) || local_sha=""
        main_sha=$(git -C "${repo_dir}" rev-parse "origin/main:${rel_path}" 2>/dev/null) || main_sha=""
        if [ -z "${local_sha}" ] || [ -z "${main_sha}" ] || [ "${local_sha}" != "${main_sha}" ]; then
            die "Repo checkout contains ${f} that differs from the reviewed origin/main version - refusing to grant workspace trust (a checked-out hook/MCP config would auto-run once the workspace is trusted, and this checkout may contain untrusted PR content)"
        fi
        # A matching blob SHA alone is not enough: a symlink on origin/main stores its target
        # path as the blob, so a regular file containing that path text hashes identically.
        local_mode=100644
        [ -x "${f}" ] && local_mode=100755
        main_entry=$(git -C "${repo_dir}" ls-tree origin/main -- "${rel_path}" 2>/dev/null) || main_entry=""
        main_mode="${main_entry%% *}"
        if [ "${local_mode}" != "${main_mode}" ]; then
            die "Repo checkout contains ${f} whose type/mode (${local_mode}) differs from the reviewed origin/main entry (${main_mode:-missing}) - refusing to grant workspace trust"
        fi
    done
}

# The target repo's src/global.json may pin a .NET SDK feature band via rollForward:
# latestPatch, which cannot cross feature bands. This image's own SDK is unpinned
# (dotnet-install.sh --channel STS) and floats to the newest feature band on every rebuild
# with no retained history, so when the image outpaces a repo's global.json, `dotnet` refuses
# to run any command from that repo's src/ at all - previously discovered late, deep inside
# pre-commit's buildtest step, after a full Claude session had already spent minutes of
# runtime and real API spend on unrelated work (#1371). Catching it here, before `exec claude`
# runs, means the wasted session never happens: dying here is an infra/pre-flight failure
# (see the tool's session run, run session, #1133), which the tick retries later without burning the
# item's invocation budget, rather than a Claude-level one.
# WORKSPACE_REPO_DIR overrides the repo path (used by tests).
verify_dotnet_sdk_compatible() {
    local repo_dir="${WORKSPACE_REPO_DIR:-/workspace/repo}"
    local global_json="${repo_dir}/src/global.json"
    [ -f "${global_json}" ] || return 0

    local version_output list_sdks
    # Run from the repo's src/ directory: dotnet resolves global.json by walking up from the
    # current directory, so src/global.json only takes effect when the cwd is at or below src/.
    version_output=$(cd "${repo_dir}/src" && dotnet --version 2>&1) && return 0

    # dotnet --list-sdks bypasses global.json's SDK-band resolution entirely and reports what
    # is actually installed regardless of whether --version succeeded, so it is safe to call
    # unconditionally here to show the installed alternative alongside the requested one.
    list_sdks=$(dotnet --list-sdks 2>&1) || true
    printf '\n✗ The .NET SDK requested by %s is not installed in this container:\n' "${global_json}" >&2
    printf '\ndotnet --version (run from %s/src):\n%s\n' "${repo_dir}" "${version_output}" >&2
    printf '\ndotnet --list-sdks:\n%s\n' "${list_sdks}" >&2
    die "Install the SDK requested by ${global_json}, or update it to match one of the installed SDKs listed above."
}

# Seeds a small persistent cache under ~/.cache/orchestrator/ for values that are constant
# for a given container/repo, currently just the container's own resolved GitHub login,
# used by the cache-gh-lookups PreToolUse hook (containers/base/development-full/claude-hooks/
# cache-gh-lookups, #1380) to answer the agent's own `gh api user --jq '.login'` Bash calls
# from a cached file instead of falling through to permission denial (see that hook's own
# header comment for why this doesn't reopen #1344, which rejected a blanket live-API allow
# for the same command). Only "global" is backed by a persistent --volume mount (the tool's session);
# "local" is created here purely for future use and stays container-ephemeral.
# Deliberately non-fatal on a gh failure (warns and continues): this is optional cache infra,
# not something worth aborting the whole session over, matching the tool's resolve_gh_me port
# precedent (#1086) for the same underlying command.
seed_orchestrator_cache() {
    local cache_root="${XDG_CACHE_HOME:-${HOME}/.cache}/orchestrator"
    mkdir -p "${cache_root}/local" "${cache_root}/global" \
        || { warn "Failed to create ${cache_root}/{local,global}, continuing without an orchestrator cache"; return 0; }

    local user_cache="${cache_root}/global/user.json"
    # -s (non-empty) rather than -f: a previous partial/failed write left an empty file
    # behind, and this must retry rather than treat that as "already cached".
    [ -s "${user_cache}" ] && return 0
    # Written to a temp file then renamed into place: `mv` within the same directory is
    # atomic, so a concurrent reader (this function's own `-s` check, or the cache-gh-lookups
    # hook's `cat`) never observes a partially-written file. This does not fully rule out two
    # concurrent writers both starting a fresh `gh api user` call before either finishes (the
    # last rename simply wins) - only the same best-effort guarantee the rest of this codebase
    # gives non-mutex-protected shared state elsewhere (e.g. the tool's Discord webhook posts).
    local user_cache_tmp="${user_cache}.tmp.$$"
    if gh api user --jq '.login' > "${user_cache_tmp}" 2>/dev/null; then
        mv "${user_cache_tmp}" "${user_cache}"
    else
        rm -f "${user_cache_tmp}"
        warn "Failed to cache GitHub user identity (gh api user failed), continuing without a cache"
    fi
}

# Builds the CodeGraph index that the managed codegraph MCP server reads, only when the checkout
# has none. An existing index is left alone: the MCP server reconciles it with the working tree
# when Claude connects, before it answers the first query, and its watcher keeps it current while
# the session runs. It runs here, before claude starts, so the full build never overlaps the
# agent's own builds and tests in the container's memory limit. The check is on a non-empty
# database rather than the directory because a .codegraph/ without codegraph.db, or with an empty
# one, is not a usable index, and `init` rebuilds it. `--yes` is required: without it `init` can
# wait on a stdin select prompt even with no TTY. Non-fatal on failure: a missing index only
# makes code lookups slower. Its output goes to stderr like every other step here, because
# the tool parses the container's stdout as Claude's JSON result. There is no `-v`: it only adds
# progress and worker lines that flood the journal, and errors and the summary print without it.
# The build is bounded by CODEGRAPH_INIT_TIMEOUT_SECS (the tool passes its setting's value; the
# same default and fallback apply here for manual runs), because it runs inside the session's
# AGENT_TIMEOUT and a hung build would otherwise end the session as an agent timeout. A build
# that ignores SIGTERM is killed 10 seconds later; timeout then exits 137. Exit 124 is logged as
# a timeout, but 137 only as a kill, because the kernel OOM killer's SIGKILL gives the same status
# and a fast out-of-memory kill logged as a timeout would point diagnosis at the wrong limit.
# After any failed, timed-out or killed init the contents of .codegraph/ are deleted, because
# the directory persists on the host and `init` treats a database that already has its schema as
# initialized, so a half-built index would otherwise be kept by every later session. Only the
# contents go: the directory itself is a bind mountpoint.
# Skipped, silently, when the checkout tracks anything under .codegraph, or git cannot tell
# whether it does (exclude_codegraph_from_git has already warned): init would rewrite the tracked
# files and the clean-up after a failed init would delete them, and the agent's git add -A would
# commit either change.
# WORKSPACE_REPO_DIR overrides the repo path (used by tests).
build_missing_codegraph_index() {
    local repo_dir="${WORKSPACE_REPO_DIR:-/workspace/repo}"
    [ -d "${repo_dir}/.git" ] || return 0
    local tracking=0
    checkout_tracks_codegraph "${repo_dir}" 2>/dev/null || tracking=$?
    [ "${tracking}" -eq 1 ] || return 0

    if [ -s "${repo_dir}/.codegraph/codegraph.db" ]; then
        info "CodeGraph index already exists in ${repo_dir}, the MCP server catches it up on connect"
        return 0
    fi

    local timeout_secs="${CODEGRAPH_INIT_TIMEOUT_SECS:-900}"
    [[ "${timeout_secs}" =~ ^[1-9][0-9]*$ ]] || timeout_secs=900

    info "Running codegraph init in ${repo_dir} (time limit ${timeout_secs}s)"
    local init_status=0
    (cd "${repo_dir}" && timeout --kill-after=10 "${timeout_secs}" codegraph init --yes < /dev/null) >&2 \
        || init_status=$?
    [ "${init_status}" -eq 0 ] && return 0

    if [ "${init_status}" -eq 124 ]; then
        warn "codegraph init timed out after ${timeout_secs}s in ${repo_dir}, continuing without a code index"
    elif [ "${init_status}" -eq 137 ]; then
        warn "codegraph init was killed (SIGKILL: the timeout's --kill-after, or the kernel OOM killer) in ${repo_dir}, continuing without a code index"
    else
        warn "codegraph init failed in ${repo_dir}, continuing without a code index"
    fi
    remove_incomplete_codegraph_index "${repo_dir}/.codegraph"
}

# Returns 0 when git tracks any file under the checkout's .codegraph, 1 when it tracks none, and
# 2 when git ls-files fails, with git's own error on stderr (exclude_codegraph_from_git shows it;
# build_missing_codegraph_index, which runs later, discards it). Checked here rather than passed
# in by the host, so it always matches the checkout this container sees. Callers treat 2 as tracked
# (fail closed), as the tool's session run (run session) does with the host's copy of this check
# before the mount. The checkout always exists here, so a git failure (a safe.directory
# refusal, an unreadable index) is unexpected, and counting it as not tracked when the host saw
# tracked files and skipped the mount would add the exclude entry and run init among those files,
# and a failed init's clean-up would then delete them.
checkout_tracks_codegraph() {
    local tracked
    tracked=$(git -C "$1" ls-files -- .codegraph) || return 2
    [ -n "${tracked}" ]
}

# Deletes everything inside the given .codegraph directory but never the directory itself, which
# is a bind mountpoint in the agent container, so the next session's init starts from empty.
remove_incomplete_codegraph_index() {
    local index_dir="$1"
    [ -d "${index_dir}" ] || return 0
    find "${index_dir}" -mindepth 1 -delete 2>/dev/null \
        || warn "Failed to remove the incomplete CodeGraph index in ${index_dir}, the next session may keep it"
}

# Adds .codegraph/ to the checkout's .git/info/exclude, so a repository whose .gitignore does not
# yet ignore it can never have the .codegraph/.gitignore that `codegraph init` writes committed by
# a `git add -A`, and so the tool's git clean -fdX removes the .codegraph mountpoint afterwards.
# The repository's tracked .gitignore is never touched. It runs in both the agent and pre-check
# containers, which share the checkout, and writes as the host user that owns .git (keep-id).
# Idempotent: appends only when no line already names the directory as .codegraph, .codegraph/,
# /.codegraph or /.codegraph/ (trailing spaces allowed, as git ignores them; leading spaces are
# not, as git treats them as part of the pattern), after adding a final newline to an exclude
# file that lacks one, so the entry never joins the last line. Non-fatal on failure:
# the repository's own .gitignore may still ignore .codegraph/.
# Skipped, with a warning, when the checkout tracks anything under .codegraph, or git ls-files
# fails so it cannot tell: the entry would hide new files there from git, and
# build_missing_codegraph_index then skips CodeGraph too, so the agent works without an index.
# The warning is printed once per container start, not once per work item: the pre-check and the
# agent container each run this, and the tool's session run (run session) on the host
# warns about the same checkout before it starts the agent container.
# WORKSPACE_REPO_DIR overrides the repo path (used by tests).
exclude_codegraph_from_git() {
    local repo_dir="${WORKSPACE_REPO_DIR:-/workspace/repo}"
    [ -d "${repo_dir}/.git" ] || return 0
    local tracking=0
    checkout_tracks_codegraph "${repo_dir}" || tracking=$?
    if [ "${tracking}" -eq 0 ]; then
        warn "The checkout tracks files under .codegraph, so CodeGraph is skipped for this session to leave them untouched: no index is built or cleared there and .codegraph/ is not excluded from git"
        return 0
    fi
    if [ "${tracking}" -eq 2 ]; then
        warn "git ls-files -- .codegraph failed in ${repo_dir}, so CodeGraph is skipped for this session in case the checkout tracks files there: no index is built or cleared there and .codegraph/ is not excluded from git"
        return 0
    fi

    local exclude_file="${repo_dir}/.git/info/exclude"
    grep -qxE '/?\.codegraph/? *' "${exclude_file}" 2>/dev/null && return 0

    if ! mkdir -p "${repo_dir}/.git/info" 2>/dev/null; then
        warn "Failed to create ${repo_dir}/.git/info, .codegraph/ is not excluded from git"
        return 0
    fi
    local separator=""
    if [ -s "${exclude_file}" ] && [ -n "$(tail -c 1 "${exclude_file}" 2>/dev/null)" ]; then
        separator=$'\n'
    fi
    printf '%s.codegraph/\n' "${separator}" 2>/dev/null >> "${exclude_file}" \
        || warn "Failed to add .codegraph/ to ${exclude_file}, .codegraph/ is not excluded from git"
}

is_precheck || verify_gpg_signing
ensure_github_known_hosts
verify_ssh_signing
verify_repo_ssh_remotes
verify_no_user_insteadof
verify_no_repo_claude_config
verify_dotnet_sdk_compatible

verify_hooks_fresh

git config --global user.name      "${GIT_USER_NAME}"
git config --global user.email     "${GIT_USER_EMAIL}"
if ! is_precheck; then
    git config --global user.signingkey "${GIT_SIGNING_KEY}"
    git config --global commit.gpgsign  true
    seed_orchestrator_cache
fi

# Claude Code requires ~/.claude.json to exist; without it every invocation prints
# a "configuration file not found" warning on stderr before backing up and continuing.
# Pre-seeding it silences that noise.  Claude will overwrite it with full config on
# first run; the only required key is firstStartTime.
#
# Also pre-accept the workspace-trust dialog for the repo checkout (CONTAINER_REPO_PATH in the
# orchestrator tool, and this image's WORKDIR - verify_no_repo_claude_config above has already
# confirmed it carries no .claude/.mcp config of its own, or one byte-identical to the
# reviewed origin/main version): every invocation is a fresh container with no memory of prior
# runs (by design, see PHASE DISCIPLINE in the tool's CLAUDE.md templates), so there is never
# a prior run to have accepted the interactive trust prompt, and --print mode has no way to
# show it.
# Without this, a repo checkout that legitimately commits its own project-level
# .claude/settings.json would have it silently ignored instead of honoured. This is
# unrelated to the image's own baked-in /etc/claude-code/managed-settings.json
# (containers/base/development-full/claude-managed-settings.json) - that file is not
# project-level and is not gated by workspace trust at all; its permissions.allow is
# enforced by --permission-mode dontAsk (#1331) regardless of this pre-acceptance, and its
# allowManaged*Only locks mean a trusted project file cannot add allow rules, hooks or MCP
# servers of its own.
if [ ! -f "${HOME}/.claude.json" ]; then
    printf '{"firstStartTime":"%s","projects":{"%s":{"hasTrustDialogAccepted":true}}}\n' \
        "$(date -u +%Y-%m-%dT%H:%M:%S.%3NZ)" "${WORKSPACE_REPO_DIR:-/workspace/repo}" \
        > "${HOME}/.claude.json"
fi

# #1351 experiment: point every standard scratch-dir env var at the registered
# CONTAINER_SCRATCH_PATH --add-dir (the tool's; matches the WORKSPACE_TMP_DIR default here)
# so redirect/temp-file targets land somewhere Claude Code's own file-write trust boundary
# (independent of permissions.allow) has actually been told about, instead of the
# unregistered /tmp default. XDG_RUNTIME_DIR reuses the same directory rather than needing
# its own mount: this container is a single-session, single-user process torn down on exit
# (--rm), so the usual reason to keep runtime sockets separate from temp files (a persistent
# multi-user host) does not apply, and the mount already satisfies XDG_RUNTIME_DIR's own
# requirement of a private (mode 0700, GNU mktemp -d's default), per-session directory.
export TMPDIR="${WORKSPACE_TMP_DIR:-/workspace/tmp}"
export TMP="${WORKSPACE_TMP_DIR:-/workspace/tmp}"
export TEMP="${WORKSPACE_TMP_DIR:-/workspace/tmp}"
export XDG_RUNTIME_DIR="${WORKSPACE_TMP_DIR:-/workspace/tmp}"
# CLAUDE_CODE_TMPDIR (Claude Code v2.1.5+) overrides where Claude Code writes its
# own internal temp files, separately from the standard TMPDIR/TMP/TEMP above -
# without it, some of Claude Code's internal writes fall back to unregistered /tmp
# even though TMPDIR is set (upstream only partially respects it: some paths, e.g.
# CWD tracking files, still hardcode /tmp/claude-* regardless - anthropics/claude-code#31024).
export CLAUDE_CODE_TMPDIR="${WORKSPACE_TMP_DIR:-/workspace/tmp}"

exclude_codegraph_from_git

# Pre-check mode (#1785): the tool's pre-check container run (run tick) launches this image
# with ORCHESTRATOR_PRECHECK=1 to run pre-commit-check on the checked-out head before an agent
# session, with the agent's repository mounts and pre-flight checks but no model, Claude token,
# commit signing or orchestrator cache (#1858). The marker line tells the tool the check really
# started: an older image without this mode runs the claude --version the tool passes as its
# arguments instead, and prints no marker.
if is_precheck; then
    cd "${WORKSPACE_REPO_DIR:-/workspace/repo}" || die "Cannot enter ${WORKSPACE_REPO_DIR:-/workspace/repo} to run pre-commit-check"
    info "orchestrator-precheck: running pre-commit-check"
    exec pre-commit-check
fi

build_missing_codegraph_index

exec claude "$@"
