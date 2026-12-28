#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# --- session transcripts: per-item mount and age-based retention purge ----------------------

make_transcript_dir() {
    local item_name="$1"
    mkdir -p "${SESSION_BASE_DIR}/transcripts/${item_name}/-workspace-repo"
    printf '{}\n' > "${SESSION_BASE_DIR}/transcripts/${item_name}/-workspace-repo/session.jsonl"
}

# Sets every file under an item's transcript directory (not the directories) to the given age.
age_transcript_files() {
    local item_name="$1" days="$2"
    find "${SESSION_BASE_DIR}/transcripts/${item_name}" -type f -exec touch -d "${days} days ago" {} +
}

# The tool hands back the pivot's PR, open and closing Issue #10.
stub_pr_closing_10() {
    tool_stub_pr_json '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"closingIssuesReferences":[{"number":10}]}'
}

@test "transcripts_root_path is the transcripts directory under SESSION_BASE_DIR" {
    [ "$(transcripts_root_path)" = "${SESSION_BASE_DIR}/transcripts" ]
}

@test "transcript_dir_path is per work item, under SESSION_BASE_DIR/transcripts" {
    [ "$(transcript_dir_path Issue 42)" = "${SESSION_BASE_DIR}/transcripts/Issue_42" ]
    [ "$(transcript_dir_path PullRequest 7)" = "${SESSION_BASE_DIR}/transcripts/PullRequest_7" ]
}

@test "prune_transcripts is a no-op that succeeds when the transcripts tree does not exist" {
    rm -rf "${SESSION_BASE_DIR}"
    run prune_transcripts
    [ "${status}" -eq 0 ]
    [ ! -e "${SESSION_BASE_DIR}" ]
}

@test "prune_transcripts keeps an item directory with a recently modified file" {
    make_transcript_dir "Issue_10"
    run prune_transcripts
    [ "${status}" -eq 0 ]
    [ -f "${SESSION_BASE_DIR}/transcripts/Issue_10/-workspace-repo/session.jsonl" ]
}

@test "prune_transcripts keeps an item directory whose files are days old but still within the retention window" {
    make_transcript_dir "Issue_10"
    age_transcript_files "Issue_10" 8
    run prune_transcripts
    [ "${status}" -eq 0 ]
    [ -f "${SESSION_BASE_DIR}/transcripts/Issue_10/-workspace-repo/session.jsonl" ]
}

@test "prune_transcripts removes an item directory whose files are all older than the item window, whatever the directory's own mtime" {
    make_transcript_dir "Issue_10"
    printf '{}\n' > "${SESSION_BASE_DIR}/transcripts/Issue_10/-workspace-repo/other.jsonl"
    age_transcript_files "Issue_10" 15
    # The directories stay fresh: appending to a transcript does not change them, so they are
    # not evidence of recent work.
    touch "${SESSION_BASE_DIR}/transcripts/Issue_10" "${SESSION_BASE_DIR}/transcripts/Issue_10/-workspace-repo"
    run prune_transcripts
    [ "${status}" -eq 0 ]
    [ ! -e "${SESSION_BASE_DIR}/transcripts/Issue_10" ]
}

@test "prune_transcripts keeps an item directory with one recent file among old ones" {
    make_transcript_dir "Issue_10"
    age_transcript_files "Issue_10" 15
    printf '{}\n' > "${SESSION_BASE_DIR}/transcripts/Issue_10/-workspace-repo/new.jsonl"
    run prune_transcripts
    [ "${status}" -eq 0 ]
    [ -f "${SESSION_BASE_DIR}/transcripts/Issue_10/-workspace-repo/session.jsonl" ]
    [ -f "${SESSION_BASE_DIR}/transcripts/Issue_10/-workspace-repo/new.jsonl" ]
}

@test "prune_transcripts ages an item directory with no files by its own mtime" {
    mkdir -p "${SESSION_BASE_DIR}/transcripts/Issue_10" "${SESSION_BASE_DIR}/transcripts/Issue_11/-workspace-repo" \
        "${SESSION_BASE_DIR}/transcripts/Issue_12"
    touch -d '15 days ago' "${SESSION_BASE_DIR}/transcripts/Issue_10" "${SESSION_BASE_DIR}/transcripts/Issue_11"
    run prune_transcripts
    [ "${status}" -eq 0 ]
    [ ! -e "${SESSION_BASE_DIR}/transcripts/Issue_10" ]
    [ ! -e "${SESSION_BASE_DIR}/transcripts/Issue_11" ]
    [ -d "${SESSION_BASE_DIR}/transcripts/Issue_12" ]
}

