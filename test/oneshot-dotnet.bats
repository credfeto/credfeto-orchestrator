#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'

# The strangler switches that hand an area of oneshot to Credfeto.Orchestrator.Cmd (#252): when on, the
# shell function delegates to ORCHESTRATOR_CMD with the same inputs, output and failure contract. The
# fingerprints have no switch since slice 67 of ~70: they always delegate.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

PR_JSON='{"title":"T","body":"B","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}'
ISSUE_JSON='{"title":"T","body":"B","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}'

# A stand-in for the tool: records its arguments, its stdin and the content of every file it was
# given, then prints a fixed fingerprint (or fails, when ${TEST_TMP}/fail exists).
make_orchestrator_cmd_stub() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$@" > "${TEST_TMP}/cmd_args"' \
        'cat > "${TEST_TMP}/cmd_stdin"' \
        'while [ "$#" -gt 0 ]; do' \
        '    case "$1" in' \
        '        --trusted-file) cat "$2" > "${TEST_TMP}/cmd_trusted"; printf "%s\n" "$2" >> "${TEST_TMP}/cmd_files" ;;' \
        '        --review-comments-file) cat "$2" > "${TEST_TMP}/cmd_review_comments"; printf "%s\n" "$2" >> "${TEST_TMP}/cmd_files" ;;' \
        '    esac' \
        '    shift' \
        'done' \
        '[ -f "${TEST_TMP}/fail" ] && exit 1' \
        'printf "9:from-the-tool"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

@test "ORCHESTRATOR_CMD defaults to credfeto-orchestrator, and the fingerprint and self-install switches are gone (#252)" {
    run env -u ORCHESTRATOR_DOTNET_FINGERPRINTS -u ORCHESTRATOR_DOTNET_SELF_INSTALL -u ORCHESTRATOR_CMD bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s|%s|%s" "${ORCHESTRATOR_DOTNET_FINGERPRINTS-unset}" "${ORCHESTRATOR_DOTNET_SELF_INSTALL-unset}" "${ORCHESTRATOR_CMD}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unset|unset|credfeto-orchestrator" ]
}

@test "oneshot has no switch for the plan-approval predicates, nothing in lib/ reads one, and they run no jq (#252)" {
    local switch="ORCHESTRATOR_DOTNET_""PREDICATES"
    mkdir -p "${TEST_TMP}/toolbin"
    printf '#!/bin/sh\nexit 0\n' > "${TEST_TMP}/toolbin/credfeto-orchestrator"
    chmod +x "${TEST_TMP}/toolbin/credfeto-orchestrator"
    run env -u ORCHESTRATOR_CMD -u "${switch}" PATH="${TEST_TMP}/toolbin:${PATH}" \
        bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s" "${'"${switch}"'-unset}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unset" ]
    run env -u ORCHESTRATOR_CMD -u "${switch}" bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s" "${'"${switch}"'-unset}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unset" ]
    run grep -rnE "${switch}([^_]|\$)" "${REPO_ROOT}/oneshot" "${REPO_ROOT}/lib"
    [ "${status}" -eq 1 ]
    # The plan-approval predicates run no jq of their own, and no area is switched any more
    [ "$(declare -f issue_json_has_plan_comment issue_json_has_human_plan_approval _plan_predicate_with_orchestrator_cmd \
        | grep -cw jq)" = 0 ]
    run grep -rn '_orchestrator_cmd_area_on' "${REPO_ROOT}/oneshot" "${REPO_ROOT}/lib"
    [ "${status}" -eq 1 ]
}

@test "oneshot has no ORCHESTRATOR_DOTNET_DISCOVERY switch, and nothing in lib/ or create-project reads one (#252)" {
    run env -u ORCHESTRATOR_CMD ORCHESTRATOR_DOTNET_DISCOVERY=0 bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s" "${ORCHESTRATOR_DOTNET_DISCOVERY}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "0" ]
    run env -u ORCHESTRATOR_DOTNET_DISCOVERY -u ORCHESTRATOR_CMD bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s" "${ORCHESTRATOR_DOTNET_DISCOVERY-unset}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unset" ]
    run grep -rn -e 'ORCHESTRATOR_DOTNET_DISCOVERY' -e '_discovery_read_with_orchestrator_cmd' "${REPO_ROOT}/oneshot" \
        "${REPO_ROOT}/lib" "${REPO_ROOT}/create-project"
    [ "${status}" -eq 1 ]
}

