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

@test "DISCORD and PREDICATES default to on where ORCHESTRATOR_CMD is found, and the environment wins either way (#252)" {
    mkdir -p "${TEST_TMP}/toolbin"
    printf '#!/bin/sh\nexit 0\n' > "${TEST_TMP}/toolbin/credfeto-orchestrator"
    chmod +x "${TEST_TMP}/toolbin/credfeto-orchestrator"
    local read_switches='source "'"${REPO_ROOT}"'/oneshot"; printf "%s%s" "${ORCHESTRATOR_DOTNET_DISCORD}" "${ORCHESTRATOR_DOTNET_PREDICATES}"'
    run env -u ORCHESTRATOR_DOTNET_DISCORD -u ORCHESTRATOR_DOTNET_PREDICATES \
        -u ORCHESTRATOR_CMD PATH="${TEST_TMP}/toolbin:${PATH}" bash -c "${read_switches}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "11" ]
    run env -u ORCHESTRATOR_DOTNET_PREDICATES -u ORCHESTRATOR_CMD \
        ORCHESTRATOR_DOTNET_DISCORD=0 PATH="${TEST_TMP}/toolbin:${PATH}" bash -c "${read_switches}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "01" ]
    run env -u ORCHESTRATOR_DOTNET_DISCORD -u ORCHESTRATOR_CMD \
        ORCHESTRATOR_DOTNET_PREDICATES=1 bash -c "${read_switches}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "01" ]
}

@test "GITHUB, PROMPTS, DISCOVERY and CHECKS default to on where ORCHESTRATOR_CMD is found, and the environment wins either way (#252)" {
    mkdir -p "${TEST_TMP}/toolbin"
    printf '#!/bin/sh\nexit 0\n' > "${TEST_TMP}/toolbin/credfeto-orchestrator"
    chmod +x "${TEST_TMP}/toolbin/credfeto-orchestrator"
    local read_switches='source "'"${REPO_ROOT}"'/oneshot"; printf "%s%s%s%s" "${ORCHESTRATOR_DOTNET_GITHUB}" "${ORCHESTRATOR_DOTNET_PROMPTS}" "${ORCHESTRATOR_DOTNET_DISCOVERY}" "${ORCHESTRATOR_DOTNET_CHECKS}"'
    run env -u ORCHESTRATOR_DOTNET_GITHUB -u ORCHESTRATOR_DOTNET_PROMPTS -u ORCHESTRATOR_DOTNET_DISCOVERY \
        -u ORCHESTRATOR_DOTNET_CHECKS -u ORCHESTRATOR_CMD PATH="${TEST_TMP}/toolbin:${PATH}" bash -c "${read_switches}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "1111" ]
    run env -u ORCHESTRATOR_DOTNET_GITHUB -u ORCHESTRATOR_DOTNET_PROMPTS -u ORCHESTRATOR_DOTNET_DISCOVERY \
        -u ORCHESTRATOR_CMD ORCHESTRATOR_DOTNET_CHECKS=0 PATH="${TEST_TMP}/toolbin:${PATH}" bash -c "${read_switches}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "1110" ]
    run env -u ORCHESTRATOR_DOTNET_GITHUB -u ORCHESTRATOR_DOTNET_PROMPTS -u ORCHESTRATOR_DOTNET_CHECKS \
        -u ORCHESTRATOR_CMD ORCHESTRATOR_DOTNET_DISCOVERY=1 bash -c "${read_switches}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "0010" ]
}

@test "STATE, AGENTS, GIT and PODMAN default to on where ORCHESTRATOR_CMD is found, and the environment wins either way (#252)" {
    mkdir -p "${TEST_TMP}/toolbin"
    printf '#!/bin/sh\nexit 0\n' > "${TEST_TMP}/toolbin/credfeto-orchestrator"
    chmod +x "${TEST_TMP}/toolbin/credfeto-orchestrator"
    local read_switches='source "'"${REPO_ROOT}"'/oneshot"; printf "%s%s%s%s" "${ORCHESTRATOR_DOTNET_STATE}" "${ORCHESTRATOR_DOTNET_AGENTS}" "${ORCHESTRATOR_DOTNET_GIT}" "${ORCHESTRATOR_DOTNET_PODMAN}"'
    run env -u ORCHESTRATOR_DOTNET_STATE -u ORCHESTRATOR_DOTNET_AGENTS -u ORCHESTRATOR_DOTNET_GIT \
        -u ORCHESTRATOR_DOTNET_PODMAN -u ORCHESTRATOR_CMD PATH="${TEST_TMP}/toolbin:${PATH}" bash -c "${read_switches}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "1111" ]
    run env -u ORCHESTRATOR_DOTNET_STATE -u ORCHESTRATOR_DOTNET_AGENTS -u ORCHESTRATOR_DOTNET_GIT \
        -u ORCHESTRATOR_CMD ORCHESTRATOR_DOTNET_PODMAN=0 PATH="${TEST_TMP}/toolbin:${PATH}" bash -c "${read_switches}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "1110" ]
    run env -u ORCHESTRATOR_DOTNET_STATE -u ORCHESTRATOR_DOTNET_AGENTS -u ORCHESTRATOR_DOTNET_PODMAN \
        -u ORCHESTRATOR_CMD ORCHESTRATOR_DOTNET_GIT=1 bash -c "${read_switches}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "0010" ]
}

@test "GIT_WRITES and PODMAN_WRITES default to on where ORCHESTRATOR_CMD is found, with their area dry runs off, and the environment wins either way (#252)" {
    mkdir -p "${TEST_TMP}/toolbin"
    printf '#!/bin/sh\nexit 0\n' > "${TEST_TMP}/toolbin/credfeto-orchestrator"
    chmod +x "${TEST_TMP}/toolbin/credfeto-orchestrator"
    local read_switches='source "'"${REPO_ROOT}"'/oneshot"; printf "%s%s%s%s" "${ORCHESTRATOR_DOTNET_GIT_WRITES}" "${ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN}" "${ORCHESTRATOR_DOTNET_PODMAN_WRITES}" "${ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN}"'
    run env -u ORCHESTRATOR_DOTNET_GIT_WRITES -u ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN -u ORCHESTRATOR_DOTNET_PODMAN_WRITES \
        -u ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN -u ORCHESTRATOR_CMD PATH="${TEST_TMP}/toolbin:${PATH}" bash -c "${read_switches}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "1010" ]
    run env -u ORCHESTRATOR_DOTNET_GIT_WRITES -u ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN -u ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN \
        -u ORCHESTRATOR_CMD ORCHESTRATOR_DOTNET_PODMAN_WRITES=0 PATH="${TEST_TMP}/toolbin:${PATH}" bash -c "${read_switches}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "1000" ]
    run env -u ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN -u ORCHESTRATOR_DOTNET_PODMAN_WRITES -u ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN \
        -u ORCHESTRATOR_CMD ORCHESTRATOR_DOTNET_GIT_WRITES=1 bash -c "${read_switches}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "1000" ]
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
        'printf "%s\n" "$@" > "${TEST_TMP}/cmd_args"' \
        'printf "%s" "${ORCHESTRATOR_CFWF_MCP_URL}" > "${TEST_TMP}/cmd_url"' \
        '[ -f "${TEST_TMP}/fail" ] && exit 1' \
        'cat "${TEST_TMP}/github_output"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

@test "ORCHESTRATOR_DOTNET_GITHUB is off where no tool is found, and ORCHESTRATOR_CFWF_MCP_URL defaults to the cfwf MCP server (#252)" {
    run env -u ORCHESTRATOR_DOTNET_GITHUB -u ORCHESTRATOR_CFWF_MCP_URL -u ORCHESTRATOR_CMD bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s|%s" "${ORCHESTRATOR_DOTNET_GITHUB}" "${ORCHESTRATOR_CFWF_MCP_URL}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "0|https://workflow-mcp.markridgwell.com/mcp" ]
}

@test "the lib/github reads never run ORCHESTRATOR_CMD while ORCHESTRATOR_DOTNET_GITHUB is off (#252)" {
    make_orchestrator_github_stub
    ORCHESTRATOR_DOTNET_GITHUB=0
    make_stub gh 'case "$*" in
        "pr list --repo org/repo --head fix/7-typo --state open --json number --jq .[].number") printf "12\n" ;;
        "pr list --repo org/repo --head fix/7-typo --state open --json number --jq length") printf "1\n" ;;
        *"/rules/branches/"*) printf "[]" ;;
        *"/branches/"*) printf "%s" "{\"name\":\"main\"}" ;;
        *) exit 1 ;;
    esac'
    run fetch_open_pr_numbers_on_head org/repo fix/7-typo
    [ "${status}" -eq 0 ]
    [ "${output}" = "12" ]
    run fetch_open_pr_count_on_head org/repo fix/7-typo
    [ "${status}" -eq 0 ]
    [ "${output}" = "1" ]
    run fetch_branch_requires_status_checks main org/repo
    [ "${status}" -eq 0 ]
    [ "${output}" = "false" ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
}

@test "the lib/github reads hand the repository and branch to ORCHESTRATOR_CMD github when switched on (#252)" {
    make_orchestrator_github_stub
    make_stub gh 'exit 1'
    ORCHESTRATOR_DOTNET_GITHUB=1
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

@test "list_bot_created_open_prs hands the repository, logins and Blocked choice to ORCHESTRATOR_CMD github when switched on (#252)" {
    make_orchestrator_github_stub
    make_stub gh 'exit 1'
    ORCHESTRATOR_DOTNET_GITHUB=1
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

@test "list_bot_created_open_prs never runs ORCHESTRATOR_CMD while ORCHESTRATOR_DOTNET_GITHUB is off (#252)" {
    make_orchestrator_github_stub
    ORCHESTRATOR_DOTNET_GITHUB=0
    _GH_ME=bot-user
    PR_CREATOR_LOGIN=app/prpixie
    make_stub gh 'case "$*" in
        "pr list --repo org/repo --state open --limit 200 --json number,labels,author") printf "%s" "[{\"number\":4,\"author\":{\"login\":\"bot-user\"},\"labels\":[]}]" ;;
        *) exit 1 ;;
    esac'
    run list_bot_created_open_prs org/repo
    [ "${status}" -eq 0 ]
    [ "${output}" = "4" ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
}

@test "fetch_branch_requires_status_checks still fails on an empty base without running ORCHESTRATOR_CMD (#252)" {
    make_orchestrator_github_stub
    ORCHESTRATOR_DOTNET_GITHUB=1
    run fetch_branch_requires_status_checks "" org/repo
    [ "${status}" -ne 0 ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
}

@test "the lib/github reads and their callers fail safe when ORCHESTRATOR_CMD fails or is missing (#252)" {
    make_orchestrator_github_stub
    make_stub gh 'exit 1'
    ORCHESTRATOR_DOTNET_GITHUB=1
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

@test "resolve_resumable_issue_branch and dirty_branch_owned_by_queued_item use the tool's reads when switched on (#252)" {
    make_orchestrator_github_stub
    make_stub gh 'exit 1'
    ORCHESTRATOR_DOTNET_GITHUB=1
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
# is missing. A predicate call goes to the tool stub (test/tool_stub.bash) instead.
make_orchestrator_github_reads_stub() {
    make_stub_multiline fake-orchestrator \
        "[ \"\$1\" = predicate ] && exec $(printf '%q' "${STUB_BIN}/orchestrator-tool-stub") \"\$@\"" \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        '[ -f "${TEST_TMP}/github_$2" ] || exit 1' \
        'cat "${TEST_TMP}/github_$2"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

@test "the stand-off reads use gh, never ORCHESTRATOR_CMD, while ORCHESTRATOR_DOTNET_GITHUB is off (#252)" {
    make_orchestrator_github_reads_stub
    ORCHESTRATOR_DOTNET_GITHUB=0
    make_stub gh 'case "$*" in
        "api user --jq .login") printf "bot-user\n" ;;
        "pr list --repo org/repo --state open --limit 200 --json number,author,closingIssuesReferences,headRefName") printf "%s" "[{\"number\":7,\"author\":{\"login\":\"x\",\"is_bot\":false},\"closingIssuesReferences\":[{\"id\":\"I\",\"number\":3}],\"headRefName\":\"fix/3-a\"}]" ;;
        "pr view 7 --repo org/repo --json commits") printf "%s" "{\"commits\":[{\"oid\":\"a\",\"authors\":[{\"id\":\"U\",\"login\":\"x\",\"email\":\"x@example.test\",\"name\":\"X\"}]}]}" ;;
        "api repos/org/repo/compare/main...fix%2F3-a --jq .behind_by") printf "4\n" ;;
        *) exit 1 ;;
    esac'
    run fetch_current_login
    [ "${status}" -eq 0 ]
    [ "${output}" = "bot-user" ]
    run fetch_open_prs_with_closing_issues org/repo
    [ "${status}" -eq 0 ]
    [ "${output}" = '[{"number":7,"author":{"login":"x"},"closingIssuesReferences":[{"number":3}],"headRefName":"fix/3-a"}]' ]
    run fetch_pr_commit_authors_json org/repo 7
    [ "${status}" -eq 0 ]
    [ "${output}" = '{"commits":[{"authors":[{"login":"x","email":"x@example.test"}]}]}' ]
    run fetch_branch_behind_by org/repo main fix/3-a
    [ "${status}" -eq 0 ]
    [ "${output}" = "4" ]
    [ ! -f "${TEST_TMP}/cmd_calls" ]
}

