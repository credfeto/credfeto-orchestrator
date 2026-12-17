#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them
#
# The non-agentic pre-commit-check run before a session (#1785): run_precommit_precheck,
# ensure_precheck_result, prepare_precheck_section, summarise_precheck_log (lib/podman), the
# result cache (lib/state), build_precheck_section (lib/prompts) and the main() wiring (oneshot).

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# Writes a podman stub. "podman run" logs its argv (one per line, then a "----" separator) to
# ${TEST_TMP}/podman_run_args, counts itself in ${TEST_TMP}/podman_runs, and runs
# ${TEST_TMP}/run_body.sh (write_run_body) with the argv; "podman secret" logs its argv on one
# line to ${TEST_TMP}/podman_secret; every other subcommand succeeds,
# except inspect (no leftover container), "container exists" (the container is still there
# unless ${TEST_TMP}/no_container exists) and rm, which is logged to ${TEST_TMP}/podman_rm and
# fails when ${TEST_TMP}/podman_rm_fails exists.
stub_precheck_podman() {
    cat > "${STUB_BIN}/podman" << 'STUBEOF'
#!/usr/bin/env bash
case "$1" in
    inspect) exit 1 ;;
    container)
        [ -f "${TEST_TMP}/no_container" ] && exit 1
        exit 0
        ;;
    rm)
        printf '%s\n' "$*" >> "${TEST_TMP}/podman_rm"
        [ -f "${TEST_TMP}/podman_rm_fails" ] && exit 1
        exit 0
        ;;
    run)
        printf '%s\n' "$@" >> "${TEST_TMP}/podman_run_args"
        printf -- '----\n' >> "${TEST_TMP}/podman_run_args"
        printf 'run\n' >> "${TEST_TMP}/podman_runs"
        [ -f "${TEST_TMP}/run_body.sh" ] && exec bash "${TEST_TMP}/run_body.sh" "$@"
        exit 0
        ;;
    secret)
        printf '%s\n' "$*" >> "${TEST_TMP}/podman_secret"
        exit 0
        ;;
    *) exit 0 ;;
esac
STUBEOF
    chmod +x "${STUB_BIN}/podman"
}

# A line for a fake tool's script that passes the podman reads on to the tool stub (test/tool_stub.bash), whose stand-ins
# run them against the podman stub, and the state reads and records that always ask the tool (the pre-check result and
# its record among them, the pull-duration history since slice 87 of ~108, and the per-item directories since slice 88),
# whose stand-ins read and write the state files, and the git writes that always ask the tool (the pre-check's
# detached checkout among them, since slice 90), whose stand-ins run git, so the fake sees only the podman writes
_podman_reads_to_tool_stub() {
    # shellcheck disable=SC2016  # the line is a script for the stub, expanded when it runs
    printf '[ "$1" != podman ] || case "$2" in container-exists | has-container | container-running | image-exists | image-sha) exec %q "$@" ;; esac; [ "$1" != state ] || case "$2" in precheck-result | last-diagnostic | pull-duration-baseline | rate-limit | save-precheck-result | save-last-diagnostic | record-pull-duration | record-preflight-failure | append-session-denials | ensure-item-dir | link-pivot-dir) exec %q "$@" ;; esac; [ "$1" != git ] || case "$2" in reset-origin-remote | fetch-prune | checkout-branch | rebase-onto | checkout-tracking-branch | stash-push | stash-drop | clone | pull-ff-only | checkout-detached | push-with-lease | clean-ignored | restore-checkout) exec %q "$@" ;; esac' \
        "${STUB_BIN}/orchestrator-tool-stub" "${STUB_BIN}/orchestrator-tool-stub" "${STUB_BIN}/orchestrator-tool-stub"
}

# What the stubbed "podman run" does, as a bash script body.
write_run_body() {
    printf '%s\n' "$@" > "${TEST_TMP}/run_body.sh"
}

podman_run_count() {
    if [ -f "${TEST_TMP}/podman_runs" ]; then
        wc -l < "${TEST_TMP}/podman_runs" | tr -d ' '
    else
        printf '0'
    fi
}

# A real clone at REPO_WORK_DIR (on main) of a local bare remote, plus a pushed PR branch
# feat/x one commit ahead. Sets MAIN_SHA and HEAD_SHA.
setup_precheck_repo() {
    setup_local_git_remote > /dev/null
    printf 'hello\n' > "${REPO_WORK_DIR}/file.txt"
    git -C "${REPO_WORK_DIR}" add file.txt
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit -q -m "add file"
    git -C "${REPO_WORK_DIR}" push -q origin main
    MAIN_SHA=$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)
    git -C "${REPO_WORK_DIR}" checkout -q -b feat/x
    printf 'change\n' >> "${REPO_WORK_DIR}/file.txt"
    git -C "${REPO_WORK_DIR}" -c commit.gpgsign=false commit -q -am "pr change"
    git -C "${REPO_WORK_DIR}" push -q origin feat/x
    HEAD_SHA=$(git -C "${REPO_WORK_DIR}" rev-parse HEAD)
    git -C "${REPO_WORK_DIR}" checkout -q main
    mkdir -p "${RULES_DIR}"
}

# A failing pre-commit-check log: two framework hooks fail (shellcheck with 15 error lines,
# yamllint with 2), one passes, then the hook dies and pre-commit-check reports the failure.
write_failing_run_body() {
    # shellcheck disable=SC2016  # the body is a script for the stub, expanded when it runs
    write_run_body \
        'printf "\n→ orchestrator-precheck: running pre-commit-check\n"' \
        'printf "→ Running /opt/git-global-hooks/pre-commit --all-files\n"' \
        'printf "\n\033[32m→\033[0m Running global linters (pre-commit)...\n"' \
        'printf "trim trailing whitespace.................................................Passed\n"' \
        'printf "shellcheck...............................................................Failed\n"' \
        'printf -- "- hook id: shellcheck\n- exit code: 1\n\n"' \
        'for i in $(seq 1 15); do printf "lib/x:%s: SC2086 error-line-%s\n" "${i}" "${i}"; done' \
        'printf "yamllint.................................................................Failed\n"' \
        'printf -- "- hook id: yamllint\n- exit code: 1\n\n"' \
        'printf "a.yml:1:1 [error] yaml-one\na.yml:2:1 [error] yaml-two\n"' \
        'printf "check json...........................................(no files to check)Skipped\n"' \
        'printf "\n\033[31m✗\033[0m pre-commit (global linters)\n" >&2' \
        'printf "\n✗ pre-commit hook failed\n" >&2' \
        'exit 1'
}