@test "oneshot has no switch for the state files, nothing in lib/ reads one, and setting it changes nothing (#252)" {
    local switch="ORCHESTRATOR_DOTNET_""STATE"
    mkdir -p "${TEST_TMP}/toolbin"
    printf '#!/bin/sh\nexit 0\n' > "${TEST_TMP}/toolbin/credfeto-orchestrator"
    chmod +x "${TEST_TMP}/toolbin/credfeto-orchestrator"
    run env -u ORCHESTRATOR_CMD -u "${switch}" PATH="${TEST_TMP}/toolbin:${PATH}" \
        bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s" "${'"${switch}"'-unset}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unset" ]
    run grep -rnE "${switch}([^_]|\$)" "${REPO_ROOT}/oneshot" "${REPO_ROOT}/lib"
    [ "${status}" -eq 1 ]
    # The per-item directories' bash and its capability check are gone
    run grep -rn -e '_state_tool_wrote' -e '_state_tool_changed' "${REPO_ROOT}/oneshot" "${REPO_ROOT}/lib"
    [ "${status}" -eq 1 ]
    # Set to 0 in the environment, it is never read: the per-item directories still ask the tool
    export "${switch}=0"
    SESSION_BASE_DIR="${TEST_TMP}/state/owner/repo"
    ensure_item_state_dir "${SESSION_BASE_DIR}/transcripts/Issue_3"
    link_pivot_pr_transcripts 3 12
    [ "$(tool_stub_calls)" = "state ensure-item-dir --dir ${SESSION_BASE_DIR}/transcripts/Issue_3
state link-pivot-dir --issue-dir ${SESSION_BASE_DIR}/transcripts/Issue_3 --pr-dir ${SESSION_BASE_DIR}/transcripts/PullRequest_12 --activity ${SESSION_BASE_DIR}/transcripts/Issue_3/.orchestrator-last-pivot" ]
    [ -L "${SESSION_BASE_DIR}/transcripts/PullRequest_12" ]
}

@test "oneshot has no switch for the podman reads, and nothing in lib/ reads one (#252)" {
    local switch="ORCHESTRATOR_DOTNET_""PODMAN"
    run env -u ORCHESTRATOR_CMD -u "${switch}" bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s" "${'"${switch}"'-unset}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unset" ]
    run grep -rnE "${switch}([^_]|\$)" "${REPO_ROOT}/oneshot" "${REPO_ROOT}/lib"
    [ "${status}" -eq 1 ]
    # The Claude result reads run no jq of their own
    [ "$(declare -f claude_result_read _claude_result_check claude_result_permission_denials_summary \
        claude_result_denied_command_names _claude_result_tool_answers | grep -cw jq)" = 0 ]
}

@test "oneshot has no switch for the git writes, and nothing in lib/ reads one or runs git for them (#252)" {
    local switch="ORCHESTRATOR_DOTNET_""GIT_WRITES"
    mkdir -p "${TEST_TMP}/toolbin"
    printf '#!/bin/sh\nexit 0\n' > "${TEST_TMP}/toolbin/credfeto-orchestrator"
    chmod +x "${TEST_TMP}/toolbin/credfeto-orchestrator"
    run env -u ORCHESTRATOR_CMD -u "${switch}" -u "${switch}_DRY_RUN" PATH="${TEST_TMP}/toolbin:${PATH}" \
        bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s%s" "${'"${switch}"'-unset}" "${'"${switch}"'_DRY_RUN-unset}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unsetunset" ]
    run grep -rnE "${switch}([^_]|\$)|${switch}_DRY_RUN" "${REPO_ROOT}/oneshot" "${REPO_ROOT}/lib"
    [ "${status}" -eq 1 ]
    # The push, the clean and the restore run no git of their own, and their bash helper is gone
    [ "$(declare -f push_with_lease clean_ignored_files restore_checkout | grep -cw git)" = 0 ]
    run grep -rn '_git_tool_wrote' "${REPO_ROOT}/oneshot" "${REPO_ROOT}/lib"
    [ "${status}" -eq 1 ]
}

@test "oneshot has no switch for the podman writes, and nothing in lib/ reads one or runs podman for them (#252)" {
    local switch="ORCHESTRATOR_DOTNET_""PODMAN_WRITES"
    mkdir -p "${TEST_TMP}/toolbin"
    printf '#!/bin/sh\nexit 0\n' > "${TEST_TMP}/toolbin/credfeto-orchestrator"
    chmod +x "${TEST_TMP}/toolbin/credfeto-orchestrator"
    run env -u ORCHESTRATOR_CMD -u "${switch}" -u "${switch}_DRY_RUN" PATH="${TEST_TMP}/toolbin:${PATH}" \
        bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s%s" "${'"${switch}"'-unset}" "${'"${switch}"'_DRY_RUN-unset}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unsetunset" ]
    run env -u ORCHESTRATOR_CMD -u "${switch}" -u "${switch}_DRY_RUN" \
        bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s%s" "${'"${switch}"'-unset}" "${'"${switch}"'_DRY_RUN-unset}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unsetunset" ]
    run grep -rnE "${switch}([^_]|\$)|${switch}_DRY_RUN" "${REPO_ROOT}/oneshot" "${REPO_ROOT}/lib"
    [ "${status}" -eq 1 ]
    # The removal, the prune, the secret removal and the run start no podman or timeout of their own, and their bash
    # helper is gone
    [ "$(declare -f remove_container cleanup_dangling_images remove_podman_secrets run_container_with_timeout \
        | grep -cwE 'podman|timeout')" = 0 ]
    run grep -rn '_podman_tool_wrote' "${REPO_ROOT}/oneshot" "${REPO_ROOT}/lib"
    [ "${status}" -eq 1 ]
}

@test "fingerprint_pr_json hands the PR JSON, trusted logins and inline review comments to ORCHESTRATOR_CMD (#252)" {
    make_orchestrator_cmd_stub
    run fingerprint_pr_json "${PR_JSON}" '["owner"]' '[{"user":{"login":"owner"},"updated_at":"t"}]'
    [ "${status}" -eq 0 ]
    [ "${output}" = "9:from-the-tool" ]
    [ "$(sed -n '1,4p' "${TEST_TMP}/cmd_args" | tr '\n' ' ')" = "fingerprint pr --schema-version ${FINGERPRINT_SCHEMA_VERSION} " ]
    grep -qx -- '--trusted-file' "${TEST_TMP}/cmd_args"
    grep -qx -- '--review-comments-file' "${TEST_TMP}/cmd_args"
    [ "$(cat "${TEST_TMP}/cmd_stdin")" = "${PR_JSON}" ]
    [ "$(cat "${TEST_TMP}/cmd_trusted")" = '["owner"]' ]
    [ "$(cat "${TEST_TMP}/cmd_review_comments")" = '[{"user":{"login":"owner"},"updated_at":"t"}]' ]
    local file
    while IFS= read -r file; do
        [ ! -e "${file}" ]
    done < "${TEST_TMP}/cmd_files"
}

@test "fingerprint_pr_json passes the defaults to ORCHESTRATOR_CMD when the optional arguments are omitted (#252)" {
    make_orchestrator_cmd_stub
    run fingerprint_pr_json "${PR_JSON}"
    [ "${status}" -eq 0 ]
    [ "$(cat "${TEST_TMP}/cmd_trusted")" = 'null' ]
    [ "$(cat "${TEST_TMP}/cmd_review_comments")" = '[]' ]
}

@test "fingerprint_issue_json hands the issue JSON, trusted logins and plan approval to ORCHESTRATOR_CMD (#252)" {
    make_orchestrator_cmd_stub
    run fingerprint_issue_json "${ISSUE_JSON}" '["owner"]' true
    [ "${status}" -eq 0 ]
    [ "${output}" = "9:from-the-tool" ]
    [ "$(tr '\n' ' ' < "${TEST_TMP}/cmd_args")" = "fingerprint issue --schema-version ${FINGERPRINT_SCHEMA_VERSION} --trusted-file $(cat "${TEST_TMP}/cmd_files") --plan-approved true " ]
    [ "$(cat "${TEST_TMP}/cmd_stdin")" = "${ISSUE_JSON}" ]
    [ "$(cat "${TEST_TMP}/cmd_trusted")" = '["owner"]' ]
    [ ! -e "$(cat "${TEST_TMP}/cmd_files")" ]

    run fingerprint_issue_json "${ISSUE_JSON}"
    [ "${status}" -eq 0 ]
    [ "$(cat "${TEST_TMP}/cmd_trusted")" = 'null' ]
    grep -qx -- 'false' "${TEST_TMP}/cmd_args"
}

@test "fingerprint_pr_json and fingerprint_issue_json fail when ORCHESTRATOR_CMD fails, prints nothing or is missing (#252)" {
    make_orchestrator_cmd_stub
    touch "${TEST_TMP}/fail"
    run fingerprint_pr_json "${PR_JSON}"
    [ "${status}" -ne 0 ]
    [ -z "${output}" ]
    run fingerprint_issue_json "${ISSUE_JSON}"
    [ "${status}" -ne 0 ]
    [ -z "${output}" ]

    make_stub silent-orchestrator 'cat > /dev/null'
    ORCHESTRATOR_CMD=silent-orchestrator
    run fingerprint_pr_json "${PR_JSON}"
    [ "${status}" -ne 0 ]

    ORCHESTRATOR_CMD=no-such-orchestrator-command
    run --separate-stderr fingerprint_issue_json "${ISSUE_JSON}"
    [ "${status}" -ne 0 ]
    [ -z "${output}" ]
}

# A stand-in for the tool's github reads: records its arguments and the cfwf MCP URL it was given,
# then prints ${TEST_TMP}/github_output (or fails, when ${TEST_TMP}/fail exists).
make_orchestrator_github_stub() {
    make_stub_multiline fake-orchestrator \
        "case \"\$1\" in discovery) exec $(printf '%q' "${STUB_BIN}/orchestrator-tool-stub") \"\$@\" ;; esac" \
        'printf "%s\n" "$@" > "${TEST_TMP}/cmd_args"' \
        'printf "%s" "${ORCHESTRATOR_CFWF_MCP_URL}" > "${TEST_TMP}/cmd_url"' \
        '[ -f "${TEST_TMP}/fail" ] && exit 1' \
        'cat "${TEST_TMP}/github_output"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

@test "oneshot has no ORCHESTRATOR_DOTNET_GITHUB switch, and ORCHESTRATOR_CFWF_MCP_URL defaults to the cfwf MCP server (#252)" {
    run env -u ORCHESTRATOR_DOTNET_GITHUB -u ORCHESTRATOR_CFWF_MCP_URL -u ORCHESTRATOR_CMD bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s|%s" "${ORCHESTRATOR_DOTNET_GITHUB-unset}" "${ORCHESTRATOR_CFWF_MCP_URL}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unset|https://workflow-mcp.markridgwell.com/mcp" ]
    run grep -rn 'ORCHESTRATOR_DOTNET_GITHUB' "${REPO_ROOT}/oneshot" "${REPO_ROOT}/lib"
    [ "${status}" -eq 1 ]
}

@test "the GitHub reads ask the tool with no ORCHESTRATOR_DOTNET_GITHUB, and a leftover =0 in the environment changes nothing (#252)" {
    make_stub gh 'printf "called\n" >> "${TEST_TMP}/gh_called"; exit 1'
    unset ORCHESTRATOR_DOTNET_GITHUB
    tool_stub_answer 0 bot-user github whoami
    run fetch_current_login
    [ "${status}" -eq 0 ]
    [ "${output}" = "bot-user" ]
    ORCHESTRATOR_DOTNET_GITHUB=0
    tool_stub_answer 0 4 github branch-behind-by
    run fetch_branch_behind_by org/repo main fix/3-a
    [ "${status}" -eq 0 ]
    [ "${output}" = "4" ]
    [ "$(tool_stub_calls)" = "$(printf '%s\n' 'github whoami' 'github branch-behind-by --repo org/repo --base main --head fix/3-a')" ]
    [ ! -f "${TEST_TMP}/gh_called" ]
}

@test "the lib/github reads hand the repository and branch to ORCHESTRATOR_CMD github (#252)" {
    make_orchestrator_github_stub
    make_stub gh 'exit 1'
    ORCHESTRATOR_CFWF_MCP_URL=https://mcp.example.test/mcp

    printf '31\n12\n' > "${TEST_TMP}/github_output"
    run fetch_open_pr_numbers_on_head org/repo fix/7-typo
    [ "${status}" -eq 0 ]
    [ "${output}" = "$(printf '31\n12')" ]
    [ "$(tr '\n' ' ' < "${TEST_TMP}/cmd_args")" = "github open-prs --repo org/repo --head fix/7-typo " ]
    [ "$(cat "${TEST_TMP}/cmd_url")" = "https://mcp.example.test/mcp" ]

    printf '2\n' > "${TEST_TMP}/github_output"
    run fetch_open_pr_count_on_head org/repo fix/7-typo
    [ "${status}" -eq 0 ]
    [ "${output}" = "2" ]
    [ "$(tr '\n' ' ' < "${TEST_TMP}/cmd_args")" = "github open-pr-count --repo org/repo --head fix/7-typo " ]

    printf 'true\n' > "${TEST_TMP}/github_output"
    run fetch_branch_requires_status_checks release/1.0 org/repo
    [ "${status}" -eq 0 ]
    [ "${output}" = "true" ]
    [ "$(tr '\n' ' ' < "${TEST_TMP}/cmd_args")" = "github branch-requires-status-checks --repo org/repo --branch release/1.0 " ]

    REPO_FULL=org/other
    run fetch_branch_requires_status_checks main
    [ "$(tr '\n' ' ' < "${TEST_TMP}/cmd_args")" = "github branch-requires-status-checks --repo org/other --branch main " ]
}

@test "list_bot_created_open_prs hands the repository, logins and Blocked choice to ORCHESTRATOR_CMD github (#252)" {
    make_orchestrator_github_stub
    make_stub gh 'exit 1'
    _GH_ME=bot-user
    PR_CREATOR_LOGIN=app/prpixie

    printf '31\n5\n' > "${TEST_TMP}/github_output"
    run list_bot_created_open_prs org/repo
    [ "${status}" -eq 0 ]
    [ "${output}" = "$(printf '31\n5')" ]
    [ "$(tr '\n' ' ' < "${TEST_TMP}/cmd_args")" = "github own-open-prs --repo org/repo --me bot-user --creator app/prpixie --include-blocked false " ]

    run list_bot_created_open_prs org/repo true
    [ "$(tr '\n' ' ' < "${TEST_TMP}/cmd_args")" = "github own-open-prs --repo org/repo --me bot-user --creator app/prpixie --include-blocked true " ]

    touch "${TEST_TMP}/fail"
    run list_bot_created_open_prs org/repo
    [ "${status}" -ne 0 ]
    [ -z "${output}" ]
}

@test "fetch_branch_requires_status_checks still fails on an empty base without running ORCHESTRATOR_CMD (#252)" {
    make_orchestrator_github_stub
    run fetch_branch_requires_status_checks "" org/repo
    [ "${status}" -ne 0 ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
}

@test "the lib/github reads and their callers fail safe when ORCHESTRATOR_CMD fails or is missing (#252)" {
    make_orchestrator_github_stub
    make_stub gh 'exit 1'
    touch "${TEST_TMP}/fail"
    run fetch_open_pr_numbers_on_head org/repo fix/7-typo
    [ "${status}" -ne 0 ]
    [ -z "${output}" ]
    run fetch_branch_requires_status_checks main org/repo
    [ "${status}" -ne 0 ]
    [ -z "${output}" ]

    REPO_FULL=org/repo
    find_stale_issue_branch() { printf 'chore/42-fix\n'; }
    run resolve_resumable_issue_branch 42
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]

    run --separate-stderr dirty_branch_owned_by_queued_item '[{"repository":"org/repo","itemType":"PullRequest","id":7}]' org/repo fix/7-typo Issue 42
    [ "${status}" -eq 2 ]
    [ -z "${output}" ]

    ORCHESTRATOR_CMD=no-such-orchestrator-command
    run -127 --separate-stderr fetch_open_pr_count_on_head org/repo fix/7-typo
    [ "${status}" -ne 0 ]
    [ -z "${output}" ]
}

@test "resolve_resumable_issue_branch and dirty_branch_owned_by_queued_item use the tool's reads (#252)" {
    make_orchestrator_github_stub
    make_stub gh 'exit 1'
    REPO_FULL=org/repo
    find_stale_issue_branch() { printf 'chore/42-fix\n'; }
    printf '0\n' > "${TEST_TMP}/github_output"
    run resolve_resumable_issue_branch 42
    [ "${status}" -eq 0 ]
    [ "${output}" = "chore/42-fix" ]

    printf '9\n7\n' > "${TEST_TMP}/github_output"
    run dirty_branch_owned_by_queued_item '[{"repository":"org/repo","itemType":"PullRequest","id":7}]' org/repo fix/7-typo Issue 42
    [ "${status}" -eq 0 ]
    [ "${output}" = "PullRequest #7" ]
}

# A stand-in for the tool that answers each github read differently: records its arguments (one
# line per call, joined with spaces) and prints ${TEST_TMP}/github_<read>, or fails when that file
# is missing. A predicate or checks call goes to the tool stub (test/tool_stub.bash) instead.
make_orchestrator_github_reads_stub() {
    make_stub_multiline fake-orchestrator \
        "case \"\$1\" in predicate | checks | discovery) exec $(printf '%q' "${STUB_BIN}/orchestrator-tool-stub") \"\$@\" ;; esac" \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        '[ -f "${TEST_TMP}/github_$2" ] || exit 1' \
        'cat "${TEST_TMP}/github_$2"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

@test "the stand-off reads hand their arguments to ORCHESTRATOR_CMD github (#252)" {
    make_orchestrator_github_reads_stub
    make_stub gh 'exit 1'
    printf 'bot-user\n' > "${TEST_TMP}/github_whoami"
    printf '[]\n' > "${TEST_TMP}/github_open-prs-closing-issues"
    printf '{"commits":[]}\n' > "${TEST_TMP}/github_pr-commit-authors"
    printf '0\n' > "${TEST_TMP}/github_branch-behind-by"

    run fetch_current_login
    [ "${status}" -eq 0 ]
    [ "${output}" = "bot-user" ]
    run fetch_open_prs_with_closing_issues org/repo
    [ "${status}" -eq 0 ]
    [ "${output}" = "[]" ]
    run fetch_pr_commit_authors_json org/repo 7
    [ "${status}" -eq 0 ]
    [ "${output}" = '{"commits":[]}' ]
    run fetch_branch_behind_by org/repo "release/1.0" "fix/3 a#b"
    [ "${status}" -eq 0 ]
    [ "${output}" = "0" ]
    [ "$(cat "${TEST_TMP}/cmd_calls")" = "$(printf '%s\n' \
        'github whoami' \
        'github open-prs-closing-issues --repo org/repo' \
        'github pr-commit-authors --repo org/repo --pr 7' \
        'github branch-behind-by --repo org/repo --base release/1.0 --head fix/3 a#b')" ]
}

@test "fetch_pr_commit_authors_json retries the tool as fetch_pr_fields_json retries gh (#252)" {
    make_orchestrator_github_reads_stub
    make_stub gh 'exit 1'
    GH_ITEM_FETCH_RETRY_ATTEMPTS=3
    GH_ITEM_FETCH_RETRY_DELAY_SECS=0
    run fetch_pr_commit_authors_json org/repo 7
    [ "${status}" -ne 0 ]
    [ -z "${output}" ]
    [ "$(wc -l < "${TEST_TMP}/cmd_calls")" -eq 3 ]
}

@test "the takeover stand-off, the pivot, the identity and the behind check use the tool's reads (#252)" {
    tool_stub_answer_once 3 "" predicate commits-have-author-identity
    tool_stub_answer_once 0 "" predicate commits-have-author-identity
    tool_stub_answer_once 0 "" predicate commits-have-author-identity
    tool_stub_answer_once 0 "" predicate commits-have-author-identity
    make_orchestrator_github_reads_stub
    make_stub gh 'exit 1'
    REPO_FULL=org/repo
    PR_CREATOR_LOGIN=app/prpixie
    GIT_USER_EMAIL=bot@example.test
    get_trusted_logins() { printf '["owner"]'; }
    _GH_ME=""
    printf 'bot-user\n' > "${TEST_TMP}/github_whoami"
    resolve_gh_me
    [ "${_GH_ME}" = "bot-user" ]

    printf '%s\n' '[{"number":31,"author":{"login":"app/prpixie"},"closingIssuesReferences":[{"number":12}],"headRefName":"feat/12-thing"},{"number":5,"author":{"login":"owner"},"closingIssuesReferences":[],"headRefName":"fix/9-other"}]' \
        > "${TEST_TMP}/github_open-prs-closing-issues"
    printf '%s\n' '{"commits":[{"authors":[{"login":"owner","email":"owner@example.test"}]}]}' > "${TEST_TMP}/github_pr-commit-authors"
    run find_human_taken_over_pr_for_issue 12
    [ "${status}" -eq 0 ]
    [ "${output}" = "31" ]

    printf '%s\n' '{"commits":[{"authors":[{"login":"","email":"Bot@Example.test"}]}]}' > "${TEST_TMP}/github_pr-commit-authors"
    run find_human_taken_over_pr_for_issue 12
    [ "${status}" -eq 1 ]
    run pr_has_bot_authored_commit org/repo 31
    [ "${status}" -eq 0 ]

    printf '31\n' > "${TEST_TMP}/github_own-open-prs"
    run find_open_nonblocked_pr_for_repo org/repo
    [ "${status}" -eq 0 ]
    [ "${output}" = "31" ]

    # The branches and the fork answer come from the pull request's field read
    _PR_FIELDS=(OPEN false UNKNOWN feat/12-thing T abc false '[]' false false)
    _PR_FIELDS_MERGE=(true false main)
    printf '3\n' > "${TEST_TMP}/github_branch-behind-by"
    run pr_branch_behind_base org/repo
    [ "${status}" -eq 0 ]
    printf '0\n' > "${TEST_TMP}/github_branch-behind-by"
    run pr_branch_behind_base org/repo
    [ "${status}" -eq 1 ]
    _PR_FIELDS[6]=true
    run pr_branch_behind_base org/repo
    [ "${status}" -eq 1 ]
}

@test "the takeover stand-off, the pivot, the identity and the behind check fail safe when ORCHESTRATOR_CMD fails (#252)" {
    make_orchestrator_github_reads_stub
    make_stub gh 'exit 1'
    GH_USER_RETRY_ATTEMPTS=2
    GH_USER_RETRY_DELAY_SECS=0
    GH_ITEM_FETCH_RETRY_ATTEMPTS=2
    GH_ITEM_FETCH_RETRY_DELAY_SECS=0
    REPO_FULL=org/repo
    PR_CREATOR_LOGIN=app/prpixie
    get_trusted_logins() { printf '["owner"]'; }
    _GH_ME=""
    run resolve_gh_me
    [ "${status}" -eq 1 ]

    _GH_ME=bot-user
    run find_human_taken_over_pr_for_issue 12
    [ "${status}" -eq 2 ]
    [ -z "${output}" ]

    printf '%s\n' '[{"number":31,"author":{"login":"app/prpixie"},"closingIssuesReferences":[{"number":12}],"headRefName":"feat/12-thing"}]' \
        > "${TEST_TMP}/github_open-prs-closing-issues"
    run find_human_taken_over_pr_for_issue 12
    [ "${status}" -eq 2 ]
    run pr_has_bot_authored_commit org/repo 31
    [ "${status}" -eq 2 ]

    _PR_FIELDS=(OPEN false UNKNOWN feat/12-thing T abc false '[]' false false)
    _PR_FIELDS_MERGE=(true false main)
    run pr_branch_behind_base org/repo
    [ "${status}" -eq 2 ]
}

@test "the comment and closing issue reads hand their arguments to ORCHESTRATOR_CMD github (#252)" {
    make_orchestrator_github_reads_stub
    make_stub gh 'exit 1'
    REPO_FULL=org/repo
    printf '[]\n' > "${TEST_TMP}/github_pr-review-comments"
    printf '[{"user":null,"body":"b","created_at":"c","updated_at":"t"}]\n' > "${TEST_TMP}/github_pr-issue-comments"
    printf '3\n5\n' > "${TEST_TMP}/github_pr-closing-issues"
    printf 'Bug\nEnhancement\n' > "${TEST_TMP}/github_closing-issue-labels"

    run fetch_pr_review_comments 7
    [ "${status}" -eq 0 ]
    [ "${output}" = "[]" ]
    run fetch_pr_issue_comments 8
    [ "${status}" -eq 0 ]
    [ "${output}" = '[{"user":null,"body":"b","created_at":"c","updated_at":"t"}]' ]
    run fetch_pr_closing_issue_numbers org/other 9
    [ "${status}" -eq 0 ]
    [ "${output}" = "$(printf '3\n5')" ]
    run fetch_closing_issue_labels org/other 10
    [ "${status}" -eq 0 ]
    [ "${output}" = "$(printf 'Bug\nEnhancement')" ]
    [ "$(cat "${TEST_TMP}/cmd_calls")" = "$(printf '%s\n' \
        'github pr-review-comments --repo org/repo --pr 7' \
        'github pr-issue-comments --repo org/repo --pr 8' \
        'github pr-closing-issues --repo org/other --pr 9' \
        'github closing-issue-labels --repo org/other --pr 10')" ]
}

@test "the comment reads retry the tool (#252)" {
    make_orchestrator_github_reads_stub
    make_stub gh 'exit 1'
    REPO_FULL=org/repo
    GH_ITEM_FETCH_RETRY_ATTEMPTS=3
    GH_ITEM_FETCH_RETRY_DELAY_SECS=0
    run fetch_pr_review_comments 7
    [ "${status}" -ne 0 ]
    [ -z "${output}" ]
    run fetch_pr_issue_comments 7
    [ "${status}" -ne 0 ]
    [ "$(wc -l < "${TEST_TMP}/cmd_calls")" -eq 6 ]
}

@test "the label and board-status sync use the tool's closing issue reads (#252)" {
    make_orchestrator_github_reads_stub
    set_repo_context "org/repo"
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"pr edit"*) exit 0 ;; *) exit 1 ;; esac'
    printf 'AI-Work\nBug\n' > "${TEST_TMP}/github_closing-issue-labels"
    sync_pr_labels_from_linked_issues 42 '{"labels":[{"name":"AI-Work"}]}'
    [ "$(cat "${call_log}")" = "pr edit 42 --repo org/repo --add-label Bug" ]

    _WF_PROJECT_ID="PVT_test"
    board_substatus_for_item() {
        case "$1" in
            383) printf 'AI Review' ;;
            *) printf 'Development' ;;
        esac
    }
    local status_log="${TEST_TMP}/status_calls"
    update_workflow_status() { printf '%s %s %s\n' "$1" "$2" "$3" >> "${status_log}"; }
    printf '383\n' > "${TEST_TMP}/github_pr-closing-issues"
    sync_pr_workflow_status_from_linked_issues 412 "false"
    [ "$(cat "${status_log}")" = "PullRequest 412 AI Review" ]
    grep -q -- "github pr-closing-issues --repo org/repo --pr 412" "${TEST_TMP}/cmd_calls"
}

