#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them

# Trusted users and trusted Apps (#2181): get_trusted_logins is both, for the comment-trust and fingerprint reads;
# only the people (get_trusted_users, trusted_users_from) are invited to a Workflow board, adopt a dependency PR,
# count as a trusted human's commit or approve a plan.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

_collaborators_stub() {
    make_stub gh 'if [[ "$*" == *collaborators* ]]; then printf "alice\nbob\n"; exit 0; fi; exit 1'
}

@test "get_trusted_apps lists GitHub's Copilot reviewer and code scanning bots by default (#2181)" {
    TRUSTED_APPS=""
    PR_CREATOR_LOGIN=prpixie
    run get_trusted_apps
    [ "${status}" -eq 0 ]
    [ "$(printf '%s' "${output}" | jq -c .)" = '["copilot-pull-request-reviewer","github-advanced-security[bot]"]' ]
}

@test "get_trusted_apps adds TRUSTED_APPS, trimmed, sorted and unique, and never the PR create bot (#2181)" {
    TRUSTED_APPS=" review-app[bot] ,, prpixie,github-advanced-security[bot],another-app "
    PR_CREATOR_LOGIN=prpixie
    run get_trusted_apps
    [ "${status}" -eq 0 ]
    [ "$(printf '%s' "${output}" | jq -c .)" = '["another-app","copilot-pull-request-reviewer","github-advanced-security[bot]","review-app[bot]"]' ]
}

@test "get_trusted_logins holds the trusted users and the trusted Apps, TRUSTED_APPS included (#2181)" {
    unset ORCHESTRATOR_DOTNET_DISCOVERY
    _collaborators_stub
    REPO_FULL=org/repo
    OWNER=org
    WHITELISTED_USERS=friend
    TRUSTED_APPS=review-app
    PR_CREATOR_LOGIN=prpixie
    GH_COLLABORATORS_RETRY_DELAY_SECS=0
    _TRUSTED_LOGINS_JSON=""
    run get_trusted_logins
    [ "${status}" -eq 0 ]
    [ "$(printf '%s' "${output}" | jq -c .)" = '["alice","bob","copilot-pull-request-reviewer","friend","github-advanced-security[bot]","org","review-app"]' ]
}

@test "get_trusted_users is get_trusted_logins less every trusted App (#2181)" {
    unset ORCHESTRATOR_DOTNET_DISCOVERY
    _collaborators_stub
    REPO_FULL=org/repo
    OWNER=org
    WHITELISTED_USERS=friend
    TRUSTED_APPS=review-app
    PR_CREATOR_LOGIN=prpixie
    GH_COLLABORATORS_RETRY_DELAY_SECS=0
    _TRUSTED_LOGINS_JSON=""
    run get_trusted_users
    [ "${status}" -eq 0 ]
    [ "$(printf '%s' "${output}" | jq -c .)" = '["alice","bob","friend","org"]' ]
}

@test "get_trusted_users fails when the trusted logins cannot be read (#2181)" {
    get_trusted_logins() { return 1; }
    run get_trusted_users
    [ "${status}" -ne 0 ]
    [ -z "${output}" ]
}

@test "trusted_users_from leaves out the trusted Apps without regard to case, and leaves anything else as it was (#2181)" {
    TRUSTED_APPS=Review-App
    run trusted_users_from '["Copilot-Pull-Request-Reviewer","alice","GITHUB-ADVANCED-SECURITY[BOT]","review-app","Bob"]'
    [ "${status}" -eq 0 ]
    [ "${output}" = '["alice","Bob"]' ]
    # Values that are not strings stay for the reader, and JSON that is not an array is printed unchanged
    run trusted_users_from '["alice",5,"review-app"]'
    [ "${output}" = '["alice",5]' ]
    run trusted_users_from '{"a":"review-app"}'
    [ "${output}" = '{"a":"review-app"}' ]
    run trusted_users_from 'null'
    [ "${status}" -eq 0 ]
    [ "${output}" = 'null' ]
    run trusted_users_from ''
    [ "${status}" -ne 0 ]
    run trusted_users_from 'not json'
    [ "${status}" -ne 0 ]
}

