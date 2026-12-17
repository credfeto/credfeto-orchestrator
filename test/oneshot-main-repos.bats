#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# The PR has merged.
stub_pr_merged() {
    fetch_pr_json() { printf '{"state":"MERGED","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}\n'; }
}

# --- dependency-prompt selection by branch, not label ---------------------------------------
# Issue-label sync copies a linked issue's "dependencies" label onto any bot PR, so the label must
# never select the CI-verify-only prompt that forbids code changes.

@test "pr_field dependency-branch matches depends/ and dependabot/ prefixes" {
    read_pr_fields '{"headRefName":"depends/dotnet/10.0.1"}'
    run pr_field dependency-branch
    [ "${output}" = true ]
    read_pr_fields '{"headRefName":"dependabot/github_actions/foo-1.2.3"}'
    run pr_field dependency-branch
    [ "${output}" = true ]
}

@test "pr_field dependency-branch does not match other branches or a mid-name depends" {
    read_pr_fields '{"headRefName":"chore/982-update-github-actions-version-pins"}'
    run pr_field dependency-branch
    [ "${output}" = false ]
    read_pr_fields '{"headRefName":"fix/depends/thing"}'
    run pr_field dependency-branch
    [ "${output}" = false ]
    read_pr_fields '{}'
    run pr_field dependency-branch
    [ "${output}" = false ]
}

@test "pr_should_use_dependency_prompt ignores a dependencies label on a non-dependency branch" {
    read_pr_fields '{"headRefName":"chore/982-update-github-actions-version-pins","labels":[{"name":"dependencies"}]}'
    run pr_should_use_dependency_prompt '{"headRefName":"chore/982-update-github-actions-version-pins","labels":[{"name":"dependencies"}]}'
    [ "${status}" -eq 1 ]
}

@test "pr_should_use_dependency_prompt accepts a depends/ branch" {
    read_pr_fields '{"headRefName":"depends/dotnet/10.0.1","labels":[],"files":[{"path":"global.json"}]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/dotnet/10.0.1","labels":[],"files":[{"path":"global.json"}]}'
    [ "${status}" -eq 0 ]
}

@test "pr_should_use_dependency_prompt falls back to the full flow when changes are requested" {
    read_pr_fields '{"headRefName":"dependabot/npm_and_yarn/x-1.0.0","reviewDecision":"CHANGES_REQUESTED"}'
    run pr_should_use_dependency_prompt '{"headRefName":"dependabot/npm_and_yarn/x-1.0.0","reviewDecision":"CHANGES_REQUESTED"}'
    [ "${status}" -eq 1 ]
}

@test "pr_should_use_dependency_prompt falls back to the full flow when a required check has failed" {
    tool_stub_answer 0 "" predicate pr-has-failed-required-check
    read_pr_fields '{"headRefName":"depends/update-xunit/3.0.1","reviewDecision":"APPROVED","statusCheckRollup":[{"name":"build-pre-release","status":"COMPLETED","conclusion":"FAILURE","isRequired":true}]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/update-xunit/3.0.1","reviewDecision":"APPROVED","statusCheckRollup":[{"name":"build-pre-release","status":"COMPLETED","conclusion":"FAILURE","isRequired":true}]}'
    [ "${status}" -eq 1 ]
}

@test "pr_should_use_dependency_prompt falls back to the full flow when a check of unknown required-ness has failed" {
    tool_stub_answer 0 "" predicate pr-has-failed-check-of-unknown-requiredness
    read_pr_fields '{"headRefName":"dependabot/nuget/x-1.0.1","statusCheckRollup":[{"name":"build","status":"COMPLETED","conclusion":"FAILURE"}]}'
    run pr_should_use_dependency_prompt '{"headRefName":"dependabot/nuget/x-1.0.1","statusCheckRollup":[{"name":"build","status":"COMPLETED","conclusion":"FAILURE"}]}'
    [ "${status}" -eq 1 ]
}

@test "pr_should_use_dependency_prompt keeps the verify-only prompt when only a non-required check failed or CI is green or pending" {
    read_pr_fields '{"headRefName":"depends/x","statusCheckRollup":[{"name":"badge","status":"COMPLETED","conclusion":"FAILURE","isRequired":false},{"name":"build","status":"COMPLETED","conclusion":"SUCCESS","isRequired":true}]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/x","statusCheckRollup":[{"name":"badge","status":"COMPLETED","conclusion":"FAILURE","isRequired":false},{"name":"build","status":"COMPLETED","conclusion":"SUCCESS","isRequired":true}]}'
    [ "${status}" -eq 0 ]
    read_pr_fields '{"headRefName":"depends/x","statusCheckRollup":[{"name":"build","status":"IN_PROGRESS","conclusion":null,"isRequired":true}]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/x","statusCheckRollup":[{"name":"build","status":"IN_PROGRESS","conclusion":null,"isRequired":true}]}'
    [ "${status}" -eq 0 ]
}

@test "pr_should_use_dependency_prompt falls back to the full flow for a DIRTY branch so the conflict gets resolved" {
    read_pr_fields '{"headRefName":"depends/update-x/1.2.3","mergeStateStatus":"DIRTY","autoMergeRequest":{"enabledAt":"now"},"statusCheckRollup":[]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/update-x/1.2.3","mergeStateStatus":"DIRTY","autoMergeRequest":{"enabledAt":"now"},"statusCheckRollup":[]}'
    [ "${status}" -eq 1 ]
}

@test "pr_should_use_dependency_prompt falls back to the full flow for a BEHIND branch the non-agentic rebase did not update" {
    read_pr_fields '{"headRefName":"depends/update-x/1.2.3","mergeStateStatus":"BEHIND","autoMergeRequest":{"enabledAt":"now"},"statusCheckRollup":[]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/update-x/1.2.3","mergeStateStatus":"BEHIND","autoMergeRequest":{"enabledAt":"now"},"statusCheckRollup":[]}'
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"dependabot/npm_and_yarn/x-1.2.3","mergeStateStatus":"BEHIND","statusCheckRollup":[]}'
    run pr_should_use_dependency_prompt '{"headRefName":"dependabot/npm_and_yarn/x-1.2.3","mergeStateStatus":"BEHIND","statusCheckRollup":[]}'
    [ "${status}" -eq 1 ]
}

@test "pr_should_use_dependency_prompt keeps the verify-only prompt for an up-to-date dependency branch with green checks" {
    for state in CLEAN UNSTABLE BLOCKED HAS_HOOKS; do
        read_pr_fields "{\"headRefName\":\"depends/update-x/1.2.3\",\"mergeStateStatus\":\"${state}\",\"statusCheckRollup\":[]}"
        run pr_should_use_dependency_prompt "{\"headRefName\":\"depends/update-x/1.2.3\",\"mergeStateStatus\":\"${state}\",\"statusCheckRollup\":[]}"
        [ "${status}" -eq 0 ]
    done
}

@test "pr_should_use_dependency_prompt keeps the verify-only prompt once a later run of the failed check passes" {
    read_pr_fields '{"headRefName":"depends/x","statusCheckRollup":[{"name":"build","workflowName":"CI","status":"COMPLETED","conclusion":"FAILURE","isRequired":true,"startedAt":"2026-10-25T10:00:00Z"},{"name":"build","workflowName":"CI","status":"COMPLETED","conclusion":"SUCCESS","isRequired":true,"startedAt":"2026-10-25T11:00:00Z"}]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/x","statusCheckRollup":[{"name":"build","workflowName":"CI","status":"COMPLETED","conclusion":"FAILURE","isRequired":true,"startedAt":"2026-10-25T10:00:00Z"},{"name":"build","workflowName":"CI","status":"COMPLETED","conclusion":"SUCCESS","isRequired":true,"startedAt":"2026-10-25T11:00:00Z"}]}'
    [ "${status}" -eq 0 ]
}

@test "pr_field dependency-branch never matches a PR from a fork, so a fork PR is not exempted from the human-driven check" {
    read_pr_fields '{"headRefName":"depends/x","isCrossRepository":true}'
    run pr_field dependency-branch
    [ "${output}" = false ]
    read_pr_fields '{"headRefName":"depends/x","isCrossRepository":false}'
    run pr_field dependency-branch
    [ "${output}" = true ]
    _GH_ME="testuser"
    local fork same
    fork='{"headRefName":"depends/x","isCrossRepository":true,"author":{"login":"alice"},"commits":[{"authors":[{"login":"alice"}]}]}'
    same='{"headRefName":"depends/x","isCrossRepository":false,"author":{"login":"alice"},"commits":[{"authors":[{"login":"alice"}]}]}'
    read_pr_fields "${fork}"
    run pr_is_human_driven "${fork}" '["alice"]'
    [ "${status}" -eq 0 ]
    read_pr_fields "${same}"
    run pr_is_human_driven "${same}" '["alice"]'
    [ "${status}" -eq 1 ]
}

@test "pr_should_use_dependency_prompt never applies to a PR from a fork, whatever its branch is called" {
    read_pr_fields '{"headRefName":"depends/dotnet/10.0.1","isCrossRepository":true,"files":[{"path":"global.json"}]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/dotnet/10.0.1","isCrossRepository":true,"files":[{"path":"global.json"}]}'
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"dependabot/npm_and_yarn/x-1.0.0","isCrossRepository":true}'
    run pr_should_use_dependency_prompt '{"headRefName":"dependabot/npm_and_yarn/x-1.0.0","isCrossRepository":true}'
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"depends/dotnet/10.0.1","isCrossRepository":false,"files":[{"path":"global.json"}]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/dotnet/10.0.1","isCrossRepository":false,"files":[{"path":"global.json"}]}'
    [ "${status}" -eq 0 ]
}

@test "fetch_pr_json asks gh for isCrossRepository" {
    local fields_log="${TEST_TMP}/fields.log"
    fetch_pr_fields_json() { printf '%s\n' "$2" > "${fields_log}"; printf '{}'; }
    fetch_pr_json 5
    grep -q 'isCrossRepository' "${fields_log}"
}

@test "pr_should_use_dependency_prompt falls back to the full flow while .deleteme.now is present" {
    tool_stub_answer 0 "" predicate pr-has-placeholder-file
    read_pr_fields '{"headRefName":"depends/x","files":[{"path":".deleteme.now"}]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/x","files":[{"path":".deleteme.now"}]}'
    [ "${status}" -eq 1 ]
}

# --- maintainer-adopted dependency PRs (#1977) -----------------------------------------------
# A dependency PR is adopted by trusted maintainers assigning it; one whose assignees are all
# trusted humans (never the orchestrator, the PR create bot or a GitHub bot) is the orchestrator's own PR, never a
# claim by another user.

@test "pr_should_use_dependency_prompt falls back to the full flow while a trusted comment is unaddressed (#1977)" {
    read_pr_fields '{"headRefName":"depends/update-x/1.2.3","statusCheckRollup":[]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/update-x/1.2.3","statusCheckRollup":[]}' true
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"depends/update-x/1.2.3","statusCheckRollup":[]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/update-x/1.2.3","statusCheckRollup":[]}' false
    [ "${status}" -eq 0 ]
    read_pr_fields '{"headRefName":"depends/update-x/1.2.3","statusCheckRollup":[]}'
    run pr_should_use_dependency_prompt '{"headRefName":"depends/update-x/1.2.3","statusCheckRollup":[]}'
    [ "${status}" -eq 0 ]
}

@test "pr_json_is_owner_adopted_dependency_pr is true only for a same-repository dependency branch whose assignees are all trusted, in any case (#1977)" {
    local trusted='["credfeto","Alice","testuser","prpixie","copilot-pull-request-reviewer","github-advanced-security[bot]"]'
    read_pr_fields '{"headRefName":"dependabot/nuget/x-1.0.1","assignees":[{"login":"credfeto"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"dependabot/nuget/x-1.0.1","assignees":[{"login":"credfeto"}]}' "${trusted}" testuser
    [ "${status}" -eq 0 ]
    # An organisation's repository: a trusted human maintainer, not the owner, holds it.
    read_pr_fields '{"headRefName":"depends/update-x/1.2.3","isCrossRepository":false,"assignees":[{"login":"ALICE"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/update-x/1.2.3","isCrossRepository":false,"assignees":[{"login":"ALICE"}]}' "${trusted}" testuser
    [ "${status}" -eq 0 ]
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"alice"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"alice"}]}' "${trusted}" testuser
    [ "${status}" -eq 0 ]
    # A trusted assignee beside an untrusted one, only untrusted, nobody, a fork, another branch.
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"mallory"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"mallory"}]}' "${trusted}" testuser
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"mallory"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"mallory"}]}' "${trusted}" testuser
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"depends/x","assignees":[]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[]}' "${trusted}" testuser
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"depends/x"}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x"}' "${trusted}" testuser
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"depends/x","isCrossRepository":true,"assignees":[{"login":"credfeto"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","isCrossRepository":true,"assignees":[{"login":"credfeto"}]}' "${trusted}" testuser
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"feat/x","labels":[{"name":"dependencies"}],"assignees":[{"login":"credfeto"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"feat/x","labels":[{"name":"dependencies"}],"assignees":[{"login":"credfeto"}]}' "${trusted}" testuser
    [ "${status}" -eq 1 ]
    # The orchestrator, the PR create bot and GitHub's bots never adopt one, even when listed as trusted.
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"TestUser"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"TestUser"}]}' "${trusted}" testuser
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"Copilot-Pull-Request-Reviewer"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"Copilot-Pull-Request-Reviewer"}]}' "${trusted}" testuser
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"github-advanced-security[bot]"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"github-advanced-security[bot]"}]}' "${trusted}" testuser
    [ "${status}" -eq 1 ]
    # No trusted list, or one that is not JSON, adopts nothing.
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"credfeto"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"credfeto"}]}' "" testuser
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"credfeto"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"credfeto"}]}' "not json" testuser
    [ "${status}" -eq 1 ]
}

