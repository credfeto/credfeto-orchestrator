#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# lib/github-status sets pr_has_unaddressed_comment for its caller. It is declared here, with no
# value so it stays unset, because shellcheck does not follow bats `load` into lib/.
declare -g pr_has_unaddressed_comment

# --- fetch_pr_review_comments (#1127) -------------------------------------------

@test "fetch_pr_review_comments asks the tool for the PR's review comments and prints its answer (#1127, #252)" {
    tool_stub_answer 0 '[{"user":{"login":"a"},"path":"x","body":"b","updated_at":"t"}]' github pr-review-comments
    run fetch_pr_review_comments 42
    [ "${status}" -eq 0 ]
    [ "${output}" = '[{"user":{"login":"a"},"path":"x","body":"b","updated_at":"t"}]' ]
    [ "$(tool_stub_calls)" = "github pr-review-comments --repo credfeto/credfeto-orchestrator --pr 42" ]
}

@test "fetch_pr_review_comments retries and succeeds after a transient tool failure (#1127)" {
    GH_ITEM_FETCH_RETRY_ATTEMPTS=3
    GH_ITEM_FETCH_RETRY_DELAY_SECS=0
    tool_stub_answer_once 1 "" github pr-review-comments
    tool_stub_answer 0 "[]" github pr-review-comments
    run fetch_pr_review_comments 5
    [ "${status}" -eq 0 ]
    [ "${output}" = "[]" ]
    [ "$(tool_stub_call_count github pr-review-comments)" -eq 2 ]
}

@test "fetch_pr_review_comments returns 1 without dying after exhausting retries (#1127)" {
    GH_ITEM_FETCH_RETRY_ATTEMPTS=2
    GH_ITEM_FETCH_RETRY_DELAY_SECS=0
    tool_stub_answer 1 "" github pr-review-comments
    run fetch_pr_review_comments 5
    [ "${status}" -ne 0 ]
    [ -z "${output}" ]
    [ "$(tool_stub_call_count github pr-review-comments)" -eq 2 ]
}

# --- fetch_pr_issue_comments (#1309) --------------------------------------------

@test "fetch_pr_issue_comments asks the tool for the PR's top-level comments and prints its answer (#1309, #252)" {
    tool_stub_answer 0 '[{"user":{"login":"a"},"body":"b","created_at":"c","updated_at":"u"}]' github pr-issue-comments
    run fetch_pr_issue_comments 42
    [ "${status}" -eq 0 ]
    [ "${output}" = '[{"user":{"login":"a"},"body":"b","created_at":"c","updated_at":"u"}]' ]
    [ "$(tool_stub_calls)" = "github pr-issue-comments --repo credfeto/credfeto-orchestrator --pr 42" ]
}

@test "fetch_pr_issue_comments retries and succeeds after a transient tool failure (#1309)" {
    GH_ITEM_FETCH_RETRY_ATTEMPTS=3
    GH_ITEM_FETCH_RETRY_DELAY_SECS=0
    tool_stub_answer_once 1 "" github pr-issue-comments
    tool_stub_answer 0 "[]" github pr-issue-comments
    run fetch_pr_issue_comments 5
    [ "${status}" -eq 0 ]
    [ "${output}" = "[]" ]
    [ "$(tool_stub_call_count github pr-issue-comments)" -eq 2 ]
}

@test "fetch_pr_issue_comments returns 1 without dying after exhausting retries (#1309)" {
    GH_ITEM_FETCH_RETRY_ATTEMPTS=2
    GH_ITEM_FETCH_RETRY_DELAY_SECS=0
    tool_stub_answer 1 "" github pr-issue-comments
    run fetch_pr_issue_comments 5
    [ "${status}" -ne 0 ]
    [ "$(tool_stub_call_count github pr-issue-comments)" -eq 2 ]
}

# --- get_trusted_logins --------------------------------------------------------

@test "get_trusted_logins includes OWNER" {
    set_repo_context "myorg/myrepo"
    WHITELISTED_USERS=""
    make_stub gh 'printf ""'
    local result
    result=$(get_trusted_logins)
    printf '%s' "${result}" | jq -e 'index("myorg") != null' > /dev/null
}

@test "get_trusted_logins includes repo collaborators from GitHub API" {
    set_repo_context "myorg/myrepo"
    WHITELISTED_USERS=""
    make_stub gh 'printf "collab1\ncollab2\n"'
    local result
    result=$(get_trusted_logins)
    printf '%s' "${result}" | jq -e 'index("collab1") != null' > /dev/null
    printf '%s' "${result}" | jq -e 'index("collab2") != null' > /dev/null
}

@test "get_trusted_logins never includes the PR create bot, even as a collaborator or a whitelisted user (#1517)" {
    set_repo_context "myorg/myrepo"
    WHITELISTED_USERS="prpixie,friend"
    make_stub gh 'printf "collab1\nprpixie\n"'
    local result
    result=$(get_trusted_logins)
    printf '%s' "${result}" | jq -e 'index("prpixie") == null' > /dev/null
    printf '%s' "${result}" | jq -e 'index("collab1") != null and index("friend") != null' > /dev/null
}

@test "get_trusted_logins includes copilot-pull-request-reviewer" {
    set_repo_context "myorg/myrepo"
    WHITELISTED_USERS=""
    make_stub gh 'printf ""'
    local result
    result=$(get_trusted_logins)
    printf '%s' "${result}" | jq -e 'index("copilot-pull-request-reviewer") != null' > /dev/null
}

@test "get_trusted_logins includes github-advanced-security[bot]" {
    set_repo_context "myorg/myrepo"
    WHITELISTED_USERS=""
    make_stub gh 'printf ""'
    local result
    result=$(get_trusted_logins)
    printf '%s' "${result}" | jq -e 'index("github-advanced-security[bot]") != null' > /dev/null
}

@test "get_trusted_logins includes whitelisted users from WHITELISTED_USERS" {
    set_repo_context "myorg/myrepo"
    WHITELISTED_USERS="trusted1,trusted2"
    make_stub gh 'printf ""'
    local result
    result=$(get_trusted_logins)
    printf '%s' "${result}" | jq -e 'index("trusted1") != null' > /dev/null
    printf '%s' "${result}" | jq -e 'index("trusted2") != null' > /dev/null
}

@test "get_trusted_logins trims spaces from WHITELISTED_USERS entries" {
    set_repo_context "myorg/myrepo"
    WHITELISTED_USERS=" spaced1 , spaced2 "
    make_stub gh 'printf ""'
    local result
    result=$(get_trusted_logins)
    printf '%s' "${result}" | jq -e 'index("spaced1") != null' > /dev/null
    printf '%s' "${result}" | jq -e 'index("spaced2") != null' > /dev/null
}

@test "get_trusted_logins fails closed (does not fall back to a shrunken list) when GitHub API always fails (#1094)" {
    set_repo_context "myorg/myrepo"
    WHITELISTED_USERS=""
    GH_COLLABORATORS_RETRY_DELAY_SECS=0
    make_stub gh 'exit 1'
    run get_trusted_logins
    [ "${status}" -ne 0 ]
    [ -z "${_TRUSTED_LOGINS_JSON}" ]
}

@test "get_trusted_logins retries GH_COLLABORATORS_RETRY_ATTEMPTS times before giving up (#1094)" {
    set_repo_context "myorg/myrepo"
    WHITELISTED_USERS=""
    GH_COLLABORATORS_RETRY_ATTEMPTS=3
    GH_COLLABORATORS_RETRY_DELAY_SECS=0
    local call_log="${TEST_TMP}/gh_calls"
    make_stub gh "printf 'called\n' >> '${call_log}'; exit 1"
    run get_trusted_logins
    [ "${status}" -ne 0 ]
    [ "$(wc -l < "${call_log}")" -eq 3 ]
}

@test "get_trusted_logins succeeds after a transient failure on an earlier attempt (#1094)" {
    set_repo_context "myorg/myrepo"
    WHITELISTED_USERS=""
    GH_COLLABORATORS_RETRY_DELAY_SECS=0
    local call_log="${TEST_TMP}/gh_calls"
    make_stub gh "printf 'called\n' >> '${call_log}'; if [ \$(wc -l < '${call_log}') -lt 2 ]; then exit 1; fi; printf 'collab1\n'"
    local result
    result=$(get_trusted_logins)
    printf '%s' "${result}" | jq -e 'index("collab1") != null' > /dev/null
}

@test "get_trusted_logins passes --paginate to the collaborators API call (#1094)" {
    set_repo_context "myorg/myrepo"
    WHITELISTED_USERS=""
    export ARGS_LOG="${TEST_TMP}/gh_args"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "${ARGS_LOG}"; exit 0'
    get_trusted_logins > /dev/null
    grep -q -- '--paginate' "${ARGS_LOG}"
}

@test "get_trusted_logins does not cache a failed fetch, so the next call retries (#1094)" {
    set_repo_context "myorg/myrepo"
    WHITELISTED_USERS=""
    GH_COLLABORATORS_RETRY_DELAY_SECS=0
    local call_log="${TEST_TMP}/gh_calls"
    make_stub gh "printf 'called\n' >> '${call_log}'; exit 1"
    run get_trusted_logins
    [ "${status}" -ne 0 ]
    local first_calls
    first_calls=$(wc -l < "${call_log}")
    run get_trusted_logins
    [ "${status}" -ne 0 ]
    [ "$(wc -l < "${call_log}")" -gt "${first_calls}" ]
}

