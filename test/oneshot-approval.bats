#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# --- plan-awaiting-human-approval detection (#1286) -------------------------

@test "issue_json_has_plan_comment detects the heading case-insensitively and is false when absent" {
    run issue_json_has_plan_comment '{"comments":[{"body":"## implementation plan\n\nstuff"}]}'
    [ "${status}" -eq 0 ]

    run issue_json_has_plan_comment '{"comments":[{"body":"just chatting"}]}'
    [ "${status}" -ne 0 ]
}

@test "issue_json_has_human_plan_approval is true for a trusted human approval comment posted after the plan" {
    local issue='{"comments":[{"author":{"login":"bot"},"body":"## Implementation Plan\n..."},{"author":{"login":"credfeto"},"authorAssociation":"OWNER","body":"approved"}]}'
    run issue_json_has_human_plan_approval "${issue}" "bot" '["credfeto"]'
    [ "${status}" -eq 0 ]
}

@test "issue_json_has_human_plan_approval is false when only the bot's OWN comment matches the approval keyword (#434, #615 regression)" {
    # Live-verified: funfair-build-check#434's only "approved"-matching comment was the bot's own,
    # explaining that approval was NOT found. The pre-#1286 matcher (no author restriction) read
    # this as approved.
    local issue='{"comments":[{"author":{"login":"bot"},"body":"## Implementation Plan\n..."},{"author":{"login":"bot"},"body":"I cannot treat it as approved yet: the board status is Todo, not Approved."}]}'
    run issue_json_has_human_plan_approval "${issue}" "bot" '["credfeto"]'
    [ "${status}" -ne 0 ]
}

@test "issue_json_has_human_plan_approval is false when the approving author is not in the trusted logins list" {
    local issue='{"comments":[{"author":{"login":"bot"},"body":"## Implementation Plan\n..."},{"author":{"login":"randomer"},"body":"lgtm"}]}'
    run issue_json_has_human_plan_approval "${issue}" "bot" '["credfeto"]'
    [ "${status}" -ne 0 ]
}

@test "issue_json_has_human_plan_approval is false when the approval comment precedes the plan comment" {
    local issue='{"comments":[{"author":{"login":"credfeto"},"body":"looks good"},{"author":{"login":"bot"},"body":"## Implementation Plan\n..."}]}'
    run issue_json_has_human_plan_approval "${issue}" "bot" '["credfeto"]'
    [ "${status}" -ne 0 ]
}

@test "issue_json_has_human_plan_approval is false when there is no plan comment at all" {
    local issue='{"comments":[{"author":{"login":"credfeto"},"body":"approved"}]}'
    run issue_json_has_human_plan_approval "${issue}" "bot" '["credfeto"]'
    [ "${status}" -ne 0 ]
}

@test "issue_plan_awaiting_human_approval is true for a plan comment with no human approval since (#1232-shaped)" {
    local issue='{"comments":[{"author":{"login":"bot"},"body":"## Implementation Plan\n### Open questions\nNone, ready to proceed pending approval."}]}'
    run issue_plan_awaiting_human_approval "${issue}" "bot" '["credfeto"]'
    [ "${status}" -eq 0 ]
}

@test "issue_plan_awaiting_human_approval is false once a trusted human approves" {
    local issue='{"comments":[{"author":{"login":"bot"},"body":"## Implementation Plan\n..."},{"author":{"login":"credfeto"},"authorAssociation":"OWNER","body":"lgtm"}]}'
    run issue_plan_awaiting_human_approval "${issue}" "bot" '["credfeto"]'
    [ "${status}" -ne 0 ]
}

@test "issue_plan_awaiting_human_approval is false when there is no plan comment at all (key negative case, #3613-shaped)" {
    # funfair-ethereum-proxy-server-monitor#3613: a tracking issue whose own open questions live on
    # sub-issues, not itself — must never be flagged just because it has comments.
    local issue='{"comments":[{"author":{"login":"bot"},"body":"Status update. Sub-issue status: ..."}]}'
    run issue_plan_awaiting_human_approval "${issue}" "bot" '["credfeto"]'
    [ "${status}" -ne 0 ]
}

