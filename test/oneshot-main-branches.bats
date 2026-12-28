#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# Set by set_repo_context (lib/git) through source_oneshot; declared so shellcheck, which does not follow load, sees them
declare -g OWNER REPO

# --- git isolation guards -----------------------------------------------------

# Regression guard for the tests below (#1169 incident): they exercise real git
# plumbing (clone/commit/push/rebase) against a local bare "remote" fixture using the
# real git binary rather than a stub. If REPO_WORK_DIR or a remote URL were ever
# misresolved for any reason, the only acceptable failure mode is the git command
# failing fast - never a real network call reaching a real remote. Confirms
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
# walking up parent directories - that let a stripped-down test session run real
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

# --- git_commits_behind unit tests (#1298) --------------------------------------

@test "git_commits_behind reports 0 when ref and upstream are the same commit" {
    # setup_local_git_remote's own push already updates REPO_WORK_DIR's origin/main tracking ref
    # locally - no separate fetch needed to observe it.
    setup_local_git_remote >/dev/null

    run git_commits_behind "${REPO_WORK_DIR}" HEAD origin/main
    [ "${status}" -eq 0 ]
    [ "${output}" = "0" ]
}

@test "git_commits_behind reports the count when origin/main has advanced" {
    local remote_dir
    remote_dir=$(setup_local_git_remote)

    # Advance the remote via a second, independent clone - REPO_WORK_DIR (the one under test)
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

# --- main() integration: an Issue's work and its stand-off count (#1517) --------

@test "main works an Issue that has no PR of its own, with no repo-wide slot deferral (#1517)" {
    # The one-active-branch-or-PR rule is per user, so there is no check that any open PR in the
    # repo defers the Issue: only the orchestrator's own PRs (run pr-path's pivot,
    # none here) and a PR that owns this Issue and is human-driven (find_human_taken_over_pr_for_issue,
    # none here) stop it being worked. That an unrelated PR is ignored by those two is covered by
    # their own tests above.
    setup_main_mocks
    priorities_feed_stub() {
        printf '[{"id":1310,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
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
    # and has only the owner's commits, so the tool (run issue-path) stands off. The Issue is
    # skipped for that one reason, under the one label.
    setup_main_mocks
    priorities_feed_stub() {
        printf '[{"id":317,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    fetch_issue_json() {
        printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'
    }
    issue_json_has_blocked_label() { return 1; }
    # shellcheck disable=SC2016  # expanded by the stub: $4 is the answer file
    tool_stub_answer_run 'printf "%s\0" issue skip "" 0 human-driven "linked PR #318 is being developed by a human - standing off" "" "" "" "" "" "" false 0 0 1 > "$4"' \
        run issue-path

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"human-driven: 1"* ]]
    [[ "${output}" == *"repo-active: 0"* ]]
    [[ "${output}" != *"active-branch/PR slot occupied"* ]]
}

# --- human-driven PR stand-off integration (#1131) -----------------------------

@test "main skips the whole repository when its Workflow board could not be converted, and still works another repository (#1519)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '[{"id":164,"itemType":"Issue","repository":"org/broken","priority":1,"status":"Open","isOnHold":false},{"id":165,"itemType":"Issue","repository":"org/broken","priority":2,"status":"Open","isOnHold":false},{"id":200,"itemType":"Issue","repository":"org/fine","priority":3,"status":"Open","isOnHold":false}]\n'
    }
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

@test "main still works another issue in the same repo after a human-driven stand-off (#1131)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '[{"id":164,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":200,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]\n'
    }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    # shellcheck disable=SC2016  # expanded by the stub: $4 is the answer file
    tool_stub_answer_run 'mapfile -d "" -t f
        if [ "${f[0]}" = 164 ]; then
            printf "%s\0" issue skip "" 0 human-driven "linked PR #167 is being developed by a human - standing off" "" "" "" "" "" "" false 0 0 1 > "$4"
        else
            printf "%s\0" issue work 2:stub 0 "" "" "" "" OPEN T "[\"credfeto\"]" "" false 0 0 1 > "$4"
        fi' run issue-path

    run main
    [ "${status}" -eq 0 ]
    # Issue #164 is stood off, but the repo is NOT marked active...
    [[ "${output}" != *"Found actionable Issue #164"* ]]
    [[ "${output}" != *"repo already has active work"* ]]
    # ...so issue #200 in the same repo is still worked.
    [[ "${output}" == *"Found actionable Issue #200 in org/repo"* ]]
}

