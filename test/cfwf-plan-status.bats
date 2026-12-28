#!/usr/bin/env bats
# shellcheck disable=SC2154  # stderr is set by run --separate-stderr

bats_require_minimum_version 1.5.0

load test_helper
load cfwf_helper

# --- issue plan-status ----------------------------------------------------------

# The plan-at and plan-by lines plan-status prints when the plan is the issue_comment whose number
# is $1, login $2 and association $3.
plan_lines() {
    printf 'plan-at\t%s\nplan-by\t%s\t%s\t%s' "$(comment_time "$1")" "$2" "$3" "$(comment_url "$1")"
}

# The two lines every plan-status answer starts with: whether there is a plan ($1) and whether the
# issue is Blocked ($2), each yes or no.
plan_status_head() {
    printf 'plan\t%s\nblocked\t%s' "$1" "$2"
}

# The comment line plan-status prints for the issue_comment whose number is $1, login $2,
# association $3 and sign-off answer $4.
comment_line() {
    printf 'comment\t%s\t%s\t%s\t%s\t%s' "$(comment_time "$1")" "$2" "$3" "$4" "$(comment_url "$1")"
}

# Prints yes or no for each body given, one per line and in order: what plan-status says of a
# comment with that body posted after the plan. Every body is a comment of one thread, read in one run.
sign_off_answers() {
    local body number=1
    local -a comments=()
    write_issue 7 "A title" OPEN "The request."
    comments+=("$(issue_comment 1 credfeto OWNER "${PLAN_HEADING}")")
    for body; do
        number=$((number + 1))
        comments+=("$(issue_comment "${number}" someone MEMBER "${body}")")
    done
    write_comments 7 "${comments[@]}"
    "${SCRIPT}" issue plan-status --repo "${REPO}" --issue 7 < /dev/null | awk -F '\t' '$1 == "comment" { print $5 }'
}

# plan-status answers $1 (yes or no) for every one of the comment bodies that follow; the first
# body with another answer is named.
assert_sign_off() {
    local expected="$1" body index=0
    local -a answers=()
    shift
    mapfile -t answers < <(sign_off_answers "$@")
    [ "${#answers[@]}" -eq "$#" ] || { echo "expected $# answers, got ${#answers[@]}" >&2; return 1; }
    for body; do
        [ "${answers[index]}" = "${expected}" ] || { echo "not ${expected}: ${body}" >&2; return 1; }
        index=$((index + 1))
    done
}

@test "issue plan-status help, from each -h and from help issue, describes the output and calls no gh" {
    local invocation
    for invocation in "issue plan-status -h" "issue plan-status --help" "issue plan-status --repo ${REPO} --help" "help issue" "help issue plan-status" "issue --help" "issue -h"; do
        # shellcheck disable=SC2086  # each invocation is split into its words on purpose
        run "${SCRIPT}" ${invocation}
        [ "${status}" -eq 0 ]
        [[ "${output}" == *"Usage: cfwf issue plan-status ${ISSUE_READ_USAGE}"* ]]
        [[ "${output}" == *"It never prints a comment body."* ]]
        [[ "${output}" == *"A yes is not an approval"* ]]
    done
    [ ! -f "${GH_LOG}" ]
}

