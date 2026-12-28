#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# --- per-PR invocation guard -----------------------------------------------
# The counter and marker reads always ask the tool (slice 82 of ~105): these tests answer them with the tool stub's
# stand-ins (test/tool_stub.bash); how the tool reads a corrupt, single-token or legacy file is tested in C#
# (test/fixtures/state-parity.json).

@test "load_pr_invocation_counts defaults to 0/0 when no guard file exists" {
    load_pr_invocation_counts 42
    [ "${PR_INVOCATION_TOTAL}" -eq 0 ]
    [ "${PR_INVOCATION_IDLE}" -eq 0 ]
}

# --- per-Issue invocation guard ----------------------------------------------

@test "load_issue_invocation_counts defaults to 0/0 when no guard file exists" {
    load_issue_invocation_counts 99
    [ "${ISSUE_INVOCATION_TOTAL}" -eq 0 ]
    [ "${ISSUE_INVOCATION_IDLE}" -eq 0 ]
}

# --- mark_capped_block_for_forgiveness (#1115) ------------------------------

@test "mark_capped_block_for_forgiveness writes the marker for a PR at the cap" {
    write_invocation_counts PullRequest 42 "${MAX_PR_TOTAL_INVOCATIONS}" 0
    mark_capped_block_for_forgiveness PullRequest 42
    [ -f "${SESSION_BASE_DIR}/PullRequest_42.runaway-blocked" ]
}

@test "mark_capped_block_for_forgiveness does not write the marker for a PR below the cap" {
    write_invocation_counts PullRequest 42 5 0
    mark_capped_block_for_forgiveness PullRequest 42
    [ ! -f "${SESSION_BASE_DIR}/PullRequest_42.runaway-blocked" ]
}

@test "mark_capped_block_for_forgiveness writes the marker for an Issue at the cap" {
    write_invocation_counts Issue 99 "${MAX_ISSUE_TOTAL_INVOCATIONS}" 0
    mark_capped_block_for_forgiveness Issue 99
    [ -f "${SESSION_BASE_DIR}/Issue_99.runaway-blocked" ]
}

@test "mark_capped_block_for_forgiveness does not write the marker for an Issue below the cap" {
    write_invocation_counts Issue 99 5 0
    mark_capped_block_for_forgiveness Issue 99
    [ ! -f "${SESSION_BASE_DIR}/Issue_99.runaway-blocked" ]
}

@test "mark_capped_block_for_forgiveness writes the marker for a PR at the idle cap even when total is well below its cap (#1264 review)" {
    write_invocation_counts PullRequest 42 4 "${MAX_PR_IDLE_INVOCATIONS}"
    mark_capped_block_for_forgiveness PullRequest 42
    [ -f "${SESSION_BASE_DIR}/PullRequest_42.runaway-blocked" ]
}

@test "mark_capped_block_for_forgiveness writes the marker for an Issue at the idle cap even when total is well below its cap (#1264 review)" {
    write_invocation_counts Issue 99 4 "${MAX_ISSUE_IDLE_INVOCATIONS}"
    mark_capped_block_for_forgiveness Issue 99
    [ -f "${SESSION_BASE_DIR}/Issue_99.runaway-blocked" ]
}

# --- fingerprinting --------------------------------------------------------

@test "hash_sha256 is deterministic and matches the known SHA-256 of 'hello'" {
    run bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "hello" | hash_sha256'
    [ "${status}" -eq 0 ]
    [ "${output}" = "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824" ]
}

# --- report_unparseable_rate_limit ----------------------------------------------