# --- a new head ------------------------------------------------------------------------------

@test "a new PR head runs pre-commit-check once in the agent image and the prompt section names that exact SHA (#1785)" {
    setup_precheck_repo
    stub_precheck_podman
    write_run_body \
        'printf "\n→ orchestrator-precheck: running pre-commit-check\n"' \
        'printf "✓ Pre-commit checks passed\n"' \
        'exit 0'

    prepare_precheck_section pr "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null

    [ "$(podman_run_count)" = "1" ]
    [ "${PRECHECK_STATUS}" = "pass" ]
    # The text is the tool's (src/Credfeto.Orchestrator.Prompts/Templates); here the stub prints what it was given.
    [[ "${PRECHECK_SECTION}" == "tool stub: prompt precheck-section"$'\n'* ]]
    [[ "${PRECHECK_SECTION}" == *$'\nkind=pr\nsha='"${HEAD_SHA}"$'\nstatus=pass\n'* ]]
    # The agent's own image, mounts and environment, plus the pre-check switch, and no model.
    local args="${TEST_TMP}/podman_run_args"
    grep -qx -- "--env" "${args}"
    grep -qx -- "ORCHESTRATOR_PRECHECK=1" "${args}"
    # Both are passed as environment variables, and the agent marker is there so the hooks run
    # as they do for the agent's own commits (#1843).
    [ "$(grep -x -B1 -- "ORCHESTRATOR_PRECHECK=1" "${args}" | head -n 1)" = "--env" ]
    [ "$(grep -x -B1 -- "CLAUDECODE=1" "${args}" | head -n 1)" = "--env" ]
    grep -qx -- "${REPO_WORK_DIR}:${CONTAINER_REPO_PATH}:rw" "${args}"
    grep -qx -- "${RULES_DIR}:${CONTAINER_RULES_PATH}:ro" "${args}"
    grep -q -- ":/home/developer/.claude/CLAUDE.md:ro$" "${args}"
    grep -qx -- "${ORCHESTRATOR_IMAGE}" "${args}"
    grep -qx -- "--version" "${args}"
    run grep -qx -- "--model" "${args}"
    [ "${status}" -eq 1 ]
    run grep -qx -- "opusplan" "${args}"
    [ "${status}" -eq 1 ]
    # Cached by SHA in the per-item state directory, with the log for the session.
    [ "$(sed -n 1p "${SESSION_BASE_DIR}/PullRequest_7.precheck")" = "${HEAD_SHA}" ]
    [ "$(sed -n 2p "${SESSION_BASE_DIR}/PullRequest_7.precheck")" = "pass" ]
    [ "${PRECHECK_SESSION_LOG}" = "${SESSION_BASE_DIR}/PullRequest_7.precheck.log" ]
    grep -qF "Pre-commit checks passed" "${PRECHECK_SESSION_LOG}"
    # The clone is back on main afterwards.
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = "main" ]
}

@test "the pre-check container gets no kb token secret even when KB_MCP_TOKEN is set (#1791)" {
    setup_precheck_repo
    stub_precheck_podman
    write_run_body \
        'printf "\n-> orchestrator-precheck: running pre-commit-check\n"' \
        'exit 0'
    export KB_MCP_TOKEN="kb-secret-token"
    export GH_ENTERPRISE_TOKEN="gh-secret-token"

    prepare_precheck_section pr "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null

    [ "${PRECHECK_STATUS}" = "pass" ]
    local args="${TEST_TMP}/podman_run_args"
    # The pre-check launch itself happened.
    grep -qx -- "ORCHESTRATOR_PRECHECK=1" "${args}"
    grep -q -- ":/home/developer/.claude/CLAUDE.md:ro$" "${args}"
    # No kb secret is created for it or passed to it, and the token never reaches its argv.
    [ "$(grep -c 'kb-mcp-token' "${args}")" -eq 0 ]
    [ "$(grep -c 'KB_MCP_TOKEN' "${args}")" -eq 0 ]
    [ "$(grep -c 'kb-secret-token' "${args}")" -eq 0 ]
    [ "$(grep -c '^secret create kb-mcp-token' "${TEST_TMP}/podman_secret")" -eq 0 ]
    # The unset is scoped to the pre-check, so the agent launch that follows still has the token.
    [ "${KB_MCP_TOKEN}" = "kb-secret-token" ]
}

@test "the pre-check container gets no CodeGraph index mount and creates no index directory (#1882)" {
    setup_precheck_repo
    stub_precheck_podman
    write_run_body \
        'printf "\n-> orchestrator-precheck: running pre-commit-check\n"' \
        'exit 0'

    prepare_precheck_section pr "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null

    [ "${PRECHECK_STATUS}" = "pass" ]
    local args="${TEST_TMP}/podman_run_args"
    grep -qx -- "ORCHESTRATOR_PRECHECK=1" "${args}"
    [ "$(grep -c -- "${CONTAINER_REPO_PATH}/.codegraph" "${args}")" -eq 0 ]
    [ ! -e "${SESSION_BASE_DIR}/codegraph" ]
}