@test "the label and board-status sync change nothing when the tool's closing issue reads fail (#252)" {
    make_orchestrator_github_reads_stub
    set_repo_context "org/repo"
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; exit 0'
    run sync_pr_labels_from_linked_issues 42 '{"labels":[]}'
    [ "${status}" -eq 0 ]
    [ ! -f "${call_log}" ]

    _WF_PROJECT_ID="PVT_test"
    board_substatus_for_item() { printf 'Development'; }
    local status_log="${TEST_TMP}/status_calls"
    update_workflow_status() { printf '%s %s %s\n' "$1" "$2" "$3" >> "${status_log}"; }
    run sync_pr_workflow_status_from_linked_issues 412 "false"
    [ "${status}" -eq 0 ]
    [ ! -f "${status_log}" ]
}

# A stand-in for the tool's discovery commands: records its arguments, prints
# ${TEST_TMP}/discovery_output when there is one, and exits with ${TEST_TMP}/discovery_rc (0 when it
# is missing).
make_orchestrator_discovery_stub() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$@" > "${TEST_TMP}/cmd_args"' \
        'printf "%s" "${ORCHESTRATOR_CFWF_MCP_URL}" > "${TEST_TMP}/cmd_url"' \
        '[ -f "${TEST_TMP}/discovery_output" ] && cat "${TEST_TMP}/discovery_output"' \
        'exit "$(cat "${TEST_TMP}/discovery_rc" 2> /dev/null || echo 0)"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