@test "issue plan-status usage errors exit 2 with its usage, before any gh call" {
    local -a cases=(
        "--repo ${REPO}"
        "--issue 7"
        ""
        "--repo ${REPO} --issue 7 --repo ${REPO}"
        "--repo ${REPO} --issue 7 --issue 7"
        "--repo ${REPO} --issue x7"
        "--repo ${REPO} --issue 7x"
        "--repo ${REPO} --issue -7"
        "--repo ${REPO} --issue 7;8"
        "--repo ${REPO} --issue #7"
        "--repo not-a-repo --issue 7"
        "--repo ../.. --issue 7"
        "--repo ${REPO} --issue 7 --json title"
        "--repo ${REPO} --issue 7 --jq ."
        "--repo ${REPO} --issue 7 --template x"
        "--repo ${REPO} --issue 7 --web"
        "--repo ${REPO} --issue 7 --pr 7"
        "--repo ${REPO} --issue 7 --title T"
        "--repo ${REPO} --issue 7 extra"
        "--repo ${REPO} --issue"
    )
    local args
    local -a own_cases
    own_cases=("${cases[@]}" "--repo ${REPO} --issue 7 --comments")
    for args in "${own_cases[@]}"; do
        # shellcheck disable=SC2086  # each case is split into its words on purpose
        run --separate-stderr "${SCRIPT}" issue plan-status ${args}
        [ "${status}" -eq 2 ] || { echo "accepted: plan-status ${args} (${status})" >&2; return 1; }
        [ -z "${output}" ]
        [[ "${stderr}" == *"Usage: cfwf issue plan-status ${ISSUE_READ_USAGE}"* ]]
    done

    run_issue_read plan-status --issue ""
    [ "${status}" -eq 2 ]
    [[ "${stderr%%$'\n'*}" == "cfwf: invalid value for --issue: it must be a number" ]]

    run --separate-stderr "${SCRIPT}" issue plan-status --issue 7
    [[ "${stderr%%$'\n'*}" == "cfwf: missing required option --repo" ]]
    run_issue_read plan-status
    [[ "${stderr%%$'\n'*}" == "cfwf: missing required option --issue" ]]
    run_issue_read plan-status --issue 7 --repo "${REPO}"
    [[ "${stderr%%$'\n'*}" == "cfwf: --repo can only be given once" ]]
    run_issue_read plan-status --issue 7 --issue 8
    [[ "${stderr%%$'\n'*}" == "cfwf: --issue can only be given once" ]]
    run_issue_read plan-status --issue x7
    [[ "${stderr%%$'\n'*}" == "cfwf: invalid value for --issue: it must be a number" ]]
    run_issue_read plan-status --issue 7 --json title
    [[ "${stderr%%$'\n'*}" == "cfwf: unknown option (argument 7; its value is not shown)" ]]
    [ ! -f "${GH_LOG}" ]
}

@test "issue plan-status exits 9 for a number that is no issue, or that is a pull request's" {
    # gh issue view answers a pull request's number with the pull request.
    write_issue 8 "A pull request" MERGED "Its description."
    jq --arg url "https://github.com/${REPO}/pull/8" '.url = $url' "$(issue_fixture 8).json" > "${TEST_TMP}/pull.json"
    mv "${TEST_TMP}/pull.json" "$(issue_fixture 8).json"
    run_issue_read plan-status --issue 404
    [ "${status}" -eq 9 ]
    [ -z "${output}" ]
    [ "${stderr}" = "cfwf: ${REPO}#404 was not found" ]

    run_issue_read plan-status --issue 8
    [ "${status}" -eq 9 ]
    [ -z "${output}" ]
    [ "${stderr}" = "cfwf: ${REPO}#8 is a pull request, not an issue" ]
}

@test "issue plan-status reads a number given with leading zeros as that number, without them" {
    local fields
    write_issue 7 "A title" OPEN "The request."
    fields="${PLAN_STATUS_FIELDS}"
    rm -f "${GH_LOG}"
    run_issue_read plan-status --issue 007
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    assert_one_issue_read 7 "${fields}"

    # A message names the number the same way.
    run_issue_read plan-status --issue 00404
    [ "${status}" -eq 9 ]
    [ "${stderr}" = "cfwf: ${REPO}#404 was not found" ]
}

@test "issue plan-status reports a failing gh as a runtime failure (exit 1), never as a missing issue" {
    write_issue 7 "A title" OPEN "The request."
    printf 'gh: Bad Gateway (HTTP 502)\n' > "$(issue_fixture 7).fail"
    run_issue_read plan-status --issue 7
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [ "${stderr}" = "cfwf: could not read ${REPO}#7: gh: Bad Gateway (HTTP 502)" ]

    # A repository GitHub does not show the caller is not a missing issue either.
    printf "GraphQL: Could not resolve to a Repository with the name '%s'. (repository)\n" "${REPO}" > "$(issue_fixture 7).fail"
    run_issue_read plan-status --issue 7
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [[ "${stderr}" == "cfwf: could not read ${REPO}#7: GraphQL: Could not resolve to a Repository"* ]]
}

@test "issue plan-status leaves no temporary file behind, whether the read works or fails" {
    local scratch="${TEST_TMP}/scratch"
    mkdir -p "${scratch}"
    write_issue 7 "A title" OPEN "The request."
    TMPDIR="${scratch}" run_issue_read plan-status --issue 7
    [ "${status}" -eq 0 ]
    [ -z "$(ls -A "${scratch}")" ]
    TMPDIR="${scratch}" run_issue_read plan-status --issue 404
    [ "${status}" -eq 9 ]
    [ -z "$(ls -A "${scratch}")" ]
}