@test "the stand-off reads hand their arguments to ORCHESTRATOR_CMD github when switched on (#252)" {
    make_orchestrator_github_reads_stub
    make_stub gh 'exit 1'
    ORCHESTRATOR_DOTNET_GITHUB=1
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
    ORCHESTRATOR_DOTNET_GITHUB=1
    GH_ITEM_FETCH_RETRY_ATTEMPTS=3
    GH_ITEM_FETCH_RETRY_DELAY_SECS=0
    run fetch_pr_commit_authors_json org/repo 7
    [ "${status}" -ne 0 ]
    [ -z "${output}" ]
    [ "$(wc -l < "${TEST_TMP}/cmd_calls")" -eq 3 ]
}

@test "the takeover stand-off, the pivot, the identity and the behind check use the tool's reads when switched on (#252)" {
    tool_stub_answer_once 3 "" predicate commits-have-author-identity
    tool_stub_answer_once 0 "" predicate commits-have-author-identity
    tool_stub_answer_once 0 "" predicate commits-have-author-identity
    tool_stub_answer_once 0 "" predicate commits-have-author-identity
    make_orchestrator_github_reads_stub
    make_stub gh 'exit 1'
    ORCHESTRATOR_DOTNET_GITHUB=1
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

    printf '3\n' > "${TEST_TMP}/github_branch-behind-by"
    run pr_branch_behind_base org/repo '{"baseRefName":"main","headRefName":"feat/12-thing"}'
    [ "${status}" -eq 0 ]
    printf '0\n' > "${TEST_TMP}/github_branch-behind-by"
    run pr_branch_behind_base org/repo '{"baseRefName":"main","headRefName":"feat/12-thing"}'
    [ "${status}" -eq 1 ]
    run pr_branch_behind_base org/repo '{"baseRefName":"main","headRefName":"feat/12-thing","isCrossRepository":true}'
    [ "${status}" -eq 1 ]
}

@test "the takeover stand-off, the pivot, the identity and the behind check fail safe when ORCHESTRATOR_CMD fails (#252)" {
    make_orchestrator_github_reads_stub
    make_stub gh 'exit 1'
    ORCHESTRATOR_DOTNET_GITHUB=1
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

    run pr_branch_behind_base org/repo '{"baseRefName":"main","headRefName":"feat/12-thing"}'
    [ "${status}" -eq 2 ]
}

@test "the comment and closing issue reads use gh, never ORCHESTRATOR_CMD, while ORCHESTRATOR_DOTNET_GITHUB is off (#252)" {
    make_orchestrator_github_reads_stub
    ORCHESTRATOR_DOTNET_GITHUB=0
    REPO_FULL=org/repo
    make_stub gh 'case "$*" in
        "api repos/org/repo/pulls/7/comments --paginate --slurp") printf "%s" "[[{\"id\":5,\"user\":{\"login\":\"x\"},\"path\":\"a\",\"body\":\"b\",\"updated_at\":\"t\"}]]" ;;
        "api repos/org/repo/issues/7/comments --paginate --slurp") printf "%s" "[[{\"id\":6,\"user\":{\"login\":\"x\"},\"body\":\"b\",\"created_at\":\"c\",\"updated_at\":\"t\"}]]" ;;
        "pr view 7 --repo org/repo --json closingIssuesReferences --jq .closingIssuesReferences[].number") printf "3\n" ;;
        "pr view 7 --repo org/repo --json closingIssuesReferences --jq "*) printf "org/repo 3\n" ;;
        "issue view 3 --repo org/repo --json labels --jq .labels[].name") printf "Bug\n" ;;
        *) exit 1 ;;
    esac'
    run fetch_pr_review_comments 7
    [ "${status}" -eq 0 ]
    [ "${output}" = '[{"user":{"login":"x"},"path":"a","body":"b","updated_at":"t"}]' ]
    run fetch_pr_issue_comments 7
    [ "${status}" -eq 0 ]
    [ "${output}" = '[{"user":{"login":"x"},"body":"b","created_at":"c","updated_at":"t"}]' ]
    run fetch_pr_closing_issue_numbers org/repo 7
    [ "${status}" -eq 0 ]
    [ "${output}" = "3" ]
    run fetch_closing_issue_labels org/repo 7
    [ "${status}" -eq 0 ]
    [ "${output}" = "Bug" ]
    [ ! -f "${TEST_TMP}/cmd_calls" ]
}

@test "the comment and closing issue reads hand their arguments to ORCHESTRATOR_CMD github when switched on (#252)" {
    make_orchestrator_github_reads_stub
    make_stub gh 'exit 1'
    ORCHESTRATOR_DOTNET_GITHUB=1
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

@test "the comment reads retry the tool as they retry gh (#252)" {
    make_orchestrator_github_reads_stub
    make_stub gh 'exit 1'
    ORCHESTRATOR_DOTNET_GITHUB=1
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

@test "the label and board-status sync use the tool's closing issue reads when switched on (#252)" {
    make_orchestrator_github_reads_stub
    ORCHESTRATOR_DOTNET_GITHUB=1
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
    ORCHESTRATOR_DOTNET_GITHUB=1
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

@test "ORCHESTRATOR_DOTNET_DISCOVERY is off where no tool is found (#252)" {
    run env -u ORCHESTRATOR_DOTNET_DISCOVERY -u ORCHESTRATOR_CMD bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s" "${ORCHESTRATOR_DOTNET_DISCOVERY}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "0" ]
}

# A stand-in for `discovery work-items`: records its arguments and stdin, prints
# ${TEST_TMP}/work_items_output (NUL-separated fields) and exits with ${TEST_TMP}/discovery_rc.
make_orchestrator_work_items_stub() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$@" > "${TEST_TMP}/cmd_args"' \
        'cat > "${TEST_TMP}/cmd_stdin"' \
        '[ -f "${TEST_TMP}/work_items_output" ] && cat "${TEST_TMP}/work_items_output"' \
        'exit "$(cat "${TEST_TMP}/discovery_rc" 2> /dev/null || echo 0)"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

@test "read_work_item_fields leaves the work list to the loop's jq calls while ORCHESTRATOR_DOTNET_DISCOVERY is off (#252)" {
    make_orchestrator_work_items_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    _WORK_ITEM_FIELDS=(stale)
    run_and_keep() { read_work_item_fields '[{"id":1,"itemType":"Issue","repository":"o/r","priority":"High"}]' 1; }
    status=0
    run_and_keep || status=$?
    [ "${status}" -eq 1 ]
    [ "${#_WORK_ITEM_FIELDS[@]}" -eq 0 ]
    [ ! -f "${TEST_TMP}/cmd_args" ]

    read_work_item_fields_with_jq '[{"id":1,"itemType":"Issue","repository":"o/r","priority":"High"}]' 0
    [ "$(printf '%s|' "${_WORK_ITEM_FIELDS[@]}")" = "1|Issue|o/r|High|" ]
}

@test "read_work_item_fields hands the work list to ORCHESTRATOR_CMD discovery work-items on stdin when switched on (#252)" {
    make_orchestrator_work_items_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    local items='[{"id":1,"itemType":"Issue","repository":"o/r","priority":"High"},{"id":2}]'
    printf '1\0Issue\0o/r\0High\0002\0null\0two\nlines\0null\0' > "${TEST_TMP}/work_items_output"
    read_work_item_fields "${items}" 2
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|work-items|" ]
    [ "$(cat "${TEST_TMP}/cmd_stdin")" = "${items}" ]
    [ "${#_WORK_ITEM_FIELDS[@]}" -eq 8 ]
    [ "${_WORK_ITEM_FIELDS[4]}" = "2" ]
    [ "${_WORK_ITEM_FIELDS[6]}" = $'two\nlines' ]
    [ "${_WORK_ITEM_FIELDS[7]}" = "null" ]
}

@test "read_work_item_fields falls back to the loop's jq calls when ORCHESTRATOR_CMD discovery work-items refuses, fails or miscounts (#252)" {
    make_orchestrator_work_items_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    local items='[{"id":1,"itemType":"Issue","repository":"o/r","priority":"High"}]'

    printf '3' > "${TEST_TMP}/discovery_rc"
    run --separate-stderr read_work_item_fields "${items}" 1
    [ "${status}" -eq 1 ]
    [ -z "${stderr}" ]

    printf '1' > "${TEST_TMP}/discovery_rc"
    run --separate-stderr read_work_item_fields "${items}" 1
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"discovery work-items failed (exit 1)"* ]]

    printf '0' > "${TEST_TMP}/discovery_rc"
    printf '1\0Issue\0' > "${TEST_TMP}/work_items_output"
    run --separate-stderr read_work_item_fields "${items}" 1
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"printed 2 field(s) for 1 item(s)"* ]]

    read_work_item_fields "${items}" 1 2> /dev/null || true
    [ "${#_WORK_ITEM_FIELDS[@]}" -eq 0 ]
}

# A stand-in for `discovery work-list`: records its arguments and stdin, prints
# ${TEST_TMP}/work_list_output and exits with ${TEST_TMP}/discovery_rc.
make_orchestrator_work_list_stub() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$@" > "${TEST_TMP}/cmd_args"' \
        'cat > "${TEST_TMP}/cmd_stdin"' \
        '[ -f "${TEST_TMP}/work_list_output" ] && cat "${TEST_TMP}/work_list_output"' \
        'exit "$(cat "${TEST_TMP}/discovery_rc" 2> /dev/null || echo 0)"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

@test "read_work_list filters and counts the work list with jq while ORCHESTRATOR_DOTNET_DISCOVERY is off (#252)" {
    make_orchestrator_work_list_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    read_work_list '[{"repository":"o/r","id":1},{"repository":"x/r"}]' o
    [ ! -f "${TEST_TMP}/cmd_args" ]
    [ "${_WORK_LIST_COUNT}" = "1" ]
    [ "${_WORK_LIST_JSON}" = '[{"repository":"o/r","id":1}]' ]

    read_work_list '[{"repository":"o/r"},{"repository":"x/r"}]' ""
    [ "${_WORK_LIST_COUNT}" = "2" ]
    [ "${_WORK_LIST_JSON}" = '[{"repository":"o/r"},{"repository":"x/r"}]' ]
}