# A stand-in for `discovery work-queue`: records its arguments and stdin, prints ${TEST_TMP}/work_queue_output
# (NUL-separated fields) and exits with ${TEST_TMP}/discovery_rc.
make_orchestrator_work_queue_stub() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$@" > "${TEST_TMP}/cmd_args"' \
        'cat > "${TEST_TMP}/cmd_stdin"' \
        '[ -f "${TEST_TMP}/work_queue_output" ] && cat "${TEST_TMP}/work_queue_output"' \
        'exit "$(cat "${TEST_TMP}/discovery_rc" 2> /dev/null || echo 0)"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

# work_queue_answer <fields>: the work-queue stand-in prints <fields>, each | there a NUL.
work_queue_answer() {
    printf '%s' "$1" | tr '|' '\0' > "${TEST_TMP}/work_queue_output"
}

@test "read_work_queue hands the feed URL, login, owner, ORCHESTRATOR_SKIP_REPOS and retry settings to ORCHESTRATOR_CMD discovery work-queue (#252)" {
    make_orchestrator_work_queue_stub
    _GH_ME='a b'
    ORCHESTRATOR_SKIP_REPOS='o/r, bad'
    PRIORITIES_FETCH_RETRY_ATTEMPTS=4
    PRIORITIES_FETCH_RETRY_DELAY_SECS=0
    work_queue_answer $'ok|2|[{"id":1},{"id":2}]|2|bad||1|Issue|o/r|High|2|null|two\nlines|null|ok|bad-type|'
    read_work_queue o
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|work-queue|--url|${PRIORITIES_URL}|--user|a b|--owner|o|--skip-repos|o/r, bad|--attempts|4|--delay-secs|0|" ]
    [ ! -s "${TEST_TMP}/cmd_stdin" ]
    [ "${_WORK_LIST_COUNT}" = 2 ]
    [ "${_WORK_LIST_JSON}" = '[{"id":1},{"id":2}]' ]
    [ "${#_ITEM_GATES_IGNORED[@]}" -eq 2 ]
    [ "${_ITEM_GATES_IGNORED[0]}" = bad ]
    [ -z "${_ITEM_GATES_IGNORED[1]}" ]
    [ "${#_WORK_ITEM_FIELDS[@]}" -eq 8 ]
    [ "${_WORK_ITEM_FIELDS[0]}" = 1 ]
    [ "${_WORK_ITEM_FIELDS[4]}" = 2 ]
    [ "${_WORK_ITEM_FIELDS[6]}" = $'two\nlines' ]
    [ "${_WORK_ITEM_FIELDS[7]}" = null ]
    [ "${_ITEM_GATES[*]}" = "ok bad-type" ]
    [ "${_ITEM_GATES_WARNED}" = 0 ]

    unset _GH_ME
    GH_USER_RETRY_ATTEMPTS=1
    GH_USER_RETRY_DELAY_SECS=0
    ORCHESTRATOR_SKIP_REPOS=''
    # The login read goes to the tool too; this stand-in only answers work-queue, so the login is made to fail
    fetch_current_login() { return 1; }
    work_queue_answer 'ok|0||0|'
    read_work_queue "" 2> /dev/null
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|work-queue|--url|${PRIORITIES_URL}|--skip-repos||--attempts|4|--delay-secs|0|" ]
    [ "${_WORK_LIST_COUNT}" = 0 ]
    [ -z "${_WORK_LIST_JSON}" ]
    [ "${#_WORK_ITEM_FIELDS[@]}" -eq 0 ]
    [ "${#_ITEM_GATES[@]}" -eq 0 ]
    [ "${#_ITEM_GATES_IGNORED[@]}" -eq 0 ]
}

@test "read_work_queue returns 1 for an unreachable feed and 2 for an unparseable one, each with the fetch's warning (#252)" {
    make_orchestrator_work_queue_stub
    _GH_ME=testuser
    PRIORITIES_FETCH_RETRY_ATTEMPTS=2

    work_queue_answer 'unreachable|https://feed.example/p?user=testuser|'
    run --separate-stderr read_work_queue ""
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [[ "${stderr}" == *"Failed to fetch priorities from https://feed.example/p?user=testuser after 2 attempt(s)"* ]]

    work_queue_answer 'unparseable|https://feed.example/p?user=testuser|'
    run --separate-stderr read_work_queue ""
    [ "${status}" -eq 2 ]
    [ -z "${output}" ]
    [[ "${stderr}" == *"Failed to parse priorities JSON from https://feed.example/p?user=testuser"* ]]
}

@test "read_work_queue returns 3, every global empty, when ORCHESTRATOR_CMD discovery work-queue fails or answers badly (#252)" {
    make_orchestrator_work_queue_stub
    _GH_ME=testuser
    local answer rc=0
    local good='ok|1|[{"id":1}]|0|1|Issue|o/r|High|ok|'

    for rc in 3 1 2; do
        printf '%s' "${rc}" > "${TEST_TMP}/discovery_rc"
        work_queue_answer "${good}"
        run --separate-stderr read_work_queue ""
        [ "${status}" -eq 3 ]
        [[ "${stderr}" == *"discovery work-queue failed (exit ${rc}) - cannot read the work list"* ]]
    done

    printf '0' > "${TEST_TMP}/discovery_rc"
    for answer in '' 'unreachable|' 'unreachable|a|b|' 'unparseable|' 'maybe|a|' 'ok|' 'ok|x|[]|0|' 'ok|0|[]|' \
        'ok|0|[]|1|bad|' 'ok|0|[]|0|ok|' 'ok|1|[{"id":1}]|0|1|Issue|o/r|High|' \
        'ok|1|[{"id":1}]|0|1|Issue|o/r|High|maybe|' 'ok|1|[{"id":1}]|0|1|Issue|o/r|High|ok|ok|' \
        'ok|1|[{"id":1}]|x|1|Issue|o/r|High|ok|' 'OK|1|[{"id":1}]|0|1|Issue|o/r|High|ok|' \
        'ok|-1|[]|0|' 'ok|1|[{"id":1}]|-0|1|Issue|o/r|High|ok|'; do
        work_queue_answer "${answer}"
        run --separate-stderr read_work_queue ""
        [ "${status}" -eq 3 ]
        [[ "${stderr}" == *"discovery work-queue printed an answer the shell cannot read - cannot read the work list"* ]]
    done

    work_queue_answer "${good}"
    read_work_queue ""
    [ "${_ITEM_GATES[*]}" = ok ]
    rc=0
    work_queue_answer 'ok|1|[{"id":1}]|0|1|Issue|o/r|High|maybe|'
    read_work_queue "" 2> /dev/null || rc=$?
    [ "${rc}" -eq 3 ]
    [ -z "${_WORK_LIST_JSON}" ]
    [ -z "${_WORK_LIST_COUNT}" ]
    [ "${#_WORK_ITEM_FIELDS[@]}" -eq 0 ]
    [ "${#_ITEM_GATES[@]}" -eq 0 ]
    [ "${#_ITEM_GATES_IGNORED[@]}" -eq 0 ]

    ORCHESTRATOR_CMD=no-such-orchestrator-command
    run --separate-stderr read_work_queue ""
    [ "${status}" -eq 3 ]
    [ -z "${output}" ]
}

@test "_work_queue_parse reads an answer as read_work_queue does, silently, emptying every global first (#252)" {
    local answer
    _WORK_LIST_JSON=stale _WORK_LIST_COUNT=stale _WORK_ITEM_FIELDS=(stale) _ITEM_GATES=(stale)
    _ITEM_GATES_IGNORED=(stale) _ITEM_GATES_WARNED=1
    run --separate-stderr _work_queue_parse ok 1 '[{"id":1}]' 1 bad 1 Issue o/r High skip-setting
    [ "${status}" -eq 0 ]
    [ -z "${output}${stderr}" ]
    _work_queue_parse ok 1 '[{"id":1}]' 1 bad 1 Issue o/r High skip-setting
    [ "${_WORK_LIST_JSON}" = '[{"id":1}]' ]
    [ "${_WORK_LIST_COUNT}" = 1 ]
    [ "${_WORK_ITEM_FIELDS[*]}" = "1 Issue o/r High" ]
    [ "${_ITEM_GATES[*]}" = skip-setting ]
    [ "${_ITEM_GATES_IGNORED[*]}" = bad ]
    [ "${_ITEM_GATES_WARNED}" = 0 ]

    run --separate-stderr _work_queue_parse unreachable https://feed.example/p
    [ "${status}" -eq 1 ]
    [ -z "${output}${stderr}" ]
    run --separate-stderr _work_queue_parse unparseable https://feed.example/p
    [ "${status}" -eq 2 ]
    [ -z "${output}${stderr}" ]

    for answer in '' 'unreachable' 'unreachable|a|b' 'ok|0|[]' 'ok|0|[]|1|bad' 'ok|1|[{"id":1}]|0|1|Issue|o/r|High|approved' \
        'ok|1|[{"id":1}]|0|1|Issue|o/r|High|ok|ok' 'ok|1|[{"id":1}]|0|1|Issue|o/r|High'; do
        local -a fields=()
        [ -z "${answer}" ] || IFS='|' read -r -a fields <<< "${answer}"
        _WORK_LIST_JSON=stale _WORK_LIST_COUNT=stale _WORK_ITEM_FIELDS=(stale) _ITEM_GATES=(stale)
        _ITEM_GATES_IGNORED=(stale) _ITEM_GATES_WARNED=1
        run --separate-stderr _work_queue_parse "${fields[@]+"${fields[@]}"}"
        [ "${status}" -eq 3 ]
        [ -z "${output}${stderr}" ]
        _work_queue_parse "${fields[@]+"${fields[@]}"}" || true
        [ -z "${_WORK_LIST_JSON}${_WORK_LIST_COUNT}" ]
        [ "${#_WORK_ITEM_FIELDS[@]}" -eq 0 ]
        [ "${#_ITEM_GATES[@]}" -eq 0 ]
        [ "${#_ITEM_GATES_IGNORED[@]}" -eq 0 ]
        [ "${_ITEM_GATES_WARNED}" = 0 ]
    done
}