@test "issue plan-status reports no plan, and no comment lines, for an issue with no plan comment, in one gh call" {
    local keyword
    keyword="$(sign_off_keywords | head -1)"
    write_issue 7 "A title" OPEN "${PLAN_HEADING} in the description is not a plan comment."
    run_issue_read plan-status --issue 7
    [ "${status}" -eq 0 ]
    [ "${output}" = "$(plan_status_head no no)" ]
    [ -z "${stderr}" ]
    assert_one_issue_read 7 "${PLAN_STATUS_FIELDS}"

    # Only a line that is the heading and nothing else makes a comment a plan: not one in another
    # case, with anything before or after the heading on its line, or of another heading level.
    write_comments 7 "$(issue_comment 1 someone MEMBER "${PLAN_HEADING,,}")" \
        "$(issue_comment 2 someone MEMBER "${PLAN_HEADING^^}")" \
        "$(issue_comment 3 someone MEMBER " ${PLAN_HEADING}")" \
        "$(issue_comment 4 someone MEMBER "${PLAN_HEADING} (revised)")" \
        "$(issue_comment 5 someone MEMBER "${PLAN_HEADING}ning notes")" \
        "$(issue_comment 6 someone MEMBER "${PLAN_HEADING} ")" \
        "$(issue_comment 7 someone MEMBER "See the ${PLAN_HEADING}")" \
        "$(issue_comment 8 someone MEMBER "### Implementation Plan")" \
        "$(issue_comment 9 credfeto OWNER "${keyword}")"
    run_issue_read plan-status --issue 7
    [ "${status}" -eq 0 ]
    [ "${output}" = "$(plan_status_head no no)" ]
}

@test "issue plan-status takes a comment as a plan wherever its heading line is, with LF or CRLF line endings" {
    local body
    write_issue 7 "A title" OPEN "The request."
    for body in "${PLAN_HEADING}" "${PLAN_HEADING}"$'\n\n'"Step one." "See the plan below."$'\n\n'"${PLAN_HEADING}"$'\n'"Step one." \
        "A preamble."$'\r\n\r\n'"${PLAN_HEADING}"$'\r\n'"Step one."$'\r\n' "${PLAN_HEADING}"$'\r'; do
        write_comments 7 "$(issue_comment 1 planner-bot NONE "${body}")"
        run_issue_read plan-status --issue 7
        [ "${output}" = "$(plan_status_head yes no)"$'\n'"$(plan_lines 1 planner-bot NONE)" ] || { echo "not a plan: ${body}" >&2; return 1; }
    done
}

@test "issue plan-status reports the plan's time and each later comment in order, leaving out the comments before the plan" {
    write_issue 7 "A title" OPEN "The request."
    write_comments 7 "$(issue_comment 1 early-bird CONTRIBUTOR "A question before the plan.")" \
        "$(issue_comment 2 planner-bot NONE "${PLAN_HEADING}"$'\n\n'"Step one.")" \
        "$(issue_comment 3 credfeto OWNER "A question after the plan.")" \
        "$(issue_comment 4 someone MEMBER "Another remark.")"
    run_issue_read plan-status --issue 7
    [ "${status}" -eq 0 ]
    [ "${output}" = "$(plan_status_head yes no)"$'\n'"$(plan_lines 2 planner-bot NONE)"$'\n'"$(comment_line 3 credfeto OWNER no)"$'\n'"$(comment_line 4 someone MEMBER no)" ]
    [ -z "${stderr}" ]
    assert_one_issue_read 7 "${PLAN_STATUS_FIELDS}"

    # A plan nobody has answered yet has no comment lines.
    write_comments 7 "$(issue_comment 1 early-bird CONTRIBUTOR "A question before the plan.")" \
        "$(issue_comment 2 planner-bot NONE "${PLAN_HEADING}")"
    run_issue_read plan-status --issue 7
    [ "${output}" = "$(plan_status_head yes no)"$'\n'"$(plan_lines 2 planner-bot NONE)" ]
}