@test "get_trusted_logins deduplicates logins when OWNER appears as a collaborator" {
    set_repo_context "myorg/myrepo"
    WHITELISTED_USERS=""
    make_stub gh 'printf "myorg\ncollab1\n"'
    local result
    result=$(get_trusted_logins)
    local count
    count=$(printf '%s' "${result}" | jq '[.[] | select(. == "myorg")] | length')
    [ "${count}" = "1" ]
}

@test "get_trusted_logins caches result so GitHub API is called only once per repo context" {
    set_repo_context "myorg/myrepo"
    WHITELISTED_USERS=""
    local call_log="${TEST_TMP}/gh_calls"
    make_stub gh "printf 'called\n' >> '${call_log}'; printf 'collab1\n'"

    _TRUSTED_LOGINS_JSON=""
    get_trusted_logins > /dev/null
    local first_calls
    first_calls=$(wc -l < "${call_log}" 2>/dev/null || printf '0')

    get_trusted_logins > /dev/null
    local second_calls
    second_calls=$(wc -l < "${call_log}" 2>/dev/null || printf '0')

    [ "${first_calls}" = "${second_calls}" ]
}

@test "compute_issue_fingerprint passes trusted logins from get_trusted_logins to fingerprint_issue_json" {
    local captured_trusted="none"
    fetch_issue_json() { printf '{"title":"T","body":"B","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    get_trusted_logins() { printf '["testowner"]\n'; }
    fingerprint_issue_json() { captured_trusted="${2:-missing}"; printf 'test-fp\n'; }
    compute_issue_fingerprint 42
    [ "${captured_trusted}" = '["testowner"]' ]
}

@test "compute_pr_fingerprint passes trusted logins from get_trusted_logins to fingerprint_pr_json" {
    local captured_trusted="none"
    fetch_pr_json() { printf '{"title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}\n'; }
    get_trusted_logins() { printf '["testowner"]\n'; }
    fetch_pr_review_comments() { printf '[]\n'; }
    fingerprint_pr_json() { captured_trusted="${2:-missing}"; printf 'test-fp\n'; }
    compute_pr_fingerprint 5
    [ "${captured_trusted}" = '["testowner"]' ]
}

@test "compute_pr_fingerprint passes inline review comments from fetch_pr_review_comments to fingerprint_pr_json (#1127)" {
    local captured_review_comments="none"
    fetch_pr_json() { printf '{"title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}\n'; }
    get_trusted_logins() { printf '["testowner"]\n'; }
    fetch_pr_review_comments() { printf '[{"user":{"login":"testowner"},"body":"Why this change?","updated_at":"2024-01-01T00:00:00Z"}]\n'; }
    fingerprint_pr_json() { captured_review_comments="${3:-missing}"; printf 'test-fp\n'; }
    compute_pr_fingerprint 5
    printf '%s' "${captured_review_comments}" | jq -e '.[0].body == "Why this change?"' > /dev/null
}

@test "compute_pr_fingerprint returns non-zero without calling fingerprint_pr_json when fetch_pr_review_comments fails (#1127)" {
    fetch_pr_json() { printf '{"title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}\n'; }
    get_trusted_logins() { printf '["testowner"]\n'; }
    fetch_pr_review_comments() { return 1; }
    fingerprint_pr_json() { printf 'called\n' >> "${TEST_TMP}/fp_called"; printf 'test-fp\n'; }
    run compute_pr_fingerprint 5
    [ "${status}" -ne 0 ]
    [ ! -f "${TEST_TMP}/fp_called" ]
}

@test "compute_issue_fingerprint passes the item's board plan-approval status to fingerprint_issue_json (#1204)" {
    local captured_plan_approved="none"
    _WF_PROJECT_ID="PVT_test"
    REPO_FULL="owner/repo"
    fetch_issue_json() { printf '{"title":"T","body":"B","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    get_trusted_logins() { printf '["testowner"]\n'; }
    fetch_board_approved_items() { _WF_APPROVED_ITEMS["owner/repo/42"]=1; }
    fingerprint_issue_json() { captured_plan_approved="${3:-missing}"; printf 'test-fp\n'; }
    compute_issue_fingerprint 42
    [ "${captured_plan_approved}" = "true" ]
}

@test "compute_issue_fingerprint passes plan_approved=false when the item is not in _WF_APPROVED_ITEMS (#1204)" {
    local captured_plan_approved="none"
    _WF_PROJECT_ID="PVT_test"
    REPO_FULL="owner/repo"
    fetch_issue_json() { printf '{"title":"T","body":"B","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    get_trusted_logins() { printf '["testowner"]\n'; }
    fetch_board_approved_items() { return 0; }
    fingerprint_issue_json() { captured_plan_approved="${3:-missing}"; printf 'test-fp\n'; }
    compute_issue_fingerprint 42
    [ "${captured_plan_approved}" = "false" ]
}

@test "compute_issue_fingerprint returns non-zero without calling fingerprint_issue_json when get_trusted_logins fails (#1094)" {
    fetch_issue_json() { printf '{"title":"T","body":"B","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    get_trusted_logins() { return 1; }
    fingerprint_issue_json() { printf 'called\n' >> "${TEST_TMP}/fp_called"; printf 'test-fp\n'; }
    run compute_issue_fingerprint 42
    [ "${status}" -ne 0 ]
    [ ! -f "${TEST_TMP}/fp_called" ]
}

@test "compute_pr_fingerprint returns non-zero without calling fingerprint_pr_json when get_trusted_logins fails (#1094)" {
    fetch_pr_json() { printf '{"title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}\n'; }
    get_trusted_logins() { return 1; }
    fingerprint_pr_json() { printf 'called\n' >> "${TEST_TMP}/fp_called"; printf 'test-fp\n'; }
    run compute_pr_fingerprint 5
    [ "${status}" -ne 0 ]
    [ ! -f "${TEST_TMP}/fp_called" ]
}

# --- fetch_all_priorities -----------------------------------------------------

@test "fetch_all_priorities returns all open and draft non-on-hold items in API order" {
    _GH_ME="testuser"
    make_stub curl 'printf '"'"'{"priorities":[
        {"id":3,"itemType":"Issue","repository":"org/repo","status":"Open","isOnHold":false,"priority":3},
        {"id":1,"itemType":"Issue","repository":"org/repo","status":"Open","isOnHold":false,"priority":1},
        {"id":2,"itemType":"PullRequest","repository":"org/repo","status":"Draft","isOnHold":false,"priority":2},
        {"id":4,"itemType":"Issue","repository":"org/repo","status":"Closed","isOnHold":false,"priority":4},
        {"id":5,"itemType":"Issue","repository":"org/repo","status":"Open","isOnHold":true,"priority":0}
    ]}\n'"'"

    run fetch_all_priorities
    [ "${status}" -eq 0 ]
    # The 3 open/draft non-on-hold items appear in API order; Closed and on-hold are excluded
    local ids
    ids=$(printf '%s' "${output}" | jq -r '.[].id')
    [ "${ids}" = "$(printf '3\n1\n2')" ]
}

@test "fetch_all_priorities includes Draft items" {
    _GH_ME="testuser"
    make_stub curl 'printf '"'"'{"priorities":[
        {"id":1,"itemType":"PullRequest","repository":"org/repo","status":"Draft","isOnHold":false,"priority":1},
        {"id":2,"itemType":"PullRequest","repository":"org/repo","status":"Open","isOnHold":false,"priority":2}
    ]}\n'"'"

    run fetch_all_priorities
    [ "${status}" -eq 0 ]
    local ids
    ids=$(printf '%s' "${output}" | jq -r '.[].id')
    [ "${ids}" = "$(printf '1\n2')" ]
}

@test "fetch_all_priorities returns empty array when no open items exist" {
    _GH_ME="testuser"
    make_stub curl 'printf '"'"'{"priorities":[]}\n'"'"
    run fetch_all_priorities
    [ "${status}" -eq 0 ]
    [ "${output}" = "[]" ]
}

@test "fetch_all_priorities includes items from multiple repositories" {
    _GH_ME="testuser"
    make_stub curl 'printf '"'"'{"priorities":[
        {"id":10,"itemType":"Issue","repository":"org/repoA","status":"Open","isOnHold":false,"priority":1},
        {"id":20,"itemType":"Issue","repository":"org/repoB","status":"Open","isOnHold":false,"priority":2}
    ]}\n'"'"

    run fetch_all_priorities
    [ "${status}" -eq 0 ]
    local repos
    repos=$(printf '%s' "${output}" | jq -r '.[].repository')
    [[ "${repos}" == *"org/repoA"* ]]
    [[ "${repos}" == *"org/repoB"* ]]
}