@test "pr_json_is_owner_adopted_dependency_pr leaves out the orchestrator and the PR create bot as neutral assignees (#1981)" {
    local trusted='["credfeto","alice","testuser","prpixie"]'
    # A trusted maintainer beside the PR create bot or the orchestrator, in any case: adopted.
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"prpixie"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"prpixie"}]}' "${trusted}" testuser
    [ "${status}" -eq 0 ]
    read_pr_fields '{"headRefName":"dependabot/nuget/x-1.0.1","assignees":[{"login":"PrPixie"},{"login":"Alice"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"dependabot/nuget/x-1.0.1","assignees":[{"login":"PrPixie"},{"login":"Alice"}]}' "${trusted}" testuser
    [ "${status}" -eq 0 ]
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"TestUser"},{"login":"credfeto"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"TestUser"},{"login":"credfeto"}]}' "${trusted}" testuser
    [ "${status}" -eq 0 ]
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"testuser"},{"login":"prpixie"},{"login":"alice"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"testuser"},{"login":"prpixie"},{"login":"alice"}]}' "${trusted}" testuser
    [ "${status}" -eq 0 ]
    # A PR create bot set by the operator is the neutral one.
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"dependency-pixie"}]}'
    PR_CREATOR_LOGIN=dependency-pixie run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"dependency-pixie"}]}' "${trusted}" testuser
    [ "${status}" -eq 0 ]
    # Only neutral assignees: not adopted.
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"prpixie"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"prpixie"}]}' "${trusted}" testuser
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"prpixie"},{"login":"testuser"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"prpixie"},{"login":"testuser"}]}' "${trusted}" testuser
    [ "${status}" -eq 1 ]
    # Any other assignee still stands it off: an untrusted human, a GitHub bot, beside a neutral one too.
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"mallory"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"mallory"}]}' "${trusted}" testuser
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"prpixie"},{"login":"mallory"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"prpixie"},{"login":"mallory"}]}' "${trusted}" testuser
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"prpixie"},{"login":"mallory"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"prpixie"},{"login":"mallory"}]}' "${trusted}" testuser
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"prpixie"},{"login":"copilot-pull-request-reviewer"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"prpixie"},{"login":"copilot-pull-request-reviewer"}]}' "${trusted}" testuser
    [ "${status}" -eq 1 ]
    # Neutral assignees never make a feature branch, a fork or an untrusted list adopted.
    read_pr_fields '{"headRefName":"feat/x","assignees":[{"login":"credfeto"},{"login":"prpixie"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"feat/x","assignees":[{"login":"credfeto"},{"login":"prpixie"}]}' "${trusted}" testuser
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"depends/x","isCrossRepository":true,"assignees":[{"login":"credfeto"},{"login":"prpixie"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","isCrossRepository":true,"assignees":[{"login":"credfeto"},{"login":"prpixie"}]}' "${trusted}" testuser
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"prpixie"}]}'
    run pr_json_is_owner_adopted_dependency_pr '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"prpixie"}]}' "" testuser
    [ "${status}" -eq 1 ]
}

@test "pr_json_assigned_to_another does not stand off a dependency PR a trusted maintainer holds beside the PR create bot (#1981)" {
    local trusted='["credfeto","alice"]'
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"prpixie"}]}'
    run pr_json_assigned_to_another '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"prpixie"}]}' testuser "${trusted}"
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"prpixie"},{"login":"mallory"},{"login":"credfeto"}]}'
    run pr_json_assigned_to_another '{"headRefName":"depends/x","assignees":[{"login":"prpixie"},{"login":"mallory"},{"login":"credfeto"}]}' testuser "${trusted}"
    [ "${status}" -eq 0 ]
    read_pr_fields '{"headRefName":"feat/x","assignees":[{"login":"credfeto"},{"login":"prpixie"}]}'
    run pr_json_assigned_to_another '{"headRefName":"feat/x","assignees":[{"login":"credfeto"},{"login":"prpixie"}]}' testuser "${trusted}"
    [ "${status}" -eq 0 ]
}

@test "pr_json_assigned_to_another stands off any untrusted assignee, but not the orchestrator, nobody or the trusted maintainers of an adopted dependency PR (#1977)" {
    local trusted='["credfeto","alice"]'
    # Assigned to someone else: a feature PR, a dependency PR, a labelled one, a maintainer beside them.
    read_pr_fields '{"headRefName":"feat/x","assignees":[{"login":"mallory"}]}'
    run pr_json_assigned_to_another '{"headRefName":"feat/x","assignees":[{"login":"mallory"}]}' testuser "${trusted}"
    [ "${status}" -eq 0 ]
    read_pr_fields '{"headRefName":"dependabot/npm_and_yarn/x-1.0.0","assignees":[{"login":"mallory"}]}'
    run pr_json_assigned_to_another '{"headRefName":"dependabot/npm_and_yarn/x-1.0.0","assignees":[{"login":"mallory"}]}' testuser "${trusted}"
    [ "${status}" -eq 0 ]
    read_pr_fields '{"headRefName":"feat/x","labels":[{"name":"dependencies"}],"assignees":[{"login":"mallory"}]}'
    run pr_json_assigned_to_another '{"headRefName":"feat/x","labels":[{"name":"dependencies"}],"assignees":[{"login":"mallory"}]}' testuser "${trusted}"
    [ "${status}" -eq 0 ]
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"mallory"}]}'
    run pr_json_assigned_to_another '{"headRefName":"depends/x","assignees":[{"login":"credfeto"},{"login":"mallory"}]}' testuser "${trusted}"
    [ "${status}" -eq 0 ]
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"prpixie"}]}'
    run pr_json_assigned_to_another '{"headRefName":"depends/x","assignees":[{"login":"prpixie"}]}' testuser '["credfeto","prpixie"]'
    [ "${status}" -eq 0 ]
    # A feature PR assigned to a trusted maintainer is still someone else's.
    read_pr_fields '{"headRefName":"feat/x","assignees":[{"login":"credfeto"}]}'
    run pr_json_assigned_to_another '{"headRefName":"feat/x","assignees":[{"login":"credfeto"}]}' testuser "${trusted}"
    [ "${status}" -eq 0 ]
    # Without the trusted list, a dependency PR's maintainer is someone else too.
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"credfeto"}]}'
    run pr_json_assigned_to_another '{"headRefName":"depends/x","assignees":[{"login":"credfeto"}]}' testuser
    [ "${status}" -eq 0 ]
    # Not someone else's: the orchestrator's (in any case, beside others), nobody's, the adopted one.
    read_pr_fields '{"headRefName":"feat/x","assignees":[{"login":"mallory"},{"login":"TestUser"}]}'
    run pr_json_assigned_to_another '{"headRefName":"feat/x","assignees":[{"login":"mallory"},{"login":"TestUser"}]}' testuser "${trusted}"
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"feat/x","assignees":[]}'
    run pr_json_assigned_to_another '{"headRefName":"feat/x","assignees":[]}' testuser "${trusted}"
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"feat/x"}'
    run pr_json_assigned_to_another '{"headRefName":"feat/x"}' testuser "${trusted}"
    [ "${status}" -eq 1 ]
    read_pr_fields '{"headRefName":"depends/x","assignees":[{"login":"CREDFETO"},{"login":"alice"}]}'
    run pr_json_assigned_to_another '{"headRefName":"depends/x","assignees":[{"login":"CREDFETO"},{"login":"alice"}]}' testuser "${trusted}"
    [ "${status}" -eq 1 ]
}

@test "main gives a maintainer-adopted dependency PR with an unaddressed trusted comment the full flow, told it is a dependency PR (#1977)" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 2026-11-18T10:00:00Z predicate pr-latest-trusted-comment-timestamp
    tool_stub_answer 0 '- credfeto (comment, 2026-11-18T10:00:00Z):
Please also bump y' predicate pr-unaddressed-trusted-comments
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    get_trusted_logins() { printf '["credfeto","testuser"]\n'; }
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"dependabot/nuget/x-1.0.1","comments":[{"author":{"login":"credfeto"},"createdAt":"2026-11-18T10:00:00Z","body":"Please also bump y"}],"reviews":[],"statusCheckRollup":[],"files":[{"path":"a.csproj"}],"isCrossRepository":false,"assignees":[{"login":"credfeto"}]}\n'; }
    fingerprint_pr_json() { printf 'fp-new\n'; }
    load_pr_fingerprint() { printf 'fp-old\n'; }
    pr_json_has_blocked_label() { return 1; }
    _GH_ME="testuser"
    build_pr_claude_md() {
        printf '%s %s\n' "$7" "${13:-}" > "${TEST_TMP}/flags"
        printf '%s' "${10}" > "${TEST_TMP}/comments"
        printf 'mock-pr-claude-md\n'
    }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"assigned to another user"* ]]
    [[ "${output}" == *"Found actionable PullRequest #5"* ]]
    [ "$(cat "${TEST_TMP}/flags")" = "false true" ]
    grep -q "Please also bump y" "${TEST_TMP}/comments"
}

@test "main keeps the verify-only prompt for a maintainer-adopted dependency PR with nothing unaddressed (#1977)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"depends/update-x/1.2.3","comments":[],"reviews":[],"statusCheckRollup":[],"files":[{"path":"a.csproj"}],"isCrossRepository":false,"assignees":[{"login":"credfeto"}]}\n'; }
    fingerprint_pr_json() { printf 'fp-new\n'; }
    load_pr_fingerprint() { printf 'fp-old\n'; }
    pr_json_has_blocked_label() { return 1; }
    _GH_ME="testuser"
    build_pr_claude_md() {
        printf '%s %s\n' "$7" "${13:-}" > "${TEST_TMP}/flags"
        printf 'mock-pr-claude-md\n'
    }

    run main
    [ "${status}" -eq 0 ]
    [ "$(cat "${TEST_TMP}/flags")" = "true true" ]
}

# Runs main once over a single feed PR with the given head branch, files JSON and isCrossRepository
# value, and prints the is_dependency_pr argument main passed to build_pr_claude_md.
main_dependency_flag() {
    local head="$1" files="$2" cross="$3"
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    PR_HEAD="${head}" PR_FILES="${files}" PR_CROSS="${cross}"
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[{"name":"dependencies"}],"headRefOid":"abc","headRefName":"%s","comments":[],"reviews":[],"statusCheckRollup":[],"files":%s,"isCrossRepository":%s}\n' "${PR_HEAD}" "${PR_FILES}" "${PR_CROSS}"; }
    fingerprint_pr_json() { printf 'fp-new\n'; }
    load_pr_fingerprint() { printf 'fp-old\n'; }
    pr_json_has_blocked_label() { return 1; }
    _GH_ME="testuser"
    build_pr_claude_md() { printf '%s\n' "$7" > "${TEST_TMP}/is_dependency_pr"; printf 'mock-pr-claude-md\n'; }
    run main
    [ "${status}" -eq 0 ]
    cat "${TEST_TMP}/is_dependency_pr"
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

@test "pr_is_human_driven returns 1 when the bot has authored a commit" {
    tool_stub_answer 0 "" predicate commits-have-author-identity
    _GH_ME="testuser"
    read_pr_fields '{"labels":[],"author":{"login":"testuser"},"commits":[{"authors":[{"login":"testuser"}]}]}'
    run pr_is_human_driven '{"labels":[],"author":{"login":"testuser"},"commits":[{"authors":[{"login":"testuser"}]}]}' '["credfeto"]'
    [ "${status}" -eq 1 ]
}

@test "pr_is_human_driven returns 1 when login is unresolved but GIT_USER_EMAIL matches (#1294)" {
    tool_stub_answer 0 "" predicate commits-have-author-identity
    _GH_ME="testuser"
    GIT_USER_EMAIL="bot@example.com"
    read_pr_fields '{"labels":[],"author":{"login":"testuser"},"commits":[{"authors":[{"login":null,"email":"bot@example.com"}]}]}'
    run pr_is_human_driven '{"labels":[],"author":{"login":"testuser"},"commits":[{"authors":[{"login":null,"email":"bot@example.com"}]}]}' '["credfeto"]'
    [ "${status}" -eq 1 ]
}

@test "pr_is_human_driven still returns 0 for a human takeover even if a co-author email matches GIT_USER_EMAIL (spoofing guard, #1294 review)" {
    # A human taking over a bot-created PR could add a "Co-Authored-By" trailer carrying the
    # bot's own commit-author email (trivially copyable from the bot's git history) without ever
    # controlling the bot's GitHub account. The resolved login on that commit is genuinely the
    # human's own — the human-takeover verdict must not flip back to "still bot-driven" just
    # because an unauthenticated email string happens to match.
    _GH_ME="testuser"
    GIT_USER_EMAIL="bot@example.com"
    read_pr_fields '{"labels":[],"author":{"login":"testuser"},"commits":[{"authors":[{"login":"humanuser","email":"someone@example.com"},{"login":"humanuser","email":"bot@example.com"}]}]}'
    run pr_is_human_driven '{"labels":[],"author":{"login":"testuser"},"commits":[{"authors":[{"login":"humanuser","email":"someone@example.com"},{"login":"humanuser","email":"bot@example.com"}]}]}' '["credfeto"]'
    [ "${status}" -eq 0 ]
}

@test "pr_is_human_driven still detects a bot-created taken-over PR when the sole commit's email does not match GIT_USER_EMAIL (#1294)" {
    # Regression guard: the email fallback must not swallow the existing "zero bot commits"
    # takeover signal (author.login == bot, but no commit — bot or otherwise-matching-email —
    # was ever authored by the bot) into a false "still bot-driven" verdict.
    _GH_ME="testuser"
    GIT_USER_EMAIL="bot@example.com"
    read_pr_fields '{"labels":[],"author":{"login":"testuser"},"commits":[{"authors":[{"login":null,"email":"someone-else@example.com"}]}]}'
    run pr_is_human_driven '{"labels":[],"author":{"login":"testuser"},"commits":[{"authors":[{"login":null,"email":"someone-else@example.com"}]}]}' '["credfeto"]'
    [ "${status}" -eq 0 ]
}

@test "pr_is_human_driven returns 0 for a bot-created PR with zero bot commits (taken over)" {
    _GH_ME="testuser"
    read_pr_fields '{"labels":[],"author":{"login":"testuser"},"commits":[{"authors":[{"login":"credfeto"}]}]}'
    run pr_is_human_driven '{"labels":[],"author":{"login":"testuser"},"commits":[{"authors":[{"login":"credfeto"}]}]}' '["credfeto"]'
    [ "${status}" -eq 0 ]
}

@test "pr_is_human_driven returns 0 for a PR opened by the PR create bot with zero bot commits (taken over) (#1517)" {
    _GH_ME="testuser"
    read_pr_fields '{"labels":[],"author":{"login":"prpixie"},"commits":[{"authors":[{"login":"credfeto"}]}]}'
    run pr_is_human_driven '{"labels":[],"author":{"login":"prpixie"},"commits":[{"authors":[{"login":"credfeto"}]}]}' '["credfeto"]'
    [ "${status}" -eq 0 ]
}

@test "pr_is_human_driven returns 1 for a PR opened by the PR create bot that has the AI agent's commits (#1517)" {
    tool_stub_answer 0 "" predicate commits-have-author-identity
    _GH_ME="testuser"
    read_pr_fields '{"labels":[],"author":{"login":"prpixie"},"commits":[{"authors":[{"login":"testuser"}]}]}'
    run pr_is_human_driven '{"labels":[],"author":{"login":"prpixie"},"commits":[{"authors":[{"login":"testuser"}]}]}' '["credfeto"]'
    [ "${status}" -eq 1 ]
}

@test "pr_is_human_driven exempts a not-yet-claimed dependency-bump PR opened under the bot's own login (credfeto-enum-source-generation#118)" {
    _GH_ME="testuser"
    # The bump tooling's commit is authored by the trusted owner login, and this one rare case
    # got opened under the bot's own account instead of the usual app/github-actions — with zero
    # bot commits yet, that would otherwise look identical to a real takeover. The "depends/"
    # branch — set once at push time, never by label-sync — must win instead.
    read_pr_fields '{"labels":[],"headRefName":"depends/update-funfair.codeanalysis/7.2.6.2145","author":{"login":"testuser"},"commits":[{"authors":[{"login":"credfeto"}]}]}'
    run pr_is_human_driven '{"labels":[],"headRefName":"depends/update-funfair.codeanalysis/7.2.6.2145","author":{"login":"testuser"},"commits":[{"authors":[{"login":"credfeto"}]}]}' '["credfeto"]'
    [ "${status}" -eq 1 ]
}