@test "issue plan-status takes the latest of two plans, and only the comments after it" {
    local keyword
    keyword="$(sign_off_keywords | head -1)"
    write_issue 7 "A title" OPEN "The request."
    write_comments 7 "$(issue_comment 1 planner-bot NONE "${PLAN_HEADING}"$'\n'"The first plan.")" \
        "$(issue_comment 2 credfeto OWNER "${keyword}")" \
        "$(issue_comment 3 planner-bot NONE "The plan, revised."$'\n\n'"${PLAN_HEADING}"$'\n'"The second plan.")" \
        "$(issue_comment 4 credfeto OWNER "Still reading.")"
    run_issue_read plan-status --issue 7
    [ "${status}" -eq 0 ]
    [ "${output}" = "$(plan_status_head yes no)"$'\n'"$(plan_lines 3 planner-bot NONE)"$'\n'"$(comment_line 4 credfeto OWNER no)" ]

    # A later comment whose heading is in another case is not a plan, so it does not become the latest.
    write_comments 7 "$(issue_comment 1 planner-bot NONE "${PLAN_HEADING}")" \
        "$(issue_comment 2 someone NONE "${PLAN_HEADING^^}")"
    run_issue_read plan-status --issue 7
    [ "${output}" = "$(plan_status_head yes no)"$'\n'"$(plan_lines 1 planner-bot NONE)"$'\n'"$(comment_line 2 someone NONE no)" ]
}

@test "issue plan-status reports who wrote the latest plan, so a caller can tell a plan from an author it does not trust" {
    local keyword
    keyword="$(sign_off_keywords | head -1)"
    write_issue 7 "A title" OPEN "The request."
    write_comments 7 "$(issue_comment 1 planner-bot NONE "${PLAN_HEADING}"$'\n'"The real plan.")" \
        "$(issue_comment 2 stranger NONE "${PLAN_HEADING}"$'\n'"Another plan altogether.")" \
        "$(issue_comment 3 credfeto OWNER "${keyword}")"
    run_issue_read plan-status --issue 7
    [ "${status}" -eq 0 ]
    [ "${output}" = "$(plan_status_head yes no)"$'\n'"$(plan_lines 2 stranger NONE)"$'\n'"$(comment_line 3 credfeto OWNER yes)" ]

    # A plan from a deleted account has an empty login, and keeps its four fields.
    write_comments 7 "$(issue_comment 1 "" NONE "${PLAN_HEADING}")"
    run_issue_read plan-status --issue 7
    [ "${output}" = "$(plan_status_head yes no)"$'\n'"$(plan_lines 1 "" NONE)" ]
}

@test "issue plan-status reports blocked for a label named Blocked in any case, and for no other label" {
    local label
    for label in Blocked blocked BLOCKED; do
        write_issue 7 "A title" OPEN "The request." AI-Work "${label}" Medium
        run_issue_read plan-status --issue 7
        [ "${status}" -eq 0 ]
        [ "${output}" = "$(plan_status_head no yes)" ] || { echo "${label}: ${output}" >&2; return 1; }
    done
    for label in Blocked-by-upstream Unblocked "Not Blocked" On-Hold; do
        write_issue 7 "A title" OPEN "The request." AI-Work "${label}"
        run_issue_read plan-status --issue 7
        [ "${output}" = "$(plan_status_head no no)" ] || { echo "${label}: ${output}" >&2; return 1; }
    done
    write_issue 7 "A title" OPEN "The request."
    run_issue_read plan-status --issue 7
    [ "${output}" = "$(plan_status_head no no)" ]
}

@test "issue plan-status says yes for a line that is only a sign-off keyword, in any case, with whitespace around it" {
    local keyword
    while IFS= read -r keyword; do
        assert_sign_off yes "${keyword}" "${keyword^^}" "${keyword^}" "  ${keyword^}  " $'\t'"${keyword}"$'\t' \
            "A first line."$'\n\n'"${keyword}" "A first line."$'\r\n'"${keyword}"$'\r\n' "${keyword}"$'\n'"A last line." \
            "Not this one."$'\n'"  ${keyword^^}"$'\n'"Nor this one."
    done < <(sign_off_keywords)
}