@test "prune_transcripts does not follow a link inside an item directory when ageing it, and never deletes through it" {
    make_transcript_dir "Issue_10"
    age_transcript_files "Issue_10" 15
    local outside="${TEST_TMP}/outside"
    mkdir -p "${outside}"
    printf 'keep\n' > "${outside}/fresh.jsonl"
    ln -s "${outside}" "${SESSION_BASE_DIR}/transcripts/Issue_10/-workspace-repo/elsewhere"
    run prune_transcripts
    [ "${status}" -eq 0 ]
    [ ! -e "${SESSION_BASE_DIR}/transcripts/Issue_10" ]
    [ -f "${outside}/fresh.jsonl" ]
}

@test "prune_transcripts never fails the run when a purge cannot delete" {
    make_transcript_dir "Issue_15"
    age_transcript_files "Issue_15" 15
    # Defined inside the function so the failing rm only exists in run's subshell and never
    # reaches teardown, which needs the real rm.
    prune_with_failing_deletes() {
        rm() { [ "$1" = "-rf" ] && return 1; command rm "$@"; }
        prune_transcripts
    }
    run prune_with_failing_deletes
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to purge transcripts at ${SESSION_BASE_DIR}/transcripts/Issue_15 - will retry on the next launch"* ]]
    [ -d "${SESSION_BASE_DIR}/transcripts/Issue_15" ]
}

@test "prune_transcripts warns and keeps an item directory when its age cannot be read" {
    make_transcript_dir "Issue_15"
    age_transcript_files "Issue_15" 15
    # A failing find prints nothing, which must not be read as "nothing recent".
    prune_with_failing_find() {
        find() { return 1; }
        prune_transcripts
    }
    run prune_with_failing_find
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to read transcripts at ${SESSION_BASE_DIR}/transcripts/Issue_15 to check their age - keeping them until the next launch"* ]]
    [ -f "${SESSION_BASE_DIR}/transcripts/Issue_15/-workspace-repo/session.jsonl" ]
}

# --- session transcripts: pivoted PR linked to its Issue's directory --------------------------

@test "link_pivot_pr_transcripts links the PR's transcript directory to the Issue's with a relative symlink" {
    run link_pivot_pr_transcripts "10" "99"
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ -L "${SESSION_BASE_DIR}/transcripts/PullRequest_99" ]
    [ "$(readlink "${SESSION_BASE_DIR}/transcripts/PullRequest_99")" = "Issue_10" ]
    [ -d "${SESSION_BASE_DIR}/transcripts/Issue_10" ]
    [ ! -L "${SESSION_BASE_DIR}/transcripts/Issue_10" ]
    [ "$(stat -c %a "${SESSION_BASE_DIR}/transcripts/Issue_10")" = "700" ]
    [ "$(stat -c %a "${SESSION_BASE_DIR}/transcripts")" = "700" ]
}

@test "link_pivot_pr_transcripts keeps the Issue's existing transcripts and is idempotent" {
    make_transcript_dir "Issue_10"
    link_pivot_pr_transcripts "10" "99"
    run link_pivot_pr_transcripts "10" "99"
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ "$(readlink "${SESSION_BASE_DIR}/transcripts/PullRequest_99")" = "Issue_10" ]
    [ -f "${SESSION_BASE_DIR}/transcripts/PullRequest_99/-workspace-repo/session.jsonl" ]
}

@test "link_pivot_pr_transcripts keeps a non-empty real PR transcript directory and says so" {
    make_transcript_dir "PullRequest_99"
    run link_pivot_pr_transcripts "10" "99"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #99 already has transcripts of its own at ${SESSION_BASE_DIR}/transcripts/PullRequest_99, so they are kept and not linked to Issue #10"* ]]
    [ ! -L "${SESSION_BASE_DIR}/transcripts/PullRequest_99" ]
    [ -f "${SESSION_BASE_DIR}/transcripts/PullRequest_99/-workspace-repo/session.jsonl" ]
}

@test "link_pivot_pr_transcripts keeps a real PR transcript directory holding only a dot-file" {
    mkdir -p "${SESSION_BASE_DIR}/transcripts/PullRequest_99"
    printf '{}\n' > "${SESSION_BASE_DIR}/transcripts/PullRequest_99/.hidden"
    run link_pivot_pr_transcripts "10" "99"
    [ "${status}" -eq 0 ]
    [ ! -L "${SESSION_BASE_DIR}/transcripts/PullRequest_99" ]
    [ -f "${SESSION_BASE_DIR}/transcripts/PullRequest_99/.hidden" ]
}