# Everything an agent launch can hand its container: the owner's Claude token, GH_ENTERPRISE_TOKEN,
# a live ssh-agent socket, ~/.database, GPG signing and the git identity.
setup_full_agent_environment() {
    mkdir -p "${XDG_CONFIG_HOME}/orchestrator/tokens" "${HOME}"
    printf 'claude-secret-token\n' > "${XDG_CONFIG_HOME}/orchestrator/tokens/credfeto"
    chmod 600 "${XDG_CONFIG_HOME}/orchestrator/tokens/credfeto"
    export GH_ENTERPRISE_TOKEN="gh-secret-token"
    local sock="${TEST_TMP}/ssh-agent.sock"
    python3 -c "import socket, sys; s=socket.socket(socket.AF_UNIX); s.bind(sys.argv[1])" "${sock}"
    export SSH_AUTH_SOCK="${sock}"
    printf 'db credentials\n' > "${HOME}/.database"
    make_gpg_stubs
    export GIT_SIGNING_KEY="ABCD1234"
    export GIT_USER_NAME="Alice"
    export GIT_USER_EMAIL="alice@example.com"
}

@test "the pre-check container gets no token secrets, signing, database or Claude session state, but keeps the ssh-agent" {
    setup_precheck_repo
    stub_precheck_podman
    write_run_body \
        'printf "\n-> orchestrator-precheck: running pre-commit-check\n"' \
        'exit 0'
    setup_full_agent_environment

    prepare_precheck_section pr "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null

    [ "${PRECHECK_STATUS}" = "pass" ]
    local args="${TEST_TMP}/podman_run_args" secrets="${TEST_TMP}/podman_secret"
    grep -qx -- "ORCHESTRATOR_PRECHECK=1" "${args}"
    grep -qx -- "${REPO_WORK_DIR}:${CONTAINER_REPO_PATH}:rw" "${args}"
    grep -qx -- "GIT_USER_NAME=Alice" "${args}"
    grep -qx -- "GIT_USER_EMAIL=alice@example.com" "${args}"
    # pre-commit-check fetches origin over SSH, so the ssh-agent stays.
    grep -qx -- "${SSH_AUTH_SOCK}:/tmp/ssh-agent.sock:ro" "${args}"
    # No token secret is created or handed over, but any left from an earlier run is removed.
    [ "$(grep -c 'claude-oauth-' "${args}")" -eq 0 ]
    [ "$(grep -c 'gh-enterprise-token-' "${args}")" -eq 0 ]
    [ "$(grep -c '^secret create' "${secrets}")" -eq 0 ]
    grep -qx -- "secret rm claude-oauth-orchestrator-credfeto" "${secrets}"
    grep -qx -- "secret rm gh-enterprise-token-orchestrator-credfeto" "${secrets}"
    [ "$(grep -c 'claude-secret-token\|gh-secret-token' "${args}")" -eq 0 ]
    # No signing, database, Claude session state, transcripts or orchestrator cache.
    [ "$(grep -c 'GIT_SIGNING_KEY' "${args}")" -eq 0 ]
    [ "$(grep -c ':/home/developer/.gnupg' "${args}")" -eq 0 ]
    [ "$(grep -c ':/home/developer/.database' "${args}")" -eq 0 ]
    [ "$(grep -cE ':/home/developer/\.claude/(sessions|session-env|plans|cache|backups|projects):rw$' "${args}")" -eq 0 ]
    [ "$(grep -c ':/home/developer/.cache/orchestrator/global' "${args}")" -eq 0 ]
    [ ! -e "${ORCHESTRATOR_CACHE_DIR}/global" ]
}

@test "the agent launch still gets the token secrets, signing, database and Claude session state" {
    mkdir -p "${REPO_WORK_DIR}" "${RULES_DIR}"
    stub_precheck_podman
    write_run_body \
        'printf "{\"session_id\":\"12345678-1234-1234-1234-123456789abc\",\"result\":\"done\"}\n"' \
        'exit 0'
    setup_full_agent_environment

    invoke_claude "prompt" "PullRequest" "7" "# mock CLAUDE.md" 2> /dev/null

    local args="${TEST_TMP}/podman_run_args" secrets="${TEST_TMP}/podman_secret"
    [ "$(grep -c 'ORCHESTRATOR_PRECHECK' "${args}")" -eq 0 ]
    grep -qx -- "${SSH_AUTH_SOCK}:/tmp/ssh-agent.sock:ro" "${args}"
    grep -qx -- "claude-oauth-orchestrator-credfeto,type=env,target=CLAUDE_CODE_OAUTH_TOKEN" "${args}"
    grep -q -- "^gh-enterprise-token-orchestrator-credfeto,type=mount,target=gh-token," "${args}"
    grep -qx -- "secret create claude-oauth-orchestrator-credfeto -" "${secrets}"
    grep -qx -- "secret create gh-enterprise-token-orchestrator-credfeto -" "${secrets}"
    grep -qx -- "GIT_SIGNING_KEY=ABCD1234" "${args}"
    grep -q -- ":/home/developer/.gnupg:rw$" "${args}"
    grep -q -- ":/home/developer/.gnupg/S.gpg-agent:ro$" "${args}"
    grep -qx -- "${HOME}/.database:/home/developer/.database:ro" "${args}"
    local d
    for d in sessions session-env plans cache backups; do
        grep -qx -- "${CLAUDE_STATE_DIR}/${d}:/home/developer/.claude/${d}:rw" "${args}"
    done
    grep -q -- ":/home/developer/.claude/projects:rw$" "${args}"
    grep -qx -- "${ORCHESTRATOR_CACHE_DIR}/global:/home/developer/.cache/orchestrator/global:rw" "${args}"
}

@test "the pre-check runs with the PR head checked out, and fixer changes are reset afterwards (#1785)" {
    setup_precheck_repo
    stub_precheck_podman
    # The stub sees REPO_WORK_DIR through the --volume argument; record its HEAD and dirty a file
    # the way a formatter hook would.
    write_run_body \
        "git -C '${REPO_WORK_DIR}' rev-parse HEAD > '${TEST_TMP}/checked_out'" \
        "printf 'reformatted\n' > '${REPO_WORK_DIR}/file.txt'" \
        'printf "→ orchestrator-precheck: running pre-commit-check\n"' \
        'exit 1'

    prepare_precheck_section pr "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null

    [ "$(cat "${TEST_TMP}/checked_out")" = "${HEAD_SHA}" ]
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = "main" ]
    [ -z "$(git -C "${REPO_WORK_DIR}" status --porcelain --untracked-files=no)" ]
    [ "$(cat "${REPO_WORK_DIR}/file.txt")" = "hello" ]
}

