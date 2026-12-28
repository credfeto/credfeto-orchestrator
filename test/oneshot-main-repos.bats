#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# --- dependency-prompt selection by branch, not label ---------------------------------------
# Issue-label sync copies a linked issue's "dependencies" label onto any bot PR, so the label must
# never select the CI-verify-only prompt that forbids code changes.

@test "pr_field dependency-branch matches depends/ and dependabot/ prefixes" {
    set_pr_fields_from_json '{"headRefName":"depends/dotnet/10.0.1"}'
    run pr_field dependency-branch
    [ "${output}" = true ]
    set_pr_fields_from_json '{"headRefName":"dependabot/github_actions/foo-1.2.3"}'
    run pr_field dependency-branch
    [ "${output}" = true ]
}

@test "pr_field dependency-branch does not match other branches or a mid-name depends" {
    set_pr_fields_from_json '{"headRefName":"chore/982-update-github-actions-version-pins"}'
    run pr_field dependency-branch
    [ "${output}" = false ]
    set_pr_fields_from_json '{"headRefName":"fix/depends/thing"}'
    run pr_field dependency-branch
    [ "${output}" = false ]
    set_pr_fields_from_json '{}'
    run pr_field dependency-branch
    [ "${output}" = false ]
}

@test "pr_should_use_dependency_prompt ignores a dependencies label on a non-dependency branch" {
    set_pr_fields_from_json '{"headRefName":"chore/982-update-github-actions-version-pins","labels":[{"name":"dependencies"}]}'
    run pr_should_use_dependency_prompt '{"headRefName":"chore/982-update-github-actions-version-pins","labels":[{"name":"dependencies"}]}'
    [ "${status}" -eq 1 ]
}

@test "pr_should_use_dependency_prompt accepts a depends/ branch" {
    set_pr_fields_from_json '{"headRefName":"depends/dotnet/10.0.1","labels":[],"files":[{"path":"global.json"}]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/dotnet/10.0.1","labels":[],"files":[{"path":"global.json"}]}'
    [ "${status}" -eq 0 ]
}

@test "pr_should_use_dependency_prompt gives the full flow to a Dependabot PR carrying a commit Dependabot did not author (#2315)" {
    local pr='{"headRefName":"dependabot/docker/debian-1","commits":[{"authors":[{"login":"dependabot[bot]","email":"49699333+dependabot[bot]@users.noreply.github.com"}]},{"authors":[{"login":"the-bot","email":"bot@example.com"}]}]}'
    set_pr_fields_from_json "${pr}"
    run pr_should_use_dependency_prompt "${pr}"
    [ "${status}" -eq 1 ]
    run pr_json_is_owned_dependabot_pr "${pr}"
    [ "${status}" -eq 0 ]
}

@test "pr_should_use_dependency_prompt keeps the verify-only prompt when every commit on a Dependabot PR is Dependabot's (#2315)" {
    local pr='{"headRefName":"dependabot/nuget/x-1.0.1","commits":[{"authors":[{"login":"dependabot[bot]","email":"49699333+dependabot[bot]@users.noreply.github.com"}]},{"authors":[{"login":"","email":"49699333+dependabot[bot]@users.noreply.github.com"}]}]}'
    set_pr_fields_from_json "${pr}"
    run pr_should_use_dependency_prompt "${pr}"
    [ "${status}" -eq 0 ]
    run pr_json_is_owned_dependabot_pr "${pr}"
    [ "${status}" -eq 1 ]
}

@test "pr_json_is_owned_dependabot_pr counts a commit with no resolved login and a non-Dependabot email as not Dependabot's (#2315)" {
    local pr='{"headRefName":"dependabot/npm_and_yarn/x-1.0.0","commits":[{"authors":[{"login":"dependabot[bot]"}]},{"authors":[{"login":"","email":"bot@example.com"}]}]}'
    set_pr_fields_from_json "${pr}"
    run pr_json_is_owned_dependabot_pr "${pr}"
    [ "${status}" -eq 0 ]
    # A resolved login decides on its own: a Dependabot email beside another login is not Dependabot's commit
    pr='{"headRefName":"dependabot/npm_and_yarn/x-1.0.0","commits":[{"authors":[{"login":"someone","email":"49699333+dependabot[bot]@users.noreply.github.com"}]}]}'
    set_pr_fields_from_json "${pr}"
    run pr_json_is_owned_dependabot_pr "${pr}"
    [ "${status}" -eq 0 ]
}

