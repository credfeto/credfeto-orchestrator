#!/usr/bin/env bash
# shellcheck shell=bash
# shellcheck disable=SC2034  # the constants here are read by the cfwf-*.bats files that load this one
#
# Shared setup/teardown, the gh stub, fixture writers and constants for the bats files of the
# cfwf script's two commands: cfwf-help.bats, cfwf-workflow-status.bats and
# cfwf-plan-status.bats. Each loads test_helper, then this. A helper or constant used by only
# one of them lives in that file instead.

#!/usr/bin/env bats
# shellcheck disable=SC2154  # stderr is set by run --separate-stderr

bats_require_minimum_version 1.5.0

load test_helper

SCRIPT="${REPO_ROOT}/containers/base/development-full/scripts/cfwf"

REPO="credfeto/credfeto-orchestrator"
ISSUE_URL="https://github.com/credfeto/credfeto-orchestrator/issues/1346"

setup() {
    setup_isolated_env
    # The suite may itself run inside an agent session; tests that need one set CLAUDECODE=1.
    unset CLAUDECODE
    export GH_LOG="${TEST_TMP}/gh.log"
    export GH_FIXTURES="${TEST_TMP}/fixtures"
    mkdir -p "${GH_FIXTURES}"

    # A gh stand-in that applies each call's --jq filter to a fixture with the real jq, so the
    # filters cfwf hands to gh are exercised against real-shaped JSON, not just recorded.
    # The stub body is deliberately single-quoted: it must expand when the stub runs, not here.
    # shellcheck disable=SC2016
    make_stub_multiline gh \
        'printf "%s\n" "$*" >> "${GH_LOG}"' \
        'jq_expr=""; prev=""' \
        'for arg in "$@"; do [ "${prev}" = "--jq" ] && jq_expr="${arg}"; prev="${arg}"; done' \
        'emit() { if [ -n "${jq_expr}" ]; then jq -r "${jq_expr}" < "$1"; else cat "$1"; fi; }' \
        'emit_asked() { f="$1"; shift; asked=""; prev=""; for arg in "$@"; do [ "${prev}" = "--json" ] && asked="${arg}"; prev="${arg}"; done; jq --arg asked "${asked}" "with_entries(select(.key as \$key | (\$asked | split(\",\")) | index(\$key)))" < "${f}.json" > "${f}.asked.json" || exit 1; emit "${f}.asked.json"; }' \
        'case " $* " in " repo view "*" --json defaultBranchRef,"*) v="${3,,}"; f="${GH_FIXTURES}/repository-${v//\//_}"; [ -f "${f}.fail" ] && { cat "${f}.fail" >&2; exit 1; }; [ -f "${f}.out" ] && { cat "${f}.out"; exit 0; }; [ -f "${f}.json" ] || { echo "GraphQL: Could not resolve to a Repository with the name ${3}. (repository)" >&2; exit 1; }; emit_asked "${f}" "$@"; exit ;; esac' \
        'case "$1 $2" in' \
        '  "pr list") f="${GH_FIXTURES}/pr-list"; [ -f "${f}.rewrite" ] && printf "%s\n" "rewritten with /tmp/leak" > "$(cat "${f}.rewrite")"; [ -f "${f}.fail" ] && { cat "${f}.fail" >&2; exit 1; }; [ -f "${f}.out" ] && { cat "${f}.out"; exit 0; }; lim=30; hd=""; lb=""; prev=""; for arg in "$@"; do [ "${prev}" = "--limit" ] && lim="${arg}"; [ "${prev}" = "--head" ] && hd="${arg}"; [ "${prev}" = "--label" ] && lb="${lb}${arg}|"; prev="${arg}"; done; [ -f "${f}.ignore-head" ] && hd=""; [ -f "${f}.ignore-label" ] && lb=""; jq --arg hd "${hd}" --arg lb "${lb}" --argjson lim "${lim}" "(\$lb | split(\"|\") | map(select(. != \"\"))) as \$want | [.[] | select(\$hd == \"\" or .headRefName == \$hd) | select(. as \$pr | all(\$want[]; . as \$w | any((\$pr.labels // [])[]; (.name | ascii_downcase) == (\$w | ascii_downcase))))] | .[:\$lim]" "${f}.json" > "${f}.asked.json" || exit 1; emit "${f}.asked.json" ;;' \
        '  "release list") f="${GH_FIXTURES}/release-list"; [ -f "${f}.fail" ] && { cat "${f}.fail" >&2; exit 1; }; [ -f "${f}.out" ] && { cat "${f}.out"; exit 0; }; lim=30; drafts=true; asked=""; prev=""; for arg in "$@"; do [ "${prev}" = "--limit" ] && lim="${arg}"; [ "${prev}" = "--json" ] && asked="${arg}"; [ "${arg}" = "--exclude-drafts" ] && drafts=false; prev="${arg}"; done; [ -f "${f}.keep-drafts" ] && drafts=true; jq --argjson drafts "${drafts}" --argjson lim "${lim}" --arg asked "${asked}" "[.[] | select(\$drafts or .isDraft != true)] | .[:\$lim] | map(with_entries(select(.key as \$key | (\$asked | split(\",\")) | index(\$key))))" "${f}.json" > "${f}.asked.json" || exit 1; emit "${f}.asked.json" ;;' \
        '  "repo view") case " $* " in *" --json visibility "*) v="${3,,}"; f="${GH_FIXTURES}/visibility-${v//\//_}"; [ -f "${f}.fail" ] && { if [ -s "${f}.fail" ]; then cat "${f}.fail" >&2; else echo "HTTP 502: Bad Gateway" >&2; fi; exit 1; }; [ -f "${f}.json" ] || { echo "GraphQL: Could not resolve to a Repository with the name ${3}. (repository)" >&2; exit 1; }; emit "${f}.json"; exit 0 ;; esac; [ -f "${GH_FIXTURES}/repo-view.fail" ] && { echo "boom" >&2; exit 1; }; emit "${GH_FIXTURES}/repo-view.json" ;;' \
        '  "project field-list") emit "${GH_FIXTURES}/field-list.json" ;;' \
        '  "project item-add") [ -f "${GH_FIXTURES}/item-add.fail" ] && { echo "boom" >&2; exit 1; }; emit "${GH_FIXTURES}/item-add.json" ;;' \
        '  "project item-edit") [ -f "${GH_FIXTURES}/item-edit.fail" ] && { echo "boom" >&2; exit 1; }; exit 0 ;;' \
        '  "project item-list") [ -f "${GH_FIXTURES}/item-list.fail" ] && { echo "boom" >&2; exit 1; }; emit "${GH_FIXTURES}/item-list.json" ;;' \
        '  "api graphql") [ -f "${GH_FIXTURES}/graphql.fail" ] && { cat "${GH_FIXTURES}/graphql.fail" >&2; exit 1; }; [ -f "${GH_FIXTURES}/graphql.failout" ] && { cat "${GH_FIXTURES}/graphql.failout"; exit 1; }; [ -f "${GH_FIXTURES}/graphql.stderr" ] && cat "${GH_FIXTURES}/graphql.stderr" >&2; emit "${GH_FIXTURES}/graphql-target.json" ;;' \
        '  "pr view") [ -f "${GH_FIXTURES}/pr-view.fail" ] && { cat "${GH_FIXTURES}/pr-view.fail" >&2; exit 1; }; [ -f "${GH_FIXTURES}/pr-view.json" ] || exit 1; emit_asked "${GH_FIXTURES}/pr-view" "$@" ;;' \
        '  "pr diff") f="${GH_FIXTURES}/pr-diff"; [ -f "${f}.fail" ] && { cat "${f}.fail" >&2; exit 1; }; [ -f "${f}.out" ] || { echo "GraphQL: Could not resolve to a PullRequest with the number of $3. (repository.pullRequest)" >&2; exit 1; }; cat "${f}.out" ;;' \
        '  "pr ready") [ -f "${GH_FIXTURES}/pr-ready.fail" ] && { cat "${GH_FIXTURES}/pr-ready.fail" >&2; exit 1; }; [ -d "${GH_FIXTURES}/pr-ready.then" ] && cp "${GH_FIXTURES}/pr-ready.then/"* "${GH_FIXTURES}/"; exit 0 ;;' \
        '  "pr merge") [ -f "${GH_FIXTURES}/pr-merge.fail" ] && { cat "${GH_FIXTURES}/pr-merge.fail" >&2; exit 1; }; exit 0 ;;' \
        '  "label list") [ -f "${GH_FIXTURES}/label-list.rewrite" ] && printf "%s\n" "rewritten with /tmp/leak" > "$(cat "${GH_FIXTURES}/label-list.rewrite")"; [ -f "${GH_FIXTURES}/label-list.fail" ] && { echo "boom" >&2; exit 1; }; emit "${GH_FIXTURES}/label-list.json" ;;' \
        '  "label create") [ -f "${GH_FIXTURES}/label-create.fail" ] && { cat "${GH_FIXTURES}/label-create.fail" >&2; exit 1; }; exit 0 ;;' \
        '  "issue create") prev=""; for arg in "$@"; do [ "${prev}" = "--body-file" ] && cp "${arg}" "${GH_FIXTURES}/issue-body.txt"; prev="${arg}"; done; [ -f "${GH_FIXTURES}/issue-create.fail" ] && { echo "boom" >&2; exit 1; }; cat "${GH_FIXTURES}/issue-create.out" ;;' \
        '  "pr create") f="${GH_FIXTURES}/pr-create"; prev=""; for arg in "$@"; do [ "${prev}" = "--body-file" ] && cp "${arg}" "${GH_FIXTURES}/pr-body.txt"; prev="${arg}"; done; readlink /proc/self/fd/0 > "${f}.stdin.txt"; [ -f "${f}.fail" ] && { [ -f "${f}.then-list.json" ] && cp "${f}.then-list.json" "${GH_FIXTURES}/pr-list.json"; [ -f "${f}.then-list.fail" ] && cp "${f}.then-list.fail" "${GH_FIXTURES}/pr-list.fail"; cat "${f}.fail" >&2; exit 1; }; cat "${f}.out" ;;' \
        '  "issue list") f="${GH_FIXTURES}/issue-list"; [ -f "${f}.fail" ] && { cat "${f}.fail" >&2; exit 1; }; [ -f "${f}.out" ] && { cat "${f}.out"; exit 0; }; lim=30; st=open; asked=""; prev=""; for arg in "$@"; do [ "${prev}" = "--limit" ] && lim="${arg}"; [ "${prev}" = "--state" ] && st="${arg}"; [ "${prev}" = "--json" ] && asked="${arg}"; prev="${arg}"; done; jq --arg st "${st}" --argjson lim "${lim}" --arg asked "${asked}" "[.[] | select(\$st == \"all\" or (.state | ascii_downcase) == \$st)] | .[:\$lim] | map(with_entries(select(.key as \$key | (\$asked | split(\",\")) | index(\$key))))" "${f}.json" > "${f}.asked.json" || exit 1; emit "${f}.asked.json" ;;' \
        '  "issue view") f="${GH_FIXTURES}/issue-view-$3"; [ -f "${f}.fail" ] && { cat "${f}.fail" >&2; exit 1; }; [ -f "${f}.json" ] || { echo "GraphQL: Could not resolve to an issue or pull request with the number of $3. (repository.issue)" >&2; exit 1; }; emit "${f}.json" ;;' \
        '  "api repos/"* | "api advisories/"* | "api users/"*) e="${2%%\?*}"; f="${GH_FIXTURES}/api-${e//\//_}"; [ -f "${f}.fail" ] && { cat "${f}.fail" >&2; exit 1; }; [ -f "${f}.out" ] && { cat "${f}.out"; exit 0; }; [ -f "${f}.pages" ] && { jq -c ".[]" "${f}.pages" | while IFS= read -r page; do printf "%s\n" "${page}" > "${f}.page.json"; emit "${f}.page.json" || exit 1; done; exit; }; [ -f "${f}.json" ] || { echo "gh: Not Found (HTTP 404)" >&2; exit 1; }; emit "${f}.json" ;;' \
        '  "pr comment" | "issue comment") prev=""; for arg in "$@"; do [ "${prev}" = "--body-file" ] && cp "${arg}" "${GH_FIXTURES}/comment-body.txt"; prev="${arg}"; done; readlink /proc/self/fd/0 > "${GH_FIXTURES}/comment-stdin.txt"; [ -f "${GH_FIXTURES}/comment.fail" ] && { echo "boom" >&2; exit 1; }; cat "${GH_FIXTURES}/comment.out" ;;' \
        '  "api user" | "api rate_limit") f="${GH_FIXTURES}/api-$2"; [ -f "${f}.fail" ] && { [ -f "${f}.failout" ] && cat "${f}.failout"; cat "${f}.fail" >&2; exit 1; }; emit "${f}.json" ;;' \
        '  "--version ") f="${GH_FIXTURES}/gh-version"; [ -f "${f}.fail" ] && { cat "${f}.fail" >&2; exit 1; }; cat "${f}.out" ;;' \
        '  "issue reopen" | "issue close" | "pr close" | "pr reopen") [ -f "${GH_FIXTURES}/state-change.fail" ] && { cat "${GH_FIXTURES}/state-change.fail" >&2; exit 1; }; exit 0 ;;' \
        '  "run rerun") [ -f "${GH_FIXTURES}/run-rerun.fail" ] && { cat "${GH_FIXTURES}/run-rerun.fail" >&2; exit 1; }; echo "stub: requested a rerun"; exit 0 ;;' \
        '  "pr edit") prev=""; for arg in "$@"; do [ "${prev}" = "--body-file" ] && cp "${arg}" "${GH_FIXTURES}/edit-body.txt"; prev="${arg}"; done; [ -f "${GH_FIXTURES}/pr-edit.fail" ] && { cat "${GH_FIXTURES}/pr-edit.fail" >&2; exit 1; }; echo "https://github.com/credfeto/credfeto-orchestrator/pull/0" ;;' \
        '  "issue edit") prev=""; for arg in "$@"; do [ "${prev}" = "--body-file" ] && cp "${arg}" "${GH_FIXTURES}/edit-body.txt"; prev="${arg}"; done; [ -f "${GH_FIXTURES}/issue-edit.fail" ] && { cat "${GH_FIXTURES}/issue-edit.fail" >&2; exit 1; }; echo "https://github.com/credfeto/credfeto-orchestrator/issues/0" ;;' \
        '  "run list") f="${GH_FIXTURES}/run-list"; [ -f "${f}.fail" ] && { cat "${f}.fail" >&2; exit 1; }; [ -f "${f}.out" ] && { cat "${f}.out"; exit 0; }; lim=30; asked=""; prev=""; for arg in "$@"; do [ "${prev}" = "--limit" ] && lim="${arg}"; [ "${prev}" = "--json" ] && asked="${arg}"; prev="${arg}"; done; jq --argjson lim "${lim}" --arg asked "${asked}" ".[:\$lim] | map(with_entries(select(.key as \$key | (\$asked | split(\",\")) | index(\$key))))" "${f}.json" > "${f}.asked.json" || exit 1; emit "${f}.asked.json" ;;' \
        '  "run view") job=""; prev=""; for arg in "$@"; do [ "${prev}" = "--job" ] && job="${arg}"; prev="${arg}"; done; if [ -n "${job}" ]; then f="${GH_FIXTURES}/run-log-job-${job}"; else f="${GH_FIXTURES}/run-log-$3"; fi; [ -f "${f}.fail" ] && { cat "${f}.fail" >&2; exit 1; }; [ -f "${f}.txt" ] || { echo "stub: no log" >&2; exit 1; }; cat "${f}.txt" ;;' \
        '  "api --method") e="${4%%\?*}"; f="${GH_FIXTURES}/api-${3}-${e//\//_}"; for arg in "$@"; do case "${arg}" in body=@*) cp "${arg#body=@}" "${f}.body.txt" ;; esac; done; [ -f "${f}.fail" ] && { [ -d "${f}.then" ] && cp "${f}.then/"* "${GH_FIXTURES}/"; cat "${f}.fail" >&2; exit 1; }; [ -f "${f}.json" ] || { echo "gh stub: no fixture for $*" >&2; exit 99; }; emit "${f}.json" ;;' \
        '  "repo list") f="${GH_FIXTURES}/repo-list"; [ -f "${f}.fail" ] && { cat "${f}.fail" >&2; exit 1; }; [ -f "${f}.out" ] && { cat "${f}.out"; exit 0; }; arch=true; for arg in "$@"; do [ "${arg}" = "--no-archived" ] && arch=false; done; jq --argjson arch "${arch}" "[.[] | select(\$arch or .isArchived != true)]" "${f}.json" > "${f}.asked.json" || exit 1; emit "${f}.asked.json" ;;' \
        '  "search repos" | "search code") f="${GH_FIXTURES}/search-$2"; [ -f "${f}.fail" ] && { cat "${f}.fail" >&2; exit 1; }; [ -f "${f}.out" ] && { cat "${f}.out"; exit 0; }; lim=30; prev=""; for arg in "$@"; do [ "${prev}" = "--limit" ] && lim="${arg}"; prev="${arg}"; done; jq --argjson lim "${lim}" ".[:\$lim]" "${f}.json" > "${f}.asked.json" || exit 1; emit "${f}.asked.json" ;;' \
        '  *) echo "gh stub: unexpected call: $*" >&2; exit 99 ;;' \
        'esac'

    write_repo_view "/users/credfeto/projects/74"
    write_field_list
    jq -n '{id: "PVTI_target"}' > "${GH_FIXTURES}/item-add.json"
    write_item_list "Approved"
    write_graphql_target
}