@test "item_gate takes the tool's gate and warns about ignored ORCHESTRATOR_SKIP_REPOS entries once, at the first item that reaches the setting (#252)" {
    _ITEM_GATES=(bad-id skip-setting ok)
    _ITEM_GATES_IGNORED=(bad '')
    _ITEM_GATES_WARNED=0
    run --separate-stderr item_gate 0
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]

    item_gate 0 2> "${TEST_TMP}/warned"
    # shellcheck disable=SC2153  # _ITEM_GATE is set by item_gate (lib/github), not a misspelling of _ITEM_GATES
    [ "${_ITEM_GATE}" = bad-id ]
    [ ! -s "${TEST_TMP}/warned" ]
    item_gate 1 2> "${TEST_TMP}/warned"
    [ "${_ITEM_GATE}" = skip-setting ]
    grep -q "ORCHESTRATOR_SKIP_REPOS entry 'bad' is not owner/name" "${TEST_TMP}/warned"
    grep -q "ORCHESTRATOR_SKIP_REPOS entry '' is not owner/name" "${TEST_TMP}/warned"
    item_gate 2 2> "${TEST_TMP}/warned"
    [ "${_ITEM_GATE}" = ok ]
    [ ! -s "${TEST_TMP}/warned" ]
}

@test "item_gate leaves _ITEM_GATE empty, which the loop skips, when the tool gave no gate for the item (#252)" {
    _ITEM_GATES=(ok)
    _ITEM_GATE=stale
    item_gate 0
    [ "${_ITEM_GATE}" = ok ]
    item_gate 1
    [ -z "${_ITEM_GATE}" ]
    _ITEM_GATES=()
    _ITEM_GATE=stale
    item_gate 0
    [ -z "${_ITEM_GATE}" ]
}

# A stand-in for `discovery standoff-candidates`: records its arguments and stdin, prints
# ${TEST_TMP}/standoff_output and exits with ${TEST_TMP}/discovery_rc.
make_orchestrator_standoff_stub() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$@" > "${TEST_TMP}/cmd_args"' \
        'cat > "${TEST_TMP}/cmd_stdin"' \
        '[ -f "${TEST_TMP}/standoff_output" ] && cat "${TEST_TMP}/standoff_output"' \
        'exit "$(cat "${TEST_TMP}/discovery_rc" 2> /dev/null || echo 0)"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

_STANDOFF_PRS='[{"number":5,"author":{"login":"me"},"closingIssuesReferences":[{"number":12}],"headRefName":"x"},{"number":6,"author":{"login":"friend"},"closingIssuesReferences":[],"headRefName":"fix/12-a"}]'

@test "standoff_candidates hands the open PRs, Issue and logins to ORCHESTRATOR_CMD discovery standoff-candidates (#252)" {
    make_orchestrator_standoff_stub
    _GH_ME=me
    PR_CREATOR_LOGIN=maker
    printf '6\n' > "${TEST_TMP}/standoff_output"
    run standoff_candidates "${_STANDOFF_PRS}" 12 '["friend"]'
    [ "${status}" -eq 0 ]
    [ "${output}" = 6 ]
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = 'discovery|standoff-candidates|--issue|12|--trusted|["friend"]|--me|me|--creator|maker|' ]
    [ "$(cat "${TEST_TMP}/cmd_stdin")" = "${_STANDOFF_PRS}" ]

    : > "${TEST_TMP}/standoff_output"
    run --separate-stderr standoff_candidates "${_STANDOFF_PRS}" 12 '["friend"]'
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ -z "${stderr}" ]
}

@test "standoff_candidates fails when ORCHESTRATOR_CMD discovery standoff-candidates fails or answers badly (#252)" {
    make_orchestrator_standoff_stub
    _GH_ME=me
    PR_CREATOR_LOGIN=maker
    local answer rc

    for rc in 3 1; do
        printf '%s' "${rc}" > "${TEST_TMP}/discovery_rc"
        run --separate-stderr standoff_candidates "${_STANDOFF_PRS}" 12 '["friend"]'
        [ "${status}" -eq 1 ]
        [ -z "${output}" ]
        [[ "${stderr}" == *"discovery standoff-candidates failed (exit ${rc}) - cannot tell which pull requests may own Issue #12"* ]]
    done

    printf '0' > "${TEST_TMP}/discovery_rc"
    for answer in 'x\n' '5\n\n6\n' '5 6\n' '-5\n' '5\nnull\n' '1.50\n'; do
        printf '%b' "${answer}" > "${TEST_TMP}/standoff_output"
        run --separate-stderr standoff_candidates "${_STANDOFF_PRS}" 12 '["friend"]'
        [ "${status}" -eq 1 ]
        [ -z "${output}" ]
        [[ "${stderr}" == *"discovery standoff-candidates printed an answer the shell cannot read"* ]]
    done
}

# A stand-in for `discovery queued-items`: records its arguments and stdin, prints
# ${TEST_TMP}/queued_output and exits with ${TEST_TMP}/discovery_rc.
make_orchestrator_queued_stub() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$@" > "${TEST_TMP}/cmd_args"' \
        'cat > "${TEST_TMP}/cmd_stdin"' \
        '[ -f "${TEST_TMP}/queued_output" ] && cat "${TEST_TMP}/queued_output"' \
        'exit "$(cat "${TEST_TMP}/discovery_rc" 2> /dev/null || echo 0)"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

_QUEUED_ITEMS='[{"repository":"o/r","itemType":"Issue","id":3},{"repository":"o/x","itemType":"Issue","id":4},{"repository":"o/r","itemType":"PullRequest","id":5,"isOnHold":true}]'

@test "queued_items_in_repo hands the queue and repository to ORCHESTRATOR_CMD discovery queued-items (#252)" {
    make_orchestrator_queued_stub
    printf 'PullRequest\t5\ttrue\n' > "${TEST_TMP}/queued_output"
    run queued_items_in_repo "${_QUEUED_ITEMS}" o/r
    [ "${status}" -eq 0 ]
    [ "${output}" = $'PullRequest\t5\ttrue' ]
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = 'discovery|queued-items|--repo|o/r|' ]
    [ "$(cat "${TEST_TMP}/cmd_stdin")" = "${_QUEUED_ITEMS}" ]

    : > "${TEST_TMP}/queued_output"
    run --separate-stderr queued_items_in_repo "${_QUEUED_ITEMS}" o/r
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ -z "${stderr}" ]
}

@test "queued_items_in_repo fails when ORCHESTRATOR_CMD discovery queued-items fails or answers badly (#252)" {
    make_orchestrator_queued_stub
    local answer rc

    for rc in 3 1; do
        printf '%s' "${rc}" > "${TEST_TMP}/discovery_rc"
        run --separate-stderr queued_items_in_repo "${_QUEUED_ITEMS}" o/r
        [ "${status}" -eq 1 ]
        [ -z "${output}" ]
        [[ "${stderr}" == *"discovery queued-items failed (exit ${rc}) - cannot read the queue for o/r"* ]]
    done

    printf '0' > "${TEST_TMP}/discovery_rc"
    for answer in 'x\n' 'Issue\t3\n' 'Issue\t3\tfalse\n\nIssue\t4\tfalse\n' 'Issue\t3\tfalse\textra\n'; do
        printf '%b' "${answer}" > "${TEST_TMP}/queued_output"
        run --separate-stderr queued_items_in_repo "${_QUEUED_ITEMS}" o/r
        [ "${status}" -eq 1 ]
        [ -z "${output}" ]
        [[ "${stderr}" == *"discovery queued-items printed an answer the shell cannot read"* ]]
    done

    # jq's own answer for an isOnHold that is not a boolean is read as it is
    printf 'PullRequest\t5\tyes\n' > "${TEST_TMP}/queued_output"
    run queued_items_in_repo "${_QUEUED_ITEMS}" o/r
    [ "${status}" -eq 0 ]
    [ "${output}" = $'PullRequest\t5\tyes' ]
}

@test "dirty_branch_owned_by_queued_item reads the queue through ORCHESTRATOR_CMD discovery queued-items (#252)" {
    make_orchestrator_queued_stub
    fetch_open_pr_numbers_on_head() { printf '5\n'; }
    printf 'PullRequest\t5\tfalse\n' > "${TEST_TMP}/queued_output"
    run dirty_branch_owned_by_queued_item "${_QUEUED_ITEMS}" o/r fix/5-a Issue 42
    [ "${status}" -eq 0 ]
    [ "${output}" = "PullRequest #5" ]
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = 'discovery|queued-items|--repo|o/r|' ]

    printf 'PullRequest\t5\ttrue\n' > "${TEST_TMP}/queued_output"
    run dirty_branch_owned_by_queued_item "${_QUEUED_ITEMS}" o/r fix/5-a Issue 42
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
}

# Answers `discovery <read>` (the remaining words up to --) with the NUL-ended fields after --, exit 0.
_answer_fields() {
    local -a words=()
    while [ "$1" != -- ]; do
        words+=("$1")
        shift
    done
    shift
    local body="printf '%s\\0'" field
    for field in "$@"; do
        body+=" $(printf '%q' "${field}")"
    done
    tool_stub_answer_run "${body}" discovery "${words[@]}"
}

_PR_FIELDS_JSON='{"state":"OPEN","isDraft":true,"mergeStateStatus":"BEHIND","headRefName":"feat/12-a","title":"A title","headRefOid":"abc123","isCrossRepository":true,"comments":[{"body":"hi","n":1.50}]}'
_ISSUE_FIELDS_JSON='{"state":"OPEN","title":"feat: x","assignees":[{"login":"human"}]}'