@test "read_work_list hands the work list and owner to ORCHESTRATOR_CMD discovery work-list on stdin when switched on (#252)" {
    make_orchestrator_work_list_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    local items='[{"repository":"o/r"},{"repository":"x/r"}]'
    printf '1\n[{"repository":"o/r","from":"tool"}]\n' > "${TEST_TMP}/work_list_output"
    read_work_list "${items}" o
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|work-list|--owner|o|" ]
    [ "$(cat "${TEST_TMP}/cmd_stdin")" = "${items}" ]
    [ "${_WORK_LIST_COUNT}" = "1" ]
    [ "${_WORK_LIST_JSON}" = '[{"repository":"o/r","from":"tool"}]' ]

    printf '7\n' > "${TEST_TMP}/work_list_output"
    read_work_list "${items}" ""
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|work-list|" ]
    [ "${_WORK_LIST_COUNT}" = "7" ]
    [ "${_WORK_LIST_JSON}" = "${items}" ]
}

@test "read_work_list falls back to jq when ORCHESTRATOR_CMD discovery work-list refuses, fails or answers badly (#252)" {
    make_orchestrator_work_list_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    local items='[{"repository":"o/r"},{"repository":"x/r"}]' answer

    printf '3' > "${TEST_TMP}/discovery_rc"
    run --separate-stderr read_work_list "${items}" o
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]

    printf '1' > "${TEST_TMP}/discovery_rc"
    run --separate-stderr read_work_list "${items}" o
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"discovery work-list failed (exit 1)"* ]]

    printf '0' > "${TEST_TMP}/discovery_rc"
    for answer in '1' 'one\n[]' '1\n[]\n[]' '1\n'; do
        printf '%b' "${answer}" > "${TEST_TMP}/work_list_output"
        run --separate-stderr read_work_list "${items}" o
        [ "${status}" -eq 0 ]
        [[ "${stderr}" == *"discovery work-list printed an answer the shell cannot read"* ]]
    done
    printf '2\n[]\n' > "${TEST_TMP}/work_list_output"
    run --separate-stderr read_work_list "${items}" ""
    [ "${status}" -eq 0 ]
    [[ "${stderr}" == *"discovery work-list printed an answer the shell cannot read"* ]]

    printf '3' > "${TEST_TMP}/discovery_rc"
    read_work_list "${items}" o
    [ "${_WORK_LIST_COUNT}" = "1" ]
    [ "${_WORK_LIST_JSON}" = '[{"repository":"o/r"}]' ]
}

@test "read_work_list returns 1 when the owner filter fails and 2 when the count is not a whole number (#252)" {
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    run read_work_list '[null]' o
    [ "${status}" -eq 1 ]
    run read_work_list '' ''
    [ "${status}" -eq 2 ]
}

# A stand-in for `discovery item-gates`: records its arguments and stdin, prints
# ${TEST_TMP}/item_gates_output and exits with ${TEST_TMP}/discovery_rc.
make_orchestrator_item_gates_stub() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$@" > "${TEST_TMP}/cmd_args"' \
        'cat > "${TEST_TMP}/cmd_stdin"' \
        '[ -f "${TEST_TMP}/item_gates_output" ] && cat "${TEST_TMP}/item_gates_output"' \
        'exit "$(cat "${TEST_TMP}/discovery_rc" 2> /dev/null || echo 0)"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

@test "read_item_gates leaves the item checks to the shell while ORCHESTRATOR_DOTNET_DISCOVERY is off (#252)" {
    make_orchestrator_item_gates_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    _ITEM_GATES=(stale)
    run read_item_gates '[{"id":1}]' 1
    [ "${status}" -eq 1 ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
    read_item_gates '[{"id":1}]' 1 || true
    [ "${#_ITEM_GATES[@]}" -eq 0 ]
}

@test "read_item_gates hands the work list and ORCHESTRATOR_SKIP_REPOS to ORCHESTRATOR_CMD discovery item-gates when switched on (#252)" {
    make_orchestrator_item_gates_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    ORCHESTRATOR_SKIP_REPOS='o/r, bad'
    local items='[{"id":1},{"id":2},{"id":3}]'
    printf '2\0bad\0\0ok\0skip-setting\0bad-id\0' > "${TEST_TMP}/item_gates_output"
    read_item_gates "${items}" 3
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|item-gates|--skip-repos|o/r, bad|" ]
    [ "$(cat "${TEST_TMP}/cmd_stdin")" = "${items}" ]
    [ "${_ITEM_GATES[*]}" = "ok skip-setting bad-id" ]
    [ "${#_ITEM_GATES_IGNORED[@]}" -eq 2 ]
    [ "${_ITEM_GATES_IGNORED[0]}" = bad ]
    [ -z "${_ITEM_GATES_IGNORED[1]}" ]
}

@test "read_item_gates leaves the checks to the shell when ORCHESTRATOR_CMD discovery item-gates refuses, fails or answers badly (#252)" {
    make_orchestrator_item_gates_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    local answer

    printf '3' > "${TEST_TMP}/discovery_rc"
    run --separate-stderr read_item_gates '[{"id":1}]' 1
    [ "${status}" -eq 1 ]
    [ -z "${stderr}" ]

    printf '1' > "${TEST_TMP}/discovery_rc"
    run --separate-stderr read_item_gates '[{"id":1}]' 1
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"discovery item-gates failed (exit 1)"* ]]

    printf '0' > "${TEST_TMP}/discovery_rc"
    for answer in '' 'x\0ok\0' '0\0' '0\0ok\0ok\0' '1\0ok\0' '0\0maybe\0' '2\0a\0ok\0'; do
        printf '%b' "${answer}" > "${TEST_TMP}/item_gates_output"
        run --separate-stderr read_item_gates '[{"id":1}]' 1
        [ "${status}" -eq 1 ]
        [[ "${stderr}" == *"discovery item-gates printed an answer the shell cannot read"* ]]
    done
    printf '0\0maybe\0' > "${TEST_TMP}/item_gates_output"
    read_item_gates '[{"id":1}]' 1 2> /dev/null || true
    [ "${#_ITEM_GATES[@]}" -eq 0 ]
}

@test "item_gate takes the tool's gate and warns about ignored ORCHESTRATOR_SKIP_REPOS entries once, at the first item that reaches the setting (#252)" {
    _ITEM_GATES=(bad-id skip-setting ok)
    _ITEM_GATES_IGNORED=(bad '')
    _ITEM_GATES_WARNED=0
    run --separate-stderr item_gate 0 x Issue o/r
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]

    item_gate 0 x Issue o/r 2> "${TEST_TMP}/warned"
    # shellcheck disable=SC2153  # _ITEM_GATE is set by item_gate (lib/github), not a misspelling of _ITEM_GATES
    [ "${_ITEM_GATE}" = bad-id ]
    [ ! -s "${TEST_TMP}/warned" ]
    item_gate 1 1 Issue o/r 2> "${TEST_TMP}/warned"
    [ "${_ITEM_GATE}" = skip-setting ]
    grep -q "ORCHESTRATOR_SKIP_REPOS entry 'bad' is not owner/name" "${TEST_TMP}/warned"
    grep -q "ORCHESTRATOR_SKIP_REPOS entry '' is not owner/name" "${TEST_TMP}/warned"
    item_gate 2 2 Issue o/r 2> "${TEST_TMP}/warned"
    [ "${_ITEM_GATE}" = ok ]
    [ ! -s "${TEST_TMP}/warned" ]
}