# --- a cached head ---------------------------------------------------------------------------

@test "a second session on the same PR head reuses the cached result and does not run pre-commit-check again (#1785)" {
    setup_precheck_repo
    stub_precheck_podman
    write_failing_run_body

    prepare_precheck_section pr "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null
    [ "$(podman_run_count)" = "1" ]
    local first_section="${PRECHECK_SECTION}"

    run --separate-stderr prepare_precheck_section pr "PullRequest_7" "${HEAD_SHA}" PullRequest 7
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"pre-commit-check result for PullRequest_7 at ${HEAD_SHA} is cached (fail), not running it again"* ]]
    prepare_precheck_section pr "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null

    [ "$(podman_run_count)" = "1" ]
    [ "${PRECHECK_STATUS}" = "fail" ]
    [ "${PRECHECK_SECTION}" = "${first_section}" ]
}

@test "a new head on the same PR replaces the cached result and runs the check again (#1785)" {
    setup_precheck_repo
    stub_precheck_podman
    write_run_body 'printf "→ orchestrator-precheck: running pre-commit-check\n"' 'exit 0'
    prepare_precheck_section pr "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null

    prepare_precheck_section pr "PullRequest_7" "${MAIN_SHA}" PullRequest 7 2> /dev/null

    [ "$(podman_run_count)" = "2" ]
    [ "$(sed -n 1p "${SESSION_BASE_DIR}/PullRequest_7.precheck")" = "${MAIN_SHA}" ]
}

# --- a failing hook --------------------------------------------------------------------------

@test "a failing hook is summarised in the prompt with its error lines truncated, and the log path (#1785)" {
    setup_precheck_repo
    stub_precheck_podman
    write_failing_run_body

    prepare_precheck_section pr "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null

    [ "${PRECHECK_STATUS}" = "fail" ]
    [[ "${PRECHECK_SECTION}" == *$'\nsha='"${HEAD_SHA}"$'\nstatus=fail\nsummary=  - shellcheck\n'* ]]
    [[ "${PRECHECK_SECTION}" == *"  - shellcheck"* ]]
    [[ "${PRECHECK_SECTION}" == *"      lib/x:1: SC2086 error-line-1"* ]]
    [[ "${PRECHECK_SECTION}" == *"      lib/x:10: SC2086 error-line-10"* ]]
    [[ "${PRECHECK_SECTION}" != *"error-line-11"* ]]
    [[ "${PRECHECK_SECTION}" == *"      (5 more line(s) in the log)"* ]]
    [[ "${PRECHECK_SECTION}" == *"  - yamllint"* ]]
    [[ "${PRECHECK_SECTION}" == *"      a.yml:2:1 [error] yaml-two"* ]]
    # Passed/skipped hooks, the framework's hook-id lines and the repeated die lines are left out.
    [[ "${PRECHECK_SECTION}" != *"trim trailing whitespace"* ]]
    [[ "${PRECHECK_SECTION}" != *"check json"* ]]
    [[ "${PRECHECK_SECTION}" != *"hook id"* ]]
    [[ "${PRECHECK_SECTION}" != *"pre-commit (global linters)"* ]]
    [[ "${PRECHECK_SECTION}" != *"pre-commit hook failed"* ]]
    [[ "${PRECHECK_SECTION}" == *$'\ncontainer-log=/workspace/tmp/pre-commit-check.log'* ]]
}

@test "the failing-hook summary reaches the generated PR CLAUDE.md (#1785)" {
    setup_precheck_repo
    stub_precheck_podman
    write_failing_run_body
    prepare_precheck_section pr "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null

    run build_pr_claude_md 7 "/resolved/.ai-instructions" "CLEAN" "feat/x" "/workspace/repo" "" "false" "" "false" "" "" "${PRECHECK_SECTION}"

    [ "${status}" -eq 0 ]
    # Where it sits in the CLAUDE.md is the tool's (PullRequestClaudeMd.md); here the stub prints its records.
    [[ "${output}" == *$'\nprecheck-section=tool stub: prompt precheck-section\n'* ]]
    [[ "${output}" == *"sha=${HEAD_SHA}"* ]]
    [[ "${output}" == *"  - shellcheck"* ]]
}

@test "summarise_precheck_log quotes the last lines before a hook script's die line (#1785)" {
    local log="${TEST_TMP}/die.log"
    {
        printf '\n\033[32m→\033[0m Detected .NET changes — running buildtest...\n'
        for i in $(seq 1 14); do printf 'build-line-%s\n' "${i}"; done
        printf '\n\033[31m✗\033[0m dotnet buildtest\n'
        printf '\n✗ pre-commit hook failed\n'
    } > "${log}"

    run summarise_precheck_log "${log}" 3

    [ "${status}" -eq 0 ]
    [ "${output}" = "  - dotnet buildtest
      build-line-12
      build-line-13
      build-line-14
      (11 earlier line(s) in the log)" ]
}

@test "summarise_precheck_log lists at most the maximum number of hooks (#1785)" {
    local log="${TEST_TMP}/many.log"
    for i in 1 2 3; do printf 'hook-%s.........Failed\nerr-%s\n' "${i}" "${i}"; done > "${log}"

    run summarise_precheck_log "${log}" 5 2

    [ "${status}" -eq 0 ]
    [[ "${output}" == *"  - hook-1"* ]]
    [[ "${output}" == *"  - hook-2"* ]]
    [[ "${output}" != *"hook-3"* ]]
    [[ "${output}" == *"  - ... and 1 more failing hook(s); see the log"* ]]
}

@test "a failure with no recognisable hook quotes the log's last lines instead (#1785)" {
    setup_precheck_repo
    stub_precheck_podman
    write_run_body \
        'printf "→ orchestrator-precheck: running pre-commit-check\n"' \
        'printf "something odd happened\n"' \
        'exit 1'

    prepare_precheck_section pr "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null

    [ "${PRECHECK_STATUS}" = "fail" ]
    [[ "${PRECHECK_SECTION}" == *"      something odd happened"* ]]
}

# --- a timeout -------------------------------------------------------------------------------

@test "a pre-check that runs past PRECHECK_TIMEOUT_MINUTES is stopped, reported and cached as timed out (#1785)" {
    setup_precheck_repo
    stub_precheck_podman
    write_run_body \
        'printf "→ orchestrator-precheck: running pre-commit-check\n"' \
        'printf "→ Detected .NET changes — running buildtest...\n"' \
        'exec sleep 30'
    PRECHECK_TIMEOUT_SECS=1

    prepare_precheck_section pr "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null

    [ "${PRECHECK_STATUS}" = "timeout" ]
    [[ "${PRECHECK_SECTION}" == *$'\nprecheck-timeout-minutes=20\n'* ]]
    [[ "${PRECHECK_SECTION}" == *$'\nsha='"${HEAD_SHA}"$'\nstatus=timeout\n'* ]]
    [[ "${PRECHECK_SECTION}" == *"      → Detected .NET changes — running buildtest..."* ]]
    grep -q "rm -f orchestrator-" "${TEST_TMP}/podman_rm"
    [ "$(sed -n 2p "${SESSION_BASE_DIR}/PullRequest_7.precheck")" = "timeout" ]
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = "main" ]
}