@test "read_pr_fields hands the pull request to ORCHESTRATOR_CMD discovery pr-fields while _GH_ME is unresolved, and moves each answer to its array (#252)" {
    _GH_ME=""
    _answer_fields pr-fields -- CLOSED false DIRTY $'two\nlines' "Other title" def456 false '[{"body":"x"}]' true false \
        true false true release/2.x true false true false true $'bug\nAI-Work'
    read_pr_fields "${_PR_FIELDS_JSON}"
    [ "$(tool_stub_calls)" = "discovery pr-fields" ]
    [ "$(tool_stub_stdin 1)" = "${_PR_FIELDS_JSON}" ]
    [ "${#_PR_FIELDS[@]}" -eq 10 ]
    [ -z "${_PR_FIELDS_ME}" ]
    # pr_field answers from the tool's fields
    [ "$(pr_field state)" = CLOSED ]
    [ "$(pr_field draft)" = false ]
    [ "$(pr_field merge-state)" = DIRTY ]
    [ "$(pr_field head-branch)" = $'two\nlines' ]
    [ "$(pr_field title)" = "Other title" ]
    [ "$(pr_field head-sha)" = def456 ]
    [ "$(pr_field cross-repository)" = false ]
    [ "$(pr_field comments)" = '[{"body":"x"}]' ]
    [ "$(pr_field dependency-branch)" = true ]
    [ "$(pr_field dependency-label)" = false ]
    [ "${_PR_FIELDS_BLOCKED}" = true ]
    [ "${_PR_FIELDS_MERGE[*]}" = "false true release/2.x" ]
    [ "${_PR_FIELDS_ROUTING[*]}" = "true false true false" ]
    [ "${_PR_FIELDS_LABELS[0]}" = true ]
    [ "${_PR_FIELDS_LABELS[1]}" = $'bug\nAI-Work' ]
    run pr_field labels
    [ "${status}" -eq 2 ]
}

@test "read_pr_fields asks discovery pr-fields-for about a resolved _GH_ME, and pr_json_assigned_to_another takes that answer for that login (#252)" {
    _GH_ME=bot
    _answer_fields pr-fields-for -- OPEN false CLEAN head T sha false '[]' false false \
        false true false main false false false false true "" true
    read_pr_fields '{}'
    [ "$(tool_stub_calls)" = "discovery pr-fields-for --me bot" ]
    [ "${#_PR_FIELDS[@]}" -eq 11 ]
    [ "${_PR_FIELDS_ME}" = bot ]
    [ "${_PR_FIELDS[10]}" = true ]
    [ "${_PR_FIELDS_BLOCKED}" = false ]
    [ "${_PR_FIELDS_LABELS[*]}" = "true " ]

    pr_json_assigned_to_another '{}' bot ""
    _PR_FIELDS[10]=false
    run pr_json_assigned_to_another '{}' bot ""
    [ "${status}" -eq 1 ]
    # No second read for the login the read asked about
    [ "$(tool_stub_call_count discovery)" -eq 1 ]
}

@test "pr_json_assigned_to_another asks the tool again about a login the read did not ask about, and returns 2 when it cannot read the assignees (#252)" {
    _PR_FIELDS=(OPEN false CLEAN head T sha false '[]' false false)
    _PR_FIELDS_ME=""
    local -a fields=(OPEN false CLEAN head T sha false '[]' false false false true false main false false false false true "")

    _answer_fields pr-fields-for -- "${fields[@]}" true
    run pr_json_assigned_to_another '{"assignees":[{"login":"human"}]}' bot ""
    [ "${status}" -eq 0 ]
    [ "$(tool_stub_calls)" = "discovery pr-fields-for --me bot" ]
    [ "$(tool_stub_stdin 1)" = '{"assignees":[{"login":"human"}]}' ]

    _answer_fields pr-fields-for -- "${fields[@]}" false
    run pr_json_assigned_to_another '{}' bot ""
    [ "${status}" -eq 1 ]

    # A failed read, too few fields or an answer that is neither true nor false is never "not assigned"
    tool_stub_answer 3 "" discovery pr-fields-for
    run --separate-stderr pr_json_assigned_to_another '{}' bot ""
    [ "${status}" -eq 2 ]
    [[ "${stderr}" == *"cannot read the assignees"* ]]
    _answer_fields pr-fields-for -- OPEN false
    run pr_json_assigned_to_another '{}' bot ""
    [ "${status}" -eq 2 ]
    _answer_fields pr-fields-for -- "${fields[@]}" ""
    run pr_json_assigned_to_another '{}' bot ""
    [ "${status}" -eq 2 ]
    run pr_json_assigned_to_another '{}' "" ""
    [ "${status}" -eq 2 ]
}

@test "read_pr_fields fails, every array empty, when ORCHESTRATOR_CMD discovery pr-fields fails, miscounts or gives no Blocked answer (#252)" {
    local -a fields=(OPEN false CLEAN head T sha false '[]' false false true true false main false false false false true "")
    _GH_ME=""

    tool_stub_answer 3 "" discovery pr-fields
    run --separate-stderr read_pr_fields '{}'
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"discovery pr-fields failed (exit 3): cannot read the pull request's fields"* ]]
    tool_stub_answer 1 "" discovery pr-fields
    run --separate-stderr read_pr_fields '{}'
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"failed (exit 1)"* ]]
    _answer_fields pr-fields -- "${fields[@]:0:19}"
    run --separate-stderr read_pr_fields '{}'
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"printed 19 field(s), not 20"* ]]
    _answer_fields pr-fields -- "${fields[@]}" true
    run --separate-stderr read_pr_fields '{}'
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"printed 21 field(s), not 20"* ]]
    fields[10]=""
    _answer_fields pr-fields -- "${fields[@]}"
    run --separate-stderr read_pr_fields '{}'
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"cannot tell whether the pull request carries Blocked"* ]]

    _PR_FIELDS=(stale)
    _PR_FIELDS_BLOCKED=true
    _PR_FIELDS_MERGE=(stale stale stale)
    read_pr_fields '{}' 2> /dev/null || true
    [ "${#_PR_FIELDS[@]}" -eq 0 ]
    [ -z "${_PR_FIELDS_BLOCKED}" ]
    [ "${#_PR_FIELDS_MERGE[@]}" -eq 0 ]
    [ "${#_PR_FIELDS_ROUTING[@]}" -eq 0 ]
    [ "${#_PR_FIELDS_LABELS[@]}" -eq 0 ]
    run pr_field state
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]

    # pr-fields-for must print the assignee answer too
    _GH_ME=bot
    fields[10]=false
    _answer_fields pr-fields-for -- "${fields[@]}"
    run --separate-stderr read_pr_fields '{}'
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"discovery pr-fields-for printed 20 field(s), not 21"* ]]
}

@test "read_issue_fields hands the Issue to ORCHESTRATOR_CMD discovery issue-fields, asking no assignee answer (#252)" {
    _GH_ME=bot
    _answer_fields issue-fields -- CLOSED "Other title" "" false
    read_issue_fields "${_ISSUE_FIELDS_JSON}"
    [ "$(tool_stub_calls)" = "discovery issue-fields" ]
    [ "$(tool_stub_stdin 1)" = "${_ISSUE_FIELDS_JSON}" ]
    [ "$(issue_field state)" = CLOSED ]
    [ "$(issue_field title)" = "Other title" ]
    [ "${_ISSUE_FIELDS_BLOCKED}" = false ]
    run issue_field labels
    [ "${status}" -eq 2 ]

    _GH_ME=""
    _answer_fields issue-fields -- OPEN "feat: x" "" true
    read_issue_fields "${_ISSUE_FIELDS_JSON}"
    [ "$(tool_stub_calls | tail -n 1)" = "discovery issue-fields" ]
    [ "$(issue_field state)" = OPEN ]
    [ "${_ISSUE_FIELDS_BLOCKED}" = true ]
    [ "$(tool_stub_call_count discovery)" -eq 2 ]
}

@test "read_issue_fields fails, the array empty, when ORCHESTRATOR_CMD discovery issue-fields fails, miscounts or gives no Blocked answer (#252)" {
    _GH_ME=""
    tool_stub_answer 3 "" discovery issue-fields
    run --separate-stderr read_issue_fields "${_ISSUE_FIELDS_JSON}"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"discovery issue-fields failed (exit 3): cannot read the Issue's fields"* ]]
    _answer_fields issue-fields -- OPEN T ""
    run --separate-stderr read_issue_fields "${_ISSUE_FIELDS_JSON}"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"printed 3 field(s), not 4"* ]]
    _answer_fields issue-fields -- OPEN T "" ""
    run --separate-stderr read_issue_fields "${_ISSUE_FIELDS_JSON}"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"cannot tell whether the Issue carries Blocked"* ]]

    _ISSUE_FIELDS=(stale stale stale)
    _ISSUE_FIELDS_BLOCKED=true
    read_issue_fields "${_ISSUE_FIELDS_JSON}" 2> /dev/null || true
    [ "${#_ISSUE_FIELDS[@]}" -eq 0 ]
    [ -z "${_ISSUE_FIELDS_BLOCKED}" ]
    run issue_field state
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
}