@test "pr_is_human_driven still stands off a taken-over bot PR on a non-depends branch (#1134 guard)" {
    _GH_ME="testuser"
    # A real feature-branch takeover must not be exempted just because it also carries a
    # dependencies-ish label — the branch-name exemption above must not widen this hole.
    read_pr_fields '{"labels":[{"name":"dependencies"}],"headRefName":"fix/123-something","author":{"login":"testuser"},"commits":[{"authors":[{"login":"credfeto"}]}]}'
    run pr_is_human_driven '{"labels":[{"name":"dependencies"}],"headRefName":"fix/123-something","author":{"login":"testuser"},"commits":[{"authors":[{"login":"credfeto"}]}]}' '["credfeto"]'
    [ "${status}" -eq 0 ]
}

@test "pr_is_human_driven returns 0 when a trusted human authored commits on a non-bot PR" {
    _GH_ME="testuser"
    read_pr_fields '{"labels":[],"author":{"login":"someone-else"},"commits":[{"authors":[{"login":"credfeto"}]}]}'
    run pr_is_human_driven '{"labels":[],"author":{"login":"someone-else"},"commits":[{"authors":[{"login":"credfeto"}]}]}' '["credfeto"]'
    [ "${status}" -eq 0 ]
}

@test "pr_is_human_driven returns 1 for an untrusted automation PR (dependabot-style, unlabelled)" {
    _GH_ME="testuser"
    read_pr_fields '{"labels":[],"author":{"login":"app/dependabot"},"commits":[{"authors":[{"login":"app/dependabot"}]}]}'
    run pr_is_human_driven '{"labels":[],"author":{"login":"app/dependabot"},"commits":[{"authors":[{"login":"app/dependabot"}]}]}' '["credfeto"]'
    [ "${status}" -eq 1 ]
}

@test "pr_is_human_driven returns 2 when the identity lookup fails" {
    _GH_ME=""
    GH_USER_RETRY_ATTEMPTS=1
    GH_USER_RETRY_DELAY_SECS=0
    make_stub gh 'exit 1'
    read_pr_fields '{"labels":[],"author":{"login":"testuser"},"commits":[]}'
    run pr_is_human_driven '{"labels":[],"author":{"login":"testuser"},"commits":[]}' '["credfeto"]'
    [ "${status}" -eq 2 ]
}

# --- main() skip_repos integration tests -------------------------------------
# These tests exercise the multi-repo iteration logic in main() by overriding
# all external-call functions.  No PATH stubs are used — all overrides are
# function-level so no teardown stub cleanup is required beyond the common hook.

@test "main is_skipped resets between iterations so different-repo items are not incorrectly skipped" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 "" predicate pr-is-terminal
    # Three-item scenario that exercises the is_skipped reset:
    # Item 1 (PR #5, org/repo): non-blocked, unchanged → skip_repos += org/repo (is_skipped stays false)
    # Item 2 (Issue #10, org/repo): for-loop matches skip_repos → is_skipped=true → "active work" skip
    # Item 3 (Issue #20, other/repo): is_skipped must be reset to false; without the reset it stays
    #   true from iteration 2 and incorrectly skips this different-repo item.
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":10,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false},{"id":20,"itemType":"Issue","repository":"other/repo","priority":3,"status":"Open","isOnHold":false}]'
    }
    # Auto-merge enabled makes the unchanged PR terminal, so it skips (rather than being
    # re-invoked to advance a phase) — this test exercises the skip_repos/is_skipped logic.
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"autoMergeRequest":{"enabledAt":"now"}}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 0; }

    run main
    [ "${status}" -eq 0 ]
    # Item 1: PR terminal (settled) → skip_repos += org/repo
    [[ "${output}" == *"PR #5 in org/repo: settled"* ]]
    # Item 2: Issue #10 correctly skipped via skip_repos (is_skipped=true at end of this iteration)
    [[ "${output}" == *"Skipping Issue #10 in org/repo — repo already has active work"* ]]
    # Item 3: Issue #20 must be evaluated (is_skipped reset to false) and hit the "blocked" path
    [[ "${output}" == *"Issue #20 in other/repo is blocked — skipping"* ]]
    # Must NOT see "repo already has active work" for other/repo (that would be the stale-is_skipped bug)
    [[ "${output}" != *"Skipping Issue #20 in other/repo — repo already has active work"* ]]
    [[ "${output}" == *"No actionable work items found"* ]]
}

@test "main skips same-repo issue when repo has a non-blocked unchanged PR in priorities" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 "" predicate pr-is-terminal
    # Item 1 (PR #5, org/repo): open, non-blocked, unchanged → skip_repos += org/repo, continue
    # Item 2 (Issue #10, org/repo): same repo → skipped with "repo already has active work"
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":10,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]'
    }
    # Auto-merge enabled makes the unchanged PR terminal, so it skips (rather than being
    # re-invoked to advance a phase) — this test exercises the skip_repos guard.
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"autoMergeRequest":{"enabledAt":"now"}}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo: settled"* ]]
    [[ "${output}" == *"Skipping Issue #10 in org/repo — repo already has active work"* ]]
    [[ "${output}" == *"No actionable work items found"* ]]
}

@test "main notifies Discord when a settled direct PR needs review approval (#1278)" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 "" predicate pr-is-terminal
    tool_stub_answer 0 "" predicate pr-needs-review-approval
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"autoMergeRequest":{"enabledAt":"now"},"reviewDecision":"REVIEW_REQUIRED"}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    local discord_log="${TEST_TMP}/discord_log"
    notify_discord_pr_needs_approval() { printf 'notified %s: %s\n' "$1" "$2" >> "${discord_log}"; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo: settled"* ]]
    [ -f "${discord_log}" ]
    grep -q '^notified 5: .*"title":"T"' "${discord_log}"
}

@test "main does not notify Discord when a settled direct PR is already approved (#1278)" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 "" predicate pr-is-terminal
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"autoMergeRequest":{"enabledAt":"now"},"reviewDecision":"APPROVED"}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    local discord_log="${TEST_TMP}/discord_log"
    notify_discord_pr_needs_approval() { printf 'notified\n' >> "${discord_log}"; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo: settled"* ]]
    [ ! -f "${discord_log}" ]
}

@test "main treats a direct PR as settled via the Workflow Status board fallback when auto-merge isn't supported (#1479)" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 "" predicate pr-is-terminal
    tool_stub_answer 0 "" predicate pr-needs-review-approval
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"autoMergeRequest":null,"reviewDecision":"REVIEW_REQUIRED"}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    pr_review_pipeline_finished_without_auto_merge() { return 0; }
    local discord_log="${TEST_TMP}/discord_log"
    notify_discord_pr_needs_approval() { printf 'notified %s: %s\n' "$1" "$2" >> "${discord_log}"; }
    invoke_claude() { printf 'called\n' >> "${TEST_TMP}/claude_log"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [ ! -f "${TEST_TMP}/claude_log" ]
    [[ "${output}" == *"PR #5 in org/repo: settled (ready to merge, nothing failed/pending) — no agent needed"* ]]
    [ -f "${discord_log}" ]
    grep -q '^notified 5: .*"title":"T"' "${discord_log}"
}

@test "main arms a missing auto-merge on a direct PR at Human Review when the repo allows auto-merge, instead of calling it settled (#1798)" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 "" predicate pr-is-terminal
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"1111111111111111111111111111111111111111","comments":[],"reviews":[],"statusCheckRollup":[],"autoMergeRequest":null,"reviewDecision":"APPROVED"}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json() { printf 'fp-same\n'; }
    load_pr_fingerprint() { printf 'fp-same\n'; }
    pr_review_pipeline_finished_without_auto_merge() { return 0; }
    repo_allows_auto_merge() { [ "$1" = "org/repo" ]; }
    arm_missing_auto_merge() {
        printf '%s %s\n' "$1" "$2" >> "${TEST_TMP}/arm_log"
        return 0
    }
    invoke_claude() {
        printf 'called\n' >> "${TEST_TMP}/claude_log"
        printf '12345678-1234-1234-1234-123456789abc\n'
    }

    run main
    [ "${status}" -eq 0 ]
    [ "$(cat "${TEST_TMP}/arm_log")" = "5 org/repo" ]
    [[ "${output}" == *"PR #5 in org/repo: auto-merge armed after missing auto-merge"* ]]
    [[ "${output}" != *"settled"* ]]
    [ ! -f "${TEST_TMP}/claude_log" ]
}

@test "main keeps the #1479 settled fallback, with no arm, for a direct PR on a repo that does not allow auto-merge (#1798)" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 "" predicate pr-is-terminal
    tool_stub_answer 0 "" predicate pr-needs-review-approval
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"1111111111111111111111111111111111111111","comments":[],"reviews":[],"statusCheckRollup":[],"autoMergeRequest":null,"reviewDecision":"REVIEW_REQUIRED"}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json() { printf 'fp-same\n'; }
    load_pr_fingerprint() { printf 'fp-same\n'; }
    pr_review_pipeline_finished_without_auto_merge() { return 0; }
    repo_allows_auto_merge() { return 1; }
    arm_missing_auto_merge() {
        printf 'armed\n' >> "${TEST_TMP}/arm_log"
        return 0
    }

    run main
    [ "${status}" -eq 0 ]
    [ ! -f "${TEST_TMP}/arm_log" ]
    [[ "${output}" == *"PR #5 in org/repo: settled (ready to merge, nothing failed/pending) — no agent needed"* ]]
}

@test "main defers a direct PR whose checks are pending without arming a missing auto-merge (#1798)" {
    tool_stub_answer 0 "" predicate pr-has-pending-ci-checks
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"1111111111111111111111111111111111111111","comments":[],"reviews":[],"statusCheckRollup":[{"isRequired":true,"status":"IN_PROGRESS"}],"autoMergeRequest":null,"reviewDecision":"REVIEW_REQUIRED"}\n'; }
    pr_json_has_blocked_label() { return 1; }
    pr_review_pipeline_finished_without_auto_merge() { return 0; }
    repo_allows_auto_merge() { return 0; }
    arm_missing_auto_merge() {
        printf 'armed\n' >> "${TEST_TMP}/arm_log"
        return 0
    }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo: CI checks pending — deferring"* ]]
    [ ! -f "${TEST_TMP}/arm_log" ]
}

@test "main leaves a direct PR whose auto-merge is already armed settled, with no arm (#1798)" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 "" predicate pr-is-terminal
    tool_stub_answer 0 "" predicate pr-needs-review-approval
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"1111111111111111111111111111111111111111","comments":[],"reviews":[],"statusCheckRollup":[],"autoMergeRequest":{"enabledAt":"now"},"reviewDecision":"REVIEW_REQUIRED"}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json() { printf 'fp-same\n'; }
    load_pr_fingerprint() { printf 'fp-same\n'; }
    repo_allows_auto_merge() { return 0; }
    arm_missing_auto_merge() {
        printf 'armed\n' >> "${TEST_TMP}/arm_log"
        return 0
    }

    run main
    [ "${status}" -eq 0 ]
    [ ! -f "${TEST_TMP}/arm_log" ]
    [[ "${output}" == *"PR #5 in org/repo: settled (ready to merge, nothing failed/pending) — no agent needed"* ]]
}

@test "main does not call a direct PR settled when arming its missing auto-merge fails, so the agent finalises it (#1798)" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer_once 0 "" predicate pr-is-terminal
    tool_stub_answer_once 3 "" predicate pr-is-terminal
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"1111111111111111111111111111111111111111","comments":[],"reviews":[],"statusCheckRollup":[],"autoMergeRequest":null,"reviewDecision":"REVIEW_REQUIRED"}\n'; }
    pr_json_has_blocked_label() { return 1; }
    pr_review_pipeline_finished_without_auto_merge() { return 0; }
    repo_allows_auto_merge() { return 0; }
    arm_missing_auto_merge() { return 1; }
    invoke_claude() {
        printf 'called\n' >> "${TEST_TMP}/claude_log"
        printf '12345678-1234-1234-1234-123456789abc\n'
    }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo: could not arm the missing auto-merge — not settled"* ]]
    [[ "${output}" != *"settled (ready to merge"* ]]
    [ -f "${TEST_TMP}/claude_log" ]
}

@test "main arms a missing auto-merge on a pivot PR at Human Review when the repo allows auto-merge (#1798)" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 "" predicate pr-is-terminal
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json() { printf '{"state":"OPEN","title":"PR title","body":"","isDraft":false,"labels":[],"headRefOid":"1111111111111111111111111111111111111111","comments":[],"reviews":[],"statusCheckRollup":[],"autoMergeRequest":null,"reviewDecision":"REVIEW_REQUIRED"}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json() { printf 'fp-same\n'; }
    load_pr_fingerprint() { printf 'fp-same\n'; }
    fingerprint_issue_json() { printf 'issue-fp-same\n'; }
    load_issue_fingerprint() { printf 'issue-fp-same\n'; }
    pr_review_pipeline_finished_without_auto_merge() { return 0; }
    repo_allows_auto_merge() { return 0; }
    arm_missing_auto_merge() {
        printf '%s %s\n' "$1" "$2" >> "${TEST_TMP}/arm_log"
        return 0
    }
    invoke_claude() {
        printf 'called\n' >> "${TEST_TMP}/claude_log"
        printf '12345678-1234-1234-1234-123456789abc\n'
    }

    run main
    [ "${status}" -eq 0 ]
    [ "$(cat "${TEST_TMP}/arm_log")" = "99 org/repo" ]
    [[ "${output}" == *"PR #99 in org/repo: auto-merge armed after missing auto-merge"* ]]
    [[ "${output}" != *"settled"* ]]
    [ ! -f "${TEST_TMP}/claude_log" ]
}

@test "main does not treat a direct PR as settled when autoMergeRequest is null and the board fallback doesn't match either (#1479)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"autoMergeRequest":null,"reviewDecision":"REVIEW_REQUIRED"}\n'; }
    pr_json_has_blocked_label() { return 1; }
    # pr_review_pipeline_finished_without_auto_merge defaults to false (setup_main_mocks) - not
    # overridden here, so the board never claims the pipeline finished.
    invoke_claude() { printf 'called\n' >> "${TEST_TMP}/claude_log"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"settled"* ]]
    [ -f "${TEST_TMP}/claude_log" ]
}

@test "main notifies Discord waiting on CI for a direct PR with pending required checks (#1375)" {
    tool_stub_answer 0 "" predicate pr-has-pending-ci-checks
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"feature/x","comments":[],"reviews":[],"statusCheckRollup":[{"isRequired":true,"status":"IN_PROGRESS"}]}\n'; }
    pr_json_has_blocked_label() { return 1; }
    local waiting_log="${TEST_TMP}/waiting_log"
    notify_discord_pr_waiting() {
        local branch
        branch=$(printf '%s' "$2" | jq -r '.headRefName // empty')
        printf 'id=%s branch=%s progress=%s\n' "$1" "${branch}" "$4" >> "${waiting_log}"
    }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo: CI checks pending — deferring"* ]]
    [ -f "${waiting_log}" ]
    grep -q '^id=5 branch=feature/x progress=Waiting on CI$' "${waiting_log}"
}