@test "PRECHECK_TIMEOUT_MINUTES defaults to 20, falls back on a bad value, and 0 turns the pre-check off (#1785)" {
    run bash -c 'BASEDIR="$1"; source "$1/lib/globals"; printf "%s %s" "${PRECHECK_TIMEOUT_MINUTES}" "${PRECHECK_TIMEOUT_SECS}"' _ "${REPO_ROOT}"
    [ "${output}" = "20 1200" ]
    run bash -c 'BASEDIR="$1"; PRECHECK_TIMEOUT_MINUTES=abc; source "$1/lib/globals"; printf "%s" "${PRECHECK_TIMEOUT_MINUTES}"' _ "${REPO_ROOT}"
    [ "${output}" = "20" ]

    setup_precheck_repo
    stub_precheck_podman
    PRECHECK_TIMEOUT_MINUTES=0
    prepare_precheck_section pr "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null
    [ "$(podman_run_count)" = "0" ]
    [ -z "${PRECHECK_SECTION}" ]
    [ -z "${PRECHECK_SESSION_LOG}" ]
}

# --- the pre-check container after the run (#1821) --------------------------------------------

# A run body that prints the start marker and then exits with code.
# A stand-in for the tool's run-container that does what the tool does with bash's own timeout: logs its arguments as
# one line to ${TEST_TMP}/cmd_args, keeps its stdin (podman's arguments, each ended by a NUL) in
# ${TEST_TMP}/tool_stdin, writes "started" to the status file, runs timeout --kill-after=<k> <duration> podman
# <arguments> with /dev/null as stdin, then writes timeout's status there and exits with it. Any other command exits
# 0 having logged its arguments.
make_podman_run_tool_stub() {
    # shellcheck disable=SC2016  # the lines are a script for the stub, expanded when it runs
    make_stub_multiline fake-orchestrator \
        "$(_podman_reads_to_tool_stub)" \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_args"' \
        '[ "$2" = run-container ] || exit 0' \
        'cat > "${TEST_TMP}/tool_stdin"' \
        'while [ $# -gt 0 ]; do case "$1" in --timeout) d=$2 ;; --kill-after) k=$2 ;; --status-file) f=$2 ;; esac; shift; done' \
        'mapfile -d "" -t args < "${TEST_TMP}/tool_stdin"' \
        'printf "started\n" > "${f}"' \
        'timeout --kill-after="${k}" "${d}" podman "${args[@]}" < /dev/null' \
        'status=$?' \
        'printf "%s\n" "${status}" >> "${f}"' \
        'exit "${status}"'
}

write_marker_run_body() {
    write_run_body \
        'printf "→ orchestrator-precheck: running pre-commit-check\n"' \
        "exit $1"
}

@test "a pre-check that timeout ends with exit 124 is a timeout and its container is removed (#1821)" {
    setup_precheck_repo
    stub_precheck_podman
    write_marker_run_body 124

    ensure_precheck_result "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null

    [ "${PRECHECK_STATUS}" = "timeout" ]
    grep -qx "rm -f orchestrator-${OWNER}" "${TEST_TMP}/podman_rm"
    [ "$(sed -n 2p "${SESSION_BASE_DIR}/PullRequest_7.precheck")" = "timeout" ]
}

@test "a pre-check that timeout had to SIGKILL (exit 137) is a timeout, cached as one, and its container is removed (#1821)" {
    setup_precheck_repo
    stub_precheck_podman
    write_marker_run_body 137

    ensure_precheck_result "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null

    [ "${PRECHECK_STATUS}" = "timeout" ]
    grep -qx "rm -f orchestrator-${OWNER}" "${TEST_TMP}/podman_rm"
    [ "$(sed -n 2p "${SESSION_BASE_DIR}/PullRequest_7.precheck")" = "timeout" ]
    # The next session on the same head reuses the cached timeout, not a fail.
    ensure_precheck_result "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null
    [ "${PRECHECK_STATUS}" = "timeout" ]
    [ "$(podman_run_count)" = "1" ]
}

@test "a failing pre-check is a fail and its container is removed if it is still there (#1821)" {
    setup_precheck_repo
    stub_precheck_podman
    write_failing_run_body

    ensure_precheck_result "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null

    [ "${PRECHECK_STATUS}" = "fail" ]
    grep -qx "rm -f orchestrator-${OWNER}" "${TEST_TMP}/podman_rm"
    [ "$(sed -n 2p "${SESSION_BASE_DIR}/PullRequest_7.precheck")" = "fail" ]
}