@test "fetch_all_priorities retries and succeeds after a transient curl failure (#1089)" {
    _GH_ME="testuser"
    PRIORITIES_FETCH_RETRY_ATTEMPTS=3
    PRIORITIES_FETCH_RETRY_DELAY_SECS=0
    # shellcheck disable=SC2016  # $n/$(...) are intentionally literal — evaluated inside the stub at run time
    make_stub curl 'n=$(cat "'"${TEST_TMP}"'/curlcount" 2>/dev/null || echo 0); n=$((n+1)); echo "$n" > "'"${TEST_TMP}"'/curlcount"; [ "$n" -lt 2 ] && exit 1; printf "{\"priorities\":[]}\n"'

    run fetch_all_priorities
    [ "${status}" -eq 0 ]
    [ "${output}" = "[]" ]
}

@test "fetch_all_priorities returns 1 without dying after exhausting retries on a persistent curl failure (#1089)" {
    _GH_ME="testuser"
    PRIORITIES_FETCH_RETRY_ATTEMPTS=2
    PRIORITIES_FETCH_RETRY_DELAY_SECS=0
    make_stub curl 'exit 1'

    run fetch_all_priorities
    [ "${status}" -eq 1 ]
}

@test "fetch_all_priorities returns 2 (not 1) without dying when the response is not valid JSON (#1089, #1171)" {
    _GH_ME="testuser"
    PRIORITIES_FETCH_RETRY_ATTEMPTS=1
    PRIORITIES_FETCH_RETRY_DELAY_SECS=0
    make_stub curl 'printf "not json"'

    run fetch_all_priorities
    [ "${status}" -eq 2 ]
}

@test "fetch_all_priorities sends the resolved GitHub login as the user query parameter (#1570)" {
    unset _GH_ME
    tool_stub_answer 0 octocat github whoami
    make_stub curl 'printf "%s\n" "$*" >> "'"${TEST_TMP}"'/curl_args"; printf "{\"priorities\":[]}\n"'

    run fetch_all_priorities
    [ "${status}" -eq 0 ]
    [ "${output}" = "[]" ]
    grep -qF -- "${PRIORITIES_URL}?user=octocat" "${TEST_TMP}/curl_args"
}

@test "fetch_all_priorities URL-encodes special characters in the user query parameter (#1570)" {
    _GH_ME='a b&c/d+e?f'
    make_stub curl 'printf "%s\n" "$*" >> "'"${TEST_TMP}"'/curl_args"; printf "{\"priorities\":[]}\n"'

    run fetch_all_priorities
    [ "${status}" -eq 0 ]
    grep -qF -- "${PRIORITIES_URL}?user=a%20b%26c%2Fd%2Be%3Ff" "${TEST_TMP}/curl_args"
}

@test "fetch_all_priorities fetches without the user query parameter when the login cannot be resolved (#1570)" {
    unset _GH_ME
    GH_USER_RETRY_ATTEMPTS=1
    GH_USER_RETRY_DELAY_SECS=0
    tool_stub_answer 1 "" github whoami
    make_stub curl 'printf "%s\n" "$*" >> "'"${TEST_TMP}"'/curl_args"; printf "{\"priorities\":[]}\n"'

    run fetch_all_priorities
    [ "${status}" -eq 0 ]
    [ "${output##*$'\n'}" = "[]" ]
    [[ "$(cat "${TEST_TMP}/curl_args")" == *" ${PRIORITIES_URL}" ]]
    [[ "$(cat "${TEST_TMP}/curl_args")" != *"user="* ]]
}

@test "fetch_all_priorities still returns 1 with the user query parameter set on a persistent curl failure (#1570)" {
    _GH_ME="testuser"
    PRIORITIES_FETCH_RETRY_ATTEMPTS=2
    PRIORITIES_FETCH_RETRY_DELAY_SECS=0
    make_stub curl 'exit 1'

    run fetch_all_priorities
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"Failed to fetch priorities from ${PRIORITIES_URL}?user=testuser after 2 attempt(s)"* ]]
}

@test "fetch_all_priorities still returns 2 with the user query parameter set when the response is not valid JSON (#1570)" {
    _GH_ME="testuser"
    PRIORITIES_FETCH_RETRY_ATTEMPTS=1
    PRIORITIES_FETCH_RETRY_DELAY_SECS=0
    make_stub curl 'printf "not json"'

    run fetch_all_priorities
    [ "${status}" -eq 2 ]
    [[ "${output}" == *"Failed to parse priorities JSON from ${PRIORITIES_URL}?user=testuser"* ]]
}

@test "fetch_all_priorities still returns 1 without the user query parameter when the login cannot be resolved (#1570)" {
    unset _GH_ME
    GH_USER_RETRY_ATTEMPTS=1
    GH_USER_RETRY_DELAY_SECS=0
    PRIORITIES_FETCH_RETRY_ATTEMPTS=1
    PRIORITIES_FETCH_RETRY_DELAY_SECS=0
    tool_stub_answer 1 "" github whoami
    make_stub curl 'exit 1'

    run fetch_all_priorities
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"Failed to fetch priorities from ${PRIORITIES_URL} after 1 attempt(s)"* ]]
}

# --- find_open_nonblocked_pr_for_repo -----------------------------------------
# The tool lists the agent's and the PR create bot's open PRs (github own-open-prs, which leaves out a
# Blocked one unless asked) and reads each candidate's commit authors (github pr-commit-authors); the
# commits-have-author-identity predicate says whether the agent wrote one. Which PRs the list keeps
# is the tool's own logic, tested in src/ (GitHubParityTests, ownOpenPullRequests).

# stub_own_open_prs <numbers>: the tool lists <numbers> (one a line) as the agent's open PRs.
stub_own_open_prs() {
    tool_stub_answer 0 "$1" github own-open-prs
}

# stub_pr_commit_authors <pr> <json>: the tool reads <json> as PR <pr>'s commit authors in org/repo.
stub_pr_commit_authors() {
    tool_stub_answer 0 "$2" github pr-commit-authors --repo org/repo --pr "$1"
}

@test "find_open_nonblocked_pr_for_repo returns the first listed PR with a bot-authored commit (#1131)" {
    tool_stub_answer 0 "" predicate commits-have-author-identity
    _GH_ME="testuser"
    stub_own_open_prs $'42\n99'
    stub_pr_commit_authors 42 '{"commits":[{"authors":[{"login":"testuser"}]}]}'
    run find_open_nonblocked_pr_for_repo "org/repo"
    [ "${status}" -eq 0 ]
    [ "${output}" = "42" ]
    [ "$(tool_stub_call_count github own-open-prs --repo org/repo --me testuser --creator prpixie --include-blocked false)" -eq 1 ]
    [ "$(tool_stub_call_count github pr-commit-authors)" -eq 1 ]
}

@test "find_open_nonblocked_pr_for_repo asks the tool to keep Blocked PRs when include_blocked is true (#1463)" {
    tool_stub_answer 0 "" predicate commits-have-author-identity
    _GH_ME="testuser"
    stub_own_open_prs 7
    stub_pr_commit_authors 7 '{"commits":[{"authors":[{"login":"testuser"}]}]}'
    run find_open_nonblocked_pr_for_repo "org/repo" true
    [ "${status}" -eq 0 ]
    [ "${output}" = "7" ]
    [ "$(tool_stub_call_count github own-open-prs --repo org/repo --me testuser --creator prpixie --include-blocked true)" -eq 1 ]
}

@test "find_open_nonblocked_pr_for_repo skips a candidate with no bot-authored commits and returns the next (#1131)" {
    tool_stub_answer_once 3 "" predicate commits-have-author-identity
    tool_stub_answer_once 0 "" predicate commits-have-author-identity
    _GH_ME="testuser"
    stub_own_open_prs $'42\n50'
    stub_pr_commit_authors 42 '{"commits":[{"authors":[{"login":"humanuser"}]}]}'
    stub_pr_commit_authors 50 '{"commits":[{"authors":[{"login":"testuser"}]}]}'
    run --separate-stderr find_open_nonblocked_pr_for_repo "org/repo"
    [ "${status}" -eq 0 ]
    [ "${output}" = "50" ]
    # shellcheck disable=SC2154  # stderr is set by run --separate-stderr
    [[ "${stderr}" == *"treating as human-driven"* ]]
}

@test "find_open_nonblocked_pr_for_repo returns empty when the only candidate has no bot-authored commits (#1131)" {
    _GH_ME="testuser"
    stub_own_open_prs 42
    stub_pr_commit_authors 42 '{"commits":[{"authors":[{"login":"humanuser"}]}]}'
    run --separate-stderr find_open_nonblocked_pr_for_repo "org/repo"
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    # shellcheck disable=SC2154  # stderr is set by run --separate-stderr
    [[ "${stderr}" == *"treating as human-driven"* ]]
}

@test "find_open_nonblocked_pr_for_repo returns 1 when the commits fetch fails (#1131)" {
    _GH_ME="testuser"
    GH_ITEM_FETCH_RETRY_ATTEMPTS=1
    GH_ITEM_FETCH_RETRY_DELAY_SECS=0
    stub_own_open_prs 42
    tool_stub_answer 1 "" github pr-commit-authors
    run find_open_nonblocked_pr_for_repo "org/repo"
    [ "${status}" -ne 0 ]
}