@test "main notifies Discord waiting on human review for a settled direct PR (#1375)" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 "" predicate pr-is-terminal
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"feature/x","comments":[],"reviews":[],"statusCheckRollup":[],"autoMergeRequest":{"enabledAt":"now"},"reviewDecision":"APPROVED"}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    local waiting_log="${TEST_TMP}/waiting_log"
    notify_discord_pr_waiting() {
        local branch
        branch=$(printf '%s' "$2" | jq -r '.headRefName // empty')
        printf 'id=%s branch=%s progress=%s\n' "$1" "${branch}" "$4" >> "${waiting_log}"
    }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo: settled"* ]]
    [ -f "${waiting_log}" ]
    grep -q '^id=5 branch=feature/x progress=Waiting on human review$' "${waiting_log}"
}

@test "main evaluates second PR in same repo when first PR is unchanged" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer_once 0 "" predicate pr-is-terminal
    tool_stub_answer_once 3 "" predicate pr-is-terminal
    # Item 1 (PR #5, org/repo): open, non-blocked, unchanged → skip_repos += org/repo, continue
    # Item 2 (PR #17, org/repo): same repo — PRs bypass the skip_repos guard → evaluated
    #   PR #17 fingerprint differs from saved → actionable → Claude invoked → exit 0
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":17,"itemType":"PullRequest","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]'
    }
    # PR #5 is unchanged; make it terminal (auto-merge enabled) so it skips instead of being
    # re-invoked to advance a phase. PR #17 is non-terminal and (below) fingerprint-changed.
    fetch_pr_json()             {
        if [ "$1" = "5" ]; then
            printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"mergeable":"MERGEABLE","mergeStateStatus":"CLEAN","headRefName":"branch-5","autoMergeRequest":{"enabledAt":"now"}}\n'
        else
            printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"mergeable":"MERGEABLE","mergeStateStatus":"CLEAN","headRefName":"branch-17"}\n'
        fi
    }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       {
        # First call (PR #5): return saved fingerprint so it is unchanged.
        # Second call (PR #17): return a different fingerprint so it is actionable.
        local _fp_call_file="${TEST_TMP}/_fp_call"
        [ -f "${_fp_call_file}" ] || printf '0' > "${_fp_call_file}"
        local _count
        _count=$(cat "${_fp_call_file}")
        _count=$((_count + 1))
        printf '%d' "${_count}" > "${_fp_call_file}"
        [ "${_count}" -eq 1 ] && printf 'fp-same\n' || printf 'fp-new\n'
    }
    load_pr_fingerprint()       {
        # PR #5 has a saved fingerprint; PR #17 has none.
        [ "$1" = "5" ] && printf 'fp-same\n' || printf ''
    }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo: settled"* ]]
    [[ "${output}" != *"Skipping PullRequest #17 in org/repo — repo already has active work"* ]]
    [[ "${output}" == *"Found actionable PullRequest #17 in org/repo"* ]]
}

@test "main does not add repo to skip_repos for a blocked PR in priorities so same-repo issue is still evaluated" {
    # Item 1 (PR #5, org/repo): blocked → skipped, NOT added to skip_repos
    # Item 2 (Issue #10, org/repo): must be evaluated; here it is also blocked → no work
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":10,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[{"name":"Blocked"}],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}\n'; }
    pr_json_has_blocked_label() { return 0; }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 0; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo is blocked — skipping (not counting as active work)"* ]]
    # Issue #10 must be evaluated (not falsely skipped due to skip_repos from the blocked PR)
    [[ "${output}" == *"Issue #10 in org/repo is blocked — skipping"* ]]
    [[ "${output}" != *"Skipping Issue #10 in org/repo — repo already has active work"* ]]
    [[ "${output}" == *"No actionable work items found"* ]]
}

@test "main does not add repo to skip_repos when switched-to PR is no longer open" {
    # Item 1 (Issue #10, org/repo): issue is open+unblocked, finds PR #99 via list (open at
    #   list time), but fetch returns MERGED — race condition.  Repo must NOT be added to
    #   skip_repos.
    # Item 2 (Issue #20, org/repo): same repo must still be evaluated; second call to
    #   find_open_nonblocked_pr_for_repo returns empty (PR gone); issue is blocked → no work.
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":20,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]'
    }
    # The function is called via $(...) substitution (subshell), so incrementing a variable
    # inside the function would not persist.  Use a temp file as a persistent call counter.
    local _pr_call_file="${TEST_TMP}/_pr_call"
    printf '0' > "${_pr_call_file}"
    find_open_nonblocked_pr_for_repo() {
        local _count
        _count=$(cat "${_pr_call_file}")
        _count=$((_count + 1))
        printf '%d' "${_count}" > "${_pr_call_file}"
        [ "${_count}" -eq 1 ] && printf '99\n' || printf ''
    }
    stub_pr_merged
    # Issue #10 (first call, pivot path): open, not blocked — allows the PR-state check to fire.
    # Issue #20 (second call, no-PR path): open, blocked.
    local _issue_call_file="${TEST_TMP}/_issue_call"
    printf '0' > "${_issue_call_file}"
    fetch_issue_json() {
        local _count
        _count=$(cat "${_issue_call_file}")
        _count=$((_count + 1))
        printf '%d' "${_count}" > "${_issue_call_file}"
        if [ "${_count}" -eq 1 ]; then
            printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'
        else
            printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'
        fi
    }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #99 in org/repo is no longer open — skipping"* ]]
    # Issue #20 must be evaluated (repo NOT in skip_repos)
    [[ "${output}" == *"Issue #20 in org/repo is blocked — skipping"* ]]
    [[ "${output}" != *"Skipping Issue #20 in org/repo — repo already has active work"* ]]
    [[ "${output}" == *"No actionable work items found"* ]]
}

@test "main skips same-repo issue when linked PR found via issue-to-PR pivot is unchanged" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 "" predicate pr-is-terminal
    # Item 1 (Issue #10, org/repo): find_open_nonblocked_pr_for_repo returns PR #99.
    #   Issue is open and unblocked; PR is open, non-blocked, fingerprint matches saved;
    #   issue fingerprint also matches saved → "unchanged — skipping repo".
    #   org/repo is added to skip_repos.
    # Item 2 (Issue #20, org/repo): same repo → "repo already has active work".
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":20,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    # Auto-merge enabled makes the unchanged pivot PR terminal, so it skips the repo rather than
    # being re-invoked to advance a phase — this test exercises the skip_repos pivot logic.
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"autoMergeRequest":{"enabledAt":"now"}}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    fingerprint_issue_json()    { printf 'issue-fp-same\n'; }
    load_issue_fingerprint()    { printf 'issue-fp-same\n'; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #99 in org/repo: settled"* ]]
    [[ "${output}" == *"Skipping Issue #20 in org/repo — repo already has active work"* ]]
    [[ "${output}" == *"No actionable work items found"* ]]
}

@test "main notifies Discord when a settled pivot PR needs review approval (#1278)" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 "" predicate pr-is-terminal
    tool_stub_answer 0 "" predicate pr-needs-review-approval
    # Same pivot scenario as above (Issue #10 → linked PR #99, settled), but the linked PR's
    # reviewDecision is REVIEW_REQUIRED — the notifier must fire from the issue-pivot call site,
    # not just the direct-PR one.
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"PR title","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"autoMergeRequest":{"enabledAt":"now"},"reviewDecision":"REVIEW_REQUIRED"}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    fingerprint_issue_json()    { printf 'issue-fp-same\n'; }
    load_issue_fingerprint()    { printf 'issue-fp-same\n'; }
    local discord_log="${TEST_TMP}/discord_log"
    notify_discord_pr_needs_approval() { printf 'notified %s: %s\n' "$1" "$2" >> "${discord_log}"; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #99 in org/repo: settled"* ]]
    [ -f "${discord_log}" ]
    grep -q '^notified 99: .*"title":"PR title"' "${discord_log}"
}

@test "main treats a pivot PR as settled via the Workflow Status board fallback when auto-merge isn't supported (#1479)" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 "" predicate pr-is-terminal
    tool_stub_answer 0 "" predicate pr-needs-review-approval
    # Same pivot scenario as above (Issue #10 → linked PR #99), but autoMergeRequest is null -
    # the fallback must still recognize the pipeline finished and both suppress the agent
    # invocation AND fire the review-needed nudge, from the issue-pivot call site.
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"PR title","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"autoMergeRequest":null,"reviewDecision":"REVIEW_REQUIRED"}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    fingerprint_issue_json()    { printf 'issue-fp-same\n'; }
    load_issue_fingerprint()    { printf 'issue-fp-same\n'; }
    pr_review_pipeline_finished_without_auto_merge() { return 0; }
    local discord_log="${TEST_TMP}/discord_log"
    notify_discord_pr_needs_approval() { printf 'notified %s: %s\n' "$1" "$2" >> "${discord_log}"; }
    invoke_claude() { printf 'called\n' >> "${TEST_TMP}/claude_log"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [ ! -f "${TEST_TMP}/claude_log" ]
    [[ "${output}" == *"PR #99 in org/repo: settled (ready to merge, nothing failed/pending) — no agent needed"* ]]
    [ -f "${discord_log}" ]
    grep -q '^notified 99: .*"title":"PR title"' "${discord_log}"
}

@test "main notifies Discord waiting on CI for a pivot PR with pending required checks (#1375)" {
    tool_stub_answer 0 "" predicate pr-has-pending-ci-checks
    # This is the ONLY CI-pending check a pivoted PR ever reaches (#1375 review) — the shared
    # Work block used to have its own (unreachable) copy where this notification was originally,
    # and mistakenly, wired up.
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"PR title","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"feature/y","comments":[],"reviews":[],"statusCheckRollup":[{"isRequired":true,"status":"IN_PROGRESS"}]}\n'; }
    pr_json_has_blocked_label() { return 1; }
    local waiting_log="${TEST_TMP}/waiting_log"
    notify_discord_pr_waiting() {
        local branch
        branch=$(printf '%s' "$2" | jq -r '.headRefName // empty')
        printf 'id=%s branch=%s progress=%s\n' "$1" "${branch}" "$4" >> "${waiting_log}"
    }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #99 in org/repo: CI checks pending — deferring"* ]]
    [ -f "${waiting_log}" ]
    grep -q '^id=99 branch=feature/y progress=Waiting on CI$' "${waiting_log}"
}

@test "main notifies Discord waiting on human review for a settled pivot PR (#1375)" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 "" predicate pr-is-terminal
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"PR title","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"feature/y","comments":[],"reviews":[],"statusCheckRollup":[],"autoMergeRequest":{"enabledAt":"now"},"reviewDecision":"APPROVED"}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    local waiting_log="${TEST_TMP}/waiting_log"
    notify_discord_pr_waiting() {
        local branch
        branch=$(printf '%s' "$2" | jq -r '.headRefName // empty')
        printf 'id=%s branch=%s progress=%s\n' "$1" "${branch}" "$4" >> "${waiting_log}"
    }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #99 in org/repo: settled"* ]]
    [ -f "${waiting_log}" ]
    grep -q '^id=99 branch=feature/y progress=Waiting on human review$' "${waiting_log}"
}