@test "link_pivot_pr_transcripts replaces an empty real PR transcript directory with the link" {
    mkdir -p "${SESSION_BASE_DIR}/transcripts/PullRequest_99"
    run link_pivot_pr_transcripts "10" "99"
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ -L "${SESSION_BASE_DIR}/transcripts/PullRequest_99" ]
    [ "$(readlink "${SESSION_BASE_DIR}/transcripts/PullRequest_99")" = "Issue_10" ]
}

@test "link_pivot_pr_transcripts warns and still succeeds when an empty real PR transcript directory cannot be removed" {
    mkdir -p "${SESSION_BASE_DIR}/transcripts/PullRequest_99"
    make_stub rmdir "exit 1"
    run link_pivot_pr_transcripts "10" "99"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to remove empty transcript directory ${SESSION_BASE_DIR}/transcripts/PullRequest_99, so PR #99 transcripts will not be linked to Issue #10"* ]]
    [ -d "${SESSION_BASE_DIR}/transcripts/PullRequest_99" ]
    [ ! -L "${SESSION_BASE_DIR}/transcripts/PullRequest_99" ]
}

@test "link_pivot_pr_transcripts leaves an existing non-directory PR transcript entry untouched" {
    mkdir -p "${SESSION_BASE_DIR}/transcripts"
    printf 'not a directory\n' > "${SESSION_BASE_DIR}/transcripts/PullRequest_99"
    run link_pivot_pr_transcripts "10" "99"
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ -f "${SESSION_BASE_DIR}/transcripts/PullRequest_99" ]
    [ ! -L "${SESSION_BASE_DIR}/transcripts/PullRequest_99" ]
}

@test "link_pivot_pr_transcripts leaves an existing link to another Issue untouched" {
    make_transcript_dir "Issue_7"
    ln -s "Issue_7" "${SESSION_BASE_DIR}/transcripts/PullRequest_99"
    run link_pivot_pr_transcripts "10" "99"
    [ "${status}" -eq 0 ]
    [ "$(readlink "${SESSION_BASE_DIR}/transcripts/PullRequest_99")" = "Issue_7" ]
}

@test "link_pivot_pr_transcripts leaves a dangling link untouched" {
    mkdir -p "${SESSION_BASE_DIR}/transcripts"
    ln -s "Issue_7" "${SESSION_BASE_DIR}/transcripts/PullRequest_99"
    run link_pivot_pr_transcripts "10" "99"
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ "$(readlink "${SESSION_BASE_DIR}/transcripts/PullRequest_99")" = "Issue_7" ]
    [ ! -e "${SESSION_BASE_DIR}/transcripts/Issue_7" ]
}

@test "link_pivot_pr_transcripts recreates the Issue directory a dangling link to it points at" {
    mkdir -p "${SESSION_BASE_DIR}/transcripts"
    ln -s "Issue_10" "${SESSION_BASE_DIR}/transcripts/PullRequest_99"
    run link_pivot_pr_transcripts "10" "99"
    [ "${status}" -eq 0 ]
    [ -d "${SESSION_BASE_DIR}/transcripts/PullRequest_99" ]
    [ "$(readlink "${SESSION_BASE_DIR}/transcripts/PullRequest_99")" = "Issue_10" ]
}

@test "link_pivot_pr_transcripts warns and still succeeds when the Issue directory cannot be created" {
    mkdir -p "${SESSION_BASE_DIR}"
    printf 'not a directory\n' > "${SESSION_BASE_DIR}/transcripts"
    run link_pivot_pr_transcripts "10" "99"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to create transcript directory ${SESSION_BASE_DIR}/transcripts/Issue_10, so PR #99 transcripts will not be linked to Issue #10"* ]]
}

@test "link_pivot_pr_transcripts warns and still succeeds when the link cannot be created" {
    make_stub ln "exit 1"
    run link_pivot_pr_transcripts "10" "99"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to link PR #99 transcripts to Issue #10, so they will be kept in a directory of their own"* ]]
    [ ! -e "${SESSION_BASE_DIR}/transcripts/PullRequest_99" ]
    [ ! -L "${SESSION_BASE_DIR}/transcripts/PullRequest_99" ]
}

@test "link_pivot_pr_transcripts records pivot activity in the Issue directory and refreshes it on each call" {
    local activity_file="${SESSION_BASE_DIR}/transcripts/Issue_10/${TRANSCRIPT_PIVOT_ACTIVITY_FILE_NAME}"
    link_pivot_pr_transcripts "10" "99"
    [ -f "${activity_file}" ]
    touch -d '15 days ago' "${activity_file}"
    run link_pivot_pr_transcripts "10" "99"
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ -n "$(find "${activity_file}" -mmin -1 -print)" ]
}

