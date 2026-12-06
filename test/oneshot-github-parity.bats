#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# Golden parity cases for the GitHub reads of the .NET rewrite (#252). test/fixtures/github-parity.json
# holds, for each case, the gh responses the shell function reads, the cfwf MCP server result the tool
# reads, and what both must print. This file checks the shell functions in lib/github against it, and
# Credfeto.Orchestrator.Commands.Tests (src/) checks the tool against the same file, so a change to what
# either side prints fails that side's own suite until the fixture and the other side agree. A null
# expected value means the function must fail; a null gh response means that gh call fails.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

PARITY_FIXTURE="${BATS_TEST_DIRNAME}/fixtures/github-parity.json"

# Writes field $3 of case $2 in collection $1 to file $4 as compact JSON, or removes the file when the
# field is null, so the gh stub fails that call.
_parity_gh_response() {
    if jq -e --arg c "$1" --argjson i "$2" --arg f "$3" '.[$c][$i][$f] == null' "${PARITY_FIXTURE}" > /dev/null; then
        rm -f "$4"
    else
        jq -c --arg c "$1" --argjson i "$2" --arg f "$3" '.[$c][$i][$f]' "${PARITY_FIXTURE}" > "$4"
    fi
}

# Prints string field $3 of case $2 in collection $1, or "null" when it is null.
_parity_field() {
    jq -r --arg c "$1" --argjson i "$2" --arg f "$3" '.[$c][$i][$f] // "null"' "${PARITY_FIXTURE}"
}

# A gh stand-in serving the case's responses: pr list applies its --jq filter to pulls.json, as gh
# does, or prints pulls.json when it has none; the branch and rules endpoints print branch.json and
# rules.json; api user and the compare endpoint apply their --jq filter to user.json and
# compare.json; pr view applies its --jq filter to pr.json, or prints it when it has none; issue view
# applies its --jq filter to issue-<owner>-<repo>-<number>.json; the pull request review comment and
# issue comment endpoints print review-comments.json and issue-comments.json; the repository
# invitations listing prints invitations.json. A missing file fails the call.
make_parity_gh_stub() {
    make_stub_multiline gh \
        'case "$*" in' \
        '    "pr list "*"--jq "*) [ -f "${TEST_TMP}/pulls.json" ] || exit 1; jq -r "${@: -1}" "${TEST_TMP}/pulls.json" ;;' \
        '    "pr list "*) [ -f "${TEST_TMP}/pulls.json" ] || exit 1; cat "${TEST_TMP}/pulls.json" ;;' \
        '    "pr view "*"--jq "*) [ -f "${TEST_TMP}/pr.json" ] || exit 1; jq -r "${@: -1}" "${TEST_TMP}/pr.json" ;;' \
        '    "pr view "*) [ -f "${TEST_TMP}/pr.json" ] || exit 1; cat "${TEST_TMP}/pr.json" ;;' \
        '    "issue view "*) f="${TEST_TMP}/issue-${5//\//-}-$3.json"; [ -f "${f}" ] || exit 1; jq -r "${@: -1}" "${f}" ;;' \
        '    *"/pulls/"*"/comments "*) [ -f "${TEST_TMP}/review-comments.json" ] || exit 1; cat "${TEST_TMP}/review-comments.json" ;;' \
        '    *"/issues/"*"/comments "*) [ -f "${TEST_TMP}/issue-comments.json" ] || exit 1; cat "${TEST_TMP}/issue-comments.json" ;;' \
        '    "api user --jq "*) [ -f "${TEST_TMP}/user.json" ] || exit 1; jq -r "${@: -1}" "${TEST_TMP}/user.json" ;;' \
        '    *"/compare/"*) [ -f "${TEST_TMP}/compare.json" ] || exit 1; jq -r "${@: -1}" "${TEST_TMP}/compare.json" ;;' \
        '    *"/rules/branches/"*) [ -f "${TEST_TMP}/rules.json" ] || exit 1; cat "${TEST_TMP}/rules.json" ;;' \
        '    *"/branches/"*) [ -f "${TEST_TMP}/branch.json" ] || exit 1; cat "${TEST_TMP}/branch.json" ;;' \
        '    "api --paginate user/repository_invitations"*) [ -f "${TEST_TMP}/invitations.json" ] || exit 1; cat "${TEST_TMP}/invitations.json" ;;' \
        '    *) exit 1 ;;' \
        'esac'
}