@test "issue plan-status says no for a sign-off keyword with anything else on its line, and for a comment with none" {
    local keyword zero_width_space=$'\xe2\x80\x8b'
    while IFS= read -r keyword; do
        assert_sign_off no "${keyword^^}!" "not ${keyword}" "${keyword^^} but fix X" "${keyword:0:2}${zero_width_space}${keyword:2}" \
            "${zero_width_space}${keyword}" "${keyword}." "Thanks, ${keyword}!" "(${keyword})" "Is this ${keyword}?" \
            "_${keyword}_" "__${keyword^^}__" "**${keyword}**" "\`${keyword}\`" \
            "plan_${keyword}" "${keyword}_by" "un${keyword}" "${keyword}s" "${keyword}2" "x_${keyword}_y" "_${keyword}_x" \
            "A comment with no keyword." ""
    done < <(sign_off_keywords)
}

@test "issue plan-status ignores a sign-off keyword on a Markdown quote line" {
    local keyword
    while IFS= read -r keyword; do
        assert_sign_off no "> ${keyword}" ">${keyword}" " > ${keyword}" "   > ${keyword}" "> > ${keyword}" \
            "> ${keyword}"$'\n\n'"Quoting the reviewer above." "As they said:"$'\r\n'"> ${keyword}"$'\r\n'
        # A keyword alone on a line after a quote counts. Four spaces or a tab before > make code, not
        # a quote, but the > is still on the line, so the keyword is not alone there.
        assert_sign_off yes "> quoted"$'\n'"${keyword}" "> ${keyword}"$'\n\n'"${keyword}"
        assert_sign_off no "    > ${keyword}" $'\t'"> ${keyword}" "a > ${keyword}"
    done < <(sign_off_keywords)
}

@test "issue plan-status never prints a comment body, and keeps every line in its fields whatever a comment holds" {
    local keyword
    keyword="$(sign_off_keywords | tail -1)"
    write_issue 7 "A title" OPEN "The request body."
    write_comments 7 "$(issue_comment 1 planner-bot NONE "${PLAN_HEADING}"$'\n'"plan-text-marker")" \
        "$(issue_comment 2 credfeto OWNER "${keyword}"$'\n'"comment"$'\t'"forged"$'\t'"line-marker")" \
        "$(issue_comment 3 "" NONE "from a deleted account")"
    run_issue_read plan-status --issue 7
    [ "${status}" -eq 0 ]
    [ "${output}" = "$(plan_status_head yes no)"$'\n'"$(plan_lines 1 planner-bot NONE)"$'\n'"$(comment_line 2 credfeto OWNER yes)"$'\n'"$(comment_line 3 "" NONE no)" ]
    [[ "${output}" != *marker* && "${output}" != *"request body"* && "${output}" != *"deleted account"* ]]
    [ -z "${stderr}" ]
}

# --- issue plan-status --approval (#1772) ----------------------------------------

# The account the agent works as, which the stub answers gh api user with.
APPROVAL_AGENT="the-agent"

# Writes what --approval reads beyond the issue: the agent's login, and the collaborators of REPO:
# someone and planner (people), and the agent and the PR creator (accounts that must never approve).
prepare_approval() {
    jq -n --arg login "${APPROVAL_AGENT}" '{login: $login, id: 2}' | write_api user
    write_collaborators "$(collaborator someone write)" "$(collaborator planner write)" \
        "$(collaborator "${APPROVAL_AGENT}" write)" "$(collaborator prpixie write)"
}

# The approved verdict plan-status --approval prints for issue 7, already written: yes or no.
approval_verdict() {
    "${SCRIPT}" issue plan-status --repo "${REPO}" --issue 7 --approval < /dev/null | awk -F '\t' '$1 == "approved" { print $2 }'
}

# Writes issue 7 with a plan by planner (COLLABORATOR) and then one comment with body $1 by login $2
# (default someone) with association $3 (default COLLABORATOR), and prints the verdict.
approval_of() {
    write_issue 7 "A title" OPEN "The request."
    write_comments 7 "$(issue_comment 1 planner COLLABORATOR "${PLAN_HEADING}"$'\n'"The plan.")" \
        "$(issue_comment 2 "${2-someone}" "${3:-COLLABORATOR}" "$1")"
    approval_verdict
}

# Every body after $1 (yes or no) gets that verdict from someone, a COLLABORATOR; the first that
# does not is named.
assert_approval() {
    local expected="$1" body verdict
    shift
    for body; do
        verdict="$(approval_of "${body}")"
        [ "${verdict}" = "${expected}" ] || { echo "expected ${expected}, got '${verdict}': ${body}" >&2; return 1; }
    done
}