@test "link_pivot_pr_transcripts keeps an idle Issue directory alive through the prune that follows the pivot" {
    make_transcript_dir "Issue_10"
    # Aged before the pivot: ageing after it would age the activity file too.
    age_transcript_files "Issue_10" 15
    link_pivot_pr_transcripts "10" "99"
    run prune_transcripts
    [ "${status}" -eq 0 ]
    [ -f "${SESSION_BASE_DIR}/transcripts/Issue_10/-workspace-repo/session.jsonl" ]
    [ "$(readlink "${SESSION_BASE_DIR}/transcripts/PullRequest_99")" = "Issue_10" ]
    [ -f "${SESSION_BASE_DIR}/transcripts/PullRequest_99/-workspace-repo/session.jsonl" ]
}

@test "link_pivot_pr_transcripts warns and still links when pivot activity cannot be recorded" {
    make_stub touch "exit 1"
    run link_pivot_pr_transcripts "10" "99"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to record pivot activity in ${SESSION_BASE_DIR}/transcripts/Issue_10, so Issue #10 transcripts may be purged as idle"* ]]
    [ "$(readlink "${SESSION_BASE_DIR}/transcripts/PullRequest_99")" = "Issue_10" ]
}

@test "main links the transcripts of the PR an Issue pivots to into the Issue's directory" {
    tool_stub_answer 0 10 predicate pr-lowest-closing-issue
    setup_main_pivot_mocks
    stub_pr_closing_10

    run main
    [ "${status}" -eq 0 ]
    [ "$(readlink "${SESSION_BASE_DIR}/transcripts/PullRequest_99")" = "Issue_10" ]
    [ -d "${SESSION_BASE_DIR}/transcripts/Issue_10" ]
}

@test "main links a pivoted PR's transcripts to the Issue it closes, not the Issue being processed" {
    tool_stub_answer 0 20 predicate pr-lowest-closing-issue
    setup_main_pivot_mocks
    stub_pr_closing_10
    # The feed lists Issue #10, but the repository's open bot PR #99 closes #20.
    tool_stub_pr_json '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"closingIssuesReferences":[{"number":20}]}'

    run main
    [ "${status}" -eq 0 ]
    [ "$(readlink "${SESSION_BASE_DIR}/transcripts/PullRequest_99")" = "Issue_20" ]
    [ -d "${SESSION_BASE_DIR}/transcripts/Issue_20" ]
    [ ! -e "${SESSION_BASE_DIR}/transcripts/Issue_10" ]
}

@test "main does not link a pivoted PR's transcripts when the PR closes no Issue" {
    setup_main_pivot_mocks
    stub_pr_closing_10
    tool_stub_pr_json '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"closingIssuesReferences":[]}'

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #99 in org/repo does not close any Issue in the repository, so its transcripts and CodeGraph index are not linked to an Issue's"* ]]
    [ ! -e "${SESSION_BASE_DIR}/transcripts/PullRequest_99" ]
    [ ! -L "${SESSION_BASE_DIR}/transcripts/PullRequest_99" ]
    [ ! -e "${SESSION_BASE_DIR}/transcripts/Issue_10" ]
}

@test "main links a pivoted PR's transcripts to the lowest-numbered Issue when the PR closes more than one" {
    tool_stub_answer 0 20 predicate pr-lowest-closing-issue
    setup_main_pivot_mocks
    stub_pr_closing_10
    tool_stub_pr_json '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[],"closingIssuesReferences":[{"number":30},{"number":20},{"number":25}]}'

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"does not close any Issue in the repository"* ]]
    [ "$(readlink "${SESSION_BASE_DIR}/transcripts/PullRequest_99")" = "Issue_20" ]
    [ -d "${SESSION_BASE_DIR}/transcripts/Issue_20" ]
    [ ! -e "${SESSION_BASE_DIR}/transcripts/Issue_25" ]
    [ ! -e "${SESSION_BASE_DIR}/transcripts/Issue_30" ]
}

@test "main still processes a pivoted PR when its transcripts cannot be linked" {
    tool_stub_answer 0 10 predicate pr-lowest-closing-issue
    setup_main_pivot_mocks
    stub_pr_closing_10
    make_stub ln "exit 1"

    run main
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to link PR #99 transcripts to Issue #10"* ]]
}

@test "prune_transcripts removes a dangling link" {
    mkdir -p "${SESSION_BASE_DIR}/transcripts"
    ln -s "Issue_10" "${SESSION_BASE_DIR}/transcripts/PullRequest_99"
    run prune_transcripts
    [ "${status}" -eq 0 ]
    [ ! -L "${SESSION_BASE_DIR}/transcripts/PullRequest_99" ]
}