@test "the plan-approval patterns in lib/globals are identical to cfwf's, which issue plan-status --approval applies (#1772)" {
    local name cfwf_line lib_line cfwf="${BATS_TEST_DIRNAME}/../containers/base/development-full/scripts/cfwf"
    for name in LOOSE_PLAN_HEADING_PATTERN APPROVAL_LINE_KEYWORD_PATTERN APPROVAL_NEGATION_PATTERN APPROVER_ASSOCIATIONS; do
        cfwf_line=$(grep -E "^readonly ${name}=" "${cfwf}")
        lib_line=$(grep -E "^${name}=" "${BATS_TEST_DIRNAME}/../lib/globals")
        [ -n "${cfwf_line}" ] && [ "${cfwf_line#readonly }" = "${lib_line}" ] || { echo "${name} differs" >&2; return 1; }
    done
}

# Prints yes or no: whether issue_json_has_human_plan_approval approves an issue whose plan is by
# planner and whose one later comment has body $1, author $2 (default credfeto) and association $3
# (default OWNER), for the orchestrator login bot and the trusted logins credfeto, someone, planner,
# bot and the two trusted GitHub bots.
host_approval_of() {
    local issue
    issue=$(jq -n --arg body "$1" --arg login "${2-credfeto}" --arg association "${3:-OWNER}" \
        '{comments: [{author: {login: "planner"}, authorAssociation: "COLLABORATOR", body: "## Implementation Plan\nThe plan."},
                     {author: (if $login == "" then null else {login: $login} end), authorAssociation: $association, body: $body}]}')
    if issue_json_has_human_plan_approval "${issue}" "bot" '["credfeto","someone","planner","bot","copilot-pull-request-reviewer","github-advanced-security[bot]"]'; then
        echo yes
    else
        echo no
    fi
}

@test "issue_json_has_human_plan_approval takes approved or lgtm on a line of its own making, from a collaborator or the owner" {
    local body
    for body in "approved" "LGTM" "Approved." "Thanks, lgtm!" "(approved)" "**approved**" "Read it."$'\n'"approved, ship it" "approved"$'\n'"No objections."; do
        [ "$(host_approval_of "${body}")" = yes ] || { echo "not approved: ${body}" >&2; return 1; }
    done
    [ "$(host_approval_of approved someone COLLABORATOR)" = yes ]
    [ "$(host_approval_of approved someone MEMBER)" = yes ]
}

@test "issue_json_has_human_plan_approval refuses what either old rule refused, negations, questions and conditions, and every author but a human collaborator (#1772)" {
    local body
    for body in "go ahead" "looks good" "_approved_" "__LGTM__" "> approved" "plan_approved" "disapproved" "not approved yet" "approved?" \
        "Is this approved?" "approved if you fix the tests" "approved once CI passes" "I don't think it is approved" "can't say lgtm" \
        "never approved" "approved - pending review" "nearly approved" "approved. No objections." ""; do
        [ "$(host_approval_of "${body}")" = no ] || { echo "approved: ${body}" >&2; return 1; }
    done
    [ "$(host_approval_of approved stranger NONE)" = no ]
    [ "$(host_approval_of approved stranger COLLABORATOR)" = no ]
    [ "$(host_approval_of approved someone CONTRIBUTOR)" = no ]
    [ "$(host_approval_of approved someone NONE)" = no ]
    [ "$(host_approval_of approved bot COLLABORATOR)" = no ]
    [ "$(host_approval_of approved planner COLLABORATOR)" = no ]
    [ "$(host_approval_of approved copilot-pull-request-reviewer NONE)" = no ]
    [ "$(host_approval_of approved "github-advanced-security[bot]" COLLABORATOR)" = no ]
    [ "$(host_approval_of approved "" NONE)" = no ]
}