teardown() {
    cleanup_stubs
}
# Writes the repo's linked-projects fixture: the Workflow project at the given path, plus a
# decoy project that is not titled Workflow.
write_repo_view() {
    jq -n --arg path "$1" '{projectsV2: {Nodes: [
        {id: "PVT_other", title: "Roadmap", number: 9, resourcePath: "/users/credfeto/projects/9", closed: false},
        {id: "PVT_proj", title: "Workflow", number: ($path | capture("/projects/(?<n>[0-9]+)$").n | tonumber), resourcePath: $path, closed: false}
    ]}}' > "${GH_FIXTURES}/repo-view.json"
}
# The ten workflow states, in board order, one per line.
workflow_states() {
    printf '%s\n' "Not Started" Planning Approved Development "AI Simplify" "AI Review" "AI Security Review" "AI Coverage" "Human Review" Complete
}
# Writes the field-list fixture for a converted board (#1519): the built-in Status field
# (PVTSSF_status) carries the ten workflow states with ids st_1 to st_10 in board order, so Approved
# is st_3 and AI Security Review st_7, and there is no Workflow Status field.
write_field_list() {
    workflow_states | jq -R -s '[split("\n")[:-1] | to_entries[] | {id: ("st_" + (.key + 1 | tostring)), name: .value}]' > "${GH_FIXTURES}/st-options.json"
    jq -n --slurpfile st "${GH_FIXTURES}/st-options.json" '{fields: [
        {id: "PVTF_title", name: "Title", type: "ProjectV2Field"},
        {id: "PVTSSF_status", name: "Status", options: $st[0], type: "ProjectV2SingleSelectField"}
    ], totalCount: 2}' > "${GH_FIXTURES}/field-list.json"
}
# Writes the field-list fixture for a board not converted yet: the built-in Status field still has
# Todo, In Progress and Done, and the old Workflow Status field (PVTSSF_wf) carries the ten states
# with ids wf_1 to wf_10 in board order.
write_legacy_field_list() {
    workflow_states | jq -R -s '[split("\n")[:-1] | to_entries[] | {id: ("wf_" + (.key + 1 | tostring)), name: .value}]' > "${GH_FIXTURES}/wf-options.json"
    jq -n --slurpfile wf "${GH_FIXTURES}/wf-options.json" '{fields: [
        {id: "PVTF_title", name: "Title", type: "ProjectV2Field"},
        {id: "PVTSSF_status", name: "Status", options: [{id: "b_todo", name: "Todo"}, {id: "b_progress", name: "In Progress"}, {id: "b_done", name: "Done"}], type: "ProjectV2SingleSelectField"},
        {id: "PVTSSF_wf", name: "Workflow Status", options: $wf[0], type: "ProjectV2SingleSelectField"}
    ], totalCount: 3}' > "${GH_FIXTURES}/field-list.json"
}
# Writes an item-list fixture for a converted board whose target item (issue 1346 of this repo) has
# the given status. Includes decoys that share the number in another repo, a PR, an item with no
# status and a draft item.
write_item_list() {
    local status="$1" file="${GH_FIXTURES}/item-list.json"
    jq -n --arg s "${status}" '{items: [
        {id: "PVTI_other", content: {number: 1346, repository: "credfeto/other-repo", type: "Issue"}, status: "Human Review"},
        {id: "PVTI_target", content: {number: 1346, repository: "credfeto/credfeto-orchestrator", type: "Issue"}, status: $s},
        {id: "PVTI_pr", content: {number: 1481, repository: "credfeto/credfeto-orchestrator", type: "PullRequest"}, status: "AI Review"},
        {id: "PVTI_nostatus", content: {number: 1500, repository: "credfeto/credfeto-orchestrator", type: "Issue"}},
        {id: "PVTI_draft", content: {type: "DraftIssue", title: "an idea with no repository"}}
    ]}' > "${file}"
}
# Writes the answer to the by-number query for an issue and for a pull request on a converted board.
# Each has an item on a decoy project as well as one on the Workflow project (PVT_proj), so the
# project filter matters.
write_graphql_target() {
    jq -n '{data: {repository: {
        issue: {projectItems: {nodes: [
            {project: {id: "PVT_other"}, legacy: null, status: {name: "Human Review"}},
            {project: {id: "PVT_proj"}, legacy: null, status: {name: "Approved"}}]}},
        pullRequest: {projectItems: {nodes: [
            {project: {id: "PVT_proj"}, legacy: null, status: {name: "AI Review"}}]}}}}}' > "${GH_FIXTURES}/graphql-target.json"
}
# Writes the by-number answer for issue 1346 on the Workflow project, with the given Workflow Status
# and built-in Status values ("null" for none): the item of a board not converted yet.
write_graphql_item() {
    jq -n --argjson legacy "$1" --argjson status "$2" \
        '{data: {repository: {issue: {projectItems: {nodes: [{project: {id: "PVT_proj"}, legacy: $legacy, status: $status}]}}}}}' \
        > "${GH_FIXTURES}/graphql-target.json"
}
# Makes every gh api graphql call fail with the given error text, so cfwf falls back to listing the board.
use_fallback() {
    printf '%s\n' "${1:-GraphQL: something went wrong}" > "${GH_FIXTURES}/graphql.fail"
}
set_args() {
    SET_ARGS=(workflow-status --set --repo "${REPO}" --issue 1346 --status Approved)
}
gh_call_count() {
    grep -cF -- "$1" "${GH_LOG}" || true
}
gh_line_of() {
    grep -nF -- "$1" "${GH_LOG}" | head -1 | cut -d: -f1
}