@test "find_open_nonblocked_pr_for_repo scans past a broken candidate to a healthy bot PR (#1134)" {
    tool_stub_answer 0 "" predicate commits-have-author-identity
    _GH_ME="testuser"
    GH_ITEM_FETCH_RETRY_ATTEMPTS=1
    GH_ITEM_FETCH_RETRY_DELAY_SECS=0
    stub_own_open_prs $'7\n9'
    # PR 7's commits read always fails; PR 9 is healthy and bot-driven.
    tool_stub_answer 1 "" github pr-commit-authors --repo org/repo --pr 7
    stub_pr_commit_authors 9 '{"commits":[{"authors":[{"login":"testuser"}]}]}'
    run find_open_nonblocked_pr_for_repo "org/repo"
    [ "${status}" -eq 0 ]
    # stderr carries the "continuing scan" warning for PR 7; the selected PR is the last line.
    [[ "${output}" == *"continuing scan"* ]]
    [ "${lines[-1]}" = "9" ]
}

@test "find_open_nonblocked_pr_for_repo returns empty when the tool lists no PR" {
    _GH_ME="testuser"
    stub_own_open_prs ""
    run find_open_nonblocked_pr_for_repo "org/repo"
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ "$(tool_stub_call_count github pr-commit-authors)" -eq 0 ]
}

@test "find_open_nonblocked_pr_for_repo returns 1 when the PR list cannot be read" {
    _GH_ME="testuser"
    tool_stub_answer 1 "" github own-open-prs
    run find_open_nonblocked_pr_for_repo "org/repo"
    [ "${status}" -ne 0 ]
}

# --- pr_has_bot_authored_commit (#1131) ----------------------------------------
# Which commits count as the agent's (login, co-author, the GIT_USER_EMAIL fallback and its spoofing
# guards, #1294) is the commits-have-author-identity predicate's logic, tested in src/ against
# test/fixtures/predicates-parity.json. These tests check what bash hands it and does with the answer.

@test "pr_has_bot_authored_commit returns 0 when the predicate finds the agent's identity in the PR's commits" {
    tool_stub_answer 0 "" predicate commits-have-author-identity
    _GH_ME="testuser"
    GIT_USER_EMAIL="bot@example.com"
    stub_pr_commit_authors 5 '{"commits":[{"authors":[{"login":"testuser","email":""}]}]}'
    run pr_has_bot_authored_commit "org/repo" 5
    [ "${status}" -eq 0 ]
    local n
    n=$(tool_stub_calls | wc -l)
    [ "$(tool_stub_calls | tail -n 1)" = "predicate commits-have-author-identity --me testuser --email bot@example.com" ]
    [ "$(tool_stub_stdin "${n}")" = '{"commits":[{"authors":[{"login":"testuser","email":""}]}]}' ]
}

@test "pr_has_bot_authored_commit returns 1 when the predicate does not find the agent's identity" {
    _GH_ME="testuser"
    stub_pr_commit_authors 5 '{"commits":[{"authors":[{"login":"humanuser"}]}]}'
    run pr_has_bot_authored_commit "org/repo" 5
    [ "${status}" -eq 1 ]
    [ "$(tool_stub_call_count predicate commits-have-author-identity)" -eq 1 ]
}

@test "pr_has_bot_authored_commit returns 2 when the commits cannot be read after retries" {
    _GH_ME="testuser"
    GH_ITEM_FETCH_RETRY_ATTEMPTS=2
    GH_ITEM_FETCH_RETRY_DELAY_SECS=0
    tool_stub_answer 1 "" github pr-commit-authors
    run pr_has_bot_authored_commit "org/repo" 5
    [ "${status}" -eq 2 ]
    [ "$(tool_stub_call_count github pr-commit-authors --repo org/repo --pr 5)" -eq 2 ]
    [ "$(tool_stub_call_count predicate)" -eq 0 ]
}

@test "pr_has_bot_authored_commit returns 2, without reading the commits, when the identity cannot be resolved (#1517)" {
    # With no identity every commit would look human-authored, so this is a failure to classify.
    _GH_ME=""
    GH_USER_RETRY_ATTEMPTS=1
    GH_USER_RETRY_DELAY_SECS=0
    tool_stub_answer 1 "" github whoami
    run pr_has_bot_authored_commit "org/repo" 5
    [ "${status}" -eq 2 ]
    [ "$(tool_stub_call_count github pr-commit-authors)" -eq 0 ]
}

# --- find_human_taken_over_pr_for_issue (#1131) --------------------------------

# Answers the takeover lookup's tool reads: `github open-prs-closing-issues` prints $1 (every open PR
# with its author, closing references and branch name, in one call) and `github pr-commit-authors` for
# PR 42 prints $2. The repo's trusted logins are cached as the owner and one collaborator.
stub_open_prs_and_commits() {
    _GH_ME="testuser"
    _TRUSTED_LOGINS_JSON='["credfeto","humanuser"]'
    tool_stub_answer 0 "$1" github open-prs-closing-issues
    tool_stub_answer 0 "$2" github pr-commit-authors --repo "${REPO_FULL}" --pr 42
}

@test "find_human_taken_over_pr_for_issue returns the bot's PR that closes the issue when a human took it over" {
    stub_open_prs_and_commits '[{"number":42,"author":{"login":"testuser"},"closingIssuesReferences":[{"number":164}],"headRefName":"feature/164-x"}]' '{"commits":[{"authors":[{"login":"humanuser"}]}]}'
    run find_human_taken_over_pr_for_issue 164
    [ "${status}" -eq 0 ]
    [ "${output}" = "42" ]
}

@test "find_human_taken_over_pr_for_issue returns a PR opened by the PR create bot that a human took over (#1517)" {
    stub_open_prs_and_commits '[{"number":42,"author":{"login":"prpixie"},"closingIssuesReferences":[{"number":164}],"headRefName":"feature/164-x"}]' '{"commits":[{"authors":[{"login":"credfeto"}]}]}'
    run find_human_taken_over_pr_for_issue 164
    [ "${status}" -eq 0 ]
    [ "${output}" = "42" ]
}

@test "find_human_taken_over_pr_for_issue returns a PR that a trusted person opened for the issue (#1517)" {
    stub_open_prs_and_commits '[{"number":42,"author":{"login":"credfeto"},"closingIssuesReferences":[{"number":164}],"headRefName":"feature/164-x"}]' '{"commits":[{"authors":[{"login":"credfeto"}]}]}'
    run find_human_taken_over_pr_for_issue 164
    [ "${status}" -eq 0 ]
    [ "${output}" = "42" ]
}

@test "find_human_taken_over_pr_for_issue ignores a stranger's PR that says it closes the issue (#1517)" {
    # Anyone who can open a PR could otherwise park the issue for good by writing "Closes #164".
    stub_open_prs_and_commits '[{"number":42,"author":{"login":"stranger"},"closingIssuesReferences":[{"number":164}],"headRefName":"feature/164-x"}]' '{"commits":[{"authors":[{"login":"stranger"}]}]}'
    run find_human_taken_over_pr_for_issue 164
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
}

@test "find_human_taken_over_pr_for_issue ignores a stranger's PR whose branch name carries the issue number (#1517)" {
    # The branch name of a fork PR is the forker's choice, so it must not park an issue either.
    stub_open_prs_and_commits '[{"number":42,"author":{"login":"stranger"},"closingIssuesReferences":[],"headRefName":"x/164-foo"}]' '{"commits":[{"authors":[{"login":"stranger"}]}]}'
    run find_human_taken_over_pr_for_issue 164
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
}

@test "find_human_taken_over_pr_for_issue asks for every open PR in one call (#1517)" {
    _GH_ME="testuser"
    _TRUSTED_LOGINS_JSON='["credfeto"]'
    tool_stub_answer 0 "[]" github open-prs-closing-issues
    run find_human_taken_over_pr_for_issue 164
    [ "${status}" -eq 1 ]
    [ "$(tool_stub_calls)" = "github open-prs-closing-issues --repo ${REPO_FULL}" ]
}

@test "find_human_taken_over_pr_for_issue scans past PRs for other issues to the one that owns this issue (#1517)" {
    stub_open_prs_and_commits '[{"number":7,"author":{"login":"credfeto"},"closingIssuesReferences":[{"number":5}],"headRefName":"feature/5-y"},{"number":42,"author":{"login":"credfeto"},"closingIssuesReferences":[{"number":164}],"headRefName":"feature/164-x"}]' '{"commits":[{"authors":[{"login":"humanuser"}]}]}'
    run find_human_taken_over_pr_for_issue 164
    [ "${status}" -eq 0 ]
    [ "${output}" = "42" ]
}

@test "find_human_taken_over_pr_for_issue returns 1 for a PR unrelated to the issue (#1517)" {
    stub_open_prs_and_commits '[{"number":42,"author":{"login":"credfeto"},"closingIssuesReferences":[],"headRefName":"fix/other-thing"}]' '{"commits":[{"authors":[{"login":"humanuser"}]}]}'
    run find_human_taken_over_pr_for_issue 164
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
}

@test "find_human_taken_over_pr_for_issue returns 1 for a PR that has the AI agent's commits" {
    tool_stub_answer 0 "" predicate commits-have-author-identity
    stub_open_prs_and_commits '[{"number":42,"author":{"login":"prpixie"},"closingIssuesReferences":[{"number":164}],"headRefName":"feature/164-x"}]' '{"commits":[{"authors":[{"login":"testuser"}]}]}'
    run find_human_taken_over_pr_for_issue 164
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
}