# Checks function $1 against field $2 of every openPullRequests case.
_check_open_pr_cases() {
    local function="$1" field="$2" count i name repo head expected actual failures=0
    make_parity_gh_stub
    count=$(jq '.openPullRequests | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        name=$(_parity_field openPullRequests "${i}" name)
        repo=$(_parity_field openPullRequests "${i}" repo)
        head=$(_parity_field openPullRequests "${i}" head)
        expected=$(_parity_field openPullRequests "${i}" "${field}")
        _parity_gh_response openPullRequests "${i}" gh "${TEST_TMP}/pulls.json"
        actual=$("${function}" "${repo}" "${head}" 2> /dev/null) || actual=null
        if [ "${actual}" != "${expected}" ]; then
            printf 'open pull request case %d (%s): expected %s, got %s\n' "${i}" "${name}" "${expected}" "${actual}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

@test "fetch_open_pr_numbers_on_head prints the golden numbers for every open pull request parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_GITHUB
    _check_open_pr_cases fetch_open_pr_numbers_on_head numbers
}

@test "fetch_open_pr_count_on_head prints the golden count for every open pull request parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_GITHUB
    _check_open_pr_cases fetch_open_pr_count_on_head count
}

@test "fetch_branch_requires_status_checks prints the golden answer for every branch parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_GITHUB
    local count i name repo branch expected actual failures=0
    make_parity_gh_stub
    count=$(jq '.branchRequiresStatusChecks | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        name=$(_parity_field branchRequiresStatusChecks "${i}" name)
        repo=$(_parity_field branchRequiresStatusChecks "${i}" repo)
        branch=$(_parity_field branchRequiresStatusChecks "${i}" branch)
        expected=$(_parity_field branchRequiresStatusChecks "${i}" expected)
        _parity_gh_response branchRequiresStatusChecks "${i}" ghBranch "${TEST_TMP}/branch.json"
        _parity_gh_response branchRequiresStatusChecks "${i}" ghRules "${TEST_TMP}/rules.json"
        actual=$(fetch_branch_requires_status_checks "${branch}" "${repo}" 2> /dev/null) || actual=null
        if [ "${actual}" != "${expected}" ]; then
            printf 'branch case %d (%s): expected %s, got %s\n' "${i}" "${name}" "${expected}" "${actual}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

@test "list_bot_created_open_prs prints the golden numbers for every own open pull request parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_GITHUB
    local count i name repo include_blocked expected actual failures=0
    make_parity_gh_stub
    count=$(jq '.ownOpenPullRequests | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        name=$(_parity_field ownOpenPullRequests "${i}" name)
        repo=$(_parity_field ownOpenPullRequests "${i}" repo)
        _GH_ME=$(_parity_field ownOpenPullRequests "${i}" me)
        PR_CREATOR_LOGIN=$(_parity_field ownOpenPullRequests "${i}" creator)
        include_blocked=$(_parity_field ownOpenPullRequests "${i}" includeBlocked)
        expected=$(_parity_field ownOpenPullRequests "${i}" numbers)
        _parity_gh_response ownOpenPullRequests "${i}" gh "${TEST_TMP}/pulls.json"
        actual=$(list_bot_created_open_prs "${repo}" "${include_blocked}" 2> /dev/null) || actual=null
        if [ "${actual}" != "${expected}" ]; then
            printf 'own open pull request case %d (%s): expected %s, got %s\n' "${i}" "${name}" "${expected}" "${actual}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

# Checks the read run by "$2" (given the case index; it prints what the read printed, or "null" when
# it failed) against field expected of every case in collection $1.
_check_read_cases() {
    local collection="$1" read="$2" count i name expected actual failures=0
    make_parity_gh_stub
    count=$(jq --arg c "${collection}" '.[$c] | length' "${PARITY_FIXTURE}")
    [ "${count}" -gt 0 ]
    for ((i = 0; i < count; i++)); do
        name=$(_parity_field "${collection}" "${i}" name)
        expected=$(_parity_field "${collection}" "${i}" expected)
        actual=$("${read}" "${i}")
        if [ "${actual}" != "${expected}" ]; then
            printf '%s case %d (%s): expected %s, got %s\n' "${collection}" "${i}" "${name}" "${expected}" "${actual}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

_read_current_login() {
    _parity_gh_response currentLogin "$1" gh "${TEST_TMP}/user.json"
    fetch_current_login 2> /dev/null || printf 'null'
}

_read_open_prs_with_closing_issues() {
    _parity_gh_response openPullRequestsWithClosingIssues "$1" gh "${TEST_TMP}/pulls.json"
    fetch_open_prs_with_closing_issues "$(_parity_field openPullRequestsWithClosingIssues "$1" repo)" 2> /dev/null \
        || printf 'null'
}

_read_pr_commit_authors() {
    _parity_gh_response pullRequestCommitAuthors "$1" gh "${TEST_TMP}/pr.json"
    fetch_pr_commit_authors_json "$(_parity_field pullRequestCommitAuthors "$1" repo)" \
        "$(_parity_field pullRequestCommitAuthors "$1" pr)" 2> /dev/null || printf 'null'
}

_read_branch_behind_by() {
    _parity_gh_response branchBehindBy "$1" gh "${TEST_TMP}/compare.json"
    fetch_branch_behind_by "$(_parity_field branchBehindBy "$1" repo)" "$(_parity_field branchBehindBy "$1" base)" \
        "$(_parity_field branchBehindBy "$1" head)" 2> /dev/null || printf 'null'
}

_read_pr_review_comments() {
    _parity_gh_response pullRequestReviewComments "$1" gh "${TEST_TMP}/review-comments.json"
    REPO_FULL=$(_parity_field pullRequestReviewComments "$1" repo)
    fetch_pr_review_comments "$(_parity_field pullRequestReviewComments "$1" pr)" 2> /dev/null || printf 'null'
}

_read_pr_issue_comments() {
    _parity_gh_response pullRequestIssueComments "$1" gh "${TEST_TMP}/issue-comments.json"
    REPO_FULL=$(_parity_field pullRequestIssueComments "$1" repo)
    fetch_pr_issue_comments "$(_parity_field pullRequestIssueComments "$1" pr)" 2> /dev/null || printf 'null'
}

_read_pr_closing_issues() {
    _parity_gh_response pullRequestClosingIssues "$1" gh "${TEST_TMP}/pr.json"
    fetch_pr_closing_issue_numbers "$(_parity_field pullRequestClosingIssues "$1" repo)" \
        "$(_parity_field pullRequestClosingIssues "$1" pr)" 2> /dev/null || printf 'null'
}

# Also writes each of the case's ghIssues ("<owner>/<repo>#<number>": the gh issue view response, or
# null when that read fails) where the gh stand-in serves it.
_read_closing_issue_labels() {
    local key file
    _parity_gh_response closingIssueLabels "$1" gh "${TEST_TMP}/pr.json"
    rm -f "${TEST_TMP}"/issue-*.json
    while IFS= read -r key; do
        file="${key%#*}"
        file="${TEST_TMP}/issue-${file//\//-}-${key##*#}.json"
        jq -c --argjson i "$1" --arg k "${key}" '.closingIssueLabels[$i].ghIssues[$k] // empty' "${PARITY_FIXTURE}" > "${file}"
        [ -s "${file}" ] || rm -f "${file}"
    done < <(jq -r --argjson i "$1" '.closingIssueLabels[$i].ghIssues | keys[]' "${PARITY_FIXTURE}")
    fetch_closing_issue_labels "$(_parity_field closingIssueLabels "$1" repo)" \
        "$(_parity_field closingIssueLabels "$1" pr)" 2> /dev/null || printf 'null'
}

_read_repo_invitations() {
    _parity_gh_response repositoryInvitations "$1" gh "${TEST_TMP}/invitations.json"
    fetch_owner_repo_invitations "$(_parity_field repositoryInvitations "$1" owner)" 2> /dev/null || printf 'null'
}

@test "fetch_owner_repo_invitations prints the golden lines for every repository invitations parity case (#2185)" {
    unset ORCHESTRATOR_DOTNET_GITHUB
    _check_read_cases repositoryInvitations _read_repo_invitations
}

@test "fetch_current_login prints the golden login for every current login parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_GITHUB
    _check_read_cases currentLogin _read_current_login
}

@test "fetch_open_prs_with_closing_issues prints the golden JSON for every closing issues parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_GITHUB
    _check_read_cases openPullRequestsWithClosingIssues _read_open_prs_with_closing_issues
}

@test "fetch_pr_commit_authors_json prints the golden JSON for every commit authors parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_GITHUB
    GH_ITEM_FETCH_RETRY_ATTEMPTS=2
    GH_ITEM_FETCH_RETRY_DELAY_SECS=0
    _check_read_cases pullRequestCommitAuthors _read_pr_commit_authors
}