@test "pr_json_is_owned_dependabot_pr leaves depends/ branches and a PR without commits alone (#2315)" {
    local pr='{"headRefName":"depends/dotnet/10.0.1","commits":[{"authors":[{"login":"the-bot"}]}]}'
    set_pr_fields_from_json "${pr}"
    run pr_json_is_owned_dependabot_pr "${pr}"
    [ "${status}" -eq 1 ]
    run pr_should_use_dependency_prompt "${pr}"
    [ "${status}" -eq 0 ]
    pr='{"headRefName":"dependabot/nuget/x-1.0.1"}'
    set_pr_fields_from_json "${pr}"
    run pr_json_is_owned_dependabot_pr "${pr}"
    [ "${status}" -eq 1 ]
    run pr_should_use_dependency_prompt "${pr}"
    [ "${status}" -eq 0 ]
}

@test "pr_should_use_dependency_prompt falls back to the full flow when changes are requested" {
    set_pr_fields_from_json '{"headRefName":"dependabot/npm_and_yarn/x-1.0.0","reviewDecision":"CHANGES_REQUESTED"}'
    run pr_should_use_dependency_prompt '{"headRefName":"dependabot/npm_and_yarn/x-1.0.0","reviewDecision":"CHANGES_REQUESTED"}'
    [ "${status}" -eq 1 ]
}

@test "pr_should_use_dependency_prompt falls back to the full flow when a required check has failed" {
    tool_stub_answer 0 "" predicate pr-has-failed-required-check
    set_pr_fields_from_json '{"headRefName":"depends/update-xunit/3.0.1","reviewDecision":"APPROVED","statusCheckRollup":[{"name":"build-pre-release","status":"COMPLETED","conclusion":"FAILURE","isRequired":true}]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/update-xunit/3.0.1","reviewDecision":"APPROVED","statusCheckRollup":[{"name":"build-pre-release","status":"COMPLETED","conclusion":"FAILURE","isRequired":true}]}'
    [ "${status}" -eq 1 ]
}

@test "pr_should_use_dependency_prompt falls back to the full flow when a check of unknown required-ness has failed" {
    tool_stub_answer 0 "" predicate pr-has-failed-check-of-unknown-requiredness
    set_pr_fields_from_json '{"headRefName":"dependabot/nuget/x-1.0.1","statusCheckRollup":[{"name":"build","status":"COMPLETED","conclusion":"FAILURE"}]}'
    run pr_should_use_dependency_prompt '{"headRefName":"dependabot/nuget/x-1.0.1","statusCheckRollup":[{"name":"build","status":"COMPLETED","conclusion":"FAILURE"}]}'
    [ "${status}" -eq 1 ]
}

@test "pr_should_use_dependency_prompt keeps the verify-only prompt when only a non-required check failed or CI is green or pending" {
    set_pr_fields_from_json '{"headRefName":"depends/x","statusCheckRollup":[{"name":"badge","status":"COMPLETED","conclusion":"FAILURE","isRequired":false},{"name":"build","status":"COMPLETED","conclusion":"SUCCESS","isRequired":true}]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/x","statusCheckRollup":[{"name":"badge","status":"COMPLETED","conclusion":"FAILURE","isRequired":false},{"name":"build","status":"COMPLETED","conclusion":"SUCCESS","isRequired":true}]}'
    [ "${status}" -eq 0 ]
    set_pr_fields_from_json '{"headRefName":"depends/x","statusCheckRollup":[{"name":"build","status":"IN_PROGRESS","conclusion":null,"isRequired":true}]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/x","statusCheckRollup":[{"name":"build","status":"IN_PROGRESS","conclusion":null,"isRequired":true}]}'
    [ "${status}" -eq 0 ]
}

@test "pr_should_use_dependency_prompt falls back to the full flow for a DIRTY branch so the conflict gets resolved" {
    set_pr_fields_from_json '{"headRefName":"depends/update-x/1.2.3","mergeStateStatus":"DIRTY","autoMergeRequest":{"enabledAt":"now"},"statusCheckRollup":[]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/update-x/1.2.3","mergeStateStatus":"DIRTY","autoMergeRequest":{"enabledAt":"now"},"statusCheckRollup":[]}'
    [ "${status}" -eq 1 ]
}