@test "load_env_config reads TRUSTED_APPS from the env file (#2181)" {
    mkdir -p "${XDG_CONFIG_HOME}/orchestrator"
    printf 'TRUSTED_APPS=review-app[bot],other-app\n' > "${XDG_CONFIG_HOME}/orchestrator/.env"
    TRUSTED_APPS=""
    load_env_config
    [ "${TRUSTED_APPS}" = "review-app[bot],other-app" ]
}

@test "_wf_invite_trusted_collaborators invites the trusted users when the trusted logins hold the code scanning bot (#2181)" {
    unset ORCHESTRATOR_DOTNET_DISCOVERY
    local gh_log="${TEST_TMP}/gh_calls"
    # GitHub fails the whole user lookup on a login that is not a User, as it does for an App's [bot] login.
    cat > "${STUB_BIN}/gh" << STUBEOF
#!/usr/bin/env bash
printf '%s\n' "\$*" >> "${gh_log}"
if [[ "\$*" == *"user(login"* ]]; then
    if [[ "\$*" == *"[bot]"* ]]; then exit 1; fi
    printf '{"data":{"u0":{"id":"U_alice"}}}\n'
    exit 0
fi
exit 0
STUBEOF
    chmod +x "${STUB_BIN}/gh"
    TRUSTED_APPS=""
    get_trusted_logins() { printf '["alice","copilot-pull-request-reviewer","github-advanced-security[bot]"]\n'; }
    run _wf_invite_trusted_collaborators "PVT_test"
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"user-node lookup failed"* ]]
    run grep -c 'user(login' "${gh_log}"
    [ "${output}" -eq 1 ]
    run grep -c 'U_alice' "${gh_log}"
    [ "${output}" -eq 0 ]
    run grep -q 'github-advanced-security' "${gh_log}"
    [ "${status}" -ne 0 ]
    # The mutation went out with the resolved user
    run grep -c -- '--input' "${gh_log}"
    [ "${output}" -eq 1 ]
}

@test "_wf_invite_trusted_collaborators never invites a TRUSTED_APPS App (#2181)" {
    unset ORCHESTRATOR_DOTNET_DISCOVERY
    local gh_log="${TEST_TMP}/gh_calls"
    cat > "${STUB_BIN}/gh" << STUBEOF
#!/usr/bin/env bash
printf '%s\n' "\$*" >> "${gh_log}"
if [[ "\$*" == *"user(login"* ]]; then printf '{"data":{"u0":{"id":"U_alice"}}}\n'; exit 0; fi
exit 0
STUBEOF
    chmod +x "${STUB_BIN}/gh"
    TRUSTED_APPS=review-app
    get_trusted_logins() { printf '["alice","review-app"]\n'; }
    _wf_invite_trusted_collaborators "PVT_test"
    run grep -q 'review-app' "${gh_log}"
    [ "${status}" -ne 0 ]
    run grep -q 'login:\\"alice\\"\|login:"alice"' "${gh_log}"
    [ "${status}" -eq 0 ]
}

@test "a new review comment from either built-in trusted App still changes the PR fingerprint (#2181)" {
    TRUSTED_APPS=""
    local pr='{"title":"T","body":"B","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}'
    local trusted='["copilot-pull-request-reviewer","credfeto","github-advanced-security[bot]"]'
    local app fp_none fp_app
    fp_none=$(fingerprint_pr_json "${pr}" "${trusted}" '[]')
    for app in copilot-pull-request-reviewer 'github-advanced-security[bot]'; do
        fp_app=$(fingerprint_pr_json "${pr}" "${trusted}" \
            "[{\"user\":{\"login\":\"${app}\"},\"body\":\"Finding\",\"updated_at\":\"2026-12-06T10:00:00Z\"}]")
        [ "${fp_none}" != "${fp_app}" ]
    done
}