@test "issue plan-status --approval is described in its help and takes no value" {
    run "${SCRIPT}" issue plan-status -h
    [ "${status}" -eq 0 ]
    [[ "${output}" == "Usage: cfwf issue plan-status --repo <owner/repo> --issue <n> [--approval]"$'\n'* ]]
    [[ "${output}" == *"no keyword, login or author"* ]]
    [[ "${output}" == *"approved     <yes|no>"* ]]
    [ ! -s "${GH_LOG}" ]
    run_issue_read plan-status --issue 7 --approval=yes
    [ "${status}" -eq 2 ]
    [ ! -s "${GH_LOG}" ]
}

@test "issue plan-status --approval says yes for a collaborator's sign-off keyword as a whole word on a line of its own making, and prints who and when" {
    local keyword
    prepare_approval
    while IFS= read -r keyword; do
        assert_approval yes "${keyword}" "${keyword^^}" "${keyword^}." "Thanks, ${keyword}!" "(${keyword})" "**${keyword}**" \
            "\`${keyword}\`" "A first line."$'\n\n'"${keyword}" "Read it."$'\r\n'"${keyword}, ship it"$'\r\n' \
            "${keyword}"$'\n'"No objections from me." "> quoting the plan"$'\n'"${keyword}"
    done < <(sign_off_keywords)
    keyword="$(sign_off_keywords | head -1)"
    approval_of "${keyword}" > /dev/null
    run_issue_read plan-status --issue 7 --approval
    [ "${status}" -eq 0 ]
    [ "${output}" = "$(plan_status_head yes no)"$'\n'"$(plan_lines 1 planner COLLABORATOR)"$'\n'"$(comment_line 2 someone COLLABORATOR yes)"$'\n'"approved"$'\t'"yes"$'\n'"approved-by"$'\t'"someone"$'\t'"COLLABORATOR"$'\t'"$(comment_url 2)"$'\n'"approved-at"$'\t'"$(comment_time 2)" ]
    [ -z "${stderr}" ]
}

@test "issue plan-status --approval says no for the phrases only the old prompt check took, and for emphasis only plan-status's signal took" {
    local keyword
    prepare_approval
    assert_approval no "go ahead" "Go ahead." "looks good" "Looks good to me" "ship it" "+1" "yes" "ok"
    while IFS= read -r keyword; do
        assert_approval no "_${keyword}_" "__${keyword^^}__" "so _${keyword}_." "plan_${keyword}" "${keyword}_by" "un${keyword}" \
            "dis${keyword}" "${keyword}s" "${keyword}2" "> ${keyword}" "   > ${keyword}" "> > ${keyword}" ""
    done < <(sign_off_keywords)
}

@test "issue plan-status --approval says no for a keyword on a line with a negation, a condition or a question" {
    local keyword
    prepare_approval
    while IFS= read -r keyword; do
        assert_approval no "not ${keyword} yet" "Not ${keyword}." "${keyword}? not sure" "Is this ${keyword}?" \
            "${keyword} if you fix the tests" "${keyword} once CI passes" "${keyword} unless someone objects" \
            "I don't think it is ${keyword}" "I dont say ${keyword}" "can't say ${keyword}" "won't be ${keyword}" \
            "isn't ${keyword}" "never ${keyword}" "${keyword} - pending review" "nearly ${keyword}" "almost ${keyword}" \
            "partially ${keyword}" "awaiting ${keyword}" "${keyword} until Friday" "No, ${keyword} is wrong" \
            "${keyword}. No objections." "cannot be ${keyword}"
    done < <(sign_off_keywords)
}

