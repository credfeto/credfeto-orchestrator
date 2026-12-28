#!/usr/bin/env bash
# shellcheck shell=bash
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them
#
# Shared setup/teardown and fixture helpers for the test/oneshot-*.bats files (split out of
# the former test/oneshot.bats, #1579). Each oneshot-*.bats file loads test_helper, then this.

setup() {
    setup_isolated_env
    source_oneshot
}

teardown() {
    cleanup_stubs
    cleanup_repo_fixtures
}

# Common overrides shared across main() integration tests.
# Call this inside each test after sourcing (i.e. after setup has run) to
# replace every function that performs real I/O.
setup_main_mocks() {
    # Deterministic baseline for the self-update staleness gate (#1298): never inherit a real
    # ORCHESTRATOR_SELF_UPDATE_MANAGED from whatever environment is actually running these tests.
    # Individual tests opt into the "systemd-managed self-update ran" path by exporting it
    # themselves.
    unset ORCHESTRATOR_SELF_UPDATE_MANAGED
    make_stub flock 'exit 0'
    # Pinned execution has its own tests (pinned-exec.bats); main tests always run the code under test
    exec_pinned_oneshot() { return 0; }
    # The self-install has its own tests (oneshot-self-install.bats); main tests never reach a feed
    self_install_orchestrator_cmd() { return 0; }
    check_required_tools()      { return 0; }
    # The invitation step (#2185) has its own tests; main tests never reach GitHub for it
    accept_owner_repo_invitations() { return 0; }
    set_repo_context()          { return 0; }
    # The Work block's steps (run work-prepare ... work-prompts, slice 127) answer as on a mocked checkout: no head,
    # the rules' .ai-instructions at /mock, and the mock-<kind>-prompt and mock-<kind>-claude-md texts
    # (test/tool_stub.bash). main() tests never reach the host's podman: the stub reads no agent image SHA, and a
    # test that needs one stubs podman or current_agent_image_sha itself.
    : > "${TOOL_STUB_DIR}/main-mocks"
    pull_agent_image_once() { return 0; }
    make_stub podman 'exit 1'
    # A PR's own stand-off (pr_standoff_verdict) is answered by the tool stub's discovery pr-standoff stand-in, from
    # the PR JSON the test gives.
    # run issue-path's stand-in (test/tool_stub.bash) cannot call the shell's functions, so the Issue fetch_issue_json
    # gives (a test's own, or lib's through the gh stub), whether issue_json_has_blocked_label takes it for Blocked and
    # the trusted logins get_trusted_logins gives are handed to it, as the tool reads them itself
    eval "_issue_path_for_item_under_test() $(declare -f issue_path_for_item | sed 1d)"
    issue_path_for_item() {
        local json blocked="" _TRUSTED_LOGINS_JSON file=""
        _TRUSTED_LOGINS_JSON=$(get_trusted_logins) || _TRUSTED_LOGINS_JSON=""
        # A test that gives the Issue with its own fetch_issue_json (lib has none since slice 127 of 128) hands it
        # over in a file; otherwise the stand-in fetches it with the gh stub, as the tool does
        if declare -F fetch_issue_json > /dev/null; then
            file="${TEST_TMP}/tool-stub-issue.json"
            rm -f "${file}"
            if json=$(fetch_issue_json "$1"); then
                printf '%s' "${json}" > "${file}"
                # A test's own issue_json_has_blocked_label decides Blocked; without one the stand-in reads the labels
                if declare -F issue_json_has_blocked_label > /dev/null; then
                    blocked=false
                    ! issue_json_has_blocked_label "${json}" || blocked=true
                fi
            fi
        fi
        TOOL_STUB_ISSUE_JSON_FILE="${file}" TOOL_STUB_ISSUE_BLOCKED="${blocked}" _issue_path_for_item_under_test "$@"
    }
    # Stub resolve_gh_me for the assignee standoff check (#1142) - no real gh call
    # in integration tests.  := preserves any _GH_ME set directly by unit tests.
    resolve_gh_me()                      { _GH_ME="${_GH_ME:-testuser}"; return 0; }
    # The pre-commit pre-check (#1785) is tested in test/precheck.bats; main() tests skip it.
    prepare_precheck_section() {
        PRECHECK_SECTION=""
        PRECHECK_SESSION_LOG=""
        return 0
    }
    # Default: no unaddressed trusted comment recorded/observed (#1307) - tests exercising the
    # unaddressed-comment override (terminal-skip/non-agentic-rebase bypass, save timing) set
    # fetch_pr_json's "comments" and/or these individually.
    # No Workflow board by default (#1204) - tests exercising board-approval behaviour override
    # these individually, matching how fetch_board_approved_items itself is a no-op when
    # _WF_PROJECT_ID is empty.
    discover_or_create_workflow_project() { return 0; }
    fetch_board_approved_items()          { return 0; }
    load_env_config()             { return 0; }
    validate_config()             { return 0; }
    get_trusted_logins()          { printf '["credfeto"]\n'; }
    notify_discord_work_item()         { return 0; }
    notify_discord_no_work()           { return 0; }
    notify_discord_blocked_item()      { return 0; }
    notify_discord_blocked_issue_replanning() { return 0; }
    notify_discord_claude_error()      { return 0; }
    notify_discord_rate_limited()      { return 0; }
    notify_discord_low_disk_space()    { return 0; }
    notify_discord_priorities_unreachable() { return 0; }
    notify_discord_session_stalled()   { return 0; }
    run_daily_digest_rollover()        { return 0; }
    check_disk_space()                 { return 0; }
    # The work list (read_work_queue) comes from the tool stub's discovery work-queue stand-in (test/tool_stub.bash).
    # A test gives its own feed by defining priorities_feed_stub, which prints the open, non-on-hold items as the
    # feed's filter would, or returns 1 for an unreachable feed and 2 for an unparseable one; the stand-in then reads
    # that list in place of the feed.
    _work_queue_answer() {
        local items url="${PRIORITIES_URL}" feed_rc=0 i
        local -a args=("$@")
        if ! declare -F priorities_feed_stub > /dev/null; then
            _discovery_with_orchestrator_cmd work-queue "$@"
            return
        fi
        for ((i = 0; i + 1 < ${#args[@]}; i++)); do
            if [ "${args[i]}" = --user ]; then
                url+="?user=$(jq -rn --arg u "${args[i + 1]}" '$u|@uri')"
            fi
        done
        items=$(priorities_feed_stub) || feed_rc=$?
        case "${feed_rc}" in
            0)
                printf '%s' "${items}" | TOOL_STUB_WORK_QUEUE_FEED=stdin \
                    ORCHESTRATOR_CFWF_MCP_URL="${ORCHESTRATOR_CFWF_MCP_URL}" "${ORCHESTRATOR_CMD}" discovery work-queue "$@"
                ;;
            2) printf 'unparseable\0%s\0' "${url}" ;;
            *) printf 'unreachable\0%s\0' "${url}" ;;
        esac
    }
}