@test "item_gate checks the item in the shell when the tool gave no gates (#252)" {
    _ITEM_GATES=()
    ORCHESTRATOR_SKIP_REPOS='o/skip'
    item_gate 0 7 Issue o/r
    [ "${_ITEM_GATE}" = ok ]
    item_gate 0 7 PullRequest O/Skip
    [ "${_ITEM_GATE}" = skip-setting ]
    item_gate 0 x Issue o/r
    [ "${_ITEM_GATE}" = bad-id ]
    item_gate 0 7 Epic o/r
    [ "${_ITEM_GATE}" = bad-type ]
    item_gate 0 7 Issue o
    [ "${_ITEM_GATE}" = bad-repo ]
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

@test "standoff_candidates picks the candidates with jq while ORCHESTRATOR_DOTNET_DISCOVERY is off (#252)" {
    make_orchestrator_standoff_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    _GH_ME=me
    PR_CREATOR_LOGIN=maker
    run standoff_candidates "${_STANDOFF_PRS}" 12 '["friend"]'
    [ "${status}" -eq 0 ]
    [ "${output}" = $'5\n6' ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
}

@test "standoff_candidates hands the open PRs, Issue and logins to ORCHESTRATOR_CMD discovery standoff-candidates when switched on (#252)" {
    make_orchestrator_standoff_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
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

@test "standoff_candidates picks the candidates with jq when ORCHESTRATOR_CMD discovery standoff-candidates refuses, fails or answers badly (#252)" {
    make_orchestrator_standoff_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _GH_ME=me
    PR_CREATOR_LOGIN=maker
    local answer

    printf '3' > "${TEST_TMP}/discovery_rc"
    run --separate-stderr standoff_candidates "${_STANDOFF_PRS}" 12 '["friend"]'
    [ "${status}" -eq 0 ]
    [ "${output}" = $'5\n6' ]
    [ -z "${stderr}" ]

    printf '1' > "${TEST_TMP}/discovery_rc"
    run --separate-stderr standoff_candidates "${_STANDOFF_PRS}" 12 '["friend"]'
    [ "${status}" -eq 0 ]
    [ "${output}" = $'5\n6' ]
    [[ "${stderr}" == *"discovery standoff-candidates failed (exit 1)"* ]]

    printf '0' > "${TEST_TMP}/discovery_rc"
    for answer in 'x\n' '5\n\n6\n' '5 6\n' '-5\n' '5\nnull\n'; do
        printf '%b' "${answer}" > "${TEST_TMP}/standoff_output"
        run --separate-stderr standoff_candidates "${_STANDOFF_PRS}" 12 '["friend"]'
        [ "${status}" -eq 0 ]
        [ "${output}" = $'5\n6' ]
        [[ "${stderr}" == *"discovery standoff-candidates printed an answer the shell cannot read"* ]]
    done

    printf '3' > "${TEST_TMP}/discovery_rc"
    run standoff_candidates '[5]' 12 '[]'
    [ "${status}" -eq 1 ]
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

@test "queued_items_in_repo reads the queue with jq while ORCHESTRATOR_DOTNET_DISCOVERY is off (#252)" {
    make_orchestrator_queued_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    run queued_items_in_repo "${_QUEUED_ITEMS}" o/r
    [ "${status}" -eq 0 ]
    [ "${output}" = $'Issue\t3\tfalse\nPullRequest\t5\ttrue' ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
}

@test "queued_items_in_repo hands the queue and repository to ORCHESTRATOR_CMD discovery queued-items when switched on (#252)" {
    make_orchestrator_queued_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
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

@test "queued_items_in_repo reads the queue with jq when ORCHESTRATOR_CMD discovery queued-items refuses, fails or answers badly (#252)" {
    make_orchestrator_queued_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    local answer

    printf '3' > "${TEST_TMP}/discovery_rc"
    run --separate-stderr queued_items_in_repo "${_QUEUED_ITEMS}" o/r
    [ "${status}" -eq 0 ]
    [ "${output}" = $'Issue\t3\tfalse\nPullRequest\t5\ttrue' ]
    [ -z "${stderr}" ]

    printf '1' > "${TEST_TMP}/discovery_rc"
    run --separate-stderr queued_items_in_repo "${_QUEUED_ITEMS}" o/r
    [ "${status}" -eq 0 ]
    [ "${output}" = $'Issue\t3\tfalse\nPullRequest\t5\ttrue' ]
    [[ "${stderr}" == *"discovery queued-items failed (exit 1)"* ]]

    printf '0' > "${TEST_TMP}/discovery_rc"
    for answer in 'x\n' 'Issue\t3\n' 'Issue\t3\tmaybe\n' 'Issue\t3\tfalse\n\nIssue\t4\tfalse\n' 'Issue\t3\tfalse\textra\n'; do
        printf '%b' "${answer}" > "${TEST_TMP}/queued_output"
        run --separate-stderr queued_items_in_repo "${_QUEUED_ITEMS}" o/r
        [ "${status}" -eq 0 ]
        [ "${output}" = $'Issue\t3\tfalse\nPullRequest\t5\ttrue' ]
        [[ "${stderr}" == *"discovery queued-items printed an answer the shell cannot read"* ]]
    done
}

@test "dirty_branch_owned_by_queued_item reads the queue through ORCHESTRATOR_CMD discovery queued-items when switched on (#252)" {
    make_orchestrator_queued_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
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

# A stand-in for `discovery pr-fields`: records its arguments and stdin, prints
# ${TEST_TMP}/pr_fields_output (NUL-ended fields) and exits with ${TEST_TMP}/discovery_rc. A predicate call goes
# to the tool stub (test/tool_stub.bash) instead.
make_orchestrator_pr_fields_stub() {
    make_stub_multiline fake-orchestrator \
        "[ \"\$1\" = predicate ] && exec $(printf '%q' "${STUB_BIN}/orchestrator-tool-stub") \"\$@\"" \
        'printf "%s\n" "$@" > "${TEST_TMP}/cmd_args"' \
        'cat > "${TEST_TMP}/cmd_stdin"' \
        '[ -f "${TEST_TMP}/pr_fields_output" ] && cat "${TEST_TMP}/pr_fields_output"' \
        'exit "$(cat "${TEST_TMP}/discovery_rc" 2> /dev/null || echo 0)"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

_PR_FIELDS_JSON='{"state":"OPEN","isDraft":true,"mergeStateStatus":"BEHIND","headRefName":"feat/12-a","title":"A title","headRefOid":"abc123","isCrossRepository":true,"comments":[{"body":"hi","n":1.50}]}'

@test "read_pr_fields leaves the pull request to pr_field's jq calls while ORCHESTRATOR_DOTNET_DISCOVERY is off (#252)" {
    make_orchestrator_pr_fields_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    _PR_FIELDS=(stale)
    run_and_keep() { read_pr_fields "${_PR_FIELDS_JSON}"; }
    status=0
    run_and_keep || status=$?
    [ "${status}" -eq 1 ]
    [ "${#_PR_FIELDS[@]}" -eq 0 ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
    [ "$(pr_field state "${_PR_FIELDS_JSON}")" = OPEN ]
    [ "$(pr_field draft "${_PR_FIELDS_JSON}")" = true ]
    [ "$(pr_field merge-state "${_PR_FIELDS_JSON}")" = BEHIND ]
    [ "$(pr_field head-branch "${_PR_FIELDS_JSON}")" = feat/12-a ]
    [ "$(pr_field title "${_PR_FIELDS_JSON}")" = "A title" ]
    [ "$(pr_field head-sha "${_PR_FIELDS_JSON}")" = abc123 ]
    [ "$(pr_field cross-repository "${_PR_FIELDS_JSON}")" = true ]
    [ "$(pr_field merge-state '{}')" = UNKNOWN ]
    [ -z "$(pr_field head-branch '{}')" ]
    [ -z "$(pr_field title '{}')" ]
    [ -z "$(pr_field head-sha '{}')" ]
    [ "$(pr_field cross-repository '{}')" = false ]
    [ "$(pr_field cross-repository '{"isCrossRepository":"true"}')" = false ]
    [ "$(pr_field cross-repository 'not json')" = false ]
    [ "$(pr_field comments "${_PR_FIELDS_JSON}")" = '[{"body":"hi","n":1.50}]' ]
    [ "$(pr_field comments '{}')" = '[]' ]
    [ "$(pr_field comments '{"comments":null}')" = '[]' ]
    [ "$(pr_field dependency-branch "${_PR_FIELDS_JSON}")" = false ]
    [ "$(pr_field dependency-branch '{"headRefName":"depends/x"}')" = true ]
    [ "$(pr_field dependency-branch '{"headRefName":"depends/x","isCrossRepository":true}')" = false ]
    [ "$(pr_field dependency-branch 'not json')" = false ]
    [ "$(pr_field dependency-label "${_PR_FIELDS_JSON}")" = false ]
    [ "$(pr_field dependency-label '{"labels":[{"name":"NPM Dependencies"}]}')" = true ]
    [ "$(pr_field dependency-label '{"labels":[{"name":"dependencies"},null]}')" = false ]
}

@test "read_pr_fields hands the pull request to ORCHESTRATOR_CMD discovery pr-fields on stdin when switched on (#252)" {
    make_orchestrator_pr_fields_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    printf 'CLOSED\0false\0DIRTY\0two\nlines\0Other title\0def456\0false\0[{"body":"x"}]\0true\0true\0' \
        > "${TEST_TMP}/pr_fields_output"
    read_pr_fields "${_PR_FIELDS_JSON}"
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|pr-fields|" ]
    [ "$(cat "${TEST_TMP}/cmd_stdin")" = "${_PR_FIELDS_JSON}" ]
    [ "${#_PR_FIELDS[@]}" -eq 10 ]
    # pr_field answers from the tool's fields, not the JSON it is given
    [ "$(pr_field state "${_PR_FIELDS_JSON}")" = CLOSED ]
    [ "$(pr_field draft "${_PR_FIELDS_JSON}")" = false ]
    [ "$(pr_field merge-state "${_PR_FIELDS_JSON}")" = DIRTY ]
    [ "$(pr_field head-branch "${_PR_FIELDS_JSON}")" = $'two\nlines' ]
    [ "$(pr_field title "${_PR_FIELDS_JSON}")" = "Other title" ]
    [ "$(pr_field head-sha "${_PR_FIELDS_JSON}")" = def456 ]
    [ "$(pr_field cross-repository "${_PR_FIELDS_JSON}")" = false ]
    [ "$(pr_field comments "${_PR_FIELDS_JSON}")" = '[{"body":"x"}]' ]
    [ "$(pr_field dependency-branch "${_PR_FIELDS_JSON}")" = true ]
    [ "$(pr_field dependency-label "${_PR_FIELDS_JSON}")" = true ]
    run pr_field labels "${_PR_FIELDS_JSON}"
    [ "${status}" -eq 2 ]
}

@test "read_pr_fields takes the first eight fields from a tool that prints only those, and pr_field reads the dependency answers with jq (#252)" {
    make_orchestrator_pr_fields_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    local pr='{"headRefName":"depends/x","labels":[{"name":"Dependencies"}]}'
    printf 'CLOSED\0false\0DIRTY\0other\0Other title\0def456\0false\0[]\0' > "${TEST_TMP}/pr_fields_output"
    run --separate-stderr read_pr_fields "${pr}"
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    read_pr_fields "${pr}"
    [ "${#_PR_FIELDS[@]}" -eq 8 ]
    [ "$(pr_field comments "${pr}")" = '[]' ]
    [ "$(pr_field dependency-branch "${pr}")" = true ]
    [ "$(pr_field dependency-label "${pr}")" = true ]
}

@test "pr_is_human_driven and pr_should_use_dependency_prompt take the dependency answers from pr_field when asked to (#252)" {
    make_orchestrator_pr_fields_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _GH_ME=testuser
    # A feature branch a trusted human committed to: human-driven, and no dependency prompt, by its own JSON
    local pr='{"headRefName":"feat/1-x","labels":[],"author":{"login":"testuser"},"commits":[{"authors":[{"login":"credfeto"}]}]}'

    run pr_is_human_driven "${pr}" '["credfeto"]'
    [ "${status}" -eq 0 ]
    run pr_should_use_dependency_prompt "${pr}" false
    [ "${status}" -eq 1 ]

    # The tool says it is a dependency branch: only the callers that pass fields take its answer
    # _GH_ME is resolved, so the tool is asked pr-fields-for and prints the assignee answer as well
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0true\0false\0false\0' > "${TEST_TMP}/pr_fields_output"
    read_pr_fields "${pr}"
    run pr_is_human_driven "${pr}" '["credfeto"]' fields
    [ "${status}" -eq 1 ]
    run pr_should_use_dependency_prompt "${pr}" false fields
    [ "${status}" -eq 0 ]
    run pr_is_human_driven "${pr}" '["credfeto"]'
    [ "${status}" -eq 0 ]
    run pr_should_use_dependency_prompt "${pr}" false
    [ "${status}" -eq 1 ]

    # The tool says it carries a dependency label (a PR the bot did not create): not human-driven
    local other='{"headRefName":"feat/1-x","labels":[],"author":{"login":"someone"},"commits":[{"authors":[{"login":"credfeto"}]}]}'
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0true\0false\0' > "${TEST_TMP}/pr_fields_output"
    read_pr_fields "${other}"
    run pr_is_human_driven "${other}" '["credfeto"]' fields
    [ "${status}" -eq 1 ]
    run pr_is_human_driven "${other}" '["credfeto"]'
    [ "${status}" -eq 0 ]

    # With the switch off, fields reads the same JSON with the same jq calls
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    read_pr_fields "${pr}" || true
    run pr_is_human_driven "${pr}" '["credfeto"]' fields
    [ "${status}" -eq 0 ]
    run pr_should_use_dependency_prompt '{"headRefName":"depends/x"}' false fields
    [ "${status}" -eq 0 ]
}

@test "read_pr_fields takes the first seven fields from a tool that prints only those, and pr_field reads the comments with jq (#252)" {
    make_orchestrator_pr_fields_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    printf 'CLOSED\0false\0DIRTY\0other\0Other title\0def456\0false\0' > "${TEST_TMP}/pr_fields_output"
    run --separate-stderr read_pr_fields "${_PR_FIELDS_JSON}"
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    read_pr_fields "${_PR_FIELDS_JSON}"
    [ "${#_PR_FIELDS[@]}" -eq 7 ]
    [ "$(pr_field title "${_PR_FIELDS_JSON}")" = "Other title" ]
    [ "$(pr_field comments "${_PR_FIELDS_JSON}")" = '[{"body":"hi","n":1.50}]' ]
}

@test "read_pr_fields takes the first four fields from a tool that prints only those, and pr_field reads the rest with jq (#252)" {
    make_orchestrator_pr_fields_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    printf 'CLOSED\0false\0DIRTY\0other\0' > "${TEST_TMP}/pr_fields_output"
    run --separate-stderr read_pr_fields "${_PR_FIELDS_JSON}"
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    read_pr_fields "${_PR_FIELDS_JSON}"
    [ "${#_PR_FIELDS[@]}" -eq 4 ]
    [ "$(pr_field state "${_PR_FIELDS_JSON}")" = CLOSED ]
    [ "$(pr_field head-branch "${_PR_FIELDS_JSON}")" = other ]
    [ "$(pr_field title "${_PR_FIELDS_JSON}")" = "A title" ]
    [ "$(pr_field head-sha "${_PR_FIELDS_JSON}")" = abc123 ]
    [ "$(pr_field cross-repository "${_PR_FIELDS_JSON}")" = true ]
    [ "$(pr_field comments "${_PR_FIELDS_JSON}")" = '[{"body":"hi","n":1.50}]' ]
}

@test "read_pr_fields falls back to pr_field's jq calls when ORCHESTRATOR_CMD discovery pr-fields refuses, fails or miscounts (#252)" {
    make_orchestrator_pr_fields_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1

    printf '3' > "${TEST_TMP}/discovery_rc"
    run --separate-stderr read_pr_fields "${_PR_FIELDS_JSON}"
    [ "${status}" -eq 1 ]
    [ -z "${stderr}" ]

    printf '1' > "${TEST_TMP}/discovery_rc"
    run --separate-stderr read_pr_fields "${_PR_FIELDS_JSON}"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"discovery pr-fields failed (exit 1)"* ]]

    printf '0' > "${TEST_TMP}/discovery_rc"
    printf 'OPEN\0true\0' > "${TEST_TMP}/pr_fields_output"
    run --separate-stderr read_pr_fields "${_PR_FIELDS_JSON}"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"printed 2 field(s) for a pull request"* ]]

    read_pr_fields "${_PR_FIELDS_JSON}" 2> /dev/null || true
    [ "${#_PR_FIELDS[@]}" -eq 0 ]
    [ "$(pr_field merge-state "${_PR_FIELDS_JSON}")" = BEHIND ]
}

@test "read_pr_fields asks discovery pr-fields-for about _GH_ME, and pr_json_assigned_to_another takes that answer when asked to (#252)" {
    make_orchestrator_pr_fields_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _GH_ME=testuser
    # Nobody is assigned by its own JSON; the tool says it is assigned to someone else
    local pr='{"headRefName":"feat/1-x","assignees":[]}'
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0true\0' > "${TEST_TMP}/pr_fields_output"
    run --separate-stderr read_pr_fields "${pr}"
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    read_pr_fields "${pr}"
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|pr-fields-for|--me|testuser|" ]
    [ "$(cat "${TEST_TMP}/cmd_stdin")" = "${pr}" ]
    [ "${#_PR_FIELDS[@]}" -eq 11 ]
    [ "${_PR_FIELDS_ME}" = testuser ]
    [ "$(pr_field title "${pr}")" = T ]

    run pr_json_assigned_to_another "${pr}" testuser '["credfeto"]' fields
    [ "${status}" -eq 0 ]
    # Without fields, or for another login than the one asked about, the jq test decides it
    run pr_json_assigned_to_another "${pr}" testuser '["credfeto"]'
    [ "${status}" -eq 1 ]
    run pr_json_assigned_to_another "${pr}" someone '["credfeto"]' fields
    [ "${status}" -eq 1 ]

    # The tool says not assigned to someone else, whatever the JSON says
    local claimed='{"headRefName":"feat/1-x","assignees":[{"login":"mallory"}]}'
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0false\0' > "${TEST_TMP}/pr_fields_output"
    read_pr_fields "${claimed}"
    run pr_json_assigned_to_another "${claimed}" testuser '["credfeto"]' fields
    [ "${status}" -eq 1 ]
    run pr_json_assigned_to_another "${claimed}" testuser '["credfeto"]'
    [ "${status}" -eq 0 ]

    # The owner-adopted check takes the dependency-branch answer from the tool too: a trusted maintainer's PR on a
    # branch the tool calls a dependency branch is the orchestrator's own
    local adopted='{"headRefName":"feat/1-x","assignees":[{"login":"credfeto"}]}'
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0true\0false\0true\0' > "${TEST_TMP}/pr_fields_output"
    read_pr_fields "${adopted}"
    run pr_json_is_owner_adopted_dependency_pr "${adopted}" '["credfeto"]' testuser fields
    [ "${status}" -eq 0 ]
    run pr_json_assigned_to_another "${adopted}" testuser '["credfeto"]' fields
    [ "${status}" -eq 1 ]
    run pr_json_is_owner_adopted_dependency_pr "${adopted}" '["credfeto"]' testuser
    [ "${status}" -eq 1 ]
    run pr_json_assigned_to_another "${adopted}" testuser '["credfeto"]'
    [ "${status}" -eq 0 ]
}

@test "read_pr_fields asks discovery pr-fields while _GH_ME is unresolved or the tool does not list pr-fields-for (#252)" {
    make_orchestrator_pr_fields_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    local pr='{"headRefName":"feat/1-x","assignees":[{"login":"mallory"}]}'
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0' > "${TEST_TMP}/pr_fields_output"

    _GH_ME=""
    read_pr_fields "${pr}"
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|pr-fields|" ]
    [ "${#_PR_FIELDS[@]}" -eq 10 ]
    [ -z "${_PR_FIELDS_ME}" ]

    # A tool that lists pr-fields but predates pr-fields-for is never asked for it, so it prints no usage error
    _GH_ME=testuser
    ORCHESTRATOR_CMD_CHECKED=1
    ORCHESTRATOR_CMD_CAPABILITIES=$'\ndiscovery issue-fields\ndiscovery pr-fields\n'
    rm -f "${TEST_TMP}/cmd_args"
    run --separate-stderr read_pr_fields "${pr}"
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    read_pr_fields "${pr}"
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|pr-fields|" ]
    [ "${#_PR_FIELDS[@]}" -eq 10 ]
    [ -z "${_PR_FIELDS_ME}" ]
    # So the stand-off check reads the assignees with jq
    run pr_json_assigned_to_another "${pr}" testuser '["credfeto"]' fields
    [ "${status}" -eq 0 ]

    # A tool that lists neither is not run at all
    ORCHESTRATOR_CMD_CAPABILITIES=$'\ndiscovery issue-fields\n'
    rm -f "${TEST_TMP}/cmd_args"
    run read_pr_fields "${pr}"
    [ "${status}" -eq 1 ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
}

@test "read_pr_fields falls back to jq when ORCHESTRATOR_CMD discovery pr-fields-for refuses, fails or miscounts (#252)" {
    make_orchestrator_pr_fields_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _GH_ME=testuser
    local pr='{"headRefName":"feat/1-x","assignees":[{"login":"mallory"}]}'

    printf '3' > "${TEST_TMP}/discovery_rc"
    run --separate-stderr read_pr_fields "${pr}"
    [ "${status}" -eq 1 ]
    [ -z "${stderr}" ]

    printf '2' > "${TEST_TMP}/discovery_rc"
    run --separate-stderr read_pr_fields "${pr}"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"discovery pr-fields-for failed (exit 2)"* ]]

    # Ten fields are a miscount for pr-fields-for, which always prints the assignee answer
    printf '0' > "${TEST_TMP}/discovery_rc"
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0' > "${TEST_TMP}/pr_fields_output"
    run --separate-stderr read_pr_fields "${pr}"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"discovery pr-fields-for printed 10 field(s) for a pull request"* ]]

    read_pr_fields "${pr}" 2> /dev/null || true
    [ "${#_PR_FIELDS[@]}" -eq 0 ]
    [ -z "${_PR_FIELDS_ME}" ]
    run pr_json_assigned_to_another "${pr}" testuser '["credfeto"]' fields
    [ "${status}" -eq 0 ]
}

@test "read_pr_fields takes the Blocked answer after the ten fields, and pr_json_has_blocked_label takes it when asked to (#252)" {
    make_orchestrator_pr_fields_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    unset ORCHESTRATOR_DOTNET_CHECKS
    _GH_ME=""
    local unlabelled='{"headRefName":"feat/1-x","labels":[],"assignees":[{"login":"mallory"}]}'
    local labelled='{"headRefName":"feat/1-x","labels":[{"name":"Blocked"}],"assignees":[{"login":"mallory"}]}'

    # pr-fields: the ten fields, then the Blocked answer, which is taken out so the fields keep their positions
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0true\0true\0' > "${TEST_TMP}/pr_fields_output"
    run --separate-stderr read_pr_fields "${unlabelled}"
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    read_pr_fields "${unlabelled}"
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|pr-fields|" ]
    [ "${#_PR_FIELDS[@]}" -eq 10 ]
    [ "${_PR_FIELDS_BLOCKED}" = true ]
    [ "$(pr_field dependency-label "${unlabelled}")" = true ]
    pr_json_has_blocked_label "${unlabelled}" fields
    # Without fields the labels in the JSON decide it
    run pr_json_has_blocked_label "${unlabelled}"
    [ "${status}" -eq 1 ]

    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0false\0' > "${TEST_TMP}/pr_fields_output"
    read_pr_fields "${labelled}"
    [ "${_PR_FIELDS_BLOCKED}" = false ]
    run pr_json_has_blocked_label "${labelled}" fields
    [ "${status}" -eq 1 ]
    pr_json_has_blocked_label "${labelled}"

    # An empty answer is one the tool left to the shell, so the labels decide it
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0\0' > "${TEST_TMP}/pr_fields_output"
    read_pr_fields "${labelled}"
    [ "${#_PR_FIELDS[@]}" -eq 10 ]
    [ -z "${_PR_FIELDS_BLOCKED}" ]
    pr_json_has_blocked_label "${labelled}" fields
    run pr_json_has_blocked_label "${unlabelled}" fields
    [ "${status}" -eq 1 ]

    # pr-fields-for: the ten fields, the Blocked answer, then the assignee answer
    _GH_ME=testuser
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0true\0false\0' > "${TEST_TMP}/pr_fields_output"
    read_pr_fields "${unlabelled}"
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|pr-fields-for|--me|testuser|" ]
    [ "${#_PR_FIELDS[@]}" -eq 11 ]
    [ "${_PR_FIELDS[10]}" = false ]
    [ "${_PR_FIELDS_BLOCKED}" = true ]
    pr_json_has_blocked_label "${unlabelled}" fields
    run pr_json_assigned_to_another "${unlabelled}" testuser '["credfeto"]' fields
    [ "${status}" -eq 1 ]

    # An older pr-fields-for prints no Blocked answer: its eleventh field is the assignee answer
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0false\0' > "${TEST_TMP}/pr_fields_output"
    read_pr_fields "${labelled}"
    [ "${#_PR_FIELDS[@]}" -eq 11 ]
    [ -z "${_PR_FIELDS_BLOCKED}" ]
    pr_json_has_blocked_label "${labelled}" fields
    run pr_json_assigned_to_another "${labelled}" testuser '["credfeto"]' fields
    [ "${status}" -eq 1 ]

    # A refused or failed read, or the switch off, leaves no answer from an earlier read behind
    _PR_FIELDS_BLOCKED=true
    printf '3' > "${TEST_TMP}/discovery_rc"
    read_pr_fields "${unlabelled}" 2> /dev/null || true
    [ -z "${_PR_FIELDS_BLOCKED}" ]
    run pr_json_has_blocked_label "${unlabelled}" fields
    [ "${status}" -eq 1 ]
    _PR_FIELDS_BLOCKED=true
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    read_pr_fields "${unlabelled}" || true
    [ -z "${_PR_FIELDS_BLOCKED}" ]
}

@test "read_pr_fields takes the auto-merge, review and base branch answers after the Blocked answer (#252)" {
    make_orchestrator_pr_fields_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _GH_ME=""
    local pr='{"headRefName":"feat/1-x","assignees":[{"login":"mallory"}]}'

    # pr-fields: the ten fields, the Blocked answer, then the three answers, all taken out of _PR_FIELDS
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0false\0true\0true\0release/1.x\0' > "${TEST_TMP}/pr_fields_output"
    run --separate-stderr read_pr_fields "${pr}"
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    read_pr_fields "${pr}"
    [ "${#_PR_FIELDS[@]}" -eq 10 ]
    [ "${_PR_FIELDS_BLOCKED}" = false ]
    [ "${#_PR_FIELDS_MERGE[@]}" -eq 3 ]
    [ "${_PR_FIELDS_MERGE[0]}" = true ]
    [ "${_PR_FIELDS_MERGE[1]}" = true ]
    [ "${_PR_FIELDS_MERGE[2]}" = release/1.x ]
    [ "$(pr_field head-sha "${pr}")" = abc ]

    # An empty base branch is an answer too
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0true\0false\0false\0\0' > "${TEST_TMP}/pr_fields_output"
    read_pr_fields "${pr}"
    [ "${_PR_FIELDS_BLOCKED}" = true ]
    [ "${#_PR_FIELDS_MERGE[@]}" -eq 3 ]
    [ "${_PR_FIELDS_MERGE[0]}" = false ]
    [ -z "${_PR_FIELDS_MERGE[2]}" ]

    # pr-fields-for: the ten fields, the Blocked answer, the three answers, then the assignee answer
    _GH_ME=testuser
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0false\0true\0false\0main\0true\0' > "${TEST_TMP}/pr_fields_output"
    read_pr_fields "${pr}"
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|pr-fields-for|--me|testuser|" ]
    [ "${#_PR_FIELDS[@]}" -eq 11 ]
    [ "${_PR_FIELDS[10]}" = true ]
    [ "${_PR_FIELDS_BLOCKED}" = false ]
    [ "${_PR_FIELDS_MERGE[*]}" = "true false main" ]
    pr_json_assigned_to_another "${pr}" testuser '["credfeto"]' fields

    # Fourteen fields are a miscount for pr-fields-for, which always prints the assignee answer
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0false\0true\0false\0main\0' > "${TEST_TMP}/pr_fields_output"
    run --separate-stderr read_pr_fields "${pr}"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"discovery pr-fields-for printed 14 field(s) for a pull request"* ]]
    read_pr_fields "${pr}" 2> /dev/null || true
    [ "${#_PR_FIELDS_MERGE[@]}" -eq 0 ]
    [ -z "${_PR_FIELDS_BLOCKED}" ]

    # An older tool prints no such answers
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0true\0false\0' > "${TEST_TMP}/pr_fields_output"
    read_pr_fields "${pr}"
    [ "${#_PR_FIELDS[@]}" -eq 11 ]
    [ "${_PR_FIELDS_BLOCKED}" = true ]
    [ "${#_PR_FIELDS_MERGE[@]}" -eq 0 ]
    _GH_ME=""
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0true\0' > "${TEST_TMP}/pr_fields_output"
    read_pr_fields "${pr}"
    [ "${#_PR_FIELDS[@]}" -eq 10 ]
    [ "${#_PR_FIELDS_MERGE[@]}" -eq 0 ]

    # A refused or failed read, or the switch off, leaves no answers from an earlier read behind
    _PR_FIELDS_MERGE=(true true main)
    printf '3' > "${TEST_TMP}/discovery_rc"
    read_pr_fields "${pr}" 2> /dev/null || true
    [ "${#_PR_FIELDS_MERGE[@]}" -eq 0 ]
    _PR_FIELDS_MERGE=(true true main)
    printf '2' > "${TEST_TMP}/discovery_rc"
    read_pr_fields "${pr}" 2> /dev/null || true
    [ "${#_PR_FIELDS_MERGE[@]}" -eq 0 ]
    _PR_FIELDS_MERGE=(true true main)
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    read_pr_fields "${pr}" || true
    [ "${#_PR_FIELDS_MERGE[@]}" -eq 0 ]
}