@test "a failing pre-check whose container is already gone does not try to remove it (#1821)" {
    setup_precheck_repo
    stub_precheck_podman
    write_failing_run_body
    touch "${TEST_TMP}/no_container"

    ensure_precheck_result "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null

    [ "${PRECHECK_STATUS}" = "fail" ]
    [ ! -f "${TEST_TMP}/podman_rm" ]
}

@test "a passing pre-check does not remove any container (#1821)" {
    setup_precheck_repo
    stub_precheck_podman
    write_marker_run_body 0

    ensure_precheck_result "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null

    [ "${PRECHECK_STATUS}" = "pass" ]
    [ ! -f "${TEST_TMP}/podman_rm" ]
}

@test "a pre-check container that cannot be removed is warned about and the result still returns (#1821)" {
    setup_precheck_repo
    stub_precheck_podman
    write_marker_run_body 137
    touch "${TEST_TMP}/podman_rm_fails"

    ensure_precheck_result "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> "${TEST_TMP}/stderr"

    [ "${PRECHECK_STATUS}" = "timeout" ]
    grep -qx "rm -f orchestrator-${OWNER}" "${TEST_TMP}/podman_rm"
    grep -qF "! Failed to remove the pre-check container orchestrator-${OWNER} (pre-check exit 137)" "${TEST_TMP}/stderr"
    [ "$(sed -n 2p "${SESSION_BASE_DIR}/PullRequest_7.precheck")" = "timeout" ]
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = "main" ]
}

@test "a failed pre-check whose container the tool cannot see is left alone, with a warning (#252)" {
    setup_precheck_repo
    stub_precheck_podman
    write_failing_run_body
    tool_stub_answer 3 "" podman has-container

    ensure_precheck_result "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> "${TEST_TMP}/stderr"

    [ "${PRECHECK_STATUS}" = "fail" ]
    [ ! -f "${TEST_TMP}/podman_rm" ]
    grep -qF "podman has-container failed (exit 3); taking its answer as unknown" "${TEST_TMP}/stderr"
    grep -qF "! Could not tell whether the pre-check container orchestrator-${OWNER} is still there (pre-check exit 1); leaving it alone" "${TEST_TMP}/stderr"
    [ "$(tool_stub_call_count podman has-container)" = 1 ]
}

@test "a failed pre-check's launch prunes, pulls, sweeps its secrets, runs and removes its container through the tool (#252)" {
    setup_precheck_repo
    stub_precheck_podman
    write_marker_run_body 137
    # shellcheck disable=SC2016  # the body is a script for the stub, expanded when it runs
    make_stub_multiline fake-orchestrator "$(_podman_reads_to_tool_stub)" \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_args"' \
        '[ "$2" != run-container ] || exec '"$(printf '%q' "${STUB_BIN}/orchestrator-tool-stub")"' "$@"' \
        'exit 0'
    ORCHESTRATOR_CMD=fake-orchestrator

    ensure_precheck_result "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null

    [ "${PRECHECK_STATUS}" = "timeout" ]
    # The launch's pre-flight (ensure_agent_container_ready) asks for the prune and the pull,
    # prepare_claude_container_args for the removal of the secrets each launch sweeps, then the run (which the tool
    # stub runs as bash did) and the removal of the timed-out container, all through the tool (no write has a bash
    # version since slice 95 of ~109)
    [ "$(grep -v '^podman run-container ' "${TEST_TMP}/cmd_args")" = "podman prune-images
podman pull-image --image ${ORCHESTRATOR_IMAGE}
podman remove-secrets --name claude-oauth-${OWNER} --name gh-enterprise-token
podman remove-secrets --name claude-oauth-orchestrator-${OWNER}
podman remove-secrets --name gh-enterprise-token-orchestrator-${OWNER}
podman remove-secrets --name kb-mcp-token-orchestrator-${OWNER}
podman remove-container --name orchestrator-${OWNER} --hide-output" ]
    [[ "$(sed -n 7p "${TEST_TMP}/cmd_args")" =~ ^podman\ run-container\ --timeout\ ${PRECHECK_TIMEOUT_SECS}\ --kill-after\ 60s\ --logged-arguments\ [1-9][0-9]*\ --status-file\ [^\ ]+$ ]]
    [ "$(podman_run_count)" = "1" ]
    [ ! -f "${TEST_TMP}/podman_rm" ]
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = "main" ]
}