# --- main() assignee standoff (#1142) -----------------------------------------

@test "main stands off an issue assigned only to a human (#1142)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[{"login":"alice"}],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    _GH_ME="testuser"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #10 in org/repo is assigned to another user - standing off"* ]]
    [[ "${output}" != *"Found actionable"* ]]
    [[ "${output}" == *"human-driven: 1"* ]]
}

@test "main processes an issue assigned to the bot (#1142)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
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
    priorities_feed_stub() {
        printf '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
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
    priorities_feed_stub() {
        printf '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[{"login":"alice"},{"login":"testuser"}],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    _GH_ME="testuser"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"assigned to another user"* ]]
    [[ "${output}" == *"Found actionable Issue #10"* ]]
}

@test "main processes a PR assigned to the bot (#1142)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    _GH_ME="testuser"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"assigned to another user"* ]]
    [[ "${output}" == *"Found actionable PullRequest #5"* ]]
}

@test "main processes an unassigned PR (#1142)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    _GH_ME="testuser"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"assigned to another user"* ]]
    [[ "${output}" == *"Found actionable PullRequest #5"* ]]
}

@test "main processes a PR assigned to both the bot and a human (#1142)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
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
    priorities_feed_stub() {
        printf '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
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

# --- main startup GPG key check -----------------------------------------------

@test "main dies at startup when GIT_SIGNING_KEY is set but absent from the keyring" {
    check_required_tools() { return 0; }
    # No self-install: it would put a downloaded tool in place of the stub, and .env is read through the tool
    self_install_orchestrator_cmd() { return 0; }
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
    # Should not reach the gpg check - verify it doesn't die due to gpg failure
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
    priorities_feed_stub() {
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    local claude_log="${TEST_TMP}/claude_log"
    tool_stub_session_log "${claude_log}" 'called\n'

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Insufficient disk space"* ]]
    [ ! -f "${claude_log}" ]
}

@test "main notifies Discord when disk space is low" {
    setup_main_mocks
    check_disk_space() { return 1; }
    priorities_feed_stub() {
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
    priorities_feed_stub() {
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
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
    priorities_feed_stub() {
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    local discord_log="${TEST_TMP}/discord_log"
    notify_discord_self_update_stale() { printf 'notified\n' >> "${discord_log}"; }
    local claude_log="${TEST_TMP}/claude_log"
    tool_stub_session_log "${claude_log}" 'called\n'

    run main
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"3 commit(s) behind origin/main"* ]]
    [ -f "${discord_log}" ]
    [ ! -f "${claude_log}" ]
}

@test "main does not refuse to run when ORCHESTRATOR_SELF_UPDATE_MANAGED is unset, even when the checkout is behind origin/main (#1298 review - loop/manual invocation must not be gated by the systemd-only policy)" {
    setup_main_mocks
    # ORCHESTRATOR_SELF_UPDATE_MANAGED deliberately left unset by setup_main_mocks - this is
    # loop's or a manual invocation's shape, neither of which lib/systemd-units' ExecStartPre ran
    # ahead of. Deliberately NOT testing this via systemd's generic INVOCATION_ID: a manual shell
    # descended from an unrelated systemd --user session would have that set too, which is
    # exactly the false-positive this variable exists to avoid (#1298 review).
    git_commits_behind() { printf '3'; return 0; }
    priorities_feed_stub() {
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    local discord_log="${TEST_TMP}/discord_log"
    notify_discord_self_update_stale() { printf 'notified\n' >> "${discord_log}"; }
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
    priorities_feed_stub() {
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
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
    priorities_feed_stub() {
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 0; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"behind origin/main"* ]]
}

# A pinned re-run (#2253, lib/pinned-exec) runs from a worktree of the tool's commit, which is behind origin/main on
# purpose: the stale check looks at the checkout the unit updates (ORCHESTRATOR_CHECKOUT_DIR) instead.
_main_proceeds_mocks() {
    priorities_feed_stub() {
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 0; }
}

@test "main checks the checkout, not the pinned worktree it runs from, for a stale self-update (#2253)" {
    setup_main_mocks
    _main_proceeds_mocks
    export ORCHESTRATOR_SELF_UPDATE_MANAGED="1"
    local checkout="${TEST_TMP}/the-checkout" behind_log="${TEST_TMP}/behind_log"
    git init -q "${checkout}"
    git -C "${checkout}" -c commit.gpgsign=false -c user.email=t@example.com -c user.name=Test commit -q --allow-empty -m c
    ORCHESTRATOR_CHECKOUT_DIR="${checkout}"
    git_commits_behind() { printf '%s %s %s\n' "$1" "$2" "$3" >> "${behind_log}"; printf '0'; return 0; }

    run main
    [ "${status}" -eq 0 ]
    [ "$(head -n 1 "${behind_log}")" = "${checkout} HEAD origin/main" ]
    [[ "${output}" != *"behind origin/main"* ]]
    local short
    short=$(git -C "${checkout}" rev-parse --short HEAD)
    [[ "${output}" == *"oneshot version: "*" (pinned to the installed tool's commit; the checkout ${checkout} is at ${short})"* ]]
}

@test "main refuses a pinned run whose checkout is behind origin/main, alerting with the checkout's commit (#2253)" {
    setup_main_mocks
    _main_proceeds_mocks
    export ORCHESTRATOR_SELF_UPDATE_MANAGED="1"
    local checkout="${TEST_TMP}/the-checkout" discord_log="${TEST_TMP}/discord_log"
    git init -q "${checkout}"
    git -C "${checkout}" -c commit.gpgsign=false -c user.email=t@example.com -c user.name=Test commit -q --allow-empty -m c
    ORCHESTRATOR_CHECKOUT_DIR="${checkout}"
    git_commits_behind() { printf '2'; return 0; }
    notify_discord_self_update_stale() { printf '%s|%s|%s\n' "$@" >> "${discord_log}"; }

    run main --owner acme
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"2 commit(s) behind origin/main"* ]]
    [ "$(cat "${discord_log}")" = "acme|$(git -C "${checkout}" rev-parse --short HEAD)|2" ]
}

@test "main checks its own directory for a stale self-update when it is not a pinned re-run" {
    setup_main_mocks
    _main_proceeds_mocks
    export ORCHESTRATOR_SELF_UPDATE_MANAGED="1"
    local behind_log="${TEST_TMP}/behind_log"
    git_commits_behind() { printf '%s\n' "$1" >> "${behind_log}"; printf '0'; return 0; }

    run main
    [ "${status}" -eq 0 ]
    [ "${ORCHESTRATOR_CHECKOUT_DIR}" = "${ONESHOT_DIR}" ]
    [ "$(head -n 1 "${behind_log}")" = "${ONESHOT_DIR}" ]
    [[ "${output}" != *"pinned to the installed tool's commit"* ]]
}

# --- main() fails closed on reads it cannot make (#252, slice 72 of ~95) ----------------------------------------------

@test "main skips an item whose gate cannot be decided, counting an error (#252)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]\n'
    }
    item_gate() { _ITEM_GATE=""; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Could not check Issue #10 in org/repo from the priorities API - skipping this item"* ]]
    [[ "${output}" != *"Found actionable"* ]]
    [[ "${output}" == *"errors: 1"* ]]
}

@test "main skips an Issue, and the rest of its repository, when run pr-path gives no usable answer for its pivot (#252)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":11,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]\n'
    }
    tool_stub_answer 3 "" run pr-path

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"run pr-path gave no usable answer for Issue #10 in org/repo (exit 3) - skipping this item for now"* ]]
    [[ "${output}" != *"Found actionable"* ]]
    [[ "${output}" == *"Skipping Issue #11 in org/repo - repo already has active work"* ]]
    [[ "${output}" == *"errors: 1"* ]]
}

@test "main skips a PR, and the rest of its repository, when run pr-path gives no usable answer (#252)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":10,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]\n'
    }
    # An answer cut short: the verdict fields only
    tool_stub_pr_path_answer pr-path work "" PullRequest 5 "" 0 "" ""

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"run pr-path gave no usable answer for PR #5 in org/repo (exit 0) - skipping this item for now"* ]]
    [[ "${output}" == *"Skipping Issue #10 in org/repo - repo already has active work"* ]]
    [[ "${output}" != *"Found actionable"* ]]
    [[ "${output}" == *"errors: 1"* ]]
}