@test "pr_should_use_dependency_prompt falls back to the full flow for a BEHIND branch the non-agentic rebase did not update" {
    set_pr_fields_from_json '{"headRefName":"depends/update-x/1.2.3","mergeStateStatus":"BEHIND","autoMergeRequest":{"enabledAt":"now"},"statusCheckRollup":[]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/update-x/1.2.3","mergeStateStatus":"BEHIND","autoMergeRequest":{"enabledAt":"now"},"statusCheckRollup":[]}'
    [ "${status}" -eq 1 ]
    set_pr_fields_from_json '{"headRefName":"dependabot/npm_and_yarn/x-1.2.3","mergeStateStatus":"BEHIND","statusCheckRollup":[]}'
    run pr_should_use_dependency_prompt '{"headRefName":"dependabot/npm_and_yarn/x-1.2.3","mergeStateStatus":"BEHIND","statusCheckRollup":[]}'
    [ "${status}" -eq 1 ]
}

@test "pr_should_use_dependency_prompt keeps the verify-only prompt for an up-to-date dependency branch with green checks" {
    for state in CLEAN UNSTABLE BLOCKED HAS_HOOKS; do
        set_pr_fields_from_json "{\"headRefName\":\"depends/update-x/1.2.3\",\"mergeStateStatus\":\"${state}\",\"statusCheckRollup\":[]}"
        run pr_should_use_dependency_prompt "{\"headRefName\":\"depends/update-x/1.2.3\",\"mergeStateStatus\":\"${state}\",\"statusCheckRollup\":[]}"
        [ "${status}" -eq 0 ]
    done
}

@test "pr_should_use_dependency_prompt keeps the verify-only prompt once a later run of the failed check passes" {
    set_pr_fields_from_json '{"headRefName":"depends/x","statusCheckRollup":[{"name":"build","workflowName":"CI","status":"COMPLETED","conclusion":"FAILURE","isRequired":true,"startedAt":"2026-10-25T10:00:00Z"},{"name":"build","workflowName":"CI","status":"COMPLETED","conclusion":"SUCCESS","isRequired":true,"startedAt":"2026-10-25T11:00:00Z"}]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/x","statusCheckRollup":[{"name":"build","workflowName":"CI","status":"COMPLETED","conclusion":"FAILURE","isRequired":true,"startedAt":"2026-10-25T10:00:00Z"},{"name":"build","workflowName":"CI","status":"COMPLETED","conclusion":"SUCCESS","isRequired":true,"startedAt":"2026-10-25T11:00:00Z"}]}'
    [ "${status}" -eq 0 ]
}

@test "pr_field dependency-branch never matches a PR from a fork, so a fork PR is not exempted from the human-driven check" {
    set_pr_fields_from_json '{"headRefName":"depends/x","isCrossRepository":true}'
    run pr_field dependency-branch
    [ "${output}" = false ]
    set_pr_fields_from_json '{"headRefName":"depends/x","isCrossRepository":false}'
    run pr_field dependency-branch
    [ "${output}" = true ]
}

@test "pr_should_use_dependency_prompt never applies to a PR from a fork, whatever its branch is called" {
    set_pr_fields_from_json '{"headRefName":"depends/dotnet/10.0.1","isCrossRepository":true,"files":[{"path":"global.json"}]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/dotnet/10.0.1","isCrossRepository":true,"files":[{"path":"global.json"}]}'
    [ "${status}" -eq 1 ]
    set_pr_fields_from_json '{"headRefName":"dependabot/npm_and_yarn/x-1.0.0","isCrossRepository":true}'
    run pr_should_use_dependency_prompt '{"headRefName":"dependabot/npm_and_yarn/x-1.0.0","isCrossRepository":true}'
    [ "${status}" -eq 1 ]
    set_pr_fields_from_json '{"headRefName":"depends/dotnet/10.0.1","isCrossRepository":false,"files":[{"path":"global.json"}]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/dotnet/10.0.1","isCrossRepository":false,"files":[{"path":"global.json"}]}'
    [ "${status}" -eq 0 ]
}

@test "pr_should_use_dependency_prompt falls back to the full flow while .deleteme.now is present" {
    tool_stub_answer 0 "" predicate pr-has-placeholder-file
    set_pr_fields_from_json '{"headRefName":"depends/x","files":[{"path":".deleteme.now"}]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/x","files":[{"path":".deleteme.now"}]}'
    [ "${status}" -eq 1 ]
}

# --- maintainer-adopted dependency PRs (#1977) -----------------------------------------------
# A dependency PR is adopted by trusted maintainers assigning it; one whose assignees are all
# trusted humans (never the orchestrator, the PR create bot or a GitHub bot) is the orchestrator's own PR, never a
# claim by another user.