@test "a review comment from either built-in trusted App still counts as the latest trusted comment (#2181)" {
    local trusted='["copilot-pull-request-reviewer","credfeto","github-advanced-security[bot]"]'
    local app
    for app in copilot-pull-request-reviewer 'github-advanced-security[bot]'; do
        run pr_json_latest_trusted_comment_timestamp \
            '{"comments":[{"author":{"login":"credfeto"},"updatedAt":"2026-12-06T09:00:00Z"}],"reviews":[]}' "${trusted}" \
            "[{\"user\":{\"login\":\"${app}\"},\"updated_at\":\"2026-12-06T10:00:00Z\"}]"
        [ "${status}" -eq 0 ]
        [ "${output}" = "2026-12-06T10:00:00Z" ]
        run pr_json_latest_trusted_comment_timestamp \
            '{"comments":[],"reviews":[{"author":{"login":"'"${app}"'"},"state":"COMMENTED","submittedAt":"2026-12-06T11:00:00Z"}]}' \
            "${trusted}"
        [ "${status}" -eq 0 ]
        [ "${output}" = "2026-12-06T11:00:00Z" ]
    done
}

@test "a trusted App never approves a plan, even as a collaborator with the approval keyword (#2181)" {
    unset ORCHESTRATOR_DOTNET_PREDICATES
    TRUSTED_APPS=review-app
    local trusted='["copilot-pull-request-reviewer","credfeto","github-advanced-security[bot]","review-app"]'
    local app issue
    for app in copilot-pull-request-reviewer review-app; do
        issue='{"comments":[{"author":{"login":"bot"},"body":"## Implementation Plan\n..."},{"author":{"login":"'"${app}"'"},"authorAssociation":"COLLABORATOR","body":"approved"}]}'
        run issue_json_has_human_plan_approval "${issue}" "bot" "${trusted}"
        [ "${status}" -ne 0 ]
    done
    # A trusted person still does
    issue='{"comments":[{"author":{"login":"bot"},"body":"## Implementation Plan\n..."},{"author":{"login":"credfeto"},"authorAssociation":"OWNER","body":"approved"}]}'
    run issue_json_has_human_plan_approval "${issue}" "bot" "${trusted}"
    [ "${status}" -eq 0 ]
}

@test "a trusted App never adopts a dependency PR, a TRUSTED_APPS App without [bot] included (#2181)" {
    TRUSTED_APPS=review-app
    local trusted='["credfeto","review-app","copilot-pull-request-reviewer","github-advanced-security[bot]"]'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"review-app"}]}' "${trusted}" testuser
    [ "${status}" -eq 1 ]
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"Review-App"}]}' "${trusted}" testuser
    [ "${status}" -eq 1 ]
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"credfeto"}]}' "${trusted}" testuser
    [ "${status}" -eq 0 ]
}

@test "a trusted App's commit never makes a PR human-driven (#2181)" {
    TRUSTED_APPS=review-app
    _GH_ME=testuser
    GIT_USER_EMAIL=bot@example.com
    resolve_gh_me() { return 0; }
    local trusted='["credfeto","review-app"]'
    local pr='{"headRefName":"feat/x","author":{"login":"someone"},"labels":[],"commits":[{"authors":[{"login":"review-app","email":"app@example.com"}]}]}'
    run pr_is_human_driven "${pr}" "${trusted}"
    [ "${status}" -eq 1 ]
    pr='{"headRefName":"feat/x","author":{"login":"someone"},"labels":[],"commits":[{"authors":[{"login":"credfeto","email":"c@example.com"}]}]}'
    run pr_is_human_driven "${pr}" "${trusted}"
    [ "${status}" -eq 0 ]
}