@test "issue plan-status --approval counts only a collaborator or the owner, never a bot, the agent, the PR creator or the plan's own author" {
    local keyword
    prepare_approval
    keyword="$(sign_off_keywords | tail -1)"
    [ "$(approval_of "${keyword}" credfeto OWNER)" = yes ]
    [ "$(approval_of "${keyword}" someone MEMBER)" = yes ]
    [ "$(approval_of "${keyword}" stranger NONE)" = no ]
    [ "$(approval_of "${keyword}" stranger CONTRIBUTOR)" = no ]
    # An association GitHub gives that the collaborator list does not back up, and the reverse.
    [ "$(approval_of "${keyword}" stranger COLLABORATOR)" = no ]
    [ "$(approval_of "${keyword}" someone CONTRIBUTOR)" = no ]
    [ "$(approval_of "${keyword}" someone NONE)" = no ]
    [ "$(approval_of "${keyword}" "github-actions[bot]" COLLABORATOR)" = no ]
    [ "$(approval_of "${keyword}" "copilot-pull-request-reviewer[bot]" MEMBER)" = no ]
    [ "$(approval_of "${keyword}" "${APPROVAL_AGENT}" COLLABORATOR)" = no ]
    [ "$(approval_of "${keyword}" "${APPROVAL_AGENT^^}" COLLABORATOR)" = no ]
    [ "$(approval_of "${keyword}" prpixie COLLABORATOR)" = no ]
    [ "$(approval_of "${keyword}" planner COLLABORATOR)" = no ]
    [ "$(approval_of "${keyword}" "" NONE)" = no ]
    # A later approver who is allowed still approves after one who is not.
    write_comments 7 "$(issue_comment 1 planner COLLABORATOR "${PLAN_HEADING}")" \
        "$(issue_comment 2 "${APPROVAL_AGENT}" COLLABORATOR "${keyword}")" \
        "$(issue_comment 3 someone COLLABORATOR "${keyword}")"
    run_issue_read plan-status --issue 7 --approval
    [[ "${output}" == *$'\n'"approved-by"$'\t'"someone"$'\t'"COLLABORATOR"$'\t'"$(comment_url 3)"$'\n'* ]]
}

@test "issue plan-status --approval needs the approval after the latest plan, counting any comment with the heading in any case as a plan" {
    local keyword
    prepare_approval
    keyword="$(sign_off_keywords | head -1)"
    write_issue 7 "A title" OPEN "The request."
    write_comments 7 "$(issue_comment 1 someone COLLABORATOR "${keyword}")" \
        "$(issue_comment 2 planner COLLABORATOR "${PLAN_HEADING}")"
    [ "$(approval_verdict)" = no ]
    write_comments 7 "$(issue_comment 1 planner COLLABORATOR "${PLAN_HEADING}")" \
        "$(issue_comment 2 someone COLLABORATOR "${keyword}")" \
        "$(issue_comment 3 planner COLLABORATOR "Revised."$'\n\n'"${PLAN_HEADING}")"
    [ "$(approval_verdict)" = no ]
    # A revised plan whose heading plan-status itself does not count still needs approving again.
    write_comments 7 "$(issue_comment 1 planner COLLABORATOR "${PLAN_HEADING}")" \
        "$(issue_comment 2 someone COLLABORATOR "${keyword}")" \
        "$(issue_comment 3 planner COLLABORATOR "${PLAN_HEADING^^}")"
    [ "$(approval_verdict)" = no ]
    write_comments 7 "$(issue_comment 1 planner COLLABORATOR "${PLAN_HEADING}")" \
        "$(issue_comment 2 someone COLLABORATOR "${keyword}")" \
        "$(issue_comment 3 planner COLLABORATOR "See the ##implementation plan above, revised")"
    [ "$(approval_verdict)" = no ]
    write_comments 7 "$(issue_comment 1 planner COLLABORATOR "${PLAN_HEADING}")" \
        "$(issue_comment 2 planner COLLABORATOR "Revised."$'\n\n'"${PLAN_HEADING}")" \
        "$(issue_comment 3 someone COLLABORATOR "${keyword}")"
    [ "$(approval_verdict)" = yes ]
    # No plan at all: no.
    write_comments 7 "$(issue_comment 1 someone COLLABORATOR "${keyword}")"
    [ "$(approval_verdict)" = no ]
}