@test "the auto-merge, review and base branch checks take the tool's answers only when asked to, and only true or false (#252)" {
    unset ORCHESTRATOR_DOTNET_PREDICATES
    local pr='{"autoMergeRequest":{"mergeMethod":"MERGE"},"reviewDecision":"CHANGES_REQUESTED","baseRefName":"decoy"}'
    pr_json_is_terminal() { return 0; }
    repo_allows_auto_merge() { return 0; }
    board_substatus_for_item() { printf 'Human Review'; }
    fetch_branch_requires_status_checks() {
        printf '%s' "$1" > "${TEST_TMP}/asked_base"
        printf 'true'
    }

    _PR_FIELDS_MERGE=(true true main)
    pr_json_auto_merge_unset "${pr}" fields
    pr_json_review_gated "${pr}" fields
    pr_review_pipeline_finished_without_auto_merge "${pr}" 5 fields
    pr_should_arm_missing_auto_merge "${pr}" org/repo fields
    [ ! -f "${TEST_TMP}/asked_base" ]
    # Without "fields" the pull request's own JSON decides
    run pr_json_auto_merge_unset "${pr}"
    [ "${status}" -eq 1 ]
    run pr_json_review_gated "${pr}"
    [ "${status}" -eq 1 ]
    run pr_review_pipeline_finished_without_auto_merge "${pr}" 5
    [ "${status}" -eq 1 ]
    run pr_should_arm_missing_auto_merge "${pr}" org/repo
    [ "${status}" -eq 1 ]

    # Not gated by a review: the base branch asked about is the tool's
    _PR_FIELDS_MERGE=(true false release/2.x)
    pr_should_arm_missing_auto_merge "${pr}" org/repo fields
    [ "$(cat "${TEST_TMP}/asked_base")" = release/2.x ]

    # An answer that is neither true nor false, or no answers at all, leaves it to jq
    _PR_FIELDS_MERGE=("" "" "")
    run pr_json_auto_merge_unset "${pr}" fields
    [ "${status}" -eq 1 ]
    run pr_json_review_gated "${pr}" fields
    [ "${status}" -eq 1 ]
    _PR_FIELDS_MERGE=()
    run pr_json_auto_merge_unset '{"autoMergeRequest":null}' fields
    [ "${status}" -eq 0 ]
    run pr_json_review_gated '{"reviewDecision":"REVIEW_REQUIRED"}' fields
    [ "${status}" -eq 0 ]
}

