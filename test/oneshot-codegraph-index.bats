#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them
#
# The per-work-item CodeGraph index directory (#1882): codegraph_index_dir_path and
# link_pivot_pr_codegraph_index (lib/state), prune_codegraph_indexes (lib/podman), and the
# pivot wiring in main (oneshot). The index follows
# the transcript lifecycle, whose shared helpers test/oneshot-main-transcripts.bats covers in full.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# The shared setup, with REPO_WORK_DIR made a git checkout that tracks nothing.
setup() {
    setup_isolated_env
    source_oneshot
    git init -q "${REPO_WORK_DIR}"
}

# Writes an index database into an item's CodeGraph index directory.
make_codegraph_index() {
    local item_name="$1"
    mkdir -p "${SESSION_BASE_DIR}/codegraph/${item_name}"
    printf 'index\n' > "${SESSION_BASE_DIR}/codegraph/${item_name}/codegraph.db"
}

# Sets an item's CodeGraph index directory and everything under it to the given age; the
# directory's own mtime counts as use in this tree (prune_codegraph_indexes).
age_codegraph_index_files() {
    local item_name="$1" days="$2"
    find "${SESSION_BASE_DIR}/codegraph/${item_name}" -exec touch -d "${days} days ago" {} +
}

# Makes the git checkout at REPO_WORK_DIR (setup) track a file under .codegraph.
track_codegraph_in_checkout() {
    mkdir -p "${REPO_WORK_DIR}/.codegraph"
    printf '*\n' > "${REPO_WORK_DIR}/.codegraph/.gitignore"
    # -f because the file ignores itself, as the one codegraph init writes does.
    git -C "${REPO_WORK_DIR}" add -f .codegraph/.gitignore
}

@test "codegraph_index_dir_path is per work item, under SESSION_BASE_DIR/codegraph" {
    [ "$(codegraph_index_root_path)" = "${SESSION_BASE_DIR}/codegraph" ]
    [ "$(codegraph_index_dir_path Issue 42)" = "${SESSION_BASE_DIR}/codegraph/Issue_42" ]
    [ "$(codegraph_index_dir_path PullRequest 7)" = "${SESSION_BASE_DIR}/codegraph/PullRequest_7" ]
}

@test "prune_codegraph_indexes keeps an index used within the window whose files are all older" {
    make_codegraph_index "Issue_5"
    age_codegraph_index_files "Issue_5" 20
    # A session that only queries the index writes no file, but its mount touches the directory.
    touch -d '10 days ago' "${SESSION_BASE_DIR}/codegraph/Issue_5"
    run prune_codegraph_indexes
    [ "${status}" -eq 0 ]
    [ -f "${SESSION_BASE_DIR}/codegraph/Issue_5/codegraph.db" ]
}

@test "prune_codegraph_indexes removes an index not used for longer than the window" {
    make_codegraph_index "Issue_5"
    age_codegraph_index_files "Issue_5" 20
    touch -d '15 days ago' "${SESSION_BASE_DIR}/codegraph/Issue_5"
    run prune_codegraph_indexes
    [ "${status}" -eq 0 ]
    [ ! -e "${SESSION_BASE_DIR}/codegraph/Issue_5" ]
}

@test "prune_codegraph_indexes keeps an index with a file written within the window, however old the directory" {
    make_codegraph_index "Issue_5"
    age_codegraph_index_files "Issue_5" 20
    touch -d '8 days ago' "${SESSION_BASE_DIR}/codegraph/Issue_5/codegraph.db"
    run prune_codegraph_indexes
    [ "${status}" -eq 0 ]
    [ -f "${SESSION_BASE_DIR}/codegraph/Issue_5/codegraph.db" ]
}

@test "prune_codegraph_indexes judges an index directory with no file by the directory's own age" {
    mkdir -p "${SESSION_BASE_DIR}/codegraph/Issue_5" "${SESSION_BASE_DIR}/codegraph/Issue_6"
    touch -d '15 days ago' "${SESSION_BASE_DIR}/codegraph/Issue_5"
    touch -d '10 days ago' "${SESSION_BASE_DIR}/codegraph/Issue_6"
    run prune_codegraph_indexes
    [ "${status}" -eq 0 ]
    [ ! -e "${SESSION_BASE_DIR}/codegraph/Issue_5" ]
    [ -d "${SESSION_BASE_DIR}/codegraph/Issue_6" ]
}

