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

# --- fetch_pr_issue_comments (#1309) --------------------------------------------

# --- get_trusted_logins --------------------------------------------------------

# stub_pr_commit_authors <pr> <json>: the tool reads <json> as PR <pr>'s commit authors in org/repo.
stub_pr_commit_authors() {
    tool_stub_answer 0 "$2" github pr-commit-authors --repo org/repo --pr "$1"
}

# --- pr_has_bot_authored_commit (#1131) ----------------------------------------
# Which commits count as the agent's (login, co-author, the GIT_USER_EMAIL fallback and its spoofing
# guards, #1294) is the commits-have-author-identity predicate's logic, tested in src/ against
# test/fixtures/predicates-parity.json. These tests check what bash hands it and does with the answer.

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

# --- tag_pr_closed_issue result contract (#1134) --------------------------------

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