# A gh stand-in for creating the tracking issue: every call's arguments are logged one per line to
# $1, `gh issue list` finds no open tracker, and `gh issue create` copies the body it reads from
# stdin (--body-file -) to ${TEST_TMP}/issue-body.txt and prints the new issue's URL. Pass "fail"
# as $2 to make `gh issue create` fail with GitHub's message.
make_issue_create_gh_stub() {
    local gh_log="$1" issue_create_result="${2:-ok}"
    cat > "${STUB_BIN}/gh" << STUBEOF
#!/usr/bin/env bash
printf '%s\n' "\$@" >> '${gh_log}'
case "\$1 \$2" in
  "issue list") exit 0 ;;
  "issue create")
    cat > '${TEST_TMP}/issue-body.txt'
    if [ '${issue_create_result}' = "fail" ]; then
        printf 'could not add label: %s not found\n' "'Medium'" >&2
        exit 1
    fi
    echo "https://github.com/credfeto/credfeto-orchestrator/issues/1600" ;;
  *) exit 0 ;;
esac
STUBEOF
    chmod +x "${STUB_BIN}/gh"
}

@test "the rate-limit tracker issue title carries the oneshot scope and is exactly the text the open tracker is found by" {
    [ "${RATE_LIMIT_ISSUE_TITLE}" = "oneshot: Unparseable Claude rate-limit reset time" ]
}

@test "report_unparseable_rate_limit creates a new issue with gh, labelled AI-Work and Medium, when no open tracking issue exists" {
    local gh_log="${TEST_TMP}/gh_args"
    make_issue_create_gh_stub "${gh_log}"

    local raw_msg="Rate limit reached - unknown format with no reset time"
    run report_unparseable_rate_limit "Issue" "7" "${raw_msg}"
    [ "${status}" -eq 0 ]
    [[ "${output}" != *"Failed"* ]]

    # One gh issue create, in the tracker repository, with the title and both labels, the body on stdin.
    [ "$(grep -c '^create$' "${gh_log}")" -eq 1 ]
    run grep -A 13 '^create$' "${gh_log}"
    [ "${output}" = "$(printf '%s\n' create --repo "${RATE_LIMIT_ISSUE_REPO}" --title "${RATE_LIMIT_ISSUE_TITLE}" --label AI-Work --label Medium --body-file -)" ]
    # The verbatim raw message is in the body gh read, never on its command line.
    grep -qF "${raw_msg}" "${TEST_TMP}/issue-body.txt"
    grep -qF -- "- Item: \`Issue #7\`" "${TEST_TMP}/issue-body.txt"
    run grep -qF "${raw_msg}" "${gh_log}"
    [ "${status}" -ne 0 ]
    # gh issue comment must NOT have been called.
    run grep -q "^comment$" "${gh_log}"
    [ "${status}" -ne 0 ]
}

@test "report_unparseable_rate_limit never runs a cfwf, the repository's or one on PATH" {
    local gh_log="${TEST_TMP}/gh_args"
    make_issue_create_gh_stub "${gh_log}"
    make_stub cfwf "touch '${TEST_TMP}/cfwf_ran'"

    report_unparseable_rate_limit "Issue" "7" "Rate limit reached - unknown format"

    [ ! -f "${TEST_TMP}/cfwf_ran" ]
    grep -q "^create$" "${gh_log}"
    run grep -n 'cfwf' "${REPO_ROOT}/lib/state"
    [ "${status}" -ne 0 ]
}

@test "lib/globals stops loudly when BASEDIR is not set" {
    [ "${BASEDIR}" = "${REPO_ROOT}" ]
    run bash -c 'BASEDIR=/some/dir; source "$1"; printf "%s" "${SECRET_FILES_DIR}"' _ "${REPO_ROOT}/lib/globals"
    [ "${status}" -eq 0 ]
    [ "${output}" = "/some/dir/containers/base/development-full/claude-hooks" ]

    run bash -c 'unset BASEDIR; source "$1"' _ "${REPO_ROOT}/lib/globals"
    [ "${status}" -ne 0 ]
    [[ "${output}" == *"BASEDIR must be set by the script that sources lib/globals"* ]]
}