@test "main re-runs via pivot PR when PR unchanged but issue has new comment" {
    # Issue #10 has linked PR #99. PR fingerprint unchanged, but issue fingerprint changed
    # (user added a comment). Expect agent to be invoked.
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[{"body":"how to fix","updatedAt":"2024-01-01"}],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    fingerprint_issue_json()    { printf 'issue-fp-new\n'; }
    load_issue_fingerprint()    { printf 'issue-fp-old\n'; }
    local _invoke_log="${TEST_TMP}/invoke_log"
    invoke_claude() { printf 'invoked\n' >> "${_invoke_log}"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #10 in org/repo changed — re-running against PR #99"* ]]
    [ -f "${_invoke_log}" ]
}

@test "main re-runs via pivot PR when PR unchanged and issue has no saved fingerprint" {
    # Issue #10 has linked PR #99. PR fingerprint unchanged, but there is no saved issue
    # fingerprint yet (first run after the fix was deployed). Expect agent to be invoked
    # so the issue fingerprint is initialised.
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    fingerprint_issue_json()    { printf 'issue-fp-new\n'; }
    load_issue_fingerprint()    { printf ''; }
    local _invoke_log="${TEST_TMP}/invoke_log"
    invoke_claude() { printf 'invoked\n' >> "${_invoke_log}"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [ -f "${_invoke_log}" ]
}

@test "main invokes the agent for an unchanged draft PR within the idle budget via issue pivot (#1447)" {
    # Both the PR's and the linked issue's fingerprints are unchanged, and the PR is a draft: this
    # must still route through the same pr_should_advance_unchanged idle-budget check a non-draft
    # pivot PR already gets, not the old unconditional "still in draft — re-running" bypass.
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":true,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    fingerprint_issue_json()    { printf 'issue-fp-same\n'; }
    load_issue_fingerprint()    { printf 'issue-fp-same\n'; }
    save_pr_invocation_counts 99 2 2
    local _invoke_log="${TEST_TMP}/invoke_log"
    invoke_claude() { printf 'invoked\n' >> "${_invoke_log}"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #99 in org/repo unchanged — re-invoking to advance the next workflow phase"* ]]
    [ -f "${_invoke_log}" ]
}

@test "main re-runs an unchanged pivot PR that needs a rebase even when the board is Complete (#1557)" {
    # The direct-PR path re-runs an unchanged BEHIND/DIRTY PR before it consults the board; the
    # pivot path must too, or the board's phase is handed to the agent instead of the rebase.
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"fix/x","comments":[],"reviews":[],"statusCheckRollup":[],"mergeStateStatus":"DIRTY"}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    fingerprint_issue_json()    { printf 'issue-fp-same\n'; }
    load_issue_fingerprint()    { printf 'issue-fp-same\n'; }
    fetch_board_item_statuses() { return 0; }
    board_substatus_for_item()  { printf 'called\n' >> "${TEST_TMP}/board_lookups"; printf 'Complete'; }
    save_pr_invocation_counts 99 2 2
    local _invoke_log="${TEST_TMP}/invoke_log"
    invoke_claude() { printf 'invoked\n' >> "${_invoke_log}"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #99 in org/repo unchanged but DIRTY - re-running"* ]]
    [ ! -f "${TEST_TMP}/board_lookups" ]
    [ -f "${_invoke_log}" ]
}

@test "main rebases a handed-off BEHIND pivot PR that only waits on human review non-agentically, with no agent session (#1889)" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 "" predicate pr-needs-review-approval
    tool_stub_answer 0 "" predicate pr-is-terminal
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json()             { printf '%s\n' '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"fix/x","comments":[],"reviews":[],"reviewDecision":"REVIEW_REQUIRED","statusCheckRollup":[],"mergeStateStatus":"BEHIND","autoMergeRequest":{"enabledAt":"now"}}'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    fingerprint_issue_json()    { printf 'issue-fp-same\n'; }
    load_issue_fingerprint()    { printf 'issue-fp-same\n'; }
    notify_discord_pr_waiting() { printf '%s %s\n' "$1" "$4" >> "${TEST_TMP}/waiting_log"; }
    save_pr_invocation_counts 99 2 2
    local _invoke_log="${TEST_TMP}/invoke_log"
    invoke_claude() { printf 'invoked\n' >> "${_invoke_log}"; printf '12345678-1234-1234-1234-123456789abc\n'; }
    try_nonagentic_rebase()     { printf 'rebased %s\n' "$1" >> "${TEST_TMP}/rebase_log"; return 0; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #99 in org/repo: settled (ready to merge, nothing failed/pending) but BEHIND — trying the non-agentic rebase"* ]]
    [[ "${output}" != *"no agent needed"* ]]
    [[ "${output}" == *"PR #99 in org/repo unchanged but BEHIND - re-running (idle budget 2/${MAX_PR_IDLE_INVOCATIONS})"* ]]
    [[ "${output}" == *"PR #99 in org/repo rebased non-agentically — idle budget reset"* ]]
    grep -qx 'rebased fix/x' "${TEST_TMP}/rebase_log"
    grep -qx '99 Waiting on human review' "${TEST_TMP}/waiting_log"
    [ ! -f "${_invoke_log}" ]
    load_pr_invocation_counts 99
    [ "${PR_INVOCATION_IDLE}" -eq 0 ]
    [ "${PR_INVOCATION_TOTAL}" -eq 2 ]
}

@test "main hands a handed-off BEHIND pivot PR to the agent when its non-agentic rebase conflicts (#1889)" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 "" predicate pr-needs-review-approval
    tool_stub_answer 0 "" predicate pr-is-terminal
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json()             { printf '%s\n' '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"fix/x","comments":[],"reviews":[],"reviewDecision":"REVIEW_REQUIRED","statusCheckRollup":[],"mergeStateStatus":"BEHIND","autoMergeRequest":{"enabledAt":"now"}}'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    fingerprint_issue_json()    { printf 'issue-fp-same\n'; }
    load_issue_fingerprint()    { printf 'issue-fp-same\n'; }
    notify_discord_pr_waiting() { printf '%s %s\n' "$1" "$4" >> "${TEST_TMP}/waiting_log"; }
    save_pr_invocation_counts 99 2 2
    local _invoke_log="${TEST_TMP}/invoke_log"
    invoke_claude() { printf 'invoked\n' >> "${_invoke_log}"; printf '12345678-1234-1234-1234-123456789abc\n'; }
    try_nonagentic_rebase()     { printf 'rebased\n' >> "${TEST_TMP}/rebase_log"; return 1; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #99 in org/repo: settled (ready to merge, nothing failed/pending) but BEHIND — trying the non-agentic rebase"* ]]
    [[ "${output}" == *"Non-agentic rebase of PR #99 in org/repo had conflicts — handing off to agent"* ]]
    [ -f "${TEST_TMP}/rebase_log" ]
    [ -f "${_invoke_log}" ]
}

@test "main still leaves a handed-off CLEAN pivot PR that only waits on human review alone, with no rebase and no agent (#1889)" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 "" predicate pr-is-terminal
    tool_stub_answer 0 "" predicate pr-needs-review-approval
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json()             { printf '%s\n' '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"fix/x","comments":[],"reviews":[],"reviewDecision":"REVIEW_REQUIRED","statusCheckRollup":[],"mergeStateStatus":"CLEAN","autoMergeRequest":{"enabledAt":"now"}}'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    fingerprint_issue_json()    { printf 'issue-fp-same\n'; }
    load_issue_fingerprint()    { printf 'issue-fp-same\n'; }
    notify_discord_pr_waiting() { printf '%s %s\n' "$1" "$4" >> "${TEST_TMP}/waiting_log"; }
    save_pr_invocation_counts 99 2 2
    local _invoke_log="${TEST_TMP}/invoke_log"
    invoke_claude() { printf 'invoked\n' >> "${_invoke_log}"; printf '12345678-1234-1234-1234-123456789abc\n'; }
    try_nonagentic_rebase()     { printf 'rebased\n' >> "${TEST_TMP}/rebase_log"; return 0; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #99 in org/repo: settled (ready to merge, nothing failed/pending) — no agent needed"* ]]
    [[ "${output}" != *"re-running"* ]]
    [ ! -f "${TEST_TMP}/rebase_log" ]
    [ ! -f "${_invoke_log}" ]
    grep -qx '99 Waiting on human review' "${TEST_TMP}/waiting_log"
    load_pr_invocation_counts 99
    [ "${PR_INVOCATION_IDLE}" -eq 2 ]
}

@test "main charges the idle budget for an unchanged DIRTY pivot PR, and blocks it with the merge-conflict reason once the budget is exhausted (#1654)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"fix/x","comments":[],"reviews":[],"statusCheckRollup":[],"mergeStateStatus":"DIRTY"}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    fingerprint_issue_json()    { printf 'issue-fp-same\n'; }
    load_issue_fingerprint()    { printf 'issue-fp-same\n'; }
    save_pr_invocation_counts 99 2 "$((MAX_PR_IDLE_INVOCATIONS - 1))"
    local _invoke_log="${TEST_TMP}/invoke_log"
    invoke_claude() { printf 'invoked\n' >> "${_invoke_log}"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #99 in org/repo unchanged but DIRTY - re-running (idle budget $((MAX_PR_IDLE_INVOCATIONS - 1))/${MAX_PR_IDLE_INVOCATIONS})"* ]]
    [ -f "${_invoke_log}" ]
    load_pr_invocation_counts 99
    [ "${PR_INVOCATION_IDLE}" -eq "${MAX_PR_IDLE_INVOCATIONS}" ]
    [ "${PR_INVOCATION_TOTAL}" -eq 3 ]

    # The next tick finds the budget exhausted: Blocked with the merge-conflict reason, no session.
    rm -f "${_invoke_log}"
    export GH_CALL_LOG="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "${GH_CALL_LOG}"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #99 in org/repo: idle budget exhausted while unchanged and DIRTY — blocking"* ]]
    [ ! -f "${_invoke_log}" ]
    grep -q 'pr comment 99 --repo org/repo --body This PR has merge conflicts that the automation could not resolve' "${GH_CALL_LOG}"
}

@test "main defers a pivot PR whose only running check is a head-commit run absent from the rollup, without charging it (#1860)" {
    stub_pending_ci_checks_from_rollup
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":true,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[{"name":"ci","status":"COMPLETED","conclusion":"SKIPPED"}]}\n'; }
    head_commit_has_running_check_runs() { printf '%s %s\n' "$1" "$2" >> "${TEST_TMP}/head_lookups"; return 0; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    fingerprint_issue_json()    { printf 'issue-fp-same\n'; }
    load_issue_fingerprint()    { printf 'issue-fp-same\n'; }
    save_pr_invocation_counts 99 2 2
    CI_CHECK_TIMEOUT_MINUTES=60
    local _invoke_log="${TEST_TMP}/invoke_log"
    invoke_claude() { printf 'invoked\n' >> "${_invoke_log}"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [ ! -f "${_invoke_log}" ]
    [[ "${output}" == *"PR #99 in org/repo: CI checks pending — deferring"* ]]
    [ "$(cat "${TEST_TMP}/head_lookups")" = "org/repo abc" ]
    load_pr_invocation_counts 99
    [ "${PR_INVOCATION_IDLE}" -eq 2 ]
    [ "${PR_INVOCATION_TOTAL}" -eq 2 ]
}

@test "main does not charge the idle budget when a required check is still pending after the session, via issue pivot (#1463)" {
    stub_pending_ci_checks_from_rollup
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    # Same race as the direct-PR path equivalent test: the pre-invocation CI-pending check can
    # miss a check that is still genuinely running by the time the agent's own session checks
    # it, so the post-session re-check must catch it and leave the idle counter unchanged.
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    local _pr_json_call_file="${TEST_TMP}/_pr_json_calls"
    printf '0' > "${_pr_json_call_file}"
    fetch_pr_json() {
        local _count
        _count=$(cat "${_pr_json_call_file}")
        _count=$((_count + 1))
        printf '%d' "${_count}" > "${_pr_json_call_file}"
        if [ "${_count}" -eq 1 ]; then
            printf '{"state":"OPEN","title":"T","body":"","isDraft":true,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}\n'
        else
            printf '{"state":"OPEN","title":"T","body":"","isDraft":true,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[{"name":"ci","status":"IN_PROGRESS","conclusion":null,"isRequired":true}]}\n'
        fi
    }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    fingerprint_issue_json()    { printf 'issue-fp-same\n'; }
    load_issue_fingerprint()    { printf 'issue-fp-same\n'; }
    save_pr_invocation_counts 99 2 2
    local _invoke_log="${TEST_TMP}/invoke_log"
    invoke_claude() { printf 'invoked\n' >> "${_invoke_log}"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [ -f "${_invoke_log}" ]
    [[ "${output}" == *"PR #99 in org/repo: still CI-pending after this session — not counting it against the idle budget"* ]]
    load_pr_invocation_counts 99
    [ "${PR_INVOCATION_IDLE}" -eq 2 ]
    [ "${PR_INVOCATION_TOTAL}" -eq 3 ]
}

@test "main resets the idle budget when the board advances during the session, via issue pivot (#1474)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":true,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}\n'; }
    local _board_call_file="${TEST_TMP}/_board_calls"
    printf '0' > "${_board_call_file}"
    fetch_single_item_workflow_status() {
        local _count
        _count=$(cat "${_board_call_file}")
        _count=$((_count + 1))
        printf '%d' "${_count}" > "${_board_call_file}"
        [ "${_count}" -eq 1 ] && printf 'AI Review' || printf 'AI Security Review'
    }
    fetch_pr_latest_trusted_comment_timestamp() { printf ''; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    fingerprint_issue_json()    { printf 'issue-fp-same\n'; }
    load_issue_fingerprint()    { printf 'issue-fp-same\n'; }
    save_pr_invocation_counts 99 2 2
    local _invoke_log="${TEST_TMP}/invoke_log"
    invoke_claude() { printf 'invoked\n' >> "${_invoke_log}"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [ -f "${_invoke_log}" ]
    [[ "${output}" == *"PR #99 in org/repo: not charging this session against the idle budget (board moved from AI Review to AI Security Review)"* ]]
    load_pr_invocation_counts 99
    [ "${PR_INVOCATION_IDLE}" -eq 0 ]
    [ "${PR_INVOCATION_TOTAL}" -eq 3 ]
}

@test "main resets the idle budget when a new trusted comment is posted during the session, via issue pivot (#1474)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":true,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}\n'; }
    fetch_single_item_workflow_status() { printf 'Development'; }
    fetch_pr_latest_trusted_comment_timestamp() { printf '2026-09-19T12:00:00Z\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    fingerprint_issue_json()    { printf 'issue-fp-same\n'; }
    load_issue_fingerprint()    { printf 'issue-fp-same\n'; }
    save_pr_invocation_counts 99 2 2
    local _invoke_log="${TEST_TMP}/invoke_log"
    invoke_claude() { printf 'invoked\n' >> "${_invoke_log}"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [ -f "${_invoke_log}" ]
    [[ "${output}" == *"PR #99 in org/repo: not charging this session against the idle budget (a trusted comment arrived during the session and is left unaddressed for the next run)"* ]]
    load_pr_invocation_counts 99
    [ "${PR_INVOCATION_IDLE}" -eq 0 ]
    [ "${PR_INVOCATION_TOTAL}" -eq 3 ]
}

@test "main still charges the idle budget when neither the board nor comments changed, via issue pivot (#1474)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":true,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}\n'; }
    fetch_single_item_workflow_status() { printf 'AI Review'; }
    fetch_pr_latest_trusted_comment_timestamp() { printf ''; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    fingerprint_issue_json()    { printf 'issue-fp-same\n'; }
    load_issue_fingerprint()    { printf 'issue-fp-same\n'; }
    save_pr_invocation_counts 99 2 2
    local _invoke_log="${TEST_TMP}/invoke_log"
    invoke_claude() { printf 'invoked\n' >> "${_invoke_log}"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [ -f "${_invoke_log}" ]
    [[ "${output}" == *"no progress this session"* ]]
    load_pr_invocation_counts 99
    [ "${PR_INVOCATION_IDLE}" -eq 3 ]
    [ "${PR_INVOCATION_TOTAL}" -eq 3 ]
}

@test "main blocks unchanged draft PR reached via issue pivot once idle budget exhausted with a failed required check (#1447)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":true,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[{"name":"ci","status":"COMPLETED","conclusion":"FAILURE","isRequired":true}]}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    fingerprint_issue_json()    { printf 'issue-fp-same\n'; }
    load_issue_fingerprint()    { printf 'issue-fp-same\n'; }
    save_pr_invocation_counts 99 4 "${MAX_PR_IDLE_INVOCATIONS}"
    export GH_CALL_LOG="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "${GH_CALL_LOG}"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    invoke_claude() { printf 'called\n' >> "${TEST_TMP}/claude_log"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [ ! -f "${TEST_TMP}/claude_log" ]
    grep -q 'pr comment 99' "${GH_CALL_LOG}"
    grep -q 'Blocked' "${GH_CALL_LOG}"
}

@test "main blocks unchanged draft PR reached via issue pivot once idle budget exhausted with an unaddressed review request (#1447)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":true,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"reviewDecision":"CHANGES_REQUESTED","statusCheckRollup":[{"name":"ci","status":"COMPLETED","conclusion":"SUCCESS","isRequired":true}]}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    fingerprint_issue_json()    { printf 'issue-fp-same\n'; }
    load_issue_fingerprint()    { printf 'issue-fp-same\n'; }
    save_pr_invocation_counts 99 4 "${MAX_PR_IDLE_INVOCATIONS}"
    export GH_CALL_LOG="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "${GH_CALL_LOG}"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    invoke_claude() { printf 'called\n' >> "${TEST_TMP}/claude_log"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [ ! -f "${TEST_TMP}/claude_log" ]
    grep -q 'pr comment 99' "${GH_CALL_LOG}"
    grep -q 'Blocked' "${GH_CALL_LOG}"
}

@test "main blocks unchanged draft PR reached via issue pivot with idle budget exhausted and no known blocking reason (#1463)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":true,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[{"name":"ci","status":"COMPLETED","conclusion":"SUCCESS","isRequired":true}]}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    fingerprint_issue_json()    { printf 'issue-fp-same\n'; }
    load_issue_fingerprint()    { printf 'issue-fp-same\n'; }
    save_pr_invocation_counts 99 4 "${MAX_PR_IDLE_INVOCATIONS}"
    export GH_CALL_LOG="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "${GH_CALL_LOG}"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    invoke_claude() { printf 'called\n' >> "${TEST_TMP}/claude_log"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [ ! -f "${TEST_TMP}/claude_log" ]
    grep -q 'pr comment 99' "${GH_CALL_LOG}"
    grep -q 'Blocked' "${GH_CALL_LOG}"
}

@test "main saves issue fingerprint after running agent on PR via issue pivot" {
    # Issue #10 has linked PR #99. Issue fingerprint changed → agent runs on PR #99.
    # Expect save_issue_fingerprint called with original issue ID (10), not PR ID (99).
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    fingerprint_issue_json()    { printf 'issue-fp-new\n'; }
    load_issue_fingerprint()    { printf 'issue-fp-old\n'; }
    local _save_issue_log="${TEST_TMP}/save_issue_log"
    save_issue_fingerprint() { printf 'id=%s fp=%s\n' "$1" "$2" >> "${_save_issue_log}"; }

    run main
    [ "${status}" -eq 0 ]
    grep -q 'id=10' "${_save_issue_log}"
}

# --- main() git clean after session -------------------------------------------

@test "main runs git clean -fdX after invoke_claude succeeds for an Issue" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    local git_log="${TEST_TMP}/git_calls"
    cat > "${STUB_BIN}/git" << STUBEOF
#!/usr/bin/env bash
printf '%s\n' "\$*" >> "${git_log}"
exit 0
STUBEOF
    chmod +x "${STUB_BIN}/git"
    hash git

    run main
    [ "${status}" -eq 0 ]
    grep -q "clean -fdX" "${git_log}"
}