@test "find_human_taken_over_pr_for_issue returns 1 when the PR closes a different issue" {
    stub_open_prs_and_commits '[{"number":42,"author":{"login":"credfeto"},"closingIssuesReferences":[{"number":164}],"headRefName":"feature/164-x"}]' '{"commits":[{"authors":[{"login":"humanuser"}]}]}'
    run find_human_taken_over_pr_for_issue 99
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
}

@test "find_human_taken_over_pr_for_issue still sees a Blocked taken-over PR (#1134)" {
    # Tagging a taken-over PR adds Blocked; the stand-off must not go blind because of it,
    # or a reopened issue would get duplicate work.
    stub_open_prs_and_commits '[{"number":42,"author":{"login":"testuser"},"labels":[{"name":"Blocked"}],"closingIssuesReferences":[{"number":164}],"headRefName":"feature/164-x"}]' '{"commits":[{"authors":[{"login":"humanuser"}]}]}'
    run find_human_taken_over_pr_for_issue 164
    [ "${status}" -eq 0 ]
    [ "${output}" = "42" ]
}

@test "find_human_taken_over_pr_for_issue returns 2 when the PR list fetch fails" {
    _GH_ME="testuser"
    _TRUSTED_LOGINS_JSON='["credfeto"]'
    tool_stub_answer 1 "" github open-prs-closing-issues
    run find_human_taken_over_pr_for_issue 164
    [ "${status}" -eq 2 ]
}

@test "find_human_taken_over_pr_for_issue returns 2 when the identity cannot be resolved (#1517)" {
    _GH_ME=""
    GH_USER_RETRY_ATTEMPTS=1
    GH_USER_RETRY_DELAY_SECS=0
    _TRUSTED_LOGINS_JSON='["credfeto"]'
    tool_stub_answer 1 "" github whoami
    run find_human_taken_over_pr_for_issue 164
    [ "${status}" -eq 2 ]
}

@test "find_human_taken_over_pr_for_issue returns 2 when the trusted logins cannot be fetched (#1517)" {
    _GH_ME="testuser"
    _TRUSTED_LOGINS_JSON=""
    GH_COLLABORATORS_RETRY_ATTEMPTS=1
    GH_COLLABORATORS_RETRY_DELAY_SECS=0
    set_repo_context "org/repo"
    make_stub gh 'exit 1'
    run find_human_taken_over_pr_for_issue 164
    [ "${status}" -eq 2 ]
}

@test "find_human_taken_over_pr_for_issue returns 2 when the commits of the PR that owns the issue cannot be read (#1134)" {
    _GH_ME="testuser"
    _TRUSTED_LOGINS_JSON='["credfeto"]'
    GH_ITEM_FETCH_RETRY_ATTEMPTS=1
    GH_ITEM_FETCH_RETRY_DELAY_SECS=0
    tool_stub_answer 0 '[{"number":42,"author":{"login":"credfeto"},"closingIssuesReferences":[{"number":164}],"headRefName":"feature/164-x"}]' github open-prs-closing-issues
    tool_stub_answer 1 "" github pr-commit-authors
    run find_human_taken_over_pr_for_issue 164
    [ "${status}" -eq 2 ]
}

@test "find_human_taken_over_pr_for_issue falls back to the branch-name convention when the closing reference is gone (#1134)" {
    stub_open_prs_and_commits '[{"number":42,"author":{"login":"testuser"},"closingIssuesReferences":[],"headRefName":"feature/164-buildtest-skip-benchmarks"}]' '{"commits":[{"authors":[{"login":"humanuser"}]}]}'
    run find_human_taken_over_pr_for_issue 164
    [ "${status}" -eq 0 ]
    [ "${output}" = "42" ]
}

@test "find_human_taken_over_pr_for_issue does not match a branch whose issue number merely starts with the target (#1134)" {
    stub_open_prs_and_commits '[{"number":42,"author":{"login":"testuser"},"closingIssuesReferences":[],"headRefName":"feature/1640-other-work"}]' '{"commits":[{"authors":[{"login":"humanuser"}]}]}'
    run find_human_taken_over_pr_for_issue 164
    [ "${status}" -eq 1 ]
}

@test "find_human_taken_over_pr_for_issue lets explicit closing references beat a stale branch name (#1134)" {
    # PR was retargeted to issue 264 (body edited) but still lives on branch fix/164-foo:
    # querying 164 must NOT match - the explicit reference wins over the branch convention.
    stub_open_prs_and_commits '[{"number":42,"author":{"login":"testuser"},"closingIssuesReferences":[{"number":264}],"headRefName":"fix/164-foo"}]' '{"commits":[{"authors":[{"login":"humanuser"}]}]}'
    run find_human_taken_over_pr_for_issue 164
    [ "${status}" -eq 1 ]
}

@test "list_bot_created_open_prs prints the tool's list, asked with the agent's login and the PR create bot (#1517, #252)" {
    _GH_ME="testuser"
    tool_stub_answer 0 $'1\n2' github own-open-prs
    run list_bot_created_open_prs "org/repo" false
    [ "${status}" -eq 0 ]
    [ "${output}" = $'1\n2' ]
    [ "$(tool_stub_calls)" = "github own-open-prs --repo org/repo --me testuser --creator prpixie --include-blocked false" ]
}

@test "list_bot_created_open_prs passes include_blocked on and fails when the list cannot be read (#1517, #252)" {
    _GH_ME="testuser"
    tool_stub_answer 0 2 github own-open-prs
    run list_bot_created_open_prs "org/repo" true
    [ "${status}" -eq 0 ]
    [ "${output}" = "2" ]
    [ "$(tool_stub_call_count github own-open-prs --repo org/repo --me testuser --creator prpixie --include-blocked true)" -eq 1 ]
    tool_stub_answer 1 "" github own-open-prs
    run list_bot_created_open_prs "org/repo" false
    [ "${status}" -ne 0 ]
}

@test "PR_CREATOR_LOGIN defaults to prpixie, can be overridden, and falls back to the default when invalid (#1517)" {
    [ "${PR_CREATOR_LOGIN}" = "prpixie" ]
    run bash -c 'PR_CREATOR_LOGIN=some-bot; BASEDIR=/x; source "$1"; printf "%s" "${PR_CREATOR_LOGIN}"' _ "${REPO_ROOT}/lib/globals"
    [ "${output}" = "some-bot" ]
    run bash -c 'PR_CREATOR_LOGIN="not a login"; BASEDIR=/x; source "$1"; printf "%s" "${PR_CREATOR_LOGIN}"' _ "${REPO_ROOT}/lib/globals"
    [ "${output}" = "prpixie" ]
    # The forms gh reports an author in are accepted: an app slug, an Enterprise Managed User login.
    run bash -c 'PR_CREATOR_LOGIN=app/some-bot; BASEDIR=/x; source "$1"; printf "%s" "${PR_CREATOR_LOGIN}"' _ "${REPO_ROOT}/lib/globals"
    [ "${output}" = "app/some-bot" ]
    run bash -c 'PR_CREATOR_LOGIN=Some_Bot; BASEDIR=/x; source "$1"; printf "%s" "${PR_CREATOR_LOGIN}"' _ "${REPO_ROOT}/lib/globals"
    [ "${output}" = "Some_Bot" ]
}

@test "pr_is_human_driven compares the PR author without regard to case (#1517)" {
    _GH_ME="testuser"
    run pr_is_human_driven '{"labels":[],"author":{"login":"PrPixie"},"commits":[{"authors":[{"login":"credfeto"}]}]}' '["credfeto"]'
    [ "${status}" -eq 0 ]
}

@test "list_bot_created_open_prs follows an overridden PR_CREATOR_LOGIN (#1517)" {
    _GH_ME="testuser"
    PR_CREATOR_LOGIN="other-bot"
    tool_stub_answer 0 3 github own-open-prs
    run list_bot_created_open_prs "org/repo" false
    [ "${output}" = "3" ]
    [ "$(tool_stub_calls)" = "github own-open-prs --repo org/repo --me testuser --creator other-bot --include-blocked false" ]
}

# --- tag_pr_closed_issue result contract (#1134) --------------------------------

@test "tag_pr_closed_issue returns 0 when at least one gh action lands" {
    make_stub gh 'case "$*" in *"pr comment"*) exit 0 ;; *) exit 1 ;; esac'
    run tag_pr_closed_issue 42 164
    [ "${status}" -eq 0 ]
}

@test "tag_pr_closed_issue returns 1 when every gh action fails" {
    make_stub gh 'exit 1'
    run tag_pr_closed_issue 42 164
    [ "${status}" -eq 1 ]
}

@test "tag_pr_closed_issue still tags a PR that is already Blocked for an unrelated reason (#1103 review)" {
    # tag_pr_closed_issue itself must not special-case an existing Blocked label — the PR may be
    # blocked for a totally unrelated reason (CI timeout, a human block) and still need the
    # closed-issue investigation comment posted for the first time. Deduplication against
    # repeated calls belongs to the caller (a marker file), not this function.
    local gh_log="${TEST_TMP}/gh.log"
    cat > "${STUB_BIN}/gh" << STUBEOF
#!/usr/bin/env bash
printf '%s\n' "\$*" >> "${gh_log}"
case "\$*" in
    *"pr view"*) printf '{"labels":[{"name":"Blocked"}]}' ;;
    *"pr comment"*) exit 0 ;;
    *) exit 1 ;;