@test "report_unparseable_rate_limit warns with gh's message, on one line, and carries on when the issue cannot be created" {
    local gh_log="${TEST_TMP}/gh_args"
    make_issue_create_gh_stub "${gh_log}" fail

    run report_unparseable_rate_limit "Issue" "7" "Rate limit reached - unknown format"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to create unparseable rate-limit tracking issue: could not add label: 'Medium' not found"* ]]
    [ "$(grep -c '^create$' "${gh_log}")" -eq 1 ]
}

@test "report_unparseable_rate_limit appends to existing open tracking issue" {
    local tracker_number=99
    local gh_log="${TEST_TMP}/gh_args"
    # Stub: gh issue list prints the open tracker, as JSON the tool reads (#252).
    # All other gh calls (issue comment) have their args logged.
    jq -cn --argjson n "${tracker_number}" --arg t "${RATE_LIMIT_ISSUE_TITLE}" '[{number: $n, title: $t}]' \
        > "${TEST_TMP}/tracker_list"
    cat > "${STUB_BIN}/gh" << STUBEOF
#!/usr/bin/env bash
if [ "\$1" = "issue" ] && [ "\$2" = "list" ]; then
    cat '${TEST_TMP}/tracker_list'
    exit 0
fi
printf '%s\n' "\$@" >> '${gh_log}'
STUBEOF
    chmod +x "${STUB_BIN}/gh"

    local raw_msg="Some brand-new unparseable Claude 429 message"
    report_unparseable_rate_limit "PullRequest" "15" "${raw_msg}"

    [ -f "${gh_log}" ]
    # gh issue comment must have been called with the existing issue number.
    grep -q "^comment$" "${gh_log}"
    grep -q "^${tracker_number}$" "${gh_log}"
    # The verbatim raw message must appear in the body.
    grep -q "${raw_msg}" "${gh_log}"
    # gh issue create must NOT have been called.
    run grep -q "^create$" "${gh_log}"
    [ "${status}" -ne 0 ]
}

# A gh stand-in for an existing open tracker #99: `gh issue list` finds it, `gh issue view` prints
# a tracker whose body is $2 (or fails when $3 is "fail"), both as JSON the tool reads (#252), and
# every other call's arguments are logged one per line to $1.
make_existing_tracker_gh_stub() {
    local gh_log="$1" tracker_text="$2" view_result="${3:-ok}"
    jq -cn --arg b "${tracker_text}" '{body: $b, comments: []}' > "${TEST_TMP}/tracker_text"
    jq -cn --arg t "${RATE_LIMIT_ISSUE_TITLE}" '[{number: 99, title: $t}]' > "${TEST_TMP}/tracker_list"
    cat > "${STUB_BIN}/gh" << STUBEOF
#!/usr/bin/env bash
case "\$1 \$2" in
  "issue list") cat '${TEST_TMP}/tracker_list' ;;
  "issue view")
    [ '${view_result}' = "fail" ] && exit 1
    cat '${TEST_TMP}/tracker_text' ;;
  *) printf '%s\n' "\$@" >> '${gh_log}' ;;
esac
STUBEOF
    chmod +x "${STUB_BIN}/gh"
}

@test "report_unparseable_rate_limit does not comment when the message is already in the open tracking issue" {
    local gh_log="${TEST_TMP}/gh_args"
    local raw_msg="Already reported unparseable Claude 429 message"
    make_existing_tracker_gh_stub "${gh_log}" $'Earlier report\n```\nAlready reported unparseable Claude 429 message\n```'

    run report_unparseable_rate_limit "PullRequest" "15" "${raw_msg}"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Rate-limit message already reported in issue #99"* ]]
    [ ! -f "${gh_log}" ]
}

@test "report_unparseable_rate_limit comments when the message is absent from the open tracking issue" {
    local gh_log="${TEST_TMP}/gh_args"
    local raw_msg="Brand-new unparseable Claude 429 message"
    make_existing_tracker_gh_stub "${gh_log}" $'Earlier report\n```\nSome other message\n```'

    run report_unparseable_rate_limit "PullRequest" "15" "${raw_msg}"
    [ "${status}" -eq 0 ]
    grep -q "^comment$" "${gh_log}"
    grep -q "^99$" "${gh_log}"
    grep -q "${raw_msg}" "${gh_log}"
}