# The fixture path (without .json or .fail) the gh stub reads for the API endpoint $1, query left out.
api_fixture() {
    local endpoint="${1%%\?*}"
    printf '%s/api-%s' "${GH_FIXTURES}" "${endpoint//\//_}"
}
# Writes the JSON on stdin as the answer to the API endpoint $1.
write_api() {
    cat > "$(api_fixture "$1").json"
}
# Makes the API endpoint $1 fail with the error text $2 (a proxy's 502 by default).
fail_api() {
    printf '%s\n' "${2:-gh: Bad Gateway (HTTP 502)}" > "$(api_fixture "$1").fail"
}

ISSUE_READ_USAGE="--repo <owner/repo> --issue <n>"
PLAN_STATUS_FIELDS="url,labels,comments"
PLAN_HEADING="## Implementation Plan"

# The two plan sign-off keywords, one per line, each built from pieces so that this file never
# holds one as a word.
sign_off_keywords() {
    printf '%s%s\n' appr oved lg tm
}
# The fixture path (without .json or .fail) the gh stub reads for gh issue view $1.
issue_fixture() {
    printf '%s/issue-view-%s' "${GH_FIXTURES}" "$1"
}
# Writes issue $1 as gh issue view --json answers it: its title $2, state $3 and body $4, then its
# label names, then -- and its assignee logins. The comments are empty; write_comments sets them.
write_issue() {
    local number="$1" title="$2" state="$3" body="$4"
    shift 4
    local -a labels=()
    while [ "$#" -gt 0 ] && [ "$1" != "--" ]; do
        labels+=("$1")
        shift
    done
    [ "$#" -eq 0 ] || shift
    jq -n --arg url "https://github.com/${REPO}/issues/${number}" --arg title "${title}" --arg state "${state}" \
        --arg body "${body}" --arg labels "$(printf '%s\037' "${labels[@]}")" --args \
        '{url: $url, title: $title, state: $state, body: $body, comments: [],
          labels: ($labels | split("\u001f") | map(select(. != "") | {id: "LA_x", name: ., color: "ffffff", description: ""})),
          assignees: ($ARGS.positional | map({id: "U_x", login: ., name: ""}))}' "$@" > "$(issue_fixture "${number}").json"
}
# The createdAt of the comment whose number in the thread is $1: one day for each, so thread order
# and time order agree.
comment_time() {
    printf '2026-10-%02dT10:00:00Z' "$1"
}
# The URL of the comment whose number in the thread is $1. Every comment fixture belongs to issue 7.
comment_url() {
    printf 'https://github.com/%s/issues/7#issuecomment-%s' "${REPO}" "$1"
}
# One comment as gh issue view --json comments lists it: its number in the thread $1 (which gives
# its time and URL), author login $2 ("" for a deleted account, whose author GitHub leaves null),
# author association $3 and body $4.
issue_comment() {
    jq -n --argjson n "$1" --arg login "$2" --arg association "$3" --arg body "$4" \
        --arg time "$(comment_time "$1")" --arg url "$(comment_url "$1")" \
        '{id: "IC_\($n)", author: (if $login == "" then null else {login: $login} end), authorAssociation: $association,
          body: $body, createdAt: $time, isMinimized: false, url: $url}'
}
# Sets the comments of issue $1, already written, to the rest of the arguments, each an
# issue_comment object, in thread order.
write_comments() {
    local file
    file="$(issue_fixture "$1").json"
    shift
    printf '%s\n' "$@" | jq -s --slurpfile issue "${file}" '$issue[0] + {comments: .}' > "${file}.new"
    mv "${file}.new" "${file}"
}
run_issue_read() {
    local subcommand="$1"
    shift
    run --separate-stderr "${SCRIPT}" issue "${subcommand}" --repo "${REPO}" "$@"
}
# gh was called once and only once: the gh issue view of issue $1 for exactly the fields $2.
assert_one_issue_read() {
    [ "$(grep -cE '^(issue|pr|repo|api|project|label) ' "${GH_LOG}")" -eq 1 ]
    [ "$(gh_call_count "issue view $1 --repo ${REPO} --json $2 --jq ")" -eq 1 ]
}
COLLABORATORS_ENDPOINT="repos/${REPO}/collaborators"
PUSH_ACCESS_ERROR="gh: Must have push access to view repository collaborators. (HTTP 403)"