@test "fetch_branch_behind_by prints the golden count for every behind-by parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_GITHUB
    _check_read_cases branchBehindBy _read_branch_behind_by
}

@test "fetch_pr_review_comments prints the golden JSON for every review comment parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_GITHUB
    GH_ITEM_FETCH_RETRY_ATTEMPTS=2
    GH_ITEM_FETCH_RETRY_DELAY_SECS=0
    _check_read_cases pullRequestReviewComments _read_pr_review_comments
}

@test "fetch_pr_issue_comments prints the golden JSON for every issue comment parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_GITHUB
    GH_ITEM_FETCH_RETRY_ATTEMPTS=2
    GH_ITEM_FETCH_RETRY_DELAY_SECS=0
    _check_read_cases pullRequestIssueComments _read_pr_issue_comments
}

@test "fetch_pr_closing_issue_numbers prints the golden numbers for every closing issue parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_GITHUB
    _check_read_cases pullRequestClosingIssues _read_pr_closing_issues
}

@test "fetch_closing_issue_labels prints the golden labels for every closing issue label parity case (#252)" {
    unset ORCHESTRATOR_DOTNET_GITHUB
    _check_read_cases closingIssueLabels _read_closing_issue_labels
}

@test "every parity case gives the tool either a cfwf MCP result or a failure, never both (#252)" {
    run jq -r '[.[][] | select(has("mcp") == has("mcpError"))] | length' "${PARITY_FIXTURE}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "0" ]
}