@test "pr_should_use_dependency_prompt falls back to the full flow while a trusted comment is unaddressed (#1977)" {
    set_pr_fields_from_json '{"headRefName":"depends/update-x/1.2.3","statusCheckRollup":[]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/update-x/1.2.3","statusCheckRollup":[]}' true
    [ "${status}" -eq 1 ]
    set_pr_fields_from_json '{"headRefName":"depends/update-x/1.2.3","statusCheckRollup":[]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/update-x/1.2.3","statusCheckRollup":[]}' false
    [ "${status}" -eq 0 ]
    set_pr_fields_from_json '{"headRefName":"depends/update-x/1.2.3","statusCheckRollup":[]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/update-x/1.2.3","statusCheckRollup":[]}'
    [ "${status}" -eq 0 ]
}

# Runs main once over a single feed PR with the given head branch, files JSON and isCrossRepository
# value, and prints the dependency-pr record main gave the tool's run work-prompts.
main_dependency_flag() {
    local head="$1" files="$2" cross="$3"
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    tool_stub_pr_json "$(printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[{"name":"dependencies"}],"headRefOid":"abc","headRefName":"%s","comments":[],"reviews":[],"statusCheckRollup":[],"files":%s,"isCrossRepository":%s}' "${head}" "${files}" "${cross}")"
    _GH_ME="testuser"
    run main
    [ "${status}" -eq 0 ]
    tool_stub_record "run work-prompts" dependency-pr
}

@test "main gives a same-repo depends/ PR without the placeholder the dependency prompt" {
    main_dependency_flag "depends/dotnet/10.0.1" '[{"path":"global.json"}]' false > "${TEST_TMP}/flag"
    [ "$(tail -1 "${TEST_TMP}/flag")" = "true" ]
}

@test "main gives a PR that only carries the dependencies label, on a feature branch, the full flow" {
    main_dependency_flag "chore/982-update-github-actions-version-pins" '[{"path":"a.cs"}]' false > "${TEST_TMP}/flag"
    [ "$(tail -1 "${TEST_TMP}/flag")" = "false" ]
}

@test "main gives a depends/ PR that still has the placeholder the full flow" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 "" predicate pr-has-placeholder-file
    main_dependency_flag "depends/dotnet/10.0.1" '[{"path":".deleteme.now"}]' false > "${TEST_TMP}/flag"
    [ "$(tail -1 "${TEST_TMP}/flag")" = "false" ]
}

@test "main gives a depends/ PR from a fork the full flow" {
    main_dependency_flag "depends/dotnet/10.0.1" '[{"path":"global.json"}]' true > "${TEST_TMP}/flag"
    [ "$(tail -1 "${TEST_TMP}/flag")" = "false" ]
}

# --- main() skip_repos integration tests -------------------------------------
# These tests exercise the multi-repo iteration logic in main() by overriding
# all external-call functions.  No PATH stubs are used - all overrides are
# function-level so no teardown stub cleanup is required beyond the common hook.

@test "main re-runs via pivot PR when PR unchanged and issue has no saved fingerprint" {
    # Issue #10 has linked PR #99. PR fingerprint unchanged, but there is no saved issue
    # fingerprint yet (first run after the fix was deployed). Expect agent to be invoked
    # so the issue fingerprint is initialised.
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    local _invoke_log="${TEST_TMP}/invoke_log"
    tool_stub_session_log "${_invoke_log}" 'invoked\n'

    run main
    [ "${status}" -eq 0 ]
    [ -f "${_invoke_log}" ]
}

# --- main() git clean after session -------------------------------------------

# --- item branch checkout and pre-flight skip (#1914) -----------------------------

# One feed PR, #5 in org/repo, with the given head branch and isCrossRepository value, whose
# fingerprint changed, so main reaches the work block for it.
setup_main_feed_pr() {
    local head="$1" cross="${2:-false}"
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    tool_stub_pr_json "$(printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"%s","comments":[],"reviews":[],"statusCheckRollup":[],"files":[],"isCrossRepository":%s}' "${head}" "${cross}")"
    _GH_ME="testuser"
}

# One feed Issue, #10 in org/repo, with no PR, that main works.
setup_main_feed_issue() {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
}