@test "report_unparseable_rate_limit warns, fails and does not comment when the tracking issue cannot be read" {
    local gh_log="${TEST_TMP}/gh_args"
    make_existing_tracker_gh_stub "${gh_log}" "" fail

    run report_unparseable_rate_limit "PullRequest" "15" "Brand-new unparseable Claude 429 message"
    [ "${status}" -ne 0 ]
    [[ "${output}" == *"Failed to read issue #99"* ]]
    [ ! -f "${gh_log}" ]
}

# --- pull_duration state helpers (#1400) --------------------------------------
# pull_duration_baseline always asks the tool (slice 83 of ~106), and so does record_pull_duration (slice 87 of ~108):
# these tests answer both with the tool stub's stand-ins (test/tool_stub.bash); how the tool reads odd lines and
# minimum-sample values, and keeps the history, is tested in C# (test/fixtures/state-parity.json and
# test/fixtures/state-writes-parity.json).

@test "pull_duration_baseline fails when no samples are recorded" {
    OWNER="owner"
    run pull_duration_baseline
    [ "${status}" -eq 1 ]
}

@test "pull_duration_baseline fails when fewer than PULL_DURATION_MIN_SAMPLES are recorded" {
    OWNER="owner"
    PULL_DURATION_MIN_SAMPLES=5
    record_pull_duration 10
    record_pull_duration 10
    run pull_duration_baseline
    [ "${status}" -eq 1 ]
}

@test "pull_duration_baseline returns the median once PULL_DURATION_MIN_SAMPLES are recorded" {
    OWNER="owner"
    PULL_DURATION_MIN_SAMPLES=3
    record_pull_duration 30
    record_pull_duration 10
    record_pull_duration 20
    run pull_duration_baseline
    [ "${status}" -eq 0 ]
    [ "${output}" = "20" ]
}

# --- pull_duration_exceeds_baseline (#1400 review) -----------------------------

@test "pull_duration_exceeds_baseline fails when there is no trusted baseline yet" {
    OWNER="owner"
    PULL_DURATION_MIN_SAMPLES=3
    record_pull_duration 10
    run pull_duration_exceeds_baseline 600
    [ "${status}" -ne 0 ]
}

@test "pull_duration_exceeds_baseline fails when the pull is not disproportionately slower" {
    OWNER="owner"
    PULL_DURATION_MIN_SAMPLES=3
    PULL_DURATION_THRESHOLD_MULTIPLIER=3
    record_pull_duration 10
    record_pull_duration 10
    record_pull_duration 10
    run pull_duration_exceeds_baseline 20
    [ "${status}" -ne 0 ]
}

@test "pull_duration_exceeds_baseline succeeds and echoes the baseline when the pull is disproportionately slower" {
    OWNER="owner"
    PULL_DURATION_MIN_SAMPLES=3
    PULL_DURATION_THRESHOLD_MULTIPLIER=3
    record_pull_duration 10
    record_pull_duration 10
    record_pull_duration 10
    run pull_duration_exceeds_baseline 40
    [ "${status}" -eq 0 ]
    [ "${output}" = "10" ]
}

@test "pull_duration_exceeds_baseline fails on a zero-second baseline rather than flagging every nonzero pull (#1400 review)" {
    # date +%s has 1-second resolution: an owner whose last few pulls all rounded to 0s would
    # otherwise see any nonzero-duration pull satisfy "> 0 * PULL_DURATION_THRESHOLD_MULTIPLIER".
    OWNER="owner"
    PULL_DURATION_MIN_SAMPLES=3
    PULL_DURATION_THRESHOLD_MULTIPLIER=3
    record_pull_duration 0
    record_pull_duration 0
    record_pull_duration 0
    run pull_duration_exceeds_baseline 1
    [ "${status}" -ne 0 ]
}