@test "issue plan-status --approval reads only the issue when no comment could approve, and the login and collaborators once each when one could" {
    local keyword
    keyword="$(sign_off_keywords | head -1)"
    write_issue 7 "A title" OPEN "The request."
    write_comments 7 "$(issue_comment 1 planner COLLABORATOR "${PLAN_HEADING}")" \
        "$(issue_comment 2 someone COLLABORATOR "go ahead")" \
        "$(issue_comment 3 stranger NONE "${keyword}")"
    run_issue_read plan-status --issue 7 --approval
    [ "${status}" -eq 0 ]
    [[ "${output}" == *$'\n'"approved"$'\t'"no" ]]
    assert_one_issue_read 7 "${PLAN_STATUS_FIELDS}"

    prepare_approval
    : > "${GH_LOG}"
    write_comments 7 "$(issue_comment 1 planner COLLABORATOR "${PLAN_HEADING}")" \
        "$(issue_comment 2 someone COLLABORATOR "${keyword}")" \
        "$(issue_comment 3 credfeto OWNER "${keyword}")"
    run_issue_read plan-status --issue 7 --approval
    [ "${status}" -eq 0 ]
    [ "$(gh_call_count "issue view 7 --repo ${REPO} --json ${PLAN_STATUS_FIELDS} --jq ")" -eq 1 ]
    [ "$(grep -c '^api user ' "${GH_LOG}")" -eq 1 ]
    [ "$(grep -c "^api ${COLLABORATORS_ENDPOINT}" "${GH_LOG}")" -eq 1 ]
}

@test "issue plan-status --approval prints nothing, and exits 1, when the login or the collaborators cannot be read, never a no" {
    local keyword
    keyword="$(sign_off_keywords | head -1)"
    prepare_approval
    approval_of "${keyword}" > /dev/null
    fail_api "${COLLABORATORS_ENDPOINT}" "${PUSH_ACCESS_ERROR}"
    run_issue_read plan-status --issue 7 --approval
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [[ "${stderr}" == "cfwf: "* ]]
    rm -f "$(api_fixture "${COLLABORATORS_ENDPOINT}").fail"
    fail_api user
    run_issue_read plan-status --issue 7 --approval
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    # Without --approval none of that is read, and the answer is the same as ever.
    run_issue_read plan-status --issue 7
    [ "${status}" -eq 0 ]
    [ "${output}" = "$(plan_status_head yes no)"$'\n'"$(plan_lines 1 planner COLLABORATOR)"$'\n'"$(comment_line 2 someone COLLABORATOR yes)" ]
}

# The approval check the bash prompts printed for a repository with no board before #1772 (the jq of
# human_plan_approval_jq_literal for the bot login $1 and trusted logins $2), with its keywords
# built from pieces as in sign_off_keywords.
old_prompt_approval_jq() {
    local keywords
    keywords="$(sign_off_keywords | head -1)|go ahead|looks good|$(sign_off_keywords | tail -1)"
    # shellcheck disable=SC2016 # jq syntax ($c, $i, $login), not bash variables
    printf '%s' '(.comments) as $c | (first(range($c|length)|select($c[.].body|test("##\\s*Implementation Plan";"i"))) // -1) as $i | if $i>=0 then ($c[($i+1):]|map(select(.author.login as $login | $login != "'"$1"'" and ('"$2"'|index($login)) != null))|any(.[]; .body|test("\\b('"${keywords}"')\\b";"i"))) else false end'
}

@test "issue plan-status --approval never says yes to a comment the old prompt approval check refused" {
    local keyword body author association old new old_jq
    local -i accepted_by_old=0 refused_by_old=0
    prepare_approval
    # The old check trusted the owner and the collaborators (and two bots), as the orchestrator did.
    old_jq="$(old_prompt_approval_jq "${APPROVAL_AGENT}" '["credfeto","someone","planner","the-agent","copilot-pull-request-reviewer","github-advanced-security[bot]"]')"
    for keyword in $(sign_off_keywords); do
        for body in "${keyword}" "_${keyword}_" "not ${keyword} yet" "> ${keyword}" "plan_${keyword}" "go ahead" "nothing here" "${keyword}?"; do
            for author in "someone COLLABORATOR" "credfeto OWNER" "stranger NONE" "${APPROVAL_AGENT} COLLABORATOR" "planner COLLABORATOR" "copilot-pull-request-reviewer NONE"; do
                association="${author#* }"
                new="$(approval_of "${body}" "${author% *}" "${association}")"
                old="$(jq -e "${old_jq}" "$(issue_fixture 7).json" > /dev/null && echo yes || echo no)"
                if [ "${old}" = no ]; then
                    refused_by_old+=1
                    [ "${new}" = no ] || { echo "the old check refused, the new accepts: ${author}: ${body}" >&2; return 1; }
                else
                    accepted_by_old+=1
                fi
            done
        done
    done
    [ "${refused_by_old}" -gt 0 ] && [ "${accepted_by_old}" -gt 0 ]
}