# --- pre-flight/infra container failure: budget exemption (#1133) --------------

@test "main does not count a pre-flight/infra container failure against the issue invocation budget (#1133)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    invoke_claude() { return 2; }

    run main
    # Exits 1, not 0, since #1361: a pre-flight container failure must make the systemd unit fail
    # so its OnFailure= handler alerts. Without that the unit reports success and the only
    # alerting path that survives a broken oneshot never fires. The budget exemption this test
    # exists for is unaffected — that is asserted below.
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"not counted against the invocation budget"* ]]
    [[ "${output}" == *"errors: 1"* ]]
    [[ "${output}" == *"exiting non-zero so the unit's OnFailure= handler reports it"* ]]

    load_issue_invocation_counts 10
    [ "${ISSUE_INVOCATION_TOTAL}" -eq 0 ]
    # The SEPARATE consecutive-infra-failure counter DOES advance (#1133 review).
    load_infra_failure_count "Issue" 10
    [ "${INFRA_FAILURE_COUNT}" -eq 1 ]
}

@test "main does not count a pre-flight/infra container failure against the PR invocation budget (#1133)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}\n'; }
    fingerprint_pr_json() { printf 'fp-new\n'; }
    load_pr_fingerprint() { printf 'fp-old\n'; }
    invoke_claude() { return 2; }

    run main
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"not counted against the invocation budget"* ]]

    load_pr_invocation_counts 5
    [ "${PR_INVOCATION_TOTAL}" -eq 0 ]
    load_infra_failure_count "PullRequest" 5
    [ "${INFRA_FAILURE_COUNT}" -eq 1 ]
}

@test "main skips the rest of the tick and exits 0 when pre-flight fails on GitHub SSH auth (#1846)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":11,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    local claude_log="${TEST_TMP}/claude_log"
    invoke_claude() {
        printf '%s\n' "$3" >> "${claude_log}"
        PREFLIGHT_GITHUB_SSH_AUTH_FAILED=1
        return 2
    }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"pre-flight git SSH auth failed — treating as a likely GitHub outage, skipping the rest of this tick"* ]]
    [[ "${output}" == *"not counted against the invocation budget"* ]]
    [[ "${output}" != *"exiting non-zero"* ]]
    # Only the first item was tried: the tick stopped picking items after it.
    [ "$(cat "${claude_log}")" = "10" ]

    load_issue_invocation_counts 10
    [ "${ISSUE_INVOCATION_TOTAL}" -eq 0 ]
    load_infra_failure_count "Issue" 10
    [ "${INFRA_FAILURE_COUNT}" -eq 1 ]
}

@test "main carries on to the next item after a pre-flight failure that is not GitHub SSH auth (#1846)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":11,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    local claude_log="${TEST_TMP}/claude_log"
    invoke_claude() {
        printf '%s\n' "$3" >> "${claude_log}"
        PREFLIGHT_GITHUB_SSH_AUTH_FAILED=0
        return 2
    }

    run main
    [ "${status}" -eq 1 ]
    [[ "${output}" != *"pre-flight git SSH auth failed"* ]]
    [[ "${output}" == *"2 item(s) had an agent container fail before Claude started — exiting non-zero"* ]]
    [ "$(cat "${claude_log}")" = "$(printf '10\n11')" ]
}

@test "main still exits 1 when an earlier item failed pre-flight for another reason before a GitHub SSH-auth failure (#1846)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":11,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false},{"id":12,"itemType":"Issue","repository":"org/repo","priority":3,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    local claude_log="${TEST_TMP}/claude_log"
    invoke_claude() {
        printf '%s\n' "$3" >> "${claude_log}"
        PREFLIGHT_GITHUB_SSH_AUTH_FAILED=0
        if [ "$3" = "11" ]; then
            PREFLIGHT_GITHUB_SSH_AUTH_FAILED=1
        fi
        return 2
    }

    run main
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"pre-flight git SSH auth failed — treating as a likely GitHub outage, skipping the rest of this tick"* ]]
    [[ "${output}" == *"1 earlier item(s) had an agent container fail before Claude started — exiting non-zero"* ]]
    [ "$(cat "${claude_log}")" = "$(printf '10\n11')" ]
}

@test "main still Blocks at MAX_CONSECUTIVE_INFRA_FAILURES on a GitHub SSH-auth pre-flight failure, then skips the rest of the tick (#1846)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":11,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    local claude_log="${TEST_TMP}/claude_log"
    invoke_claude() {
        printf '%s\n' "$3" >> "${claude_log}"
        PREFLIGHT_GITHUB_SSH_AUTH_FAILED=1
        return 2
    }
    apply_blocked_label() {
        printf 'BLOCKED %s #%s\n' "$1" "$2"
        return 0
    }
    make_stub gh 'exit 0'
    save_infra_failure_count "Issue" 10 "$((MAX_CONSECUTIVE_INFRA_FAILURES - 1))"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"BLOCKED Issue #10"* ]]
    [[ "${output}" == *"pre-flight git SSH auth failed — treating as a likely GitHub outage, skipping the rest of this tick"* ]]
    [ "$(cat "${claude_log}")" = "10" ]
}

@test "main escalates to Blocked after MAX_CONSECUTIVE_INFRA_FAILURES consecutive host infra failures (#1133 review)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    invoke_claude() {
        PREFLIGHT_FAILURE_KIND="name-conflict"
        return 2
    }
    apply_blocked_label() { printf 'BLOCKED %s #%s\n' "$1" "$2"; return 0; }
    make_stub gh 'exit 0'
    save_infra_failure_count "Issue" 10 "$(( MAX_CONSECUTIVE_INFRA_FAILURES - 1 ))"

    run main
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"BLOCKED Issue #10"* ]]
    [[ "${output}" == *"failed ${MAX_CONSECUTIVE_INFRA_FAILURES} times in a row before Claude could even start"* ]]
    [[ "${output}" == *"blocked: 1"* ]]
}

@test "main posts the infra-failure reason as the comment body and to Discord when escalating (#1140 review)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    invoke_claude() {
        PREFLIGHT_FAILURE_KIND="name-conflict"
        return 2
    }
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    local _notif_log="${TEST_TMP}/discord_calls"
    notify_discord_blocked_item() { printf 'type=%s id=%s reason=%s\n' "$1" "$2" "$3" >> "${_notif_log}"; }
    save_infra_failure_count "Issue" 10 "$(( MAX_CONSECUTIVE_INFRA_FAILURES - 1 ))"

    run main
    [ "${status}" -eq 1 ]
    grep -q "issue comment 10 --repo org/repo --body This item's agent container has failed ${MAX_CONSECUTIVE_INFRA_FAILURES} times in a row before Claude could even start" "${call_log}"
    grep -q "type=Issue id=10 reason=This item's agent container has failed ${MAX_CONSECUTIVE_INFRA_FAILURES} times in a row before Claude could even start" "${_notif_log}"
}

# --- item branch checkout and pre-flight skip (#1914) -----------------------------

# One feed PR, #5 in org/repo, with the given head branch and isCrossRepository value, whose
# fingerprint changed, so main reaches the work block for it.
setup_main_feed_pr() {
    local head="$1" cross="${2:-false}"
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    PR_HEAD="${head}" PR_CROSS="${cross}"
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"%s","comments":[],"reviews":[],"statusCheckRollup":[],"files":[],"isCrossRepository":%s}\n' "${PR_HEAD}" "${PR_CROSS}"; }
    fingerprint_pr_json() { printf 'fp-new\n'; }
    load_pr_fingerprint() { printf 'fp-old\n'; }
    pr_json_has_blocked_label() { return 1; }
    _GH_ME="testuser"
}

# One feed Issue, #10 in org/repo, with no PR, that main works.
setup_main_feed_issue() {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
}

@test "main checks out a PR item's head branch before launching it (#1914)" {
    setup_main_feed_pr feature/sdk-bump
    local log="${TEST_TMP}/calls"
    checkout_item_branch() { printf 'checkout %s\n' "$1" >> "${log}"; }
    invoke_claude() { printf 'invoke %s %s\n' "$2" "$3" >> "${log}"; }

    run main
    [ "${status}" -eq 0 ]
    [ "$(cat "${log}")" = "$(printf 'checkout feature/sdk-bump\ninvoke PullRequest 5')" ]
}

@test "main keeps an Issue, and a PR from a fork, on main (#1914)" {
    local log="${TEST_TMP}/calls"
    setup_main_feed_issue
    checkout_item_branch() { printf '%s\n' "$1" >> "${log}"; }
    run main
    [ "${status}" -eq 0 ]

    setup_main_feed_pr feature/from-fork true
    checkout_item_branch() { printf '%s\n' "$1" >> "${log}"; }
    run main
    [ "${status}" -eq 0 ]
    [ "$(cat "${log}")" = "$(printf 'main\nmain')" ]
}

@test "main skips an item whose branch cannot be checked out, without Blocking or charging it (#1914)" {
    setup_main_feed_pr feature/sdk-bump
    local claude_log="${TEST_TMP}/claude_log"
    checkout_item_branch() { return 1; }
    invoke_claude() { printf '%s\n' "$3" >> "${claude_log}"; }
    apply_blocked_label() {
        printf 'BLOCKED %s #%s\n' "$1" "$2"
        return 0
    }

    run main
    [ "${status}" -eq 0 ]
    [ "$(grep -c "could not check out its branch 'feature/sdk-bump' — retrying next tick" <<< "${output}")" -eq 1 ]
    [[ "${output}" != *"BLOCKED"* ]]
    [ ! -f "${claude_log}" ]
    [ ! -f "$(pr_invocation_guard_file_path 5)" ]
    [ ! -f "$(infra_failure_guard_file_path PullRequest 5)" ]
}

@test "main skips an item when the checkout cannot be returned to main, without Blocking or charging it (#1914)" {
    setup_main_feed_issue
    local claude_log="${TEST_TMP}/claude_log"
    ensure_repo_current() { return 3; }
    invoke_claude() { printf '%s\n' "$3" >> "${claude_log}"; }
    apply_blocked_label() {
        printf 'BLOCKED %s #%s\n' "$1" "$2"
        return 0
    }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Skipping Issue #10 in org/repo: the checkout could not be returned to main and rebased"* ]]
    [[ "${output}" != *"BLOCKED"* ]]
    [ ! -f "${claude_log}" ]
    [ ! -f "$(invocation_guard_file_path Issue 10)" ]
}

@test "main skips a PR item while the checkout holds uncommitted changes on another queued item's branch (#1914, #1917)" {
    setup_main_feed_pr feature/sdk-bump
    local log="${TEST_TMP}/calls"
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":6,"itemType":"PullRequest","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json() {
        local head="${PR_HEAD}"
        [ "$1" = "6" ] && head="feature/other-item"
        printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"%s","comments":[],"reviews":[],"statusCheckRollup":[],"files":[],"isCrossRepository":false}\n' "${head}"
    }
    tool_stub_answer 0 6 github open-prs --repo org/repo --head feature/other-item
    ensure_repo_current() {
        DIRTY_BRANCH="feature/other-item"
        return 1
    }
    autostash_dirty_checkout() { printf 'stash %s\n' "$1" >> "${log}"; }
    invoke_claude() { printf 'invoke %s\n' "$3" >> "${log}"; }
    apply_blocked_label() {
        printf 'BLOCKED %s #%s\n' "$1" "$2"
        return 0
    }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Skipping PullRequest #5 in org/repo: the checkout has uncommitted changes on 'feature/other-item', which is not this item's branch (PullRequest #6 in the queue owns it)"* ]]
    [[ "${output}" != *"BLOCKED"* ]]
    # Nothing is stashed, and the item that owns the branch gets the checkout.
    [ "$(cat "${log}")" = "invoke 6" ]
    [ ! -f "$(pr_invocation_guard_file_path 5)" ]
}

@test "main still works the queued Issue that owns a dirty checkout after a same-repo PR is skipped for it (#2051)" {
    setup_main_feed_pr feature/sdk-bump
    local log="${TEST_TMP}/calls"
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":10,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    # No open PR on the Issue's branch, so the Issue still owns it (#2053).
    tool_stub_answer 0 "" github open-prs
    ensure_repo_current() {
        DIRTY_BRANCH="fix/10-precheck"
        return 1
    }
    autostash_dirty_checkout() { printf 'stash %s\n' "$1" >> "${log}"; }
    invoke_claude() { printf 'invoke %s %s\n' "$2" "$3" >> "${log}"; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Skipping PullRequest #5 in org/repo: the checkout has uncommitted changes on 'fix/10-precheck', which is not this item's branch (Issue #10 in the queue owns it)"* ]]
    # The skipped PR did not serialize the repo, so the owning Issue gets the checkout.
    [[ "${output}" != *"Skipping Issue #10 in org/repo — repo already has active work"* ]]
    [ "$(cat "${log}")" = "invoke Issue 10" ]
}

@test "main keeps a repo serialized by an earlier item when a later PR is skipped for a dirty checkout (#2051)" {
    setup_main_feed_pr feature/sdk-bump
    local log="${TEST_TMP}/calls"
    priorities_feed_stub() {
        printf '%s\n' '[{"id":4,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":2,"status":"Open","isOnHold":false},{"id":10,"itemType":"Issue","repository":"org/repo","priority":3,"status":"Open","isOnHold":false}]'
    }
    # PR #4's state cannot be fetched, which serializes the repo (#1134).
    fetch_pr_json() {
        [ "$1" = "4" ] && return 1
        printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"%s","comments":[],"reviews":[],"statusCheckRollup":[],"files":[],"isCrossRepository":false}\n' "${PR_HEAD}"
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    ensure_repo_current() {
        DIRTY_BRANCH="fix/10-precheck"
        return 1
    }
    autostash_dirty_checkout() { printf 'stash %s\n' "$1" >> "${log}"; }
    invoke_claude() { printf 'invoke %s %s\n' "$2" "$3" >> "${log}"; }

    run main
    [[ "${output}" == *"Failed to fetch state for PR #4 in org/repo"* ]]
    [[ "${output}" == *"Skipping PullRequest #5 in org/repo: the checkout has uncommitted changes on 'fix/10-precheck'"* ]]
    # PR #5 only drops its own mark: the repo stays serialized by PR #4.
    [[ "${output}" == *"Skipping Issue #10 in org/repo — repo already has active work"* ]]
    [ ! -f "${log}" ]
}

@test "main stashes a dirty checkout whose owning Issue has a Blocked PR, and works a same-repo PR (#2053)" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 "" predicate labels-include-blocked
    setup_main_feed_pr feature/sdk-bump
    local log="${TEST_TMP}/calls"
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":10,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]'
    }
    tool_stub_answer 0 77 github open-prs --repo org/repo --head fix/10-precheck
    make_stub gh 'case "$*" in *"pr view 77"*) printf "{\"labels\":[{\"name\":\"Blocked\"}]}" ;; esac'
    ensure_repo_current() {
        printf 'ensure\n' >> "${log}"
        if [ -z "${_dirty_reported:-}" ]; then
            _dirty_reported=1
            DIRTY_BRANCH="fix/10-precheck"
            return 1
        fi
        return 0
    }
    autostash_dirty_checkout() { printf 'stash %s\n' "$1" >> "${log}"; }
    checkout_item_branch() { printf 'checkout %s\n' "$1" >> "${log}"; }
    invoke_claude() { printf 'invoke %s\n' "$3" >> "${log}"; }
    apply_blocked_label() {
        printf 'BLOCKED %s #%s\n' "$1" "$2"
        return 0
    }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"uncommitted changes on"* ]]
    [[ "${output}" != *"BLOCKED"* ]]
    [ "$(cat "${log}")" = "$(printf 'ensure\nstash fix/10-precheck\nensure\ncheckout feature/sdk-bump\ninvoke 5')" ]
}