@test "prune_transcripts removes a link left dangling by the same pass's purge of its Issue" {
    make_transcript_dir "Issue_10"
    age_transcript_files "Issue_10" 15
    ln -s "Issue_10" "${SESSION_BASE_DIR}/transcripts/PullRequest_99"
    run prune_transcripts
    [ "${status}" -eq 0 ]
    [ ! -e "${SESSION_BASE_DIR}/transcripts/Issue_10" ]
    [ ! -L "${SESSION_BASE_DIR}/transcripts/PullRequest_99" ]
}

@test "prune_transcripts keeps a live link and its target's files, however old the link is" {
    make_transcript_dir "Issue_10"
    ln -s "Issue_10" "${SESSION_BASE_DIR}/transcripts/PullRequest_99"
    touch -h -d '30 days ago' "${SESSION_BASE_DIR}/transcripts/PullRequest_99"
    run prune_transcripts
    [ "${status}" -eq 0 ]
    [ "$(readlink "${SESSION_BASE_DIR}/transcripts/PullRequest_99")" = "Issue_10" ]
    [ -f "${SESSION_BASE_DIR}/transcripts/Issue_10/-workspace-repo/session.jsonl" ]
}

@test "prune_transcripts never deletes through a live link to a directory outside the transcripts tree" {
    local outside="${TEST_TMP}/outside"
    mkdir -p "${outside}" "${SESSION_BASE_DIR}/transcripts"
    printf '{}\n' > "${outside}/old.jsonl"
    touch -d '30 days ago' "${outside}/old.jsonl" "${outside}"
    ln -s "${outside}" "${SESSION_BASE_DIR}/transcripts/PullRequest_99"
    run prune_transcripts
    [ "${status}" -eq 0 ]
    [ -L "${SESSION_BASE_DIR}/transcripts/PullRequest_99" ]
    [ -f "${outside}/old.jsonl" ]
}

@test "prune_transcripts warns when a dangling link cannot be removed" {
    mkdir -p "${SESSION_BASE_DIR}/transcripts"
    ln -s "Issue_10" "${SESSION_BASE_DIR}/transcripts/PullRequest_99"
    # Defined inside the function so the failing rm only exists in run's subshell and never
    # reaches teardown, which needs the real rm.
    prune_with_failing_link_delete() {
        rm() { [ "$2" = "${SESSION_BASE_DIR}/transcripts/PullRequest_99" ] && return 1; command rm "$@"; }
        prune_transcripts
    }
    run prune_with_failing_link_delete
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to remove transcript link at ${SESSION_BASE_DIR}/transcripts/PullRequest_99 - will retry on the next launch"* ]]
    [ -L "${SESSION_BASE_DIR}/transcripts/PullRequest_99" ]
}

@test "prune_transcripts never calls gh, including when it removes directories and links" {
    local gh_log="${TEST_TMP}/gh_calls"
    make_stub gh "printf '%s\n' \"\$*\" >> \"${gh_log}\"; exit 1"
    make_transcript_dir "Issue_10"
    age_transcript_files "Issue_10" 15
    ln -s "Issue_10" "${SESSION_BASE_DIR}/transcripts/PullRequest_99"
    make_transcript_dir "Issue_11"
    ln -s "Issue_11" "${SESSION_BASE_DIR}/transcripts/PullRequest_100"
    run prune_transcripts
    [ "${status}" -eq 0 ]
    [ ! -e "${gh_log}" ]
    [ ! -e "${SESSION_BASE_DIR}/transcripts/Issue_10" ]
    [ ! -L "${SESSION_BASE_DIR}/transcripts/PullRequest_99" ]
    [ -L "${SESSION_BASE_DIR}/transcripts/PullRequest_100" ]
}

# --- a clean review the session reported but did not record (#1735) ---------------------------

@test "the PHASE E and PHASE F prompts ask for the review result line" {
    [ "${REVIEW_RESULT_CLEAN_MARKER}" = "REVIEW RESULT: CLEAN" ]
    [ "${REVIEW_RESULT_FINDINGS_MARKER}" = "REVIEW RESULT: FINDINGS" ]
    local template
    template="${BATS_TEST_DIRNAME}/../src/Credfeto.Orchestrator.Prompts/Templates/PullRequestClaudeMd.md"
    [ "$(grep -c '{{review_result_clean_marker}}" when the' "${template}")" -eq 2 ]
    [ "$(grep -c '{{review_result_findings_marker}}" otherwise' "${template}")" -eq 2 ]
}