@test "the pre-check's container runs through the tool (#252)" {
    setup_precheck_repo
    stub_precheck_podman
    write_run_body 'printf "→ orchestrator-precheck: running pre-commit-check\n"' 'printf "a hook failed\n" >&2' 'exit 1'
    make_podman_run_tool_stub
    ORCHESTRATOR_CMD=fake-orchestrator

    ensure_precheck_result "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> "${TEST_TMP}/stderr"

    [ "${PRECHECK_STATUS}" = "fail" ]
    [ "$(podman_run_count)" = "1" ]
    [ "$(grep -c '^podman run-container --timeout ' "${TEST_TMP}/cmd_args")" = "1" ]
    # The tool ran timeout and podman with the pre-check's arguments, which came on its stdin, and both of podman's
    # streams went to the one log
    [ "$(tr '\0' '\n' < "${TEST_TMP}/tool_stdin" | tail -n 2)" = "${ORCHESTRATOR_IMAGE}
--version" ]
    grep -rqF "a hook failed" "${SESSION_BASE_DIR}"
    [ "$(grep -c "the run not done" "${TEST_TMP}/stderr")" = "0" ]
}

@test "a pre-check run the tool gives no answer for is an error, never cached, and no container starts (#252)" {
    setup_precheck_repo
    stub_precheck_podman
    write_run_body 'printf "→ orchestrator-precheck: running pre-commit-check\n"' 'exit 0'
    tool_stub_answer 3 "" podman run-container
    tool_stub_answer 1 "" podman has-container

    ensure_precheck_result "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> "${TEST_TMP}/stderr"

    [ "${PRECHECK_STATUS}" = "error" ]
    [ "${PRECHECK_ERROR}" = "pre-commit-check did not start in the agent image (exit 125)" ]
    grep -qF "podman run-container failed (exit 3); the run not done" "${TEST_TMP}/stderr"
    [ "$(podman_run_count)" = "0" ]
    [ ! -f "${SESSION_BASE_DIR}/PullRequest_7.precheck" ]
    [ "$(tool_stub_call_count podman run-container)" = 1 ]
    [ "$(git -C "${REPO_WORK_DIR}" branch --show-current)" = "main" ]
}

# --- the check could not run ------------------------------------------------------------------

@test "an image without the pre-check mode is reported as no result and not cached (#1785)" {
    setup_precheck_repo
    stub_precheck_podman
    # An older entrypoint just runs claude --version.
    write_run_body 'printf "2.1.0 (Claude Code)\n"' 'exit 0'

    prepare_precheck_section pr "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null

    [ "${PRECHECK_STATUS}" = "error" ]
    [[ "${PRECHECK_SECTION}" == *$'\nsha='"${HEAD_SHA}"$'\nstatus=error\n'* ]]
    [[ "${PRECHECK_SECTION}" == *$'\nerror=pre-commit-check did not start in the agent image (exit 0)\n'* ]]
    [ ! -f "${SESSION_BASE_DIR}/PullRequest_7.precheck" ]
    [ -z "${PRECHECK_SESSION_LOG}" ]
    prepare_precheck_section pr "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> /dev/null
    [ "$(podman_run_count)" = "2" ]
}

@test "a head that is not in the clone is reported without launching a container (#1785)" {
    setup_precheck_repo
    stub_precheck_podman

    prepare_precheck_section pr "PullRequest_7" "0123456789abcdef0123456789abcdef01234567" PullRequest 7 2> /dev/null

    [ "$(podman_run_count)" = "0" ]
    [ "${PRECHECK_STATUS}" = "error" ]
    [[ "${PRECHECK_SECTION}" == *"is not in the orchestrator's clone"* ]]
}

# --- issue sessions: the default branch's baseline --------------------------------------------

@test "an issue session on a clean main is told the baseline is clean, and every issue shares one run per SHA (#1785)" {
    setup_precheck_repo
    stub_precheck_podman
    write_run_body 'printf "→ orchestrator-precheck: running pre-commit-check\n"' 'exit 0'

    prepare_precheck_section main main "${MAIN_SHA}" Issue 10 2> /dev/null

    [[ "${PRECHECK_SECTION}" == *$'\nkind=main\nsha='"${MAIN_SHA}"$'\nstatus=pass\n'* ]]
    [ "$(sed -n 1p "${SESSION_BASE_DIR}/main.precheck")" = "${MAIN_SHA}" ]

    prepare_precheck_section main main "${MAIN_SHA}" Issue 11 2> /dev/null
    [ "$(podman_run_count)" = "1" ]
    [[ "${PRECHECK_SECTION}" == *$'\nstatus=pass\n'* ]]

    run build_issue_claude_md 11 "/resolved/.ai-instructions" "/workspace/repo" "true" "" "" "" "false" "${PRECHECK_SECTION}"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *$'\nprecheck-section=tool stub: prompt precheck-section\n'* ]]
    [[ "${output}" == *$'\nkind=main\nsha='"${MAIN_SHA}"$'\nstatus=pass\n'* ]]
}

@test "an issue session on a main with failures lists them as already failing (#1785)" {
    setup_precheck_repo
    stub_precheck_podman
    write_failing_run_body

    prepare_precheck_section main main "${MAIN_SHA}" Issue 10 2> /dev/null

    [ "${PRECHECK_STATUS}" = "fail" ]
    [[ "${PRECHECK_SECTION}" == *$'\nkind=main\nsha='"${MAIN_SHA}"$'\nstatus=fail\n'* ]]
    [[ "${PRECHECK_SECTION}" == *"  - shellcheck"* ]]
    [[ "${PRECHECK_SECTION}" == *"  - yamllint"* ]]
    [[ "${PRECHECK_SECTION}" == *$'\ncontainer-log=/workspace/tmp/pre-commit-check.log'* ]]
}

# --- the session's container gets the log ------------------------------------------------------

@test "the agent session's container finds the pre-check log in its scratch directory (#1785)" {
    mkdir -p "${REPO_WORK_DIR}" "${RULES_DIR}"
    printf 'the full pre-check log\n' > "${TEST_TMP}/saved.log"
    PRECHECK_SESSION_LOG="${TEST_TMP}/saved.log"
    cat > "${STUB_BIN}/podman" << 'STUBEOF'
#!/usr/bin/env bash
[ "$1" = "pull" ] && exit 0
[ "$1" = "inspect" ] && exit 1
if [ "$1" = "run" ]; then
    for a in "$@"; do
        case "${a}" in
            *:/workspace/tmp:rw) cat "${a%%:*}/pre-commit-check.log" > "${TEST_TMP}/seen_log" ;;
        esac
    done
    printf '{"session_id":"12345678-1234-1234-1234-123456789abc","result":"done"}\n'
fi
exit 0
STUBEOF
    chmod +x "${STUB_BIN}/podman"

    invoke_claude "prompt" "PullRequest" "7" "# mock CLAUDE.md" 2> /dev/null

    [ "$(cat "${TEST_TMP}/seen_log")" = "the full pre-check log" ]
}

# --- main() wiring ------------------------------------------------------------------------------

# main mocks for one open full-flow PR #5 with head abc123; prepare_precheck_section logs its
# arguments and sets a section, and build_pr_claude_md logs its 12th argument.
setup_main_precheck_pr() {
    setup_main_mocks
    local merge_state="${1:-CLEAN}"
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    eval "fetch_pr_json() { printf '%s\n' '{\"state\":\"OPEN\",\"title\":\"T\",\"body\":\"\",\"isDraft\":false,\"labels\":[],\"headRefOid\":\"abc123\",\"headRefName\":\"feat/test\",\"comments\":[],\"reviews\":[],\"statusCheckRollup\":[],\"mergeable\":\"MERGEABLE\",\"mergeStateStatus\":\"${merge_state}\"}'; }"
    fingerprint_pr_json() { printf 'fp-new\n'; }
    load_pr_fingerprint() { printf 'fp-old\n'; }
    prepare_precheck_section() {
        printf '%s\n' "$*" >> "${TEST_TMP}/precheck_calls"
        PRECHECK_SECTION="PRECHECK-SECTION-MARKER"
    }
    build_pr_claude_md() {
        printf '%s\n' "${12:-}" > "${TEST_TMP}/pr_md_precheck_arg"
        printf 'mock-pr-claude-md\n'
    }
}