esac
STUBEOF
    chmod +x "${STUB_BIN}/gh"
    run tag_pr_closed_issue 42 164
    [ "${status}" -eq 0 ]
    grep -q "pr comment" "${gh_log}"
}

# --- resolve_resumable_issue_branch (#1262) -------------------------------------

@test "resolve_resumable_issue_branch returns 1 when find_stale_issue_branch finds no candidate" {
    REPO_FULL="org/repo"
    find_stale_issue_branch() { return 1; }
    run resolve_resumable_issue_branch 42
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
}

@test "resolve_resumable_issue_branch returns the branch when no PR covers it" {
    REPO_FULL="org/repo"
    find_stale_issue_branch() { printf 'chore/42-fix\n'; return 0; }
    tool_stub_answer 0 0 github open-pr-count --repo org/repo --head chore/42-fix
    run resolve_resumable_issue_branch 42
    [ "${status}" -eq 0 ]
    [ "${output}" = "chore/42-fix" ]
}

@test "resolve_resumable_issue_branch returns 1 when a PR already covers the candidate branch (#1262)" {
    REPO_FULL="org/repo"
    find_stale_issue_branch() { printf 'chore/42-fix\n'; return 0; }
    tool_stub_answer 0 1 github open-pr-count --repo org/repo --head chore/42-fix
    run resolve_resumable_issue_branch 42
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
}

@test "resolve_resumable_issue_branch returns 1 (fails safe) when the open PR count cannot be read" {
    REPO_FULL="org/repo"
    find_stale_issue_branch() { printf 'chore/42-fix\n'; return 0; }
    tool_stub_answer 1 "" github open-pr-count
    run resolve_resumable_issue_branch 42
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
}

# --- pr_is_human_driven (#1131) -------------------------------------------------
# Operates on the caller's pr_json (author/commits included by fetch_pr_json, #1134) — no gh
# fetch of its own; the stubs below exist only to prove no call happens or to fail resolve_gh_me.

@test "pr_is_human_driven exempts a dependencies-labelled dependency PR even after a trusted human pushed to it" {
    _GH_ME="testuser"
    # No gh call should be needed — everything comes from the passed pr_json.
    make_stub gh 'exit 1'
    run pr_is_human_driven '{"labels":[{"name":"Dependencies"}],"author":{"login":"app/dependabot"},"commits":[{"authors":[{"login":"credfeto"}]}]}' '["credfeto"]'
    [ "${status}" -eq 1 ]
}

@test "pr_is_human_driven exempts customised dependency label variants like 'npm dependencies' (#1134)" {
    _GH_ME="testuser"
    run pr_is_human_driven '{"labels":[{"name":"npm dependencies"}],"author":{"login":"app/dependabot"},"commits":[{"authors":[{"login":"app/dependabot"}]}]}' '["credfeto"]'
    [ "${status}" -eq 1 ]
}

@test "pr_is_human_driven stands off a taken-over bot PR regardless of a dependencies-ish label (#1134)" {
    _GH_ME="testuser"
    # Issue-label sync can put any label on a bot-created PR — a takeover must win over the
    # label exemption (the author check runs first).
    run pr_is_human_driven '{"labels":[{"name":"update-dependencies-major"}],"author":{"login":"testuser"},"commits":[{"authors":[{"login":"credfeto"}]}]}' '["credfeto"]'
    [ "${status}" -eq 0 ]
}

# --- resolve_gh_me (#1085) ----------------------------------------------------

@test "resolve_gh_me sets _GH_ME and returns 0 when the tool reads the login (#1085)" {
    _GH_ME=""
    GH_USER_RETRY_DELAY_SECS=0
    tool_stub_answer 0 testuser github whoami
    run resolve_gh_me
    [ "${status}" -eq 0 ]
    resolve_gh_me
    [ "${_GH_ME}" = "testuser" ]
}

@test "resolve_gh_me short-circuits and returns 0 when _GH_ME is already cached (#1085)" {
    _GH_ME="cacheduser"
    GH_USER_RETRY_DELAY_SECS=0
    run resolve_gh_me
    [ "${status}" -eq 0 ]
    [ -z "$(tool_stub_calls)" ]
}

@test "resolve_gh_me retries and succeeds after a transient failure (#1085)" {
    _GH_ME=""
    GH_USER_RETRY_ATTEMPTS=3
    GH_USER_RETRY_DELAY_SECS=0
    tool_stub_answer_once 1 "" github whoami
    tool_stub_answer 0 testuser github whoami
    resolve_gh_me
    [ "${_GH_ME}" = "testuser" ]
    [ "$(tool_stub_call_count github whoami)" -eq 2 ]
}

@test "resolve_gh_me returns 1 without dying after exhausting retries (#1085)" {
    _GH_ME=""
    GH_USER_RETRY_ATTEMPTS=2
    GH_USER_RETRY_DELAY_SECS=0
    tool_stub_answer 1 "" github whoami
    run resolve_gh_me
    [ "${status}" -ne 0 ]
    [ -z "${_GH_ME}" ]
    [ "$(tool_stub_call_count github whoami)" -eq 2 ]
}

@test "resolve_gh_me refuses an empty login (#1085)" {
    _GH_ME=""
    GH_USER_RETRY_ATTEMPTS=1
    GH_USER_RETRY_DELAY_SECS=0
    tool_stub_answer 0 "" github whoami
    run resolve_gh_me
    [ "${status}" -ne 0 ]
}

@test "find_open_nonblocked_pr_for_repo returns 1 (not fatal) when identity lookup fails (#1085)" {
    _GH_ME=""
    GH_USER_RETRY_ATTEMPTS=1
    GH_USER_RETRY_DELAY_SECS=0
    tool_stub_answer 1 "" github whoami
    run find_open_nonblocked_pr_for_repo "org/repo"
    [ "${status}" -ne 0 ]
}

# --- fetch_pr_json / fetch_issue_json retry (#1090) ---------------------------

@test "fetch_pr_json retries and succeeds after a transient gh failure (#1090)" {
    GH_ITEM_FETCH_RETRY_ATTEMPTS=3
    GH_ITEM_FETCH_RETRY_DELAY_SECS=0
    # shellcheck disable=SC2016  # $n/$(...) are intentionally literal — evaluated inside the stub at run time
    make_stub gh 'n=$(cat "'"${TEST_TMP}"'/ghcount" 2>/dev/null || echo 0); n=$((n+1)); echo "$n" > "'"${TEST_TMP}"'/ghcount"; [ "$n" -lt 2 ] && exit 1; printf "{}\n"'
    run fetch_pr_json 5
    [ "${status}" -eq 0 ]
    [ "${output}" = "{}" ]
}

@test "fetch_pr_json returns 1 without dying after exhausting retries (#1090)" {
    GH_ITEM_FETCH_RETRY_ATTEMPTS=2
    GH_ITEM_FETCH_RETRY_DELAY_SECS=0
    make_stub gh 'exit 1'
    run fetch_pr_json 5
    [ "${status}" -ne 0 ]
}

@test "fetch_issue_json retries and succeeds after a transient gh failure (#1090)" {
    GH_ITEM_FETCH_RETRY_ATTEMPTS=3
    GH_ITEM_FETCH_RETRY_DELAY_SECS=0
    # shellcheck disable=SC2016  # $n/$(...) are intentionally literal — evaluated inside the stub at run time
    make_stub gh 'n=$(cat "'"${TEST_TMP}"'/ghcount" 2>/dev/null || echo 0); n=$((n+1)); echo "$n" > "'"${TEST_TMP}"'/ghcount"; [ "$n" -lt 2 ] && exit 1; printf "{}\n"'
    run fetch_issue_json 5
    [ "${status}" -eq 0 ]
    [ "${output}" = "{}" ]
}

@test "fetch_issue_json returns 1 without dying after exhausting retries (#1090)" {
    GH_ITEM_FETCH_RETRY_ATTEMPTS=2
    GH_ITEM_FETCH_RETRY_DELAY_SECS=0
    make_stub gh 'exit 1'
    run fetch_issue_json 5
    [ "${status}" -ne 0 ]
}

# --- the orchestrator's own comments are not trusted activity -----------------------------------

@test "set_pr_has_unaddressed_comment excludes _GH_ME" {
    tool_stub_answer_once 0 "" predicate pr-latest-trusted-comment-timestamp
    tool_stub_answer_once 0 2026-10-01T12:00:00Z predicate pr-latest-trusted-comment-timestamp
    pr_json='{"comments":[{"author":{"login":"bot"},"createdAt":"2026-10-01T12:00:00Z"}],"reviews":[]}'
    trusted_logins='["credfeto","bot"]'
    pr_review_comments='[]'
    pr_issue_comments='[]'
    save_pr_last_agent_comment_seen 42 "2026-10-01T10:00:00Z"
    _GH_ME="bot"
    set_pr_has_unaddressed_comment 42 || true
    [ "${pr_has_unaddressed_comment}" = "false" ]
    _GH_ME=""
    set_pr_has_unaddressed_comment 42
    [ "${pr_has_unaddressed_comment}" = "true" ]
}