@test "set_pr_required_checks asks about the tool's base branch only when asked to (#252)" {
    unset ORCHESTRATOR_DOTNET_PREDICATES
    pr_json_has_only_passed_checks() { return 1; }
    fetch_pr_required_check_names() { printf '[]'; }
    annotate_pr_json_required_checks() { printf '%s' "$1"; }
    fetch_branch_requires_status_checks() {
        printf '%s' "$1" > "${TEST_TMP}/asked_base"
        printf 'true'
    }
    local pr_json='{"baseRefName":"decoy","statusCheckRollup":[]}' pr_required_checks pr_base_requires_checks
    local pr_required_checks_lookup_failed

    _PR_FIELDS_MERGE=(true false release/2.x)
    set_pr_required_checks 5 fields
    [ "$(cat "${TEST_TMP}/asked_base")" = release/2.x ]
    [ "${pr_base_requires_checks}" = true ]
    set_pr_required_checks 5
    [ "$(cat "${TEST_TMP}/asked_base")" = decoy ]
    _PR_FIELDS_MERGE=()
    set_pr_required_checks 5 fields
    [ "$(cat "${TEST_TMP}/asked_base")" = decoy ]
}

@test "annotate_pr_json_head_check_runs and ci_checks_timed_out take the head commit from pr_field when asked to (#252)" {
    unset ORCHESTRATOR_DOTNET_PREDICATES
    local pr='{"headRefOid":"fromjson","statusCheckRollup":[]}'
    head_commit_has_running_check_runs() {
        printf '%s' "$2" > "${TEST_TMP}/asked_head"
        return 1
    }
    _PR_FIELDS=(OPEN false CLEAN feat/1-x T fromtool false '[]' false false)

    annotate_pr_json_head_check_runs "${pr}" 5 org/repo fields > /dev/null
    [ "$(cat "${TEST_TMP}/asked_head")" = fromtool ]
    annotate_pr_json_head_check_runs "${pr}" 5 org/repo > /dev/null
    [ "$(cat "${TEST_TMP}/asked_head")" = fromjson ]

    run ci_checks_timed_out 42 "${pr}" fields
    [ "${status}" -ne 0 ]
    [[ "$(cat "$(pr_head_oid_file_path 42)")" == "fromtool "* ]]
    run ci_checks_timed_out 42 "${pr}"
    [ "${status}" -ne 0 ]
    [[ "$(cat "$(pr_head_oid_file_path 42)")" == "fromjson "* ]]

    # With no fields from the tool, pr_field reads the JSON itself
    _PR_FIELDS=()
    annotate_pr_json_head_check_runs "${pr}" 5 org/repo fields > /dev/null
    [ "$(cat "${TEST_TMP}/asked_head")" = fromjson ]
}

# A stand-in for `discovery issue-fields`: records its arguments and stdin, prints
# ${TEST_TMP}/issue_fields_output (NUL-ended fields) and exits with ${TEST_TMP}/discovery_rc.
make_orchestrator_issue_fields_stub() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$@" > "${TEST_TMP}/cmd_args"' \
        'cat > "${TEST_TMP}/cmd_stdin"' \
        '[ -f "${TEST_TMP}/issue_fields_output" ] && cat "${TEST_TMP}/issue_fields_output"' \
        'exit "$(cat "${TEST_TMP}/discovery_rc" 2> /dev/null || echo 0)"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

_ISSUE_FIELDS_JSON='{"state":"OPEN","title":"feat: x","assignees":[{"login":"human"}]}'

@test "read_issue_fields leaves the Issue to issue_field's and issue_assigned_to_another's jq calls while ORCHESTRATOR_DOTNET_DISCOVERY is off (#252)" {
    make_orchestrator_issue_fields_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    _GH_ME=bot
    _ISSUE_FIELDS=(stale)
    _ISSUE_FIELDS_ME=stale
    status=0
    read_issue_fields "${_ISSUE_FIELDS_JSON}" || status=$?
    [ "${status}" -eq 1 ]
    [ "${#_ISSUE_FIELDS[@]}" -eq 0 ]
    [ -z "${_ISSUE_FIELDS_ME}" ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
    [ "$(issue_field state "${_ISSUE_FIELDS_JSON}")" = OPEN ]
    [ "$(issue_field title "${_ISSUE_FIELDS_JSON}")" = "feat: x" ]
    [ -z "$(issue_field title '{}')" ]
    issue_assigned_to_another "${_ISSUE_FIELDS_JSON}" bot
    run ! issue_assigned_to_another "${_ISSUE_FIELDS_JSON}" human
    run ! issue_assigned_to_another '{"assignees":[]}' bot
}

@test "read_issue_fields hands the Issue and the resolved login to ORCHESTRATOR_CMD discovery issue-fields on stdin when switched on (#252)" {
    make_orchestrator_issue_fields_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _GH_ME=bot
    printf 'CLOSED\0two\nlines\0false\0' > "${TEST_TMP}/issue_fields_output"
    read_issue_fields "${_ISSUE_FIELDS_JSON}"
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|issue-fields|--me|bot|" ]
    [ "$(cat "${TEST_TMP}/cmd_stdin")" = "${_ISSUE_FIELDS_JSON}" ]
    [ "${#_ISSUE_FIELDS[@]}" -eq 3 ]
    [ "${_ISSUE_FIELDS_ME}" = bot ]
    # The answers come from the tool's fields, not the JSON they are given
    [ "$(issue_field state "${_ISSUE_FIELDS_JSON}")" = CLOSED ]
    [ "$(issue_field title "${_ISSUE_FIELDS_JSON}")" = $'two\nlines' ]
    run ! issue_assigned_to_another "${_ISSUE_FIELDS_JSON}" bot
    # A different login is not what the tool was asked about, so jq answers it
    run ! issue_assigned_to_another "${_ISSUE_FIELDS_JSON}" human
    issue_assigned_to_another '{"assignees":[{"login":"x"}]}' other
    run issue_field number "${_ISSUE_FIELDS_JSON}"
    [ "${status}" -eq 2 ]
}

@test "read_issue_fields asks no login of ORCHESTRATOR_CMD before _GH_ME is resolved, and the assignee answer stays with jq (#252)" {
    make_orchestrator_issue_fields_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _GH_ME=""
    printf 'OPEN\0t\0\0' > "${TEST_TMP}/issue_fields_output"
    read_issue_fields "${_ISSUE_FIELDS_JSON}"
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|issue-fields|" ]
    [ -z "${_ISSUE_FIELDS_ME}" ]
    [ "$(issue_field title "${_ISSUE_FIELDS_JSON}")" = t ]
    issue_assigned_to_another "${_ISSUE_FIELDS_JSON}" bot
}

@test "read_issue_fields takes the Blocked answer after the three fields, and issue_json_has_blocked_label takes it when asked to (#252)" {
    make_orchestrator_issue_fields_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    unset ORCHESTRATOR_DOTNET_CHECKS
    _GH_ME=bot
    local unlabelled='{"state":"OPEN","title":"t","labels":[{"name":"AI-Work"}]}'
    local labelled='{"state":"OPEN","title":"t","labels":[{"name":"blocked"}]}'

    printf 'OPEN\0t\0false\0true\0' > "${TEST_TMP}/issue_fields_output"
    run --separate-stderr read_issue_fields "${unlabelled}"
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    read_issue_fields "${unlabelled}"
    [ "${#_ISSUE_FIELDS[@]}" -eq 3 ]
    [ "${_ISSUE_FIELDS_BLOCKED}" = true ]
    [ "${_ISSUE_FIELDS_ME}" = bot ]
    [ "$(issue_field title "${unlabelled}")" = t ]
    run ! issue_assigned_to_another "${unlabelled}" bot
    issue_json_has_blocked_label "${unlabelled}" fields
    run issue_json_has_blocked_label "${unlabelled}"
    [ "${status}" -eq 1 ]

    printf 'OPEN\0t\0false\0false\0' > "${TEST_TMP}/issue_fields_output"
    read_issue_fields "${labelled}"
    [ "${_ISSUE_FIELDS_BLOCKED}" = false ]
    run issue_json_has_blocked_label "${labelled}" fields
    [ "${status}" -eq 1 ]
    issue_json_has_blocked_label "${labelled}"

    # An empty answer, or an older tool's three fields, leave it to the labels
    printf 'OPEN\0t\0false\0\0' > "${TEST_TMP}/issue_fields_output"
    read_issue_fields "${labelled}"
    [ "${#_ISSUE_FIELDS[@]}" -eq 3 ]
    [ -z "${_ISSUE_FIELDS_BLOCKED}" ]
    issue_json_has_blocked_label "${labelled}" fields
    printf 'OPEN\0t\0false\0' > "${TEST_TMP}/issue_fields_output"
    read_issue_fields "${labelled}"
    [ "${#_ISSUE_FIELDS[@]}" -eq 3 ]
    [ -z "${_ISSUE_FIELDS_BLOCKED}" ]
    issue_json_has_blocked_label "${labelled}" fields
    run issue_json_has_blocked_label "${unlabelled}" fields
    [ "${status}" -eq 1 ]

    # A refused read, or the switch off, leaves no answer from an earlier read behind
    _ISSUE_FIELDS_BLOCKED=true
    printf '3' > "${TEST_TMP}/discovery_rc"
    read_issue_fields "${unlabelled}" 2> /dev/null || true
    [ -z "${_ISSUE_FIELDS_BLOCKED}" ]
    _ISSUE_FIELDS_BLOCKED=true
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    read_issue_fields "${unlabelled}" || true
    [ -z "${_ISSUE_FIELDS_BLOCKED}" ]
}

@test "read_issue_fields falls back to the jq calls when ORCHESTRATOR_CMD discovery issue-fields refuses, fails or miscounts (#252)" {
    make_orchestrator_issue_fields_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _GH_ME=bot

    printf '3' > "${TEST_TMP}/discovery_rc"
    run --separate-stderr read_issue_fields "${_ISSUE_FIELDS_JSON}"
    [ "${status}" -eq 1 ]
    [ -z "${stderr}" ]

    printf '1' > "${TEST_TMP}/discovery_rc"
    run --separate-stderr read_issue_fields "${_ISSUE_FIELDS_JSON}"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"discovery issue-fields failed (exit 1)"* ]]

    printf '0' > "${TEST_TMP}/discovery_rc"
    printf 'OPEN\0t\0' > "${TEST_TMP}/issue_fields_output"
    run --separate-stderr read_issue_fields "${_ISSUE_FIELDS_JSON}"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"printed 2 field(s) for an Issue"* ]]

    read_issue_fields "${_ISSUE_FIELDS_JSON}" 2> /dev/null || true
    [ "${#_ISSUE_FIELDS[@]}" -eq 0 ]
    [ -z "${_ISSUE_FIELDS_ME}" ]
    [ "$(issue_field title "${_ISSUE_FIELDS_JSON}")" = "feat: x" ]
    issue_assigned_to_another "${_ISSUE_FIELDS_JSON}" bot
}