@test "prune_codegraph_indexes warns in CodeGraph terms when a purge or a link removal fails" {
    make_codegraph_index "Issue_15"
    age_codegraph_index_files "Issue_15" 15
    ln -s "Issue_99" "${SESSION_BASE_DIR}/codegraph/PullRequest_98"
    # Defined inside the function so the failing rm only exists in run's subshell and never
    # reaches teardown, which needs the real rm.
    prune_with_failing_deletes() {
        rm() { return 1; }
        prune_codegraph_indexes
    }
    run prune_with_failing_deletes
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to purge CodeGraph index files at ${SESSION_BASE_DIR}/codegraph/Issue_15 - will retry on the next launch"* ]]
    [[ "${output}" == *"Failed to remove CodeGraph index link at ${SESSION_BASE_DIR}/codegraph/PullRequest_98 - will retry on the next launch"* ]]
}

@test "prune_codegraph_indexes removes a dangling link and is a no-op when the tree does not exist" {
    run prune_codegraph_indexes
    [ "${status}" -eq 0 ]
    [ ! -e "${SESSION_BASE_DIR}/codegraph" ]
    mkdir -p "${SESSION_BASE_DIR}/codegraph"
    ln -s "Issue_99" "${SESSION_BASE_DIR}/codegraph/PullRequest_98"
    run prune_codegraph_indexes
    [ "${status}" -eq 0 ]
    [ ! -L "${SESSION_BASE_DIR}/codegraph/PullRequest_98" ]
}

@test "link_pivot_pr_codegraph_index links the PR's index directory to the Issue's and records pivot activity" {
    local issue_dir="${SESSION_BASE_DIR}/codegraph/Issue_10"
    make_codegraph_index "Issue_10"
    age_codegraph_index_files "Issue_10" 15
    run link_pivot_pr_codegraph_index "10" "99"
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ "$(readlink "${SESSION_BASE_DIR}/codegraph/PullRequest_99")" = "Issue_10" ]
    # The activity is the directory's own mtime: nothing is written into CodeGraph's .codegraph.
    [ -n "$(find "${issue_dir}" -maxdepth 0 -mmin -1 -print)" ]
    [ "$(find "${issue_dir}" -mindepth 1 -printf '%P\n')" = "codegraph.db" ]
    # The pivot's activity keeps the Issue's idle index through the prune before the launch.
    run prune_codegraph_indexes
    [ -f "${SESSION_BASE_DIR}/codegraph/PullRequest_99/codegraph.db" ]
}

@test "link_pivot_pr_codegraph_index keeps a new empty Issue index directory empty" {
    run link_pivot_pr_codegraph_index "10" "99"
    [ "${status}" -eq 0 ]
    [ -d "${SESSION_BASE_DIR}/codegraph/Issue_10" ]
    [ -z "$(find "${SESSION_BASE_DIR}/codegraph/Issue_10" -mindepth 1 -print -quit)" ]
    [ "$(readlink "${SESSION_BASE_DIR}/codegraph/PullRequest_99")" = "Issue_10" ]
}

@test "link_pivot_pr_codegraph_index warns and still links when pivot activity cannot be recorded" {
    make_stub touch "exit 1"
    run link_pivot_pr_codegraph_index "10" "99"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to record pivot activity in ${SESSION_BASE_DIR}/codegraph/Issue_10, so Issue #10 CodeGraph index files may be purged as idle"* ]]
    [ "$(readlink "${SESSION_BASE_DIR}/codegraph/PullRequest_99")" = "Issue_10" ]
}

@test "link_pivot_pr_codegraph_index keeps a PR index of its own and says so in CodeGraph terms" {
    make_codegraph_index "PullRequest_99"
    run link_pivot_pr_codegraph_index "10" "99"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"PR #99 already has CodeGraph index files of its own at ${SESSION_BASE_DIR}/codegraph/PullRequest_99, so they are kept and not linked to Issue #10"* ]]
    [ ! -L "${SESSION_BASE_DIR}/codegraph/PullRequest_99" ]
}

@test "link_pivot_pr_codegraph_index links even when the checkout tracks files under .codegraph" {
    # The pivot has no tracked check: it sees whatever branch the previous session left, and the
    # mount's own check, on the item's branch, is what keeps such an index unused.
    track_codegraph_in_checkout
    run link_pivot_pr_codegraph_index "10" "99"
    [ "${status}" -eq 0 ]
    [ -d "${SESSION_BASE_DIR}/codegraph/Issue_10" ]
    [ "$(readlink "${SESSION_BASE_DIR}/codegraph/PullRequest_99")" = "Issue_10" ]
}

@test "main links the CodeGraph index of the PR an Issue pivots to into the Issue's directory" {
    tool_stub_answer 0 10 predicate pr-lowest-closing-issue
    setup_main_pivot_mocks

    run main
    [ "${status}" -eq 0 ]
    [ "$(readlink "${SESSION_BASE_DIR}/codegraph/PullRequest_99")" = "Issue_10" ]
    [ -d "${SESSION_BASE_DIR}/codegraph/Issue_10" ]
}