@test "issue_json_has_human_plan_approval needs the approval after the latest plan, a revised one included (#1772)" {
    local issue
    issue='{"comments":[{"author":{"login":"bot"},"body":"## Implementation Plan\nfirst"},{"author":{"login":"credfeto"},"authorAssociation":"OWNER","body":"approved"},{"author":{"login":"bot"},"body":"## Implementation Plan\nrevised"}]}'
    run issue_json_has_human_plan_approval "${issue}" "bot" '["credfeto"]'
    [ "${status}" -ne 0 ]
    issue='{"comments":[{"author":{"login":"bot"},"body":"## Implementation Plan\nfirst"},{"author":{"login":"credfeto"},"authorAssociation":"OWNER","body":"approved"},{"author":{"login":"bot"},"body":"The ##implementation plan, revised"}]}'
    run issue_json_has_human_plan_approval "${issue}" "bot" '["credfeto"]'
    [ "${status}" -ne 0 ]
    issue='{"comments":[{"author":{"login":"bot"},"body":"## Implementation Plan\nfirst"},{"author":{"login":"bot"},"body":"## Implementation Plan\nrevised"},{"author":{"login":"credfeto"},"authorAssociation":"OWNER","body":"approved"}]}'
    run issue_json_has_human_plan_approval "${issue}" "bot" '["credfeto"]'
    [ "${status}" -eq 0 ]
}

# The approval jq the orchestrator used before #1772 (issue_json_has_human_plan_approval's old filter).
old_host_approval() {
    printf '%s' "$1" | jq -e --arg me "$2" --argjson trusted "$3" '
        (.comments) as $c
        | (first(range($c|length) | select($c[.].body // "" | test("##\\s*Implementation Plan";"i"))) // -1) as $i
        | if $i >= 0 then
            $c[($i+1):]
            | map(select(.author.login as $login | $login != $me and (($trusted // []) | index($login)) != null))
            | any(.[]; .body // "" | test("\\b(approved|go ahead|looks good|lgtm)\\b";"i"))
          else
            false
          end
    ' > /dev/null 2>&1
}

@test "issue_json_has_human_plan_approval never approves an issue the old check refused (#1772 regression)" {
    local body author issue trusted='["credfeto","someone","planner","bot","copilot-pull-request-reviewer"]'
    local -i refused_by_old=0 accepted_by_old=0
    for body in "approved" "lgtm" "go ahead" "_approved_" "not approved yet" "> approved" "plan_approved" "approved?" "nothing"; do
        for author in "credfeto OWNER" "someone COLLABORATOR" "stranger NONE" "bot COLLABORATOR" "planner COLLABORATOR" "copilot-pull-request-reviewer NONE"; do
            for order in after before revised; do
                issue=$(jq -n --arg body "${body}" --arg login "${author% *}" --arg association "${author#* }" --arg order "${order}" '
                    {author: {login: "planner"}, authorAssociation: "COLLABORATOR", body: "## Implementation Plan\nplan"} as $plan
                    | {author: {login: $login}, authorAssociation: $association, body: $body} as $comment
                    | {comments: (if $order == "after" then [$plan, $comment]
                                  elif $order == "before" then [$comment, $plan]
                                  else [$plan, $comment, ($plan | .body = "## Implementation Plan\nrevised")] end)}')
                if old_host_approval "${issue}" bot "${trusted}"; then
                    accepted_by_old+=1
                else
                    refused_by_old+=1
                    run issue_json_has_human_plan_approval "${issue}" bot "${trusted}"
                    [ "${status}" -ne 0 ] || { echo "old refused, new accepts: ${author} ${order}: ${body}" >&2; return 1; }
                fi
            done
        done
    done
    [ "${refused_by_old}" -gt 0 ] && [ "${accepted_by_old}" -gt 0 ]
}

@test "fetch_pr_json requests baseRefName, reviewDecision, reviewRequests, assignees, and milestone fields (#1096)" {
    make_stub gh 'printf "%s" "$*" > "'"${TEST_TMP}"'/gh_args"; printf "{}"'
    fetch_pr_json 42 > /dev/null
    run cat "${TEST_TMP}/gh_args"
    [[ "${output}" == *"baseRefName"* ]]
    [[ "${output}" == *"reviewDecision"* ]]
    [[ "${output}" == *"reviewRequests"* ]]
    [[ "${output}" == *"assignees"* ]]
    [[ "${output}" == *"milestone"* ]]
}