@test "work discovery never runs ORCHESTRATOR_CMD while ORCHESTRATOR_DOTNET_DISCOVERY is off (#252)" {
    make_orchestrator_discovery_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    printf '{"incidents":[]}' > "${TEST_TMP}/status.json"
    GITHUB_STATUS_URL="file://${TEST_TMP}/status.json"
    run github_incident_open
    [ "${status}" -eq 1 ]

    _GH_ME=testuser
    make_stub curl 'printf "{\"priorities\":[{\"id\":1,\"status\":\"Open\",\"isOnHold\":false}]}"'
    run fetch_all_priorities
    [ "${status}" -eq 0 ]
    [ "${output}" = '[{"id":1,"status":"Open","isOnHold":false}]' ]

    set_repo_context org/repo
    WHITELISTED_USERS=""
    make_stub gh 'printf "collab1\n"'
    run get_trusted_logins
    [ "${status}" -eq 0 ]
    [ "$(printf '%s' "${output}" | jq -c .)" = '["collab1","copilot-pull-request-reviewer","github-advanced-security[bot]","org"]' ]
    [ ! -f "${TEST_TMP}/cmd_args" ]
}

@test "fetch_all_priorities hands the feed URL, login and retry settings to ORCHESTRATOR_CMD discovery when switched on (#252)" {
    make_orchestrator_discovery_stub
    make_stub curl 'exit 1'
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _GH_ME='a b'
    PRIORITIES_FETCH_RETRY_ATTEMPTS=4
    PRIORITIES_FETCH_RETRY_DELAY_SECS=0
    printf '[{"id":1}]\n' > "${TEST_TMP}/discovery_output"
    run --separate-stderr fetch_all_priorities
    [ "${status}" -eq 0 ]
    [ "${output}" = '[{"id":1}]' ]
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|priorities|--url|${PRIORITIES_URL}|--user|a b|--attempts|4|--delay-secs|0|" ]

    unset _GH_ME
    GH_USER_RETRY_ATTEMPTS=1
    GH_USER_RETRY_DELAY_SECS=0
    make_stub gh 'exit 1'
    run --separate-stderr fetch_all_priorities
    [ "${status}" -eq 0 ]
    [ "$(tr '\n' '|' < "${TEST_TMP}/cmd_args")" = "discovery|priorities|--url|${PRIORITIES_URL}|--attempts|4|--delay-secs|0|" ]
}

@test "fetch_all_priorities maps ORCHESTRATOR_CMD discovery's failures to its own return codes and warnings (#252)" {
    make_orchestrator_discovery_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _GH_ME=testuser
    PRIORITIES_FETCH_RETRY_ATTEMPTS=2

    printf '3' > "${TEST_TMP}/discovery_rc"
    run --separate-stderr fetch_all_priorities
    [ "${status}" -eq 2 ]
    [ -z "${output}" ]
    [[ "${stderr}" == *"Failed to parse priorities JSON from ${PRIORITIES_URL}?user=testuser"* ]]

    printf '1' > "${TEST_TMP}/discovery_rc"
    run --separate-stderr fetch_all_priorities
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [[ "${stderr}" == *"Failed to fetch priorities from ${PRIORITIES_URL}?user=testuser after 2 attempt(s)"* ]]

    ORCHESTRATOR_CMD=no-such-orchestrator-command
    run -1 --separate-stderr fetch_all_priorities
    [ -z "${output}" ]
}