# One collaborator as the REST API lists it: login $1 and role name $2, left out when it is empty.
collaborator() {
    jq -n --arg login "$1" --arg role "${2:-}" \
        '{login: $login, id: 1, type: "User", permissions: {admin: false, push: true, pull: true}}
         + (if $role == "" then {} else {role_name: $role} end)'
}
# Writes the collaborators of REPO: each argument a collaborator object, in the order given, none
# for an empty list.
write_collaborators() {
    printf '%s\n' "$@" | jq -s '.' | write_api "${COLLABORATORS_ENDPOINT}"
}
# One release as gh release list --json gives it: tag, publication time, name, and any of the words
# latest, prerelease and draft in $4. It also has a field release list never asks for.
release() {
    jq -n --arg tag "$1" --arg at "$2" --arg name "$3" --arg flags "${4:-}" \
        '{tagName: $tag, name: $name, publishedAt: $at, createdAt: "2020-01-01T00:00:00Z", isLatest: ($flags | contains("latest")),
          isPrerelease: ($flags | contains("prerelease")), isDraft: ($flags | contains("draft"))}'
}

OWNER="credfeto"

# One workflow as the REST API lists it: name $1, path $2 and state $3.
workflow() {
    jq -n --arg name "$1" --arg path "$2" --arg state "$3" '{id: 1, node_id: "decoy", name: $name, path: $path, state: $state, badge_url: "decoy"}'
}