@test "main launches a parked item again once the agent image changes, and clears its record (#1914)" {
    setup_main_feed_issue
    local claude_log="${TEST_TMP}/claude_log"
    tool_stub_session_log "${claude_log}" '%s\n' ITEM_ID
    current_agent_image_sha() { printf 'img1'; }
    mkdir -p "${SESSION_BASE_DIR}"
    printf 'img1 head1 1\n' > "$(preflight_failure_file_path Issue 10)"
    current_agent_image_sha() { printf 'img2'; }

    run main
    [ "${status}" -eq 0 ]
    [ "$(cat "${claude_log}")" = "10" ]
    [[ "${output}" == *"agent image is now img2 (pre-flight failed on img1) - trying again"* ]]
    [ ! -f "$(preflight_failure_file_path Issue 10)" ]
}

# --- issue-to-PR pivot: issue state/blocked checks ----------------------------

@test "main skips issue-to-PR pivot without tagging PR when issue is blocked" {
    # Issue #10 has a linked open PR #99, but the issue is blocked.
    # Expect: blocked skip message, no tagging, no Claude invocation.
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    local _tag_log="${TEST_TMP}/tag_log"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #10 in org/repo is blocked - skipping"* ]]
    [[ "${output}" != *"switching to PR workflow"* ]]
    [[ "${output}" != *"Starting new Claude session"* ]]
    [[ "${output}" == *"No actionable work items found"* ]]
    [ ! -f "${_tag_log}" ] || [ ! -s "${_tag_log}" ]
}

# --- main() Discord notification integration ----------------------------------

@test "main sends start notification when starting new work on an issue" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_issue_json() { printf '{"title":"Do the thing","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    load_session() { SESSION_ID=""; }
    local _notif_log="${TEST_TMP}/notif_log"
    notify_discord_work_item() { printf 'type=%s item=%s id=%s\n' "$1" "$2" "$3" >> "${_notif_log}"; }

    run main
    [ "${status}" -eq 0 ]
    grep -q 'type=start item=Issue id=10' "${_notif_log}"
}

@test "main always sends a start notification (no resume) even when prior work exists" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_issue_json() { printf '{"title":"Do the thing","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    local _notif_log="${TEST_TMP}/notif_log"
    notify_discord_work_item() { printf 'type=%s item=%s id=%s\n' "$1" "$2" "$3" >> "${_notif_log}"; }

    run main
    [ "${status}" -eq 0 ]
    grep -q 'type=start item=Issue id=10' "${_notif_log}"
    run grep -q 'type=resume' "${_notif_log}"
    [ "${status}" -ne 0 ]
}

@test "main sends no-work notification when no actionable items found" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    local _notif_log="${TEST_TMP}/notif_log"
    notify_discord_no_work() { printf 'no_work owner=%s\n' "${1:-}" >> "${_notif_log}"; }

    run main
    [ "${status}" -eq 0 ]
    grep -q 'no_work' "${_notif_log}"
}

@test "main passes owner to no-work notification when --owner flag is set" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    local _notif_log="${TEST_TMP}/notif_log"
    notify_discord_no_work() { printf 'no_work owner=%s\n' "${1:-}" >> "${_notif_log}"; }

    run main --owner org
    [ "${status}" -eq 0 ]
    grep -q 'no_work owner=org' "${_notif_log}"
}

@test "main passes blocked count of 1 to no-work notification when a single issue is blocked" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    local _notif_log="${TEST_TMP}/notif_log"
    notify_discord_no_work() { printf 'blocked=%s\n' "${2:-0}" >> "${_notif_log}"; }

    run main
    [ "${status}" -eq 0 ]
    grep -q 'blocked=1' "${_notif_log}"
}

@test "main passes unchanged count of 1 to no-work notification when a single issue fingerprint is unchanged" {
    setup_main_mocks
    # shellcheck disable=SC2016  # expanded by the stub: $4 is the answer file
    tool_stub_answer_run 'printf "%s\0" issue skip "" 0 unchanged "unchanged - skipping" "" "" "" "" "" "" false 0 0 1 > "$4"' run issue-path
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    local _notif_log="${TEST_TMP}/notif_log"
    notify_discord_no_work() { printf 'unchanged=%s\n' "${3:-0}" >> "${_notif_log}"; }

    run main
    [ "${status}" -eq 0 ]
    grep -q 'unchanged=1' "${_notif_log}"
}