@test "main stashes a dirty checkout on a branch no queued item owns and runs the item on its own branch (#1917)" {
    setup_main_feed_pr feature/sdk-bump
    local log="${TEST_TMP}/calls"
    ensure_repo_current() {
        printf 'ensure\n' >> "${log}"
        if [ -z "${_dirty_reported:-}" ]; then
            _dirty_reported=1
            DIRTY_BRANCH="feature/abandoned"
            return 1
        fi
        return 0
    }
    autostash_dirty_checkout() { printf 'stash %s\n' "$1" >> "${log}"; }
    checkout_item_branch() { printf 'checkout %s\n' "$1" >> "${log}"; }
    invoke_claude() { printf 'invoke %s\n' "$3" >> "${log}"; }
    apply_blocked_label() {
        printf 'BLOCKED %s #%s\n' "$1" "$2"
        return 0
    }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"uncommitted changes on"* ]]
    [[ "${output}" != *"BLOCKED"* ]]
    [ "$(cat "${log}")" = "$(printf 'ensure\nstash feature/abandoned\nensure\ncheckout feature/sdk-bump\ninvoke 5')" ]
}

@test "main stashes a dirty detached HEAD and runs the item (#1917)" {
    setup_main_feed_issue
    local log="${TEST_TMP}/calls"
    ensure_repo_current() {
        if [ -z "${_dirty_reported:-}" ]; then
            _dirty_reported=1
            DIRTY_BRANCH=""
            return 1
        fi
        return 0
    }
    autostash_dirty_checkout() { printf 'stash [%s]\n' "$1" >> "${log}"; }
    checkout_item_branch() { printf 'checkout %s\n' "$1" >> "${log}"; }
    invoke_claude() { printf 'invoke %s\n' "$3" >> "${log}"; }

    run main
    [ "${status}" -eq 0 ]
    [ "$(cat "${log}")" = "$(printf 'stash []\ncheckout main\ninvoke 10')" ]
}

@test "main still skips the item, without Blocking or charging it, when stashing an unowned dirty checkout fails (#1917)" {
    setup_main_feed_pr feature/sdk-bump
    local claude_log="${TEST_TMP}/claude_log"
    ensure_repo_current() {
        DIRTY_BRANCH="feature/abandoned"
        return 1
    }
    autostash_dirty_checkout() { return 1; }
    invoke_claude() { printf '%s\n' "$3" >> "${claude_log}"; }
    apply_blocked_label() {
        printf 'BLOCKED %s #%s\n' "$1" "$2"
        return 0
    }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"uncommitted changes on 'feature/abandoned', which is not this item's branch (no queued item owns it, but stashing it failed)"* ]]
    [[ "${output}" != *"BLOCKED"* ]]
    [ ! -f "${claude_log}" ]
    [ ! -f "$(pr_invocation_guard_file_path 5)" ]
}

@test "main hands a dirty checkout to the agent of the item whose branch it is on, without switching branch (#1914)" {
    setup_main_feed_pr feature/sdk-bump
    local log="${TEST_TMP}/calls"
    ensure_repo_current() {
        DIRTY_BRANCH="feature/sdk-bump"
        return 1
    }
    checkout_item_branch() { printf 'checkout %s\n' "$1" >> "${log}"; }
    autostash_dirty_checkout() { printf 'stash %s\n' "$1" >> "${log}"; }
    invoke_claude() { printf 'invoke %s\n' "$3" >> "${log}"; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Repo not clean for org/repo — handing off to agent to recover"* ]]
    [ "$(cat "${log}")" = "invoke 5" ]
}

@test "main never Blocks an item whose own checkout fails the container pre-flight, and records the image and head (#1914)" {
    setup_main_feed_issue
    invoke_claude() {
        PREFLIGHT_GITHUB_SSH_AUTH_FAILED=0
        PREFLIGHT_FAILURE_KIND="container"
        return 2
    }
    current_agent_image_sha() { printf 'img1'; }
    checkout_head_sha() { printf 'head1'; }
    apply_blocked_label() {
        printf 'BLOCKED %s #%s\n' "$1" "$2"
        return 0
    }
    make_stub gh 'exit 0'
    # Past the host-fault threshold already: the item's own pre-flight failure must still not Block.
    save_infra_failure_count "Issue" 10 "${MAX_CONSECUTIVE_INFRA_FAILURES}"
    # It failed once already on this image and head, so this repeat parks it.
    record_preflight_failure Issue 10 head1 > /dev/null

    run main
    # Still a failed tick, so the unit's failure alert fires once for it.
    [ "${status}" -eq 1 ]
    [[ "${output}" != *"BLOCKED"* ]]
    [[ "${output}" != *"times in a row before Claude could even start"* ]]
    [ "$(grep -c "agent container failed its pre-flight on 'main' (head1) with image img1 — skipping it until the image or the branch changes" <<< "${output}")" -eq 1 ]
    [ "$(cat "$(preflight_failure_file_path Issue 10)")" = "img1 head1 2" ]
    [ ! -f "$(invocation_guard_file_path Issue 10)" ]
    # The host-fault counter is left as it was.
    load_infra_failure_count "Issue" 10
    [ "${INFRA_FAILURE_COUNT}" -eq "${MAX_CONSECUTIVE_INFRA_FAILURES}" ]
}

@test "main retries an item after its first pre-flight failure on an image and head, before parking it (#1914)" {
    setup_main_feed_issue
    invoke_claude() {
        PREFLIGHT_GITHUB_SSH_AUTH_FAILED=0
        PREFLIGHT_FAILURE_KIND="container"
        return 2
    }
    current_agent_image_sha() { printf 'img1'; }
    checkout_head_sha() { printf 'head1'; }

    run main
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"agent container failed its pre-flight on 'main' (head1) with image img1 (1/${PREFLIGHT_FAILURES_BEFORE_SKIP}) — retrying next tick"* ]]
    [ "$(cat "$(preflight_failure_file_path Issue 10)")" = "img1 head1 1" ]
    [ ! -f "$(invocation_guard_file_path Issue 10)" ]
    # The first failure still marks the item as touched, so the board is not reset on the retry.
    [ -f "$(infra_failure_guard_file_path Issue 10)" ]
}

@test "main skips an item whose pre-flight failure the tool cannot record, saying the record may be what failed (#252)" {
    setup_main_feed_issue
    invoke_claude() {
        PREFLIGHT_GITHUB_SSH_AUTH_FAILED=0
        PREFLIGHT_FAILURE_KIND="container"
        printf 'invoke %s\n' "$3" >> "${TEST_TMP}/invocations"
        return 2
    }
    current_agent_image_sha() { printf 'img1'; }
    checkout_head_sha() { printf 'head1'; }
    # The tool prints a record but fails: nothing it printed is taken for one
    tool_stub_answer 1 'img1 9' state record-preflight-failure

    run main
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"state record-preflight-failure failed (exit 1); taking the state change as not made"* ]]
    [[ "${output}" == *"agent container failed its pre-flight on 'main' (head1) and the image SHA could not be read or the failure could not be recorded — retrying next tick"* ]]
    [[ "${output}" != *"with image img1"* ]]
    [[ "${output}" == *"errors: 1"* ]]
    [ ! -f "$(preflight_failure_file_path Issue 10)" ]
    [ "$(cat "${TEST_TMP}/invocations")" = "invoke 10" ]
    [ ! -f "$(invocation_guard_file_path Issue 10)" ]
}

@test "main skips an item parked on a pre-flight failure without launching it while the image and head are unchanged (#1914)" {
    setup_main_feed_issue
    local claude_log="${TEST_TMP}/claude_log"
    invoke_claude() { printf '%s\n' "$3" >> "${claude_log}"; }
    current_agent_image_sha() { printf 'img1'; }
    checkout_head_sha() { printf 'head1'; }
    record_preflight_failure Issue 10 head1 > /dev/null
    record_preflight_failure Issue 10 head1 > /dev/null

    run main
    [ "${status}" -eq 0 ]
    [ ! -f "${claude_log}" ]
    [[ "${output}" == *"unchanged: 1"* ]]
    [[ "${output}" != *"failed its pre-flight"* ]]
    [ -f "$(preflight_failure_file_path Issue 10)" ]
}

@test "main launches a parked item again once the agent image changes, and clears its record after a real session (#1914)" {
    setup_main_feed_issue
    local claude_log="${TEST_TMP}/claude_log"
    invoke_claude() { printf '%s\n' "$3" >> "${claude_log}"; }
    current_agent_image_sha() { printf 'img1'; }
    checkout_head_sha() { printf 'head1'; }
    record_preflight_failure Issue 10 head1 > /dev/null
    current_agent_image_sha() { printf 'img2'; }

    run main
    [ "${status}" -eq 0 ]
    [ "$(cat "${claude_log}")" = "10" ]
    [[ "${output}" == *"agent image is now img2 (pre-flight failed on img1) — trying again"* ]]
    [ ! -f "$(preflight_failure_file_path Issue 10)" ]
}

@test "main does not escalate to Blocked below the consecutive-infra-failure threshold (#1133 review)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    invoke_claude() { return 2; }
    apply_blocked_label() { printf 'BLOCKED %s #%s\n' "$1" "$2"; return 0; }
    save_infra_failure_count "Issue" 10 "$(( MAX_CONSECUTIVE_INFRA_FAILURES - 2 ))"

    run main
    [ "${status}" -eq 1 ]
    [[ "${output}" != *"BLOCKED"* ]]
    [[ "${output}" == *"errors: 1"* ]]
}

@test "main does not reset the workflow board on a second consecutive infra failure (#1133 review)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    invoke_claude() { return 2; }
    local status_log="${TEST_TMP}/status_calls"
    update_workflow_status() { printf '%s %s %s\n' "$1" "$2" "$3" >> "${status_log}"; }
    # Simulate a prior tick's infra failure already having happened.
    save_infra_failure_count "Issue" 10 1

    run main
    [ "${status}" -eq 1 ]
    [ ! -f "${status_log}" ]
}

@test "main resets the workflow board on the very first attempt even though it fails (#1133 review)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    invoke_claude() { return 2; }
    local status_log="${TEST_TMP}/status_calls"
    update_workflow_status() { printf '%s %s %s\n' "$1" "$2" "$3" >> "${status_log}"; }

    run main
    [ "${status}" -eq 1 ]
    grep -q 'Issue 10 Not Started' "${status_log}"
}

@test "main clears the infra-failure streak once a real Claude session runs (#1133 review)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    save_infra_failure_count "Issue" 10 2
    invoke_claude() { return 0; }

    run main
    [ "${status}" -eq 0 ]
    load_infra_failure_count "Issue" 10
    [ "${INFRA_FAILURE_COUNT}" -eq 0 ]
}

@test "main still runs git clean -fdX and does not die when invoke_claude returns a pre-flight failure (#1133)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    invoke_claude() { return 2; }
    local git_log="${TEST_TMP}/git_calls"
    cat > "${STUB_BIN}/git" << STUBEOF
#!/usr/bin/env bash
printf '%s\n' "\$*" >> "${git_log}"
exit 0
STUBEOF
    chmod +x "${STUB_BIN}/git"
    hash git

    run main
    [ "${status}" -eq 1 ]
    grep -q "clean -fdX" "${git_log}"
    [[ "${output}" != *"Failed to invoke Claude"* ]]
}

@test "main runs git clean -fdX after invoke_claude succeeds for a PullRequest" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"feat/test","comments":[],"reviews":[],"statusCheckRollup":[],"mergeable":"MERGEABLE","mergeStateStatus":"CLEAN"}\n'; }
    fingerprint_pr_json() { printf 'fp-new\n'; }
    load_pr_fingerprint() { printf 'fp-old\n'; }
    local git_log="${TEST_TMP}/git_calls"
    cat > "${STUB_BIN}/git" << STUBEOF
#!/usr/bin/env bash
printf '%s\n' "\$*" >> "${git_log}"
exit 0
STUBEOF
    chmod +x "${STUB_BIN}/git"
    hash git

    run main
    [ "${status}" -eq 0 ]
    grep -q "clean -fdX" "${git_log}"
}

# --- issue-to-PR pivot: issue state/blocked checks ----------------------------