@test "main runs the pre-check on a full-flow PR's head and passes the section to build_pr_claude_md (#1785)" {
    setup_main_precheck_pr CLEAN

    run main

    [ "${status}" -eq 0 ]
    [ "$(cat "${TEST_TMP}/precheck_calls")" = "pr PullRequest_5 abc123 PullRequest 5" ]
    [ "$(cat "${TEST_TMP}/pr_md_precheck_arg")" = "PRECHECK-SECTION-MARKER" ]
}

@test "main skips a PR, running no session, when the pre-check could not put its checkout back (#252)" {
    setup_main_precheck_pr CLEAN
    prepare_precheck_section() {
        printf '%s\n' "$*" >> "${TEST_TMP}/precheck_calls"
        PRECHECK_SECTION="PRECHECK-SECTION-MARKER"
        PRECHECK_RESTORE_FAILED=1
    }
    invoke_claude() { : > "${TEST_TMP}/claude_ran"; }

    run main

    [ "$(cat "${TEST_TMP}/precheck_calls")" = "pr PullRequest_5 abc123 PullRequest 5" ]
    [[ "${output}" == *"Skipping PullRequest #5 in org/repo: the checkout could not be put back after the pre-check"* ]]
    [ ! -f "${TEST_TMP}/pr_md_precheck_arg" ]
    [ ! -f "${TEST_TMP}/claude_ran" ]
}

@test "main skips the pre-check for a BEHIND PR, whose session rebases first (#1785)" {
    setup_main_precheck_pr BEHIND

    run main

    [ "${status}" -eq 0 ]
    [ ! -f "${TEST_TMP}/precheck_calls" ]
    [ -z "$(cat "${TEST_TMP}/pr_md_precheck_arg")" ]
}

@test "main skips the pre-check for a dependency PR (#1785)" {
    setup_main_precheck_pr CLEAN
    pr_should_use_dependency_prompt() { return 0; }

    run main

    [ "${status}" -eq 0 ]
    [ ! -f "${TEST_TMP}/precheck_calls" ]
}

# main mocks for one open Issue #10 with no PR; plan_approved_or_later comes from the stub.
setup_main_precheck_issue() {
    setup_main_mocks
    local approved="$1"
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    eval "issue_plan_approved_or_later() { printf '%s' '${approved}'; }"
    prepare_precheck_section() {
        printf '%s\n' "$*" >> "${TEST_TMP}/precheck_calls"
        PRECHECK_SECTION="PRECHECK-SECTION-MARKER"
    }
    build_issue_claude_md() {
        printf '%s\n' "${9:-}" > "${TEST_TMP}/issue_md_precheck_arg"
        printf 'mock-issue-claude-md\n'
    }
}

@test "main runs the main-branch pre-check for an issue whose plan is approved (#1785)" {
    setup_main_precheck_issue true

    run main

    [ "${status}" -eq 0 ]
    [[ "$(cat "${TEST_TMP}/precheck_calls")" == "main main "*" Issue 10" ]]
    [ "$(cat "${TEST_TMP}/issue_md_precheck_arg")" = "PRECHECK-SECTION-MARKER" ]
}

@test "main skips an issue, running no session, when the pre-check could not put its checkout back (#252)" {
    setup_main_precheck_issue true
    prepare_precheck_section() {
        PRECHECK_SECTION="PRECHECK-SECTION-MARKER"
        PRECHECK_RESTORE_FAILED=1
    }
    invoke_claude() { : > "${TEST_TMP}/claude_ran"; }

    run main

    [[ "${output}" == *"Skipping Issue #10 in org/repo: the checkout could not be put back after the pre-check"* ]]
    [ ! -f "${TEST_TMP}/issue_md_precheck_arg" ]
    [ ! -f "${TEST_TMP}/claude_ran" ]
}

@test "main skips the pre-check for an issue in plan mode (#1785)" {
    setup_main_precheck_issue false

    run main

    [ "${status}" -eq 0 ]
    [ ! -f "${TEST_TMP}/precheck_calls" ]
    [ -z "$(cat "${TEST_TMP}/issue_md_precheck_arg")" ]
}

@test "the pre-check and the agent launch share one host-sized memory limit, logged once (#2089)" {
    setup_precheck_repo
    stub_precheck_podman
    write_run_body \
        'printf "\n-> orchestrator-precheck: running pre-commit-check\n"' \
        'exit 0'
    setup_full_agent_environment
    HOST_MEMINFO_PATH="${TEST_TMP}/meminfo"
    printf 'MemTotal:        7969178 kB\n' > "${HOST_MEMINFO_PATH}"

    prepare_precheck_section pr "PullRequest_7" "${HEAD_SHA}" PullRequest 7 2> "${TEST_TMP}/log"
    [ "${PRECHECK_STATUS}" = "pass" ]
    write_run_body \
        'printf "{\"session_id\":\"12345678-1234-1234-1234-123456789abc\",\"result\":\"done\"}\n"' \
        'exit 0'
    invoke_claude "prompt" "PullRequest" "7" "# mock CLAUDE.md" 2>> "${TEST_TMP}/log"

    [ "$(podman_run_count)" -eq 2 ]
    local args="${TEST_TMP}/podman_run_args"
    [ "$(grep -cx -- '--memory=6246m' "${args}")" -eq 2 ]
    [ "$(grep -cx -- '--memory-swap=6246m' "${args}")" -eq 2 ]
    [ "$(grep -c 'Agent container memory limit:' "${TEST_TMP}/log")" -eq 1 ]
}