@test "the pull request read's consumers take their answers from the field read, whatever the JSON says (#252)" {
    local sha=0123456789abcdef0123456789abcdef01234567
    local decoy='{"headRefOid":"fromjson","isCrossRepository":true,"baseRefName":"other","headRefName":"decoy","autoMergeRequest":{},"reviewDecision":"APPROVED","mergeStateStatus":"CLEAN","statusCheckRollup":[]}'
    _PR_FIELDS=(OPEN false UNKNOWN feat/12-thing T "${sha}" false '[]' true false)
    _PR_FIELDS_MERGE=(true false release/2.x)
    _PR_FIELDS_ROUTING=(false false true false)

    pr_json_auto_merge_unset
    run pr_json_review_gated
    [ "${status}" -eq 1 ]
    pr_json_dirty_or_behind
    _PR_FIELDS_ROUTING[2]=false
    run pr_json_dirty_or_behind
    [ "${status}" -eq 1 ]

    fetch_branch_behind_by() { printf '%s\n' "$*" >> "${TEST_TMP}/compare_log"; printf '3'; }
    pr_branch_behind_base org/repo
    [ "$(cat "${TEST_TMP}/compare_log")" = "org/repo release/2.x feat/12-thing" ]
    pr_unknown_merge_state_recheck_due() { return 0; }
    clear_pr_unknown_merge_state() { :; }
    : > "${TEST_TMP}/compare_log"
    pr_merge_state_stuck_behind 42 org/repo UNKNOWN
    [ "$(cat "${TEST_TMP}/compare_log")" = "org/repo release/2.x feat/12-thing" ]
    # A fork pull request is never compared, nor an empty base branch
    _PR_FIELDS[6]=true
    : > "${TEST_TMP}/compare_log"
    run pr_branch_behind_base org/repo
    [ "${status}" -eq 1 ]
    _PR_FIELDS[6]=false
    _PR_FIELDS_MERGE=(true false "")
    run pr_branch_behind_base org/repo
    [ "${status}" -eq 1 ]
    [ ! -s "${TEST_TMP}/compare_log" ]
    _PR_FIELDS_MERGE=(true false release/2.x)

    head_commit_has_running_check_runs() {
        printf '%s' "$2" > "${TEST_TMP}/asked_head"
        return 1
    }
    annotate_pr_json_head_check_runs "${decoy}" 5 org/repo > /dev/null
    [ "$(cat "${TEST_TMP}/asked_head")" = "${sha}" ]
    pr_ci_gate 42 "${decoy}"
    [[ "$(tool_stub_calls)" == *"discovery pr-ci-gate --state-file $(pr_head_oid_file_path 42) --head-sha ${sha} --now "* ]]

    pr_json_has_only_passed_checks() { return 1; }
    fetch_pr_required_check_names() { printf '[]'; }
    annotate_pr_json_required_checks() { printf '%s' "$1"; }
    fetch_branch_requires_status_checks() {
        printf '%s' "$1" > "${TEST_TMP}/asked_base"
        printf 'true'
    }
    local pr_json="${decoy}" pr_required_checks pr_base_requires_checks pr_required_checks_lookup_failed
    set_pr_required_checks 5
    [ "$(cat "${TEST_TMP}/asked_base")" = release/2.x ]
    [ "${pr_base_requires_checks}" = true ]
    [ "${pr_required_checks_lookup_failed}" = false ]

    gh() { printf '%s\n' "$*" >> "${TEST_TMP}/gh_log"; }
    _wf_gh_read() { printf 'true'; }
    arm_missing_auto_merge 42 org/repo
    [ "$(head -n 1 "${TEST_TMP}/gh_log")" = "pr merge 42 --repo org/repo --auto --merge --match-head-commit ${sha}" ]

    pr_json_has_failed_required_check() { return 1; }
    pr_json_has_failed_check_of_unknown_requiredness() { return 1; }
    pr_should_use_dependency_prompt "${decoy}" false
    _PR_FIELDS_ROUTING=(true false false false)
    run pr_should_use_dependency_prompt "${decoy}" false
    [ "${status}" -eq 1 ]
    _PR_FIELDS_ROUTING=(false false false true)
    run pr_should_use_dependency_prompt "${decoy}" false
    [ "${status}" -eq 1 ]
}

@test "the pull request read's consumers fail closed when no read filled the fields (#252)" {
    local pr='{"headRefOid":"0123456789abcdef0123456789abcdef01234567","baseRefName":"main","headRefName":"depends/x","autoMergeRequest":null,"reviewDecision":"APPROVED","mergeStateStatus":"DIRTY","statusCheckRollup":[]}'
    _PR_FIELDS=()
    _PR_FIELDS_MERGE=()
    _PR_FIELDS_ROUTING=()

    run pr_json_auto_merge_unset
    [ "${status}" -eq 2 ]
    run pr_json_review_gated
    [ "${status}" -eq 2 ]
    run pr_json_dirty_or_behind
    [ "${status}" -eq 2 ]

    fetch_branch_behind_by() { printf '%s\n' "$*" >> "${TEST_TMP}/compare_log"; printf '3'; }
    run pr_branch_behind_base org/repo
    [ "${status}" -eq 2 ]
    [ ! -f "${TEST_TMP}/compare_log" ]

    head_commit_has_running_check_runs() { : > "${TEST_TMP}/asked_head"; return 0; }
    run annotate_pr_json_head_check_runs "${pr}" 5 org/repo
    [ "${output}" = "${pr}" ]
    [ ! -f "${TEST_TMP}/asked_head" ]
    pr_ci_gate 42 "${pr}"
    [[ "$(tool_stub_calls)" == *"discovery pr-ci-gate --state-file "* ]]
    [[ "$(tool_stub_calls)" != *"--head-sha"* ]]

    pr_json_has_only_passed_checks() { return 1; }
    fetch_pr_required_check_names() { printf '[]'; }
    annotate_pr_json_required_checks() { printf '%s' "$1"; }
    fetch_branch_requires_status_checks() { : > "${TEST_TMP}/asked_base"; printf 'false'; }
    local pr_json="${pr}" pr_required_checks pr_base_requires_checks pr_required_checks_lookup_failed
    set_pr_required_checks 5 2> /dev/null
    [ "${pr_required_checks_lookup_failed}" = true ]
    [ ! -f "${TEST_TMP}/asked_base" ]

    gh() { : > "${TEST_TMP}/gh_called"; }
    run arm_missing_auto_merge 42 org/repo
    [ "${status}" -eq 1 ]
    [ ! -f "${TEST_TMP}/gh_called" ]
    pr_json_is_terminal() { return 0; }
    repo_allows_auto_merge() { return 0; }
    run pr_should_arm_missing_auto_merge "${pr}" org/repo
    [ "${status}" -eq 1 ]
    board_substatus_for_item() { printf 'Human Review'; }
    run pr_review_pipeline_finished_without_auto_merge 42
    [ "${status}" -eq 1 ]

    pr_json_has_failed_required_check() { return 1; }
    pr_json_has_failed_check_of_unknown_requiredness() { return 1; }
    run pr_should_use_dependency_prompt "${pr}" false
    [ "${status}" -eq 1 ]
    run pr_json_is_owner_adopted_dependency_pr "${pr}" '["alice"]' bot
    [ "${status}" -eq 1 ]
}

@test "get_trusted_logins hands the repository, owner, whitelist, PR bot and retry settings to ORCHESTRATOR_CMD discovery (#252)" {
    make_orchestrator_discovery_stub
    make_stub gh 'exit 1'
    ORCHESTRATOR_CFWF_MCP_URL=https://mcp.example.test/mcp
    set_repo_context org/repo
    WHITELISTED_USERS=" friend, other"
    PR_CREATOR_LOGIN=prpixie
    GH_COLLABORATORS_RETRY_ATTEMPTS=5
    GH_COLLABORATORS_RETRY_DELAY_SECS=0
    printf '[\n  "org"\n]\n' > "${TEST_TMP}/discovery_output"
    run get_trusted_logins
    [ "${status}" -eq 0 ]
    [ "${output}" = $'[\n  "org"\n]' ]
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|trusted-logins|--repo|org/repo|--owner|org|--whitelist| friend, other|--creator|prpixie|--attempts|5|--delay-secs|0|" ]
    [ "$(cat "${TEST_TMP}/cmd_url")" = "https://mcp.example.test/mcp" ]

    # The list is cached for the repository context, as the shell version caches it
    get_trusted_logins > /dev/null
    rm "${TEST_TMP}/cmd_args"
    run get_trusted_logins
    [ "${output}" = $'[\n  "org"\n]' ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
}

@test "get_trusted_logins hands TRUSTED_APPS to ORCHESTRATOR_CMD discovery as --apps only when it is set (#2181)" {
    make_orchestrator_discovery_stub
    make_stub gh 'exit 1'
    set_repo_context org/repo
    WHITELISTED_USERS=""
    TRUSTED_APPS=" review-app[bot], other-app"
    PR_CREATOR_LOGIN=prpixie
    GH_COLLABORATORS_RETRY_ATTEMPTS=3
    GH_COLLABORATORS_RETRY_DELAY_SECS=0
    printf '[\n  "org"\n]\n' > "${TEST_TMP}/discovery_output"
    run get_trusted_logins
    [ "${status}" -eq 0 ]
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|trusted-logins|--repo|org/repo|--owner|org|--whitelist||--creator|prpixie|--apps| review-app[bot], other-app|--attempts|3|--delay-secs|0|" ]
}

@test "get_trusted_logins fails closed and caches nothing when ORCHESTRATOR_CMD discovery fails, prints nothing or is missing (#252)" {
    make_orchestrator_discovery_stub
    set_repo_context org/repo

    printf '1' > "${TEST_TMP}/discovery_rc"
    get_trusted_logins > /dev/null 2>&1 || true
    [ -z "${_TRUSTED_LOGINS_JSON}" ]
    run --separate-stderr get_trusted_logins
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]

    printf '0' > "${TEST_TMP}/discovery_rc"
    run --separate-stderr get_trusted_logins
    [ "${status}" -eq 1 ]

    ORCHESTRATOR_CMD=no-such-orchestrator-command
    run -1 --separate-stderr get_trusted_logins
    [ -z "${output}" ]
}

@test "github_incident_open hands the status URL and lib/globals' lists to ORCHESTRATOR_CMD discovery (#252)" {
    make_orchestrator_discovery_stub
    GITHUB_STATUS_URL=https://status.example.test/summary.json
    GITHUB_HEALTH_COMPONENTS=("Git Operations" "Issues")
    GITHUB_HEALTH_SERIOUS_IMPACTS=(major)
    GITHUB_HEALTH_OUTAGE_STATUSES=(major_outage)
    printf 'Git is down\t2026-11-04T10:00:00Z\n' > "${TEST_TMP}/discovery_output"
    run github_incident_open
    [ "${status}" -eq 0 ]
    [ "${output}" = $'Git is down\t2026-11-04T10:00:00Z' ]
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|github-incident|--url|https://status.example.test/summary.json|--component|Git Operations|--component|Issues|--serious-impact|major|--outage-status|major_outage|" ]

    printf 'PRs slow\tt\tIssues: degraded_performance\n' > "${TEST_TMP}/discovery_output"
    printf '3' > "${TEST_TMP}/discovery_rc"
    run github_incident_open
    [ "${status}" -eq 3 ]
    [ "${output}" = $'PRs slow\tt\tIssues: degraded_performance' ]
}

@test "github_health_gate hands the status URL and lib/globals' lists to ORCHESTRATOR_CMD discovery github-gate (#252)" {
    make_orchestrator_discovery_stub
    GITHUB_STATUS_URL=https://status.example.test/summary.json
    GITHUB_HEALTH_COMPONENTS=("Git Operations" "Issues")
    GITHUB_HEALTH_SERIOUS_IMPACTS=(major)
    GITHUB_HEALTH_OUTAGE_STATUSES=(major_outage)
    : > "${TEST_TMP}/discovery_output"
    run github_health_gate
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|github-gate|--url|https://status.example.test/summary.json|--component|Git Operations|--component|Issues|--serious-impact|major|--outage-status|major_outage|" ]
}