make_gpg_stubs() {
    local extra_socket="${TEST_TMP}/S.gpg-agent.extra"
    # Create a real socket file so [ -S ] passes.
    python3 -c "import socket,os; s=socket.socket(socket.AF_UNIX); s.bind('${extra_socket}')"
    cat > "${STUB_BIN}/gpgconf" << STUBEOF
#!/usr/bin/env bash
printf '%s\n' "${extra_socket}"
STUBEOF
    chmod +x "${STUB_BIN}/gpgconf"
    cat > "${STUB_BIN}/gpg" << 'STUBEOF'
#!/usr/bin/env bash
# Simulate export producing real bytes, import succeeding, and key listing succeeding.
if [[ "$*" == *"--export"* ]]; then
    printf 'FAKEPUBKEYDATA\n'
    exit 0
fi
if [[ "$*" == *"--import"* ]]; then
    exit 0
fi
if [[ "$*" == *"--list-secret-keys"* ]]; then
    exit 0
fi
exit 0
STUBEOF
    chmod +x "${STUB_BIN}/gpg"
    make_stub gpg-connect-agent 'exit 0'
}

# main mocks for Issue 10, open and not Blocked, pivoting to PR 99 (run pr-path's stand-in; tool_stub_pr_json gives its JSON).
setup_main_pivot_mocks() {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    tool_stub_pivot_pr 99
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
}


# Writes an item's invocation counters as the tool's state save-invocations writes them: write_invocation_counts
# <PullRequest|Issue> <id> <total> <idle>, for a test that needs counters on disk before the code under test reads them
write_invocation_counts() {
    "${ORCHESTRATOR_CMD}" state save-invocations --session-dir "${SESSION_BASE_DIR}" --type "$1" --id "$2" \
        --total "$3" --idle "$4" < /dev/null
}

# Fills the pull request field arrays from <pr_json> as run pr-path's answer fills them (_pr_path_take, lib/github),
# with the tool stub's discovery pr-fields read (pr-fields-for while _GH_ME is resolved), for a test of the shell code
# that reads them
set_pr_fields_from_json() {
    local -a fields=()
    if [ -n "${_GH_ME:-}" ]; then
        mapfile -d '' -t fields < <(printf '%s' "$1" | "${ORCHESTRATOR_CMD}" discovery pr-fields-for --me "${_GH_ME}")
    else
        mapfile -d '' -t fields < <(printf '%s' "$1" | "${ORCHESTRATOR_CMD}" discovery pr-fields)
    fi
    _pr_path_take "${_GH_ME:-}" "" "" "" "" "${#fields[@]}" "${fields[@]}"
}