@test "get_trusted_logins hands the repository, owner, whitelist, PR bot and retry settings to ORCHESTRATOR_CMD discovery when switched on (#252)" {
    make_orchestrator_discovery_stub
    make_stub gh 'exit 1'
    ORCHESTRATOR_DOTNET_DISCOVERY=1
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
    ORCHESTRATOR_DOTNET_DISCOVERY=1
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
    ORCHESTRATOR_DOTNET_DISCOVERY=1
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

@test "github_incident_open hands the status URL and lib/globals' lists to ORCHESTRATOR_CMD discovery when switched on (#252)" {
    make_orchestrator_discovery_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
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

@test "github_incident_open maps ORCHESTRATOR_CMD discovery's answers to its own and fails open when the tool fails (#252)" {
    make_orchestrator_discovery_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1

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

@test "read_pr_fields takes the routing answers after the base branch (#252)" {
    make_orchestrator_pr_fields_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _GH_ME=""
    local pr='{"headRefName":"feat/1-x","assignees":[{"login":"mallory"}]}'

    # pr-fields: the ten fields, the Blocked answer, the three merge answers, then the four routing answers
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0false\0true\0true\0main\0true\0false\0true\0false\0' > "${TEST_TMP}/pr_fields_output"
    run --separate-stderr read_pr_fields "${pr}"
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    read_pr_fields "${pr}"
    [ "${#_PR_FIELDS[@]}" -eq 10 ]
    [ "${_PR_FIELDS_BLOCKED}" = false ]
    [ "${_PR_FIELDS_MERGE[*]}" = "true true main" ]
    [ "${_PR_FIELDS_ROUTING[*]}" = "true false true false" ]

    # An empty base branch keeps the routing answers in place
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0true\0false\0false\0\0false\0true\0false\0true\0' > "${TEST_TMP}/pr_fields_output"
    read_pr_fields "${pr}"
    [ "${#_PR_FIELDS_MERGE[@]}" -eq 3 ]
    [ -z "${_PR_FIELDS_MERGE[2]}" ]
    [ "${_PR_FIELDS_ROUTING[*]}" = "false true false true" ]

    # pr-fields-for: the routing answers, then the assignee answer
    _GH_ME=testuser
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0false\0true\0false\0main\0false\0false\0false\0true\0true\0' > "${TEST_TMP}/pr_fields_output"
    read_pr_fields "${pr}"
    [ "${#_PR_FIELDS[@]}" -eq 11 ]
    [ "${_PR_FIELDS[10]}" = true ]
    [ "${_PR_FIELDS_MERGE[*]}" = "true false main" ]
    [ "${_PR_FIELDS_ROUTING[*]}" = "false false false true" ]

    # Eighteen fields are a miscount for pr-fields-for, which always prints the assignee answer
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0false\0true\0false\0main\0false\0false\0false\0true\0' > "${TEST_TMP}/pr_fields_output"
    run --separate-stderr read_pr_fields "${pr}"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"discovery pr-fields-for printed 18 field(s) for a pull request"* ]]
    read_pr_fields "${pr}" 2> /dev/null || true
    [ "${#_PR_FIELDS_ROUTING[@]}" -eq 0 ]
    [ "${#_PR_FIELDS_MERGE[@]}" -eq 0 ]

    # An older tool prints no routing answers
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0false\0true\0false\0main\0true\0' > "${TEST_TMP}/pr_fields_output"
    read_pr_fields "${pr}"
    [ "${#_PR_FIELDS[@]}" -eq 11 ]
    [ "${_PR_FIELDS_MERGE[*]}" = "true false main" ]
    [ "${#_PR_FIELDS_ROUTING[@]}" -eq 0 ]
    _GH_ME=""
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0true\0false\0false\0main\0' > "${TEST_TMP}/pr_fields_output"
    read_pr_fields "${pr}"
    [ "${#_PR_FIELDS[@]}" -eq 10 ]
    [ "${#_PR_FIELDS_ROUTING[@]}" -eq 0 ]

    # A refused or failed read, or the switch off, leaves no answers from an earlier read behind
    _PR_FIELDS_ROUTING=(true true true true)
    printf '3' > "${TEST_TMP}/discovery_rc"
    read_pr_fields "${pr}" 2> /dev/null || true
    [ "${#_PR_FIELDS_ROUTING[@]}" -eq 0 ]
    _PR_FIELDS_ROUTING=(true true true true)
    printf '2' > "${TEST_TMP}/discovery_rc"
    read_pr_fields "${pr}" 2> /dev/null || true
    [ "${#_PR_FIELDS_ROUTING[@]}" -eq 0 ]
    _PR_FIELDS_ROUTING=(true true true true)
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    read_pr_fields "${pr}" || true
    [ "${#_PR_FIELDS_ROUTING[@]}" -eq 0 ]
}

@test "the review-decision, merge-state and placeholder checks take the tool's answers only when asked to, and only true or false (#252)" {
    unset ORCHESTRATOR_DOTNET_PREDICATES
    local pr='{"reviewDecision":"REVIEW_REQUIRED","mergeStateStatus":"CLEAN","files":[]}'
    # Without usable answers the predicates ask the tool (#252), which says what this pull request's JSON says
    tool_stub_answer 0 "" predicate pr-needs-review-approval

    # With "fields" the tool's answers decide, whatever the pull request's own JSON says
    _PR_FIELDS_ROUTING=(true false true true)
    pr_json_has_unaddressed_review_request "${pr}" fields
    run pr_json_needs_review_approval "${pr}" fields
    [ "${status}" -eq 1 ]
    pr_json_dirty_or_behind "${pr}" fields
    pr_json_has_placeholder_file "${pr}" fields

    # Without "fields" the pull request's own JSON decides
    run pr_json_has_unaddressed_review_request "${pr}"
    [ "${status}" -eq 1 ]
    pr_json_needs_review_approval "${pr}"
    run pr_json_dirty_or_behind "${pr}"
    [ "${status}" -eq 1 ]
    run pr_json_has_placeholder_file "${pr}"
    [ "${status}" -eq 1 ]

    # An answer that is neither true nor false, or the wrong number of answers, falls back to the JSON
    _PR_FIELDS_ROUTING=("" "" "" "")
    run pr_json_has_unaddressed_review_request "${pr}" fields
    [ "${status}" -eq 1 ]
    pr_json_needs_review_approval "${pr}" fields
    _PR_FIELDS_ROUTING=(true true true)
    run pr_json_dirty_or_behind "${pr}" fields
    [ "${status}" -eq 1 ]
    run pr_json_has_placeholder_file "${pr}" fields
    [ "${status}" -eq 1 ]
    # Only the calls without usable answers asked the tool
    [ "$(tool_stub_call_count predicate pr-has-unaddressed-review-request)" -eq 2 ]
    [ "$(tool_stub_call_count predicate pr-needs-review-approval)" -eq 2 ]
    [ "$(tool_stub_call_count predicate pr-has-placeholder-file)" -eq 2 ]
}

@test "pr_should_use_dependency_prompt takes the routing answers only with fields (#252)" {
    unset ORCHESTRATOR_DOTNET_PREDICATES ORCHESTRATOR_DOTNET_DISCOVERY
    local clean='{"headRefName":"depends/x","isCrossRepository":false,"reviewDecision":null,"mergeStateStatus":"CLEAN","files":[]}'
    local dirty='{"headRefName":"depends/x","isCrossRepository":false,"reviewDecision":"CHANGES_REQUESTED","mergeStateStatus":"DIRTY","files":[{"path":".deleteme.now"}]}'
    pr_json_has_failed_required_check() { return 1; }
    pr_json_has_failed_check_of_unknown_requiredness() { return 1; }
    _PR_FIELDS=()

    # The tool's answers decide with fields: each one alone is enough to give the full flow
    _PR_FIELDS_ROUTING=(false false false false)
    pr_should_use_dependency_prompt "${dirty}" false fields
    _PR_FIELDS_ROUTING=(true false false false)
    run pr_should_use_dependency_prompt "${clean}" false fields
    [ "${status}" -eq 1 ]
    _PR_FIELDS_ROUTING=(false false true false)
    run pr_should_use_dependency_prompt "${clean}" false fields
    [ "${status}" -eq 1 ]
    _PR_FIELDS_ROUTING=(false false false true)
    run pr_should_use_dependency_prompt "${clean}" false fields
    [ "${status}" -eq 1 ]

    # Without fields, or without answers, the JSON decides
    _PR_FIELDS_ROUTING=(false false false false)
    run pr_should_use_dependency_prompt "${dirty}" false
    [ "${status}" -eq 1 ]
    _PR_FIELDS_ROUTING=()
    pr_should_use_dependency_prompt "${clean}" false fields
    run pr_should_use_dependency_prompt "${dirty}" false fields
    [ "${status}" -eq 1 ]
}

@test "read_pr_fields takes the label answers after the routing answers (#252)" {
    make_orchestrator_pr_fields_stub
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _GH_ME=""
    local pr='{"headRefName":"feat/1-x","labels":[{"name":"bug"}]}'

    # pr-fields: the ten fields, the Blocked answer, the three merge answers, the four routing answers, then the two
    # label answers
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0false\0true\0true\0main\0true\0false\0true\0false\0true\0bug\nAI-Work\0' > "${TEST_TMP}/pr_fields_output"
    run --separate-stderr read_pr_fields "${pr}"
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    read_pr_fields "${pr}"
    [ "${#_PR_FIELDS[@]}" -eq 10 ]
    [ "${_PR_FIELDS_MERGE[*]}" = "true true main" ]
    [ "${_PR_FIELDS_ROUTING[*]}" = "true false true false" ]
    [ "${#_PR_FIELDS_LABELS[@]}" -eq 2 ]
    [ "${_PR_FIELDS_LABELS[0]}" = true ]
    [ "${_PR_FIELDS_LABELS[1]}" = $'bug\nAI-Work' ]

    # Labels only jq can compare: both answers empty, the rest in place
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0false\0true\0true\0main\0true\0false\0true\0false\0\0\0' > "${TEST_TMP}/pr_fields_output"
    read_pr_fields "${pr}"
    [ "${#_PR_FIELDS_LABELS[@]}" -eq 2 ]
    [ -z "${_PR_FIELDS_LABELS[0]}" ]
    [ "${_PR_FIELDS_ROUTING[*]}" = "true false true false" ]

    # pr-fields-for: the label answers, then the assignee answer
    _GH_ME=testuser
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0false\0true\0false\0main\0false\0false\0false\0true\0true\0\0true\0' > "${TEST_TMP}/pr_fields_output"
    read_pr_fields "${pr}"
    [ "${#_PR_FIELDS[@]}" -eq 11 ]
    [ "${_PR_FIELDS[10]}" = true ]
    [ "${_PR_FIELDS_ROUTING[*]}" = "false false false true" ]
    [ "${_PR_FIELDS_LABELS[*]}" = "true " ]

    # Twenty fields are a miscount for pr-fields-for, which always prints the assignee answer
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0false\0true\0false\0main\0false\0false\0false\0true\0true\0bug\0' > "${TEST_TMP}/pr_fields_output"
    run --separate-stderr read_pr_fields "${pr}"
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == *"discovery pr-fields-for printed 20 field(s) for a pull request"* ]]
    read_pr_fields "${pr}" 2> /dev/null || true
    [ "${#_PR_FIELDS_LABELS[@]}" -eq 0 ]
    [ "${#_PR_FIELDS_ROUTING[@]}" -eq 0 ]

    # An older tool prints no label answers
    printf 'OPEN\0false\0CLEAN\0feat/1-x\0T\0abc\0false\0[]\0false\0false\0false\0true\0false\0main\0false\0false\0false\0true\0true\0' > "${TEST_TMP}/pr_fields_output"
    read_pr_fields "${pr}"
    [ "${#_PR_FIELDS[@]}" -eq 11 ]
    [ "${_PR_FIELDS_ROUTING[*]}" = "false false false true" ]
    [ "${#_PR_FIELDS_LABELS[@]}" -eq 0 ]

    # A refused or failed read, or the switch off, leaves no answers from an earlier read behind
    _PR_FIELDS_LABELS=(true bug)
    printf '3' > "${TEST_TMP}/discovery_rc"
    read_pr_fields "${pr}" 2> /dev/null || true
    [ "${#_PR_FIELDS_LABELS[@]}" -eq 0 ]
    _PR_FIELDS_LABELS=(true bug)
    printf '2' > "${TEST_TMP}/discovery_rc"
    read_pr_fields "${pr}" 2> /dev/null || true
    [ "${#_PR_FIELDS_LABELS[@]}" -eq 0 ]
    _PR_FIELDS_LABELS=(true bug)
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    read_pr_fields "${pr}" || true
    [ "${#_PR_FIELDS_LABELS[@]}" -eq 0 ]
}

@test "sync_pr_labels_from_linked_issues compares with the tool's label names only with fields and a true answer (#252)" {
    set_repo_context "org/repo"
    local call_log="${TEST_TMP}/gh_calls"
    fetch_closing_issue_labels() { printf 'Bug\nAI-Work\n*\n'; }
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"'
    local pr='{"labels":[{"name":"Bug"}]}'

    # With fields the tool's names decide, whatever the pull request's own JSON says
    _PR_FIELDS_LABELS=(true $'AI-Work\nother')
    : > "${call_log}"
    sync_pr_labels_from_linked_issues 42 "${pr}" fields
    [ "$(grep -c -- "pr edit" "${call_log}")" -eq 2 ]
    grep -q -- "pr edit 42 --repo org/repo --add-label Bug" "${call_log}"
    grep -q -- "pr edit 42 --repo org/repo --add-label \*" "${call_log}"

    # A name is matched whole, never as a pattern or a part of another
    _PR_FIELDS_LABELS=(true $'AI-Work-x\nB*\n?')
    : > "${call_log}"
    sync_pr_labels_from_linked_issues 42 "${pr}" fields
    [ "$(grep -c -- "pr edit" "${call_log}")" -eq 3 ]

    # Without fields, with an empty answer, or with no answers, the pull request's own JSON decides
    _PR_FIELDS_LABELS=(true $'Bug\nAI-Work\n*')
    : > "${call_log}"
    sync_pr_labels_from_linked_issues 42 "${pr}"
    [ "$(grep -c -- "pr edit" "${call_log}")" -eq 2 ]
    _PR_FIELDS_LABELS=("" "")
    : > "${call_log}"
    sync_pr_labels_from_linked_issues 42 "${pr}" fields
    [ "$(grep -c -- "pr edit" "${call_log}")" -eq 2 ]
    _PR_FIELDS_LABELS=()
    : > "${call_log}"
    sync_pr_labels_from_linked_issues 42 "${pr}" fields
    [ "$(grep -c -- "pr edit" "${call_log}")" -eq 2 ]
    run grep -- "--add-label Bug" "${call_log}"
    [ "${status}" -ne 0 ]
}

@test "pr_branch_behind_base reads the fork answer and both branches from the field read only with fields (#252)" {
    local compare_log="${TEST_TMP}/compare_log"
    fetch_branch_behind_by() { printf '%s\n' "$*" >> "${compare_log}"; printf '3'; }
    local decoy='{"isCrossRepository":true,"baseRefName":"other","headRefName":"decoy"}'
    _PR_FIELDS=(OPEN false UNKNOWN feat/12-thing T abc false '[]' false false)
    _PR_FIELDS_MERGE=(true false main)

    # With fields the field read decides, whatever the pull request's own JSON says
    : > "${compare_log}"
    pr_branch_behind_base org/repo "${decoy}" fields
    [ "$(cat "${compare_log}")" = "org/repo main feat/12-thing" ]

    # A fork pull request is never compared
    _PR_FIELDS[6]=true
    : > "${compare_log}"
    run pr_branch_behind_base org/repo '{"baseRefName":"main","headRefName":"feat/12-thing"}' fields
    [ "${status}" -eq 1 ]
    [ ! -s "${compare_log}" ]

    # An empty base branch is not compared either
    _PR_FIELDS[6]=false
    _PR_FIELDS_MERGE=(true false "")
    run pr_branch_behind_base org/repo '{"baseRefName":"main","headRefName":"feat/12-thing"}' fields
    [ "${status}" -eq 1 ]
    [ ! -s "${compare_log}" ]

    # Without fields, or without the merge answers, the JSON decides
    _PR_FIELDS_MERGE=(true false main)
    run pr_branch_behind_base org/repo "${decoy}"
    [ "${status}" -eq 1 ]
    _PR_FIELDS_MERGE=()
    run pr_branch_behind_base org/repo "${decoy}" fields
    [ "${status}" -eq 1 ]
    [ ! -s "${compare_log}" ]
    pr_branch_behind_base org/repo '{"baseRefName":"base","headRefName":"head"}' fields
    [ "$(cat "${compare_log}")" = "org/repo base head" ]
}

@test "pr_merge_state_stuck_behind passes fields on to pr_branch_behind_base (#252)" {
    local mode_log="${TEST_TMP}/mode_log"
    pr_branch_behind_base() { printf '[%s]\n' "${3:-}" >> "${mode_log}"; return 0; }
    pr_merge_state_stuck_behind 42 org/repo '{}' UNKNOWN fields
    pr_merge_state_stuck_behind 43 org/repo '{}' UNKNOWN
    [ "$(cat "${mode_log}")" = $'[fields]\n[]' ]
}