@test "github_health_gate logs the tool's message and skips the tick on skip, carries on on warn (#252)" {
    make_orchestrator_discovery_stub

    printf 'skip GitHub incident open (Git is down, since t) - skipping work this tick\n' > "${TEST_TMP}/discovery_output"
    run --separate-stderr github_health_gate
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [ "${stderr}" = '! GitHub incident open (Git is down, since t) - skipping work this tick' ]

    printf 'warn Could not read GitHub status from u - carrying on as if GitHub is healthy\n' > "${TEST_TMP}/discovery_output"
    run --separate-stderr github_health_gate
    [ "${status}" -eq 0 ]
    [ "${stderr}" = '! Could not read GitHub status from u - carrying on as if GitHub is healthy' ]
}

@test "github_health_gate stops the run when the tool gives no answer or one it does not apply (#252)" {
    make_orchestrator_discovery_stub
    local rc answer

    for rc in 1 2 3 4 130; do
        printf 'skip x\n' > "${TEST_TMP}/discovery_output"
        printf '%s' "${rc}" > "${TEST_TMP}/discovery_rc"
        run github_health_gate
        if [ "${status}" -ne 1 ] || [[ "${output}" != *"discovery github-gate gave no answer"* ]]; then
            printf 'tool exit %s gave rc %s, output %s\n' "${rc}" "${status}" "${output}" >&2
            return 1
        fi
    done

    printf '0' > "${TEST_TMP}/discovery_rc"
    for answer in 'skip' 'warn' 'continue' 'Skip x' ' skip x' $'skip x\nwarn y' $'warn y\n\nskip x' 'GitHub incident open'; do
        printf '%s\n' "${answer}" > "${TEST_TMP}/discovery_output"
        run github_health_gate
        if [ "${status}" -ne 1 ] || [[ "${output}" != *"discovery github-gate printed a line oneshot does not apply"* ]]; then
            printf 'answer %q gave rc %s, output %s\n' "${answer}" "${status}" "${output}" >&2
            return 1
        fi
    done

    ORCHESTRATOR_CMD=no-such-orchestrator-command
    run github_health_gate
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"discovery github-gate gave no answer"* ]]
}

@test "github_incident_open maps ORCHESTRATOR_CMD discovery's answers to its own and fails open when the tool fails (#252)" {
    make_orchestrator_discovery_stub

    printf '4' > "${TEST_TMP}/discovery_rc"
    run github_incident_open
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]

    local rc
    for rc in 1 2 5 130; do
        printf '%s' "${rc}" > "${TEST_TMP}/discovery_rc"
        run --separate-stderr github_incident_open
        if [ "${status}" -ne 2 ] || [ -n "${output}" ]; then
            printf 'tool exit %s gave rc %s, output %s\n' "${rc}" "${status}" "${output}" >&2
            return 1
        fi
    done

    # A serious or minor answer without its line is not trusted either
    printf '0' > "${TEST_TMP}/discovery_rc"
    run github_incident_open
    [ "${status}" -eq 2 ]

    ORCHESTRATOR_CMD=no-such-orchestrator-command
    run -2 --separate-stderr github_incident_open
    [ -z "${output}" ]
}

# --- issue_standoff_verdict (slice 104 of ~110) -----------------------------------------------
# Which open Issues main stands off is the tool's decision (discovery issue-standoff), tested in C# against the old
# shell's answers (test/fixtures/discovery-parity.json, issueStandOff); these test the bash around the call.

@test "issue_standoff_verdict hands the Issue and the login to ORCHESTRATOR_CMD discovery issue-standoff (#252)" {
    _GH_ME=bot
    tool_stub_answer 0 $'none\n' discovery issue-standoff
    issue_standoff_verdict '{"number":12}'
    [ "${_ISSUE_STANDOFF}" = none ]
    [ "$(tool_stub_calls)" = "discovery issue-standoff --me bot" ]
    [ "$(tool_stub_stdin 1)" = '{"number":12}' ]
}

@test "issue_standoff_verdict takes each answer the tool gives (#252)" {
    _GH_ME=bot
    local answer
    for answer in assigned none; do
        tool_stub_answer 0 "${answer}"$'\n' discovery issue-standoff
        issue_standoff_verdict '{}'
        [ "${_ISSUE_STANDOFF}" = "${answer}" ]
    done
}

@test "issue_standoff_verdict answers assignees-unknown, with a warning, when the tool fails or answers anything else (#252)" {
    _GH_ME=bot
    local answer
    tool_stub_answer 3 "" discovery issue-standoff
    issue_standoff_verdict '{}' > "${TEST_TMP}/out" 2>&1
    [ "${_ISSUE_STANDOFF}" = assignees-unknown ]
    grep -q "discovery issue-standoff failed (exit 3) - cannot tell whether someone else holds the Issue" "${TEST_TMP}/out"
    tool_stub_answer 1 $'none\n' discovery issue-standoff
    issue_standoff_verdict '{}' > "${TEST_TMP}/out" 2>&1
    [ "${_ISSUE_STANDOFF}" = assignees-unknown ]
    grep -q "discovery issue-standoff failed (exit 1)" "${TEST_TMP}/out"
    for answer in "" none $'none\n\n' $'None\n' $'none \n' $'none\r\n' $'assigned\nnone\n' $'me-unknown\n' \
        $'assignees-unknown\n' $'true\n'; do
        tool_stub_answer 0 "${answer}" discovery issue-standoff
        issue_standoff_verdict '{}' > "${TEST_TMP}/out" 2>&1
        [ "${_ISSUE_STANDOFF}" = assignees-unknown ]
        grep -q "discovery issue-standoff printed an answer the shell cannot read - cannot tell whether someone else holds the Issue" "${TEST_TMP}/out"
    done
}

@test "issue_standoff_verdict answers me-unknown without asking the tool when the login cannot be resolved (#252)" {
    _GH_ME=""
    resolve_gh_me() { return 1; }
    issue_standoff_verdict '{}'
    [ "${_ISSUE_STANDOFF}" = me-unknown ]
    [ "$(tool_stub_call_count discovery issue-standoff)" -eq 0 ]
}

@test "the tool stub's issue-standoff keeps the jq -e test the Issue stand-off ran (slice 104 of ~110)" {
    _GH_ME=bot
    issue_standoff_verdict '{"assignees":[{"login":"alice"}]}'
    [ "${_ISSUE_STANDOFF}" = assigned ]
    issue_standoff_verdict '{"assignees":[{"login":"alice"},{"login":"bot"}]}'
    [ "${_ISSUE_STANDOFF}" = none ]
    issue_standoff_verdict '{"assignees":[]}'
    [ "${_ISSUE_STANDOFF}" = none ]
    issue_standoff_verdict 'null'
    [ "${_ISSUE_STANDOFF}" = none ]
    issue_standoff_verdict 'not json' 2> /dev/null
    [ "${_ISSUE_STANDOFF}" = assignees-unknown ]
}

# --- pr_standoff_verdict (slice 102 of ~110) --------------------------------------------------
# Which pull requests main stands off is the tool's decision (discovery pr-standoff), tested in C# against the old
# shell's answers (test/fixtures/discovery-parity.json, prStandOff); these test the bash around the call.

@test "pr_standoff_verdict hands the pull request, login, email, PR create bot and trusted users to ORCHESTRATOR_CMD discovery pr-standoff (#252)" {
    _GH_ME=bot
    GIT_USER_EMAIL=bot@example.test
    PR_CREATOR_LOGIN=maker
    TRUSTED_APPS=helper-app
    tool_stub_answer 0 $'none\n' discovery pr-standoff
    pr_standoff_verdict '{"number":5}' '["alice","Helper-App"]'
    [ "${_PR_STANDOFF}" = none ]
    [ "$(tool_stub_calls | tail -n 1)" = 'discovery pr-standoff --me bot --email bot@example.test --creator maker --trusted-users ["alice"]' ]
    [ "$(tool_stub_stdin "$(tool_stub_calls | wc -l)")" = '{"number":5}' ]
}

@test "pr_standoff_verdict leaves out --trusted-users when the trusted users cannot be read, and the PR create bot is prpixie when unset (#252)" {
    _GH_ME=bot
    GIT_USER_EMAIL=""
    PR_CREATOR_LOGIN=""
    tool_stub_answer 0 $'assigned\n' discovery pr-standoff
    pr_standoff_verdict '{}' ''
    [ "${_PR_STANDOFF}" = assigned ]
    [ "$(tool_stub_calls | tail -n 1)" = "discovery pr-standoff --me bot --email  --creator prpixie" ]
    pr_standoff_verdict '{}' 'not json'
    [ "${_PR_STANDOFF}" = assigned ]
    [ "$(tool_stub_calls | tail -n 1)" = "discovery pr-standoff --me bot --email  --creator prpixie" ]
}

@test "pr_standoff_verdict takes each answer the tool gives (#252)" {
    _GH_ME=bot
    local answer
    for answer in human-driven assigned none authorship-unknown; do
        tool_stub_answer 0 "${answer}"$'\n' discovery pr-standoff
        pr_standoff_verdict '{}' '["alice"]'
        [ "${_PR_STANDOFF}" = "${answer}" ]
    done
}

@test "pr_standoff_verdict answers authorship-unknown, with a warning, when the tool fails or answers anything else (#252)" {
    _GH_ME=bot
    local answer
    tool_stub_answer 3 "" discovery pr-standoff
    pr_standoff_verdict '{}' '["alice"]' > "${TEST_TMP}/out" 2>&1
    [ "${_PR_STANDOFF}" = authorship-unknown ]
    grep -q "discovery pr-standoff failed (exit 3) - cannot tell who is developing the pull request" "${TEST_TMP}/out"
    tool_stub_answer 1 $'none\n' discovery pr-standoff
    pr_standoff_verdict '{}' '["alice"]' > "${TEST_TMP}/out" 2>&1
    [ "${_PR_STANDOFF}" = authorship-unknown ]
    grep -q "discovery pr-standoff failed (exit 1)" "${TEST_TMP}/out"
    for answer in "" none $'none\n\n' $'None\n' $'none \n' $'none\r\n' $'human-driven\nnone\n' $'assignees-unknown\n'; do
        tool_stub_answer 0 "${answer}" discovery pr-standoff
        pr_standoff_verdict '{}' '["alice"]' > "${TEST_TMP}/out" 2>&1
        [ "${_PR_STANDOFF}" = authorship-unknown ]
        grep -q "discovery pr-standoff printed an answer the shell cannot read - cannot tell who is developing the pull request" "${TEST_TMP}/out"
    done
}

@test "pr_standoff_verdict answers authorship-unknown without asking the tool when the login cannot be resolved (#252)" {
    _GH_ME=""
    resolve_gh_me() { return 1; }
    pr_standoff_verdict '{}' '["alice"]'
    [ "${_PR_STANDOFF}" = authorship-unknown ]
    [ "$(tool_stub_call_count discovery pr-standoff)" -eq 0 ]
}