@test "main's no-work Discord payload includes the blocked issue in the item breakdown (#1291)" {
    # End-to-end: unlike the notify_discord_no_work-stubbing tests above, this leaves the real
    # notifier and curl call in place to verify the item_status_log wiring actually reaches the
    # Discord payload, not just the count arguments. setup_main_mocks stubs notify_discord_no_work
    # to a no-op along with everything else, so re-source lib/discord afterward to restore the
    # real implementation while keeping every other stub in place.
    setup_main_mocks
    # shellcheck source=/dev/null
    source "${REPO_ROOT}/lib/discord"
    DISCORD_WEBHOOK_URL="https://discord.example.com/hook"
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    local args_log="${TEST_TMP}/curl_args"
    make_stub curl "printf '%s\n' \"\$@\" >> '${args_log}'"

    # The stand-in breakdown is the items the tool was given, so the posted payload shows what reached it
    tool_stub_answer_run 'cat' discord no-work-breakdown

    run main
    [ "${status}" -eq 0 ]
    local call items
    call=$(tool_stub_calls | grep -n '^discord no-work-breakdown ' | head -n 1 | cut -d: -f1)
    [ -n "${call}" ]
    items=$(tool_stub_stdin "${call}")
    [ "$(jq -c '.[] | select(.id == "10")' <<< "${items}")" = '{"type":"Issue","id":"10","repo":"org/repo","reason":"blocked - skipping"}' ]
    grep -q "blocked - skipping" "${args_log}"
}

# --- main() blocked Discord notification integration --------------------------

@test "main sends blocked notification when a direct Issue is blocked" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 0; }
    local _notif_log="${TEST_TMP}/notif_log"
    notify_discord_blocked_item() { printf 'type=%s id=%s\n' "$1" "$2" >> "${_notif_log}"; }

    run main
    [ "${status}" -eq 0 ]
    grep -q 'type=Issue id=10' "${_notif_log}"
}

# --- main() Blocked Issue with no plan is re-invoked to plan --------------------

# main mocks for Issue 10, Blocked, with no open PR, on the given board status and comments.
setup_main_blocked_issue_mocks() {
    local board_status="$1" comments_json="$2"
    setup_main_mocks
    _BLOCKED_BOARD_STATUS="${board_status}"
    _BLOCKED_ISSUE_JSON="{\"title\":\"T\",\"body\":\"\",\"state\":\"OPEN\",\"labels\":[{\"name\":\"Blocked\"}],\"comments\":${comments_json},\"assignees\":[],\"milestone\":null}"
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_issue_json() { printf '%s\n' "${_BLOCKED_ISSUE_JSON}"; }
    board_substatus_for_item() { printf '%s\n' "${_BLOCKED_BOARD_STATUS}"; }
    tool_stub_session_log "${TEST_TMP}/invoke_log" 'invoked\n'
    notify_discord_blocked_issue_replanning() { printf 'replanning id=%s\n' "$1" >> "${TEST_TMP}/replan_notif_log"; }
}

@test "main still skips a Blocked Issue that has a plan posted" {
    setup_main_blocked_issue_mocks "Planning" '[{"body":"## Implementation Plan\n\n1. Do it.","updatedAt":"2024-01-01"}]'

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #10 in org/repo is blocked - skipping"* ]]
    [[ "${output}" != *"re-invoking to plan"* ]]
    [ ! -f "${TEST_TMP}/invoke_log" ]
    [ ! -f "${TEST_TMP}/replan_notif_log" ]
}

@test "main still skips a Blocked Issue with no plan once it is past Planning on the board" {
    setup_main_blocked_issue_mocks "Development" '[]'

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #10 in org/repo is blocked - skipping"* ]]
    [ ! -f "${TEST_TMP}/invoke_log" ]
}

@test "main still skips a Blocked Issue with no plan when its board status is unknown" {
    setup_main_blocked_issue_mocks "Unknown" '[]'

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #10 in org/repo is blocked - skipping"* ]]
    [ ! -f "${TEST_TMP}/invoke_log" ]
}

@test "main still skips a Blocked Issue with no plan whose idle budget is spent" {
    setup_main_blocked_issue_mocks "Planning" '[]'
    load_issue_invocation_counts() {
        ISSUE_INVOCATION_TOTAL=0
        ISSUE_INVOCATION_IDLE="${MAX_ISSUE_IDLE_INVOCATIONS}"
    }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #10 in org/repo is blocked - skipping"* ]]
    [ ! -f "${TEST_TMP}/invoke_log" ]
}

@test "main sends blocked notification for Issue with linked PR when the Issue itself is blocked" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 0; }
    local _notif_log="${TEST_TMP}/notif_log"
    notify_discord_blocked_item() { printf 'type=%s id=%s\n' "$1" "$2" >> "${_notif_log}"; }

    run main
    [ "${status}" -eq 0 ]
    grep -q 'type=Issue id=10' "${_notif_log}"
}