@test "fetch_pr_latest_trusted_comment_timestamp ignores the orchestrator's own newer comment" {
    tool_stub_answer 0 2026-10-01T10:00:00Z predicate pr-latest-trusted-comment-timestamp
    fetch_pr_json() { printf '{"comments":[{"author":{"login":"credfeto"},"createdAt":"2026-10-01T10:00:00Z"},{"author":{"login":"bot"},"createdAt":"2026-10-01T12:00:00Z"}],"reviews":[]}\n'; }
    get_trusted_logins() { printf '["credfeto","bot"]\n'; }
    fetch_pr_review_comments() { printf '[]\n'; }
    fetch_pr_issue_comments() { printf '[]\n'; }
    run fetch_pr_latest_trusted_comment_timestamp 42 "bot"
    [ "${status}" -eq 0 ]
    [ "${output}" = "2026-10-01T10:00:00Z" ]
}

@test "fetch_pr_latest_trusted_comment_timestamp uses the PR state it is given instead of fetching it" {
    tool_stub_answer 0 2026-10-01T10:00:00Z predicate pr-latest-trusted-comment-timestamp
    fetch_pr_json() { return 1; }
    get_trusted_logins() { printf '["credfeto"]\n'; }
    fetch_pr_review_comments() { printf '[]\n'; }
    fetch_pr_issue_comments() { printf '[]\n'; }
    run fetch_pr_latest_trusted_comment_timestamp 42 "" '{"comments":[{"author":{"login":"credfeto"},"createdAt":"2026-10-01T10:00:00Z"}],"reviews":[]}'
    [ "${status}" -eq 0 ]
    [ "${output}" = "2026-10-01T10:00:00Z" ]
}

# --- required checks come from GitHub's own isRequired, not an assumed field -----------------------

@test "fetch_pr_required_check_names returns the unique names GitHub marks required" {
    cat > "${TEST_TMP}/graphql.json" <<'JSON'
{"data":{"repository":{"pullRequest":{"commits":{"nodes":[{"commit":{"statusCheckRollup":{"contexts":{"pageInfo":{"hasNextPage":false},"nodes":[{"__typename":"CheckRun","name":"build","isRequired":true},{"__typename":"CheckRun","name":"build","isRequired":true},{"__typename":"CheckRun","name":"badge","isRequired":false},{"__typename":"StatusContext","context":"legacy/ci","isRequired":true}]}}}}]}}}}}
JSON
    make_stub gh "cat '${TEST_TMP}/graphql.json'"
    run fetch_pr_required_check_names 42 "org/repo"
    [ "${status}" -eq 0 ]
    [ "${output}" = '["build","legacy/ci"]' ]
}

@test "fetch_pr_required_check_names returns an empty list when the head commit has no checks" {
    make_stub gh "printf '%s' '{\"data\":{\"repository\":{\"pullRequest\":{\"commits\":{\"nodes\":[{\"commit\":{\"statusCheckRollup\":null}}]}}}}}'"
    run fetch_pr_required_check_names 42 "org/repo"
    [ "${status}" -eq 0 ]
    [ "${output}" = '[]' ]
}

@test "fetch_pr_required_check_names fails when the contexts do not fit in one page" {
    make_stub gh "printf '%s' '{\"data\":{\"repository\":{\"pullRequest\":{\"commits\":{\"nodes\":[{\"commit\":{\"statusCheckRollup\":{\"contexts\":{\"pageInfo\":{\"hasNextPage\":true},\"nodes\":[]}}}}]}}}}}'"
    run fetch_pr_required_check_names 42 "org/repo"
    [ "${status}" -ne 0 ]
}

@test "fetch_pr_required_check_names fails on a gh failure or a response with no pull request" {
    make_stub gh 'exit 1'
    run fetch_pr_required_check_names 42 "org/repo"
    [ "${status}" -ne 0 ]
    make_stub gh "printf '{}'"
    run fetch_pr_required_check_names 42 "org/repo"
    [ "${status}" -ne 0 ]
}

@test "fetch_branch_requires_status_checks asks the tool for the base branch and prints its answer (#1557, #252)" {
    tool_stub_answer 0 true github branch-requires-status-checks --repo org/repo --branch release/1.0
    tool_stub_answer 0 false github branch-requires-status-checks --repo org/repo --branch main
    run fetch_branch_requires_status_checks "release/1.0" "org/repo"
    [ "${status}" -eq 0 ]
    [ "${output}" = "true" ]
    run fetch_branch_requires_status_checks "main" "org/repo"
    [ "${status}" -eq 0 ]
    [ "${output}" = "false" ]
    REPO_FULL="other/repo"
    tool_stub_answer 0 true github branch-requires-status-checks --repo other/repo --branch main
    run fetch_branch_requires_status_checks "main"
    [ "${output}" = "true" ]
}

@test "fetch_branch_requires_status_checks fails on an empty base, without asking, or a failed read (#1557)" {
    run fetch_branch_requires_status_checks "" "org/repo"
    [ "${status}" -ne 0 ]
    [ -z "$(tool_stub_calls)" ]
    tool_stub_answer 1 "" github branch-requires-status-checks
    run fetch_branch_requires_status_checks "main" "org/repo"
    [ "${status}" -ne 0 ]
}

# --- re-arming a missing auto-merge (#1798) -------------------------------------------------------

ARM_SHA="1111111111111111111111111111111111111111"

@test "repo_allows_auto_merge reads allow_auto_merge once per repo, and returns 2 when it cannot be read (#1798)" {
    # shellcheck disable=SC2016  # expanded by the stub, not here
    make_stub gh 'printf "%s\n" "$*" >> "'"${TEST_TMP}"'/gh_args"; cat "'"${TEST_TMP}"'/allowed"'
    printf 'true' > "${TEST_TMP}/allowed"
    repo_allows_auto_merge "org/repo"
    repo_allows_auto_merge "org/repo"
    [ "$(grep -c 'api repos/org/repo --jq .allow_auto_merge // false' "${TEST_TMP}/gh_args")" -eq 1 ]
    printf 'false' > "${TEST_TMP}/allowed"
    run repo_allows_auto_merge "org/other"
    [ "${status}" -eq 1 ]
    printf 'surprise' > "${TEST_TMP}/allowed"
    run repo_allows_auto_merge "org/third"
    [ "${status}" -eq 2 ]
    make_stub gh 'exit 1'
    run repo_allows_auto_merge "org/fourth"
    [ "${status}" -eq 2 ]
}

@test "pr_should_arm_missing_auto_merge arms a finished PR on a repo that allows auto-merge when a review or a required check gates the merge (#1798)" {
    tool_stub_answer 0 "" predicate pr-is-terminal
    repo_allows_auto_merge() { return 0; }
    fetch_branch_requires_status_checks() { printf 'false'; }
    run pr_should_arm_missing_auto_merge '{"isDraft":false,"statusCheckRollup":[],"autoMergeRequest":null,"reviewDecision":"REVIEW_REQUIRED"}' "org/repo"
    [ "${status}" -eq 0 ]
    run pr_should_arm_missing_auto_merge '{"isDraft":false,"statusCheckRollup":[],"autoMergeRequest":null,"reviewDecision":"APPROVED"}' "org/repo"
    [ "${status}" -eq 0 ]
    fetch_branch_requires_status_checks() { [ "$1" = main ] && [ "$2" = org/repo ] && printf 'true'; }
    run pr_should_arm_missing_auto_merge '{"isDraft":false,"statusCheckRollup":[],"autoMergeRequest":null,"reviewDecision":null,"baseRefName":"main"}' "org/repo"
    [ "${status}" -eq 0 ]
}

@test "pr_should_arm_missing_auto_merge does not arm a PR already armed, not finished, on a repo without auto-merge, or whose base requires nothing (#1798)" {
    repo_allows_auto_merge() { return 0; }
    fetch_branch_requires_status_checks() { printf 'false'; }
    local ok='"isDraft":false,"statusCheckRollup":[],"reviewDecision":"REVIEW_REQUIRED"'
    run pr_should_arm_missing_auto_merge "{${ok},\"autoMergeRequest\":{\"enabledAt\":\"now\"}}" "org/repo"
    [ "${status}" -eq 1 ]
    run pr_should_arm_missing_auto_merge '{"isDraft":true,"statusCheckRollup":[],"autoMergeRequest":null,"reviewDecision":"REVIEW_REQUIRED"}' "org/repo"
    [ "${status}" -eq 1 ]
    run pr_should_arm_missing_auto_merge '{"isDraft":false,"statusCheckRollup":[],"autoMergeRequest":null,"reviewDecision":"CHANGES_REQUESTED"}' "org/repo"
    [ "${status}" -eq 1 ]
    run pr_should_arm_missing_auto_merge '{"isDraft":false,"statusCheckRollup":[{"__typename":"CheckRun","name":"build","isRequired":true,"status":"COMPLETED","conclusion":"FAILURE"}],"autoMergeRequest":null,"reviewDecision":"REVIEW_REQUIRED"}' "org/repo"
    [ "${status}" -eq 1 ]
    # No review policy, and a base that requires no check, or whose checks cannot be read.
    run pr_should_arm_missing_auto_merge '{"isDraft":false,"statusCheckRollup":[],"autoMergeRequest":null,"reviewDecision":null,"baseRefName":"main"}' "org/repo"
    [ "${status}" -eq 1 ]
    fetch_branch_requires_status_checks() { return 1; }
    run pr_should_arm_missing_auto_merge '{"isDraft":false,"statusCheckRollup":[],"autoMergeRequest":null,"reviewDecision":"","baseRefName":"main"}' "org/repo"
    [ "${status}" -eq 1 ]
    # A repo that disallows auto-merge, or whose setting cannot be read, keeps the #1479 fallback.
    repo_allows_auto_merge() { return 1; }
    run pr_should_arm_missing_auto_merge "{${ok},\"autoMergeRequest\":null}" "org/repo"
    [ "${status}" -eq 1 ]
    repo_allows_auto_merge() { return 2; }
    run pr_should_arm_missing_auto_merge "{${ok},\"autoMergeRequest\":null}" "org/repo"
    [ "${status}" -eq 1 ]
}