@test "main tags PR for investigation and skips when linked issue is no longer open" {
    # Issue #10 has a linked open PR #99, but the issue itself is CLOSED.
    # Expect: tag_pr_closed_issue called, no Claude invocation, repo not in skip_repos.
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"CLOSED","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    local _tag_log="${TEST_TMP}/tag_log"
    tag_pr_closed_issue() { printf 'pr=%s issue=%s\n' "$1" "$2" >> "${_tag_log}"; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #10 in org/repo is no longer open"* ]]
    [[ "${output}" == *"PR #99"* ]]
    [[ "${output}" != *"Starting new Claude session"* ]]
    [[ "${output}" == *"No actionable work items found"* ]]
    grep -q 'pr=99 issue=10' "${_tag_log}"
}

@test "main tags a closed-issue PR only once across ticks via the marker file, regardless of the PR's own labels (#1103 review)" {
    # Reproduces the reviewer-found regression: tag_pr_closed_issue must not be skipped just
    # because the PR happens to already carry Blocked (for a totally unrelated reason) — dedup
    # is the marker file keyed on the Issue, not a check of the PR's current labels. Two ticks:
    # first tags (marker absent), second is a no-op (marker present).
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"CLOSED","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    local _tag_log="${TEST_TMP}/tag_log"
    tag_pr_closed_issue() { printf 'pr=%s issue=%s\n' "$1" "$2" >> "${_tag_log}"; return 0; }

    run main
    [ "${status}" -eq 0 ]
    grep -q 'pr=99 issue=10' "${_tag_log}"
    [ "$(wc -l < "${_tag_log}")" -eq 1 ]

    run main
    [ "${status}" -eq 0 ]
    [ "$(wc -l < "${_tag_log}")" -eq 1 ]
}

@test "main skips issue-to-PR pivot without tagging PR when issue is blocked" {
    # Issue #10 has a linked open PR #99, but the issue is blocked.
    # Expect: blocked skip message, no tagging, no Claude invocation.
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    local _tag_log="${TEST_TMP}/tag_log"
    tag_pr_closed_issue() { printf 'pr=%s issue=%s\n' "$1" "$2" >> "${_tag_log}"; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #10 in org/repo is blocked — skipping"* ]]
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
    find_open_nonblocked_pr_for_repo() { printf ''; }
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
    find_open_nonblocked_pr_for_repo() { printf ''; }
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
    find_open_nonblocked_pr_for_repo() { printf ''; }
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
    find_open_nonblocked_pr_for_repo() { printf ''; }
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
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    local _notif_log="${TEST_TMP}/notif_log"
    notify_discord_no_work() { printf 'blocked=%s\n' "${2:-0}" >> "${_notif_log}"; }

    run main
    [ "${status}" -eq 0 ]
    grep -q 'blocked=1' "${_notif_log}"
}

@test "main passes unchanged count of 1 to no-work notification when a single issue fingerprint is unchanged" {
    setup_main_mocks
    stub_plan_already_self_heal_marked
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json()          { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    fingerprint_issue_json()    { printf 'fp-same\n'; }
    load_issue_fingerprint()    { printf 'fp-same\n'; }
    local _notif_log="${TEST_TMP}/notif_log"
    notify_discord_no_work() { printf 'unchanged=%s\n' "${3:-0}" >> "${_notif_log}"; }

    run main
    [ "${status}" -eq 0 ]
    grep -q 'unchanged=1' "${_notif_log}"
}

@test "main passes repo-active count to no-work notification when items are skipped for active repo" {
    tool_stub_answer 0 "" predicate pr-has-only-passed-checks
    tool_stub_answer 0 "" predicate pr-is-terminal
    # PR #5 (org/repo): unchanged → adds org/repo to skip_repos, count_unchanged=1
    # Issue #10 (org/repo): skipped because org/repo already in skip_repos, count_active_repo=1
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":10,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]'
    }
    # Auto-merge enabled makes the unchanged PR terminal so it is counted as unchanged/skipped.
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"autoMergeRequest":{"enabledAt":"now"}}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-same\n'; }
    load_pr_fingerprint()       { printf 'fp-same\n'; }
    local _notif_log="${TEST_TMP}/notif_log"
    notify_discord_no_work() { printf 'unchanged=%s active=%s\n' "${3:-0}" "${4:-0}" >> "${_notif_log}"; }

    run main
    [ "${status}" -eq 0 ]
    grep -q 'unchanged=1' "${_notif_log}"
    grep -q 'active=1' "${_notif_log}"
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
    find_open_nonblocked_pr_for_repo() { printf ''; }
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

@test "main does not block same-repo Issue after a successful non-agentic rebase of a direct PR (#1114)" {
    # PR #5 (org/repo): BEHIND → non-agentic rebase succeeds → item_repo removed from skip_repos.
    # Issue #10 (org/repo): same repo — must be evaluated, not skipped as "active work".
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":10,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json()              { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"feat/test","comments":[],"reviews":[],"statusCheckRollup":[],"mergeable":"MERGEABLE","mergeStateStatus":"BEHIND"}\n'; }
    pr_json_has_blocked_label()  { return 1; }
    fingerprint_pr_json()        { printf 'fp-new\n'; }
    load_pr_fingerprint()        { printf 'fp-old\n'; }
    try_nonagentic_rebase()      { return 0; }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json()           { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #5 in org/repo rebased non-agentically"* ]]
    [[ "${output}" == *"Issue #10 in org/repo is blocked — skipping"* ]]
    [[ "${output}" != *"Skipping Issue #10 in org/repo — repo already has active work"* ]]
}

@test "main does not block same-repo Issue after a successful non-agentic rebase via issue-to-PR pivot (#1114)" {
    # Issue #10 (org/repo): pivots to PR #99 which is BEHIND → non-agentic rebase succeeds
    #   → item_repo removed from skip_repos.
    # Issue #20 (org/repo): same repo — must be evaluated, not skipped as "active work".
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":20,"itemType":"Issue","repository":"org/repo","priority":2,"status":"Open","isOnHold":false}]'
    }
    local _pr_call_file="${TEST_TMP}/_pr_call"
    printf '0' > "${_pr_call_file}"
    find_open_nonblocked_pr_for_repo() {
        local _count
        _count=$(cat "${_pr_call_file}")
        _count=$((_count + 1))
        printf '%d' "${_count}" > "${_pr_call_file}"
        [ "${_count}" -eq 1 ] && printf '99\n' || printf ''
    }
    fetch_issue_json() {
        local _id="$1"
        if [ "${_id}" = "10" ]; then
            printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'
        else
            printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'
        fi
    }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"feat/test","comments":[],"reviews":[],"statusCheckRollup":[],"mergeable":"MERGEABLE","mergeStateStatus":"BEHIND"}\n'; }
    pr_json_has_blocked_label() { return 1; }
    fingerprint_pr_json()       { printf 'fp-new\n'; }
    load_pr_fingerprint()       { printf 'fp-old\n'; }
    try_nonagentic_rebase()     { return 0; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #99 in org/repo rebased non-agentically"* ]]
    [[ "${output}" == *"Issue #20 in org/repo is blocked — skipping"* ]]
    [[ "${output}" != *"Skipping Issue #20 in org/repo — repo already has active work"* ]]
}

# --- main() blocked Discord notification integration --------------------------

@test "main sends blocked notification when a PR in priorities is blocked" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[{"name":"Blocked"}],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}\n'; }
    pr_json_has_blocked_label() { return 0; }
    local _notif_log="${TEST_TMP}/notif_log"
    notify_discord_blocked_item() { printf 'type=%s id=%s\n' "$1" "$2" >> "${_notif_log}"; }

    run main
    [ "${status}" -eq 0 ]
    grep -q 'type=PullRequest id=5' "${_notif_log}"
}

@test "main sends blocked notification when a direct Issue is blocked" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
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
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '%s\n' "${_BLOCKED_ISSUE_JSON}"; }
    board_substatus_for_item() { printf '%s\n' "${_BLOCKED_BOARD_STATUS}"; }
    invoke_claude() { printf 'invoked\n' >> "${TEST_TMP}/invoke_log"; printf '12345678-1234-1234-1234-123456789abc\n'; }
    notify_discord_blocked_issue_replanning() { printf 'replanning id=%s\n' "$1" >> "${TEST_TMP}/replan_notif_log"; }
}

@test "main re-invokes a Blocked Issue in Planning with no plan posted" {
    setup_main_blocked_issue_mocks "Planning" '[]'

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #10 in org/repo is blocked with no plan posted, re-invoking to plan"* ]]
    [[ "${output}" != *"Issue #10 in org/repo is blocked — skipping"* ]]
    grep -q 'invoked' "${TEST_TMP}/invoke_log"
    grep -q 'replanning id=10' "${TEST_TMP}/replan_notif_log"
    issue_blocked_replan_marked 10
}

@test "main re-invokes a Blocked Issue in Not Started with no plan posted" {
    setup_main_blocked_issue_mocks "Not Started" '[{"body":"Waiting on a decision.","updatedAt":"2024-01-01"}]'

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #10 in org/repo is blocked with no plan posted, re-invoking to plan"* ]]
    grep -q 'invoked' "${TEST_TMP}/invoke_log"
}

@test "main still skips a Blocked Issue that has a plan posted" {
    setup_main_blocked_issue_mocks "Planning" '[{"body":"## Implementation Plan\n\n1. Do it.","updatedAt":"2024-01-01"}]'

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #10 in org/repo is blocked — skipping"* ]]
    [[ "${output}" != *"re-invoking to plan"* ]]
    [ ! -f "${TEST_TMP}/invoke_log" ]
    [ ! -f "${TEST_TMP}/replan_notif_log" ]
}

@test "main still skips a Blocked Issue with no plan once it is past Planning on the board" {
    setup_main_blocked_issue_mocks "Development" '[]'

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #10 in org/repo is blocked — skipping"* ]]
    [ ! -f "${TEST_TMP}/invoke_log" ]
}

@test "main still skips a Blocked Issue with no plan when its board status is unknown" {
    setup_main_blocked_issue_mocks "Unknown" '[]'

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #10 in org/repo is blocked — skipping"* ]]
    [ ! -f "${TEST_TMP}/invoke_log" ]
}

@test "main re-invokes a Blocked Issue with no plan only once per Blocked spell" {
    setup_main_blocked_issue_mocks "Planning" '[]'
    mark_issue_blocked_replan 10

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #10 in org/repo is blocked — skipping"* ]]
    [ ! -f "${TEST_TMP}/invoke_log" ]
}

@test "main still skips a Blocked Issue with no plan that the runaway cap blocked" {
    setup_main_blocked_issue_mocks "Planning" '[]'
    mkdir -p "${SESSION_BASE_DIR}"
    touch "$(runaway_blocked_marker_file_path "Issue" 10)"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #10 in org/repo is blocked — skipping"* ]]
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
    [[ "${output}" == *"Issue #10 in org/repo is blocked — skipping"* ]]
    [ ! -f "${TEST_TMP}/invoke_log" ]
}

@test "main clears the blocked-replan marker once the Issue is seen un-blocked" {
    setup_main_blocked_issue_mocks "Planning" '[]'
    _BLOCKED_ISSUE_JSON='{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}'
    mark_issue_blocked_replan 10

    run main
    [ "${status}" -eq 0 ]
    run issue_blocked_replan_marked 10
    [ "${status}" -ne 0 ]
}

@test "main sends blocked notification for Issue when the Issue has a linked PR that is blocked" {
    setup_main_pivot_mocks
    fetch_pr_json()             { printf '{"state":"OPEN","title":"PR title","body":"","isDraft":false,"labels":[{"name":"Blocked"}],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}\n'; }
    pr_json_has_blocked_label() { return 0; }
    local _notif_log="${TEST_TMP}/notif_log"
    notify_discord_blocked_item() { printf 'type=%s id=%s\n' "$1" "$2" >> "${_notif_log}"; }

    run main
    [ "${status}" -eq 0 ]
    grep -q 'type=PullRequest id=99' "${_notif_log}"
}

@test "main finds and skips a Blocked linked PR via the real lookup instead of falling through to plan-approved re-invocation (#1463)" {
    tool_stub_answer 0 "" predicate commits-have-author-identity
    # Regression test for the real end-to-end bug: find_open_nonblocked_pr_for_repo used to
    # exclude Blocked PRs from its own candidates, making a Blocked linked PR invisible to the
    # issue-pivot lookup — the Issue then fell through into "plan approved, no PR yet" idle
    # re-invocation instead of recognizing "this issue's own PR exists, but is blocked" and
    # standing off. Deliberately does NOT stub find_open_nonblocked_pr_for_repo itself, so the
    # real function — and the include_blocked=true argument threaded from oneshot's call site —
    # is exercised end to end, unlike the test above which stubs the lookup away entirely.
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    _GH_ME="testuser"
    # The tool keeps the Blocked PR only when asked to (--include-blocked true): answer only that call
    tool_stub_answer 0 99 github own-open-prs --repo org/repo --me testuser --creator prpixie --include-blocked true
    tool_stub_answer 0 '{"commits":[{"authors":[{"login":"testuser"}]}]}' github pr-commit-authors --repo org/repo --pr 99
    make_stub gh 'exit 1'
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    fetch_pr_json()             { printf '{"state":"OPEN","title":"PR title","body":"","isDraft":false,"labels":[{"name":"Blocked"}],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}\n'; }
    pr_json_has_blocked_label() { return 0; }
    local _invoke_log="${TEST_TMP}/invoke_log"
    invoke_claude() { printf 'invoked\n' >> "${_invoke_log}"; printf '12345678-1234-1234-1234-123456789abc\n'; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Issue #10 in org/repo: found open PR #99 — switching to PR workflow"* ]]
    [[ "${output}" == *"PR #99 in org/repo is blocked — skipping (not counting as active work)"* ]]
    [[ "${output}" != *"plan approved"* ]]
    [ ! -f "${_invoke_log}" ]
}

@test "main posts an explanatory comment and reason when no .ai-instructions is found (#1140)" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    find_ai_instructions() { return 1; }
    apply_blocked_label() { return 0; }
    local comment_log="${TEST_TMP}/gh_comment_log"
    make_stub gh "if [ \"\$1\" = \"issue\" ] && [ \"\$2\" = \"comment\" ]; then printf '%s\n' \"\$*\" >> '${comment_log}'; fi; exit 0"
    local _notif_log="${TEST_TMP}/notif_log"
    notify_discord_blocked_item() { printf 'type=%s id=%s reason=%s\n' "$1" "$2" "${3:-}" >> "${_notif_log}"; }

    run main
    [ "${status}" -eq 0 ]
    [ -f "${comment_log}" ]
    grep -q "No .ai-instructions file was found" "${comment_log}"
    grep -q "reason=No .ai-instructions file was found" "${_notif_log}"
}

@test "main sends blocked notification for Issue with linked PR when the Issue itself is blocked" {
    setup_main_mocks
    priorities_feed_stub() {
        printf '%s\n' '[{"id":10,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    find_open_nonblocked_pr_for_repo() { printf '99\n'; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[{"name":"Blocked"}],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 0; }
    local _notif_log="${TEST_TMP}/notif_log"
    notify_discord_blocked_item() { printf 'type=%s id=%s\n' "$1" "$2" >> "${_notif_log}"; }

    run main
    [ "${status}" -eq 0 ]
    grep -q 'type=Issue id=10' "${_notif_log}"
}

# --- main() rate-limit integration --------------------------------------------

@test "main skips items for a rate-limited owner and continues to other owners" {
    setup_main_mocks
    # Let set_repo_context set OWNER so is_owner_rate_limited can check it.
    set_repo_context() { OWNER="${1%%/*}"; REPO_FULL="$1"; REPO_WORK_DIR="/work/$1"; }
    priorities_feed_stub() {
        printf '%s\n' '[{"id":1,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false},{"id":2,"itemType":"Issue","repository":"other/repo","priority":2,"status":"Open","isOnHold":false}]'
    }
    is_owner_rate_limited() {
        [ "${OWNER}" = "org" ] && return 0
        return 1
    }
    find_open_nonblocked_pr_for_repo() { printf ''; }
    # Issues are open and non-blocked so they reach the rate-limit check (which now fires after ensure_repo_current).
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    issue_json_has_blocked_label() { return 1; }
    fingerprint_issue_json() { printf 'fp-new\n'; }
    load_issue_fingerprint()  { printf ''; }

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"rate-limited"* ]]
    # org/repo rate-limited before ensure_rules_current; other/repo must still be invoked
    [[ "${output}" == *"Issue #2 in other/repo"* ]]
}