@test "arm_missing_auto_merge requests a merge-commit auto-merge pinned to the head, never --admin, and confirms it by re-reading the PR (#1798)" {
    # shellcheck disable=SC2016  # expanded by the stub, not here
    make_stub gh 'printf "%s\n" "$*" >> "'"${TEST_TMP}"'/gh_args"
case "$1 $2" in
    "pr merge") exit 0 ;;
    "pr view") cat "'"${TEST_TMP}"'/armed" ;;
    *) exit 1 ;;
esac'
    printf 'true' > "${TEST_TMP}/armed"
    run arm_missing_auto_merge 42 "org/repo" "{\"headRefOid\":\"${ARM_SHA}\"}"
    [ "${status}" -eq 0 ]
    grep -qxF "pr merge 42 --repo org/repo --auto --merge --match-head-commit ${ARM_SHA}" "${TEST_TMP}/gh_args"
    grep -qxF "pr view 42 --repo org/repo --json autoMergeRequest --jq .autoMergeRequest != null" "${TEST_TMP}/gh_args"
    [ "$(grep -c -- "--admin" "${TEST_TMP}/gh_args")" -eq 0 ]

    # The re-read does not show the request.
    printf 'false' > "${TEST_TMP}/armed"
    run arm_missing_auto_merge 42 "org/repo" "{\"headRefOid\":\"${ARM_SHA}\"}"
    [ "${status}" -eq 1 ]
}

@test "arm_missing_auto_merge fails without a merge request for a head that is not a commit SHA, and when the request fails (#1798)" {
    # shellcheck disable=SC2016  # expanded by the stub, not here
    make_stub gh 'printf "%s\n" "$*" >> "'"${TEST_TMP}"'/gh_args"; exit 1'
    run arm_missing_auto_merge 42 "org/repo" '{"headRefOid":"abc"}'
    [ "${status}" -eq 1 ]
    [ ! -f "${TEST_TMP}/gh_args" ]
    run arm_missing_auto_merge 42 "org/repo" "{\"headRefOid\":\"${ARM_SHA}\"}"
    [ "${status}" -eq 1 ]
    [ "$(grep -c "pr merge" "${TEST_TMP}/gh_args")" -eq 1 ]
    [ "$(grep -c "pr view" "${TEST_TMP}/gh_args")" -eq 0 ]
}

@test "set_pr_required_checks skips the lookup when every check passed, and annotates otherwise" {
    tool_stub_answer_once 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer_once 3 "" predicate pr-has-only-passed-checks
    tool_stub_answer_once 3 "" predicate pr-has-only-passed-checks
    fetch_pr_required_check_names() { printf 'called\n' >> "${TEST_TMP}/lookups"; printf '["build"]'; }
    local pr_required_checks="stale"
    local pr_json='{"statusCheckRollup":[{"name":"build","status":"COMPLETED","conclusion":"SUCCESS"}]}'
    set_pr_required_checks 42
    [ -z "${pr_required_checks}" ]
    [ ! -f "${TEST_TMP}/lookups" ]
    pr_json='{"statusCheckRollup":[{"name":"build","status":"COMPLETED","conclusion":"FAILURE"}]}'
    set_pr_required_checks 42
    [ "${pr_required_checks}" = '["build"]' ]
    # The annotation is the tool's (#252), asked with the required names
    [[ "$(tool_stub_calls | tail -n 1)" == "predicate pr-annotate-required-checks --required-file "*" --base-requires-checks " ]]
    [ "$(tool_stub_file "$(tool_stub_calls | wc -l)" required-file)" = '["build"]' ]
    fetch_pr_required_check_names() { printf '[]'; }
    fetch_branch_requires_status_checks() { printf '%s\n' "$1" >> "${TEST_TMP}/base_lookups"; printf 'false'; }
    pr_json='{"baseRefName":"main","statusCheckRollup":[{"name":"lint","status":"COMPLETED","conclusion":"FAILURE"}]}'
    set_pr_required_checks 42
    [ "${pr_required_checks}" = '[]' ]
    [ "${pr_base_requires_checks}" = "false" ]
    [ "${pr_required_checks_lookup_failed}" = "false" ]
    [[ "$(tool_stub_calls | tail -n 1)" == "predicate pr-annotate-required-checks --required-file "*" --base-requires-checks false" ]]
    [ "$(cat "${TEST_TMP}/base_lookups")" = "main" ]
}

@test "set_pr_required_checks asks the base branch only when nothing on the commit is required (#1557)" {
    fetch_branch_requires_status_checks() { printf 'called\n' >> "${TEST_TMP}/base_lookups"; printf 'true'; }
    local pr_required_checks="" pr_base_requires_checks="stale" pr_required_checks_lookup_failed=false
    local pr_json='{"baseRefName":"main","statusCheckRollup":[{"name":"badge","status":"COMPLETED","conclusion":"FAILURE"}]}'
    fetch_pr_required_check_names() { printf '["build"]'; }
    set_pr_required_checks 42
    [ -z "${pr_base_requires_checks}" ]
    [ ! -f "${TEST_TMP}/base_lookups" ]
    fetch_pr_required_check_names() { printf '[]'; }
    pr_json='{"baseRefName":"main","statusCheckRollup":[{"name":"badge","status":"COMPLETED","conclusion":"FAILURE"}]}'
    tool_stub_answer 0 '{"annotated":true}' predicate pr-annotate-required-checks
    set_pr_required_checks 42
    [ "${pr_base_requires_checks}" = "true" ]
    [ "${pr_required_checks_lookup_failed}" = "false" ]
    # The annotation is the tool's (#252): it is asked with the required names and the base branch's answer
    [ "${pr_json}" = '{"annotated":true}' ]
    [[ "$(tool_stub_calls | tail -n 1)" == "predicate pr-annotate-required-checks --required-file "*" --base-requires-checks true" ]]
    [ "$(tool_stub_file "$(tool_stub_calls | wc -l)" required-file)" = "[]" ]
}

@test "set_pr_required_checks warns and flags a failed base-branch lookup, leaving pr_json unannotated (#1557)" {
    fetch_pr_required_check_names() { printf '[]'; }
    fetch_branch_requires_status_checks() { return 1; }
    local pr_required_checks="stale" pr_base_requires_checks="stale" pr_required_checks_lookup_failed=false
    local pr_json='{"baseRefName":"main","statusCheckRollup":[{"name":"badge","status":"COMPLETED","conclusion":"FAILURE"}]}'
    set_pr_required_checks 42 2> "${TEST_TMP}/stderr"
    [ -z "${pr_required_checks}" ]
    [ -z "${pr_base_requires_checks}" ]
    [ "${pr_required_checks_lookup_failed}" = "true" ]
    grep -q 'Failed to look up whether the base branch of PR #42 requires any check' "${TEST_TMP}/stderr"
    [ "$(printf '%s' "${pr_json}" | jq -r '.statusCheckRollup[0].isRequired // "unset"')" = "unset" ]
    [ "$(printf '%s' "${pr_json}" | jq -r '.requiredChecksNotYetReported // "unset"')" = "unset" ]
}

@test "set_pr_required_checks warns and flags a failed lookup, leaving pr_json unannotated (#1557)" {
    fetch_pr_required_check_names() { return 1; }
    local pr_required_checks="stale" pr_required_checks_lookup_failed=false
    local pr_json='{"statusCheckRollup":[{"name":"build","status":"COMPLETED","conclusion":"FAILURE"}]}'
    set_pr_required_checks 42 2> "${TEST_TMP}/stderr"
    [ -z "${pr_required_checks}" ]
    [ "${pr_required_checks_lookup_failed}" = "true" ]
    grep -q 'Failed to look up the required checks for PR #42: a failed required check cannot be detected this tick' "${TEST_TMP}/stderr"
    [ "$(printf '%s' "${pr_json}" | jq -r '.statusCheckRollup[0].isRequired // "unset"')" = "unset" ]
    fetch_pr_required_check_names() { printf '["build"]'; }
    set_pr_required_checks 42 2> "${TEST_TMP}/stderr"
    [ "${pr_required_checks_lookup_failed}" = "false" ]
    [ ! -s "${TEST_TMP}/stderr" ]
}
