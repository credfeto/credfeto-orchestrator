#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# --- environment-block auto-unblock (#1118) ---------------------------------

@test "current_agent_image_sha extracts IMAGE_SHA_DEVELOPMENT_AGENT from podman inspect output" {
    # shellcheck disable=SC2016
    make_stub podman 'printf "PATH=/usr/bin\nIMAGE_SHA_DEVELOPMENT_AGENT=deadbeef\nHOME=/root\n"'
    run current_agent_image_sha
    [ "${status}" -eq 0 ]
    [ "${output}" = "deadbeef" ]
}

@test "current_agent_image_sha fails when the image has no IMAGE_SHA_DEVELOPMENT_AGENT env var" {
    make_stub podman 'printf "PATH=/usr/bin\nHOME=/root\n"'
    run current_agent_image_sha
    [ "${status}" -ne 0 ]
}

@test "current_agent_image_sha fails when podman inspect itself fails" {
    make_stub podman 'exit 1'
    run current_agent_image_sha
    [ "${status}" -ne 0 ]
}

# --- pre-flight failure record (#1914) ------------------------------------------

@test "record_preflight_failure records the image and head the item failed on and prints the image SHA and count (#1914)" {
    current_agent_image_sha() { printf 'img1'; }
    run record_preflight_failure Issue 10 head1
    [ "${status}" -eq 0 ]
    [ "${output}" = "img1 1" ]
    [ "$(cat "$(preflight_failure_file_path Issue 10)")" = "img1 head1 1" ]
}

@test "record_preflight_failure counts failures in a row on the same image and head, and restarts on a new one (#1914)" {
    current_agent_image_sha() { printf 'img1'; }
    record_preflight_failure Issue 10 head1 > /dev/null
    run record_preflight_failure Issue 10 head1
    [ "${output}" = "img1 2" ]
    run record_preflight_failure Issue 10 head2
    [ "${output}" = "img1 1" ]
    current_agent_image_sha() { printf 'img2'; }
    run record_preflight_failure Issue 10 head2
    [ "${output}" = "img2 1" ]
    [ "$(cat "$(preflight_failure_file_path Issue 10)")" = "img2 head2 1" ]
}

@test "record_preflight_failure records nothing when the image SHA cannot be read (#1914)" {
    current_agent_image_sha() { return 1; }
    run record_preflight_failure Issue 10 head1
    [ "${status}" -ne 0 ]
    [ ! -f "$(preflight_failure_file_path Issue 10)" ]
}

@test "preflight_failure_still_applies is false, and pulls nothing, for an item with no record (#1914)" {
    local pull_log="${TEST_TMP}/pulls"
    pull_agent_image_once() { printf 'pull\n' >> "${pull_log}"; }
    current_agent_image_sha() { printf 'img1'; }
    run preflight_failure_still_applies Issue 10 head1
    [ "${status}" -eq 1 ]
    [ ! -f "${pull_log}" ]
}

@test "preflight_failure_still_applies is true, silently, while the image and the head are unchanged (#1914)" {
    local pull_log="${TEST_TMP}/pulls"
    pull_agent_image_once() { printf 'pull %s %s\n' "$1" "$2" >> "${pull_log}"; }
    current_agent_image_sha() { printf 'img1'; }
    record_preflight_failure Issue 10 head1 > /dev/null
    record_preflight_failure Issue 10 head1 > /dev/null

    run preflight_failure_still_applies Issue 10 head1
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    # The image is pulled first, so a newly built image is seen without launching the item.
    [ "$(cat "${pull_log}")" = "pull Issue 10" ]
    [ -f "$(preflight_failure_file_path Issue 10)" ]
}

@test "preflight_failure_still_applies retries, keeping the record, until the failure has repeated (#1914)" {
    pull_agent_image_once() { return 0; }
    current_agent_image_sha() { printf 'img1'; }
    record_preflight_failure Issue 10 head1 > /dev/null

    run preflight_failure_still_applies Issue 10 head1
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [ -f "$(preflight_failure_file_path Issue 10)" ]
}

@test "preflight_failure_still_applies retries the item once the agent image changes (#1914)" {
    pull_agent_image_once() { return 0; }
    current_agent_image_sha() { printf 'img1'; }
    record_preflight_failure Issue 10 head1 > /dev/null
    current_agent_image_sha() { printf 'img2'; }

    run preflight_failure_still_applies Issue 10 head1
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"agent image is now img2 (pre-flight failed on img1)"* ]]
    [ ! -f "$(preflight_failure_file_path Issue 10)" ]
}

@test "preflight_failure_still_applies retries the item once its branch head changes (#1914)" {
    pull_agent_image_once() { return 0; }
    current_agent_image_sha() { printf 'img1'; }
    record_preflight_failure PullRequest 5 head1 > /dev/null

    run preflight_failure_still_applies PullRequest 5 head2
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"checkout head is now head2 (pre-flight failed on head1)"* ]]
    [ ! -f "$(preflight_failure_file_path PullRequest 5)" ]
}

@test "preflight_failure_still_applies retries the item when the image SHA cannot be read (#1914)" {
    pull_agent_image_once() { return 0; }
    current_agent_image_sha() { printf 'img1'; }
    record_preflight_failure Issue 10 head1 > /dev/null
    current_agent_image_sha() { return 1; }

    run preflight_failure_still_applies Issue 10 head1
    [ "${status}" -eq 1 ]
}

@test "try_auto_unblock_env_diagnosed_pr does nothing when the PR has no environment-block marker" {
    export GH_CALL_LOG="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "${GH_CALL_LOG}"; exit 0'
    run try_auto_unblock_env_diagnosed_pr 5 org/repo '{"comments":[{"body":"a design question, not an environment issue"}]}'
    [ "${status}" -ne 0 ]
    [ ! -f "${GH_CALL_LOG}" ]
}

@test "try_auto_unblock_env_diagnosed_pr does nothing when the image sha has not changed" {
    tool_stub_answer 0 abc1234 predicate pr-env-block-image-sha
    make_stub podman 'printf "IMAGE_SHA_DEVELOPMENT_AGENT=abc1234\n"'
    export GH_CALL_LOG="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "${GH_CALL_LOG}"; exit 0'
    run try_auto_unblock_env_diagnosed_pr 5 org/repo '{"comments":[{"body":"diagnosis\n<!-- orchestrator:env-block image-sha=abc1234 -->"}]}'
    [ "${status}" -ne 0 ]
    [ ! -f "${GH_CALL_LOG}" ]
}

@test "try_auto_unblock_env_diagnosed_pr clears Blocked and comments when a newer image has been built" {
    tool_stub_answer 0 abc1234 predicate pr-env-block-image-sha
    make_stub podman 'printf "IMAGE_SHA_DEVELOPMENT_AGENT=def5678\n"'
    export GH_CALL_LOG="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "${GH_CALL_LOG}"; exit 0'
    run try_auto_unblock_env_diagnosed_pr 5 org/repo '{"comments":[{"body":"diagnosis\n<!-- orchestrator:env-block image-sha=abc1234 -->"}]}'
    [ "${status}" -eq 0 ]
    grep -q 'pr edit 5 --repo org/repo --remove-label Blocked' "${GH_CALL_LOG}"
    grep -q 'pr comment 5' "${GH_CALL_LOG}"
    [ "$(cat "${SESSION_BASE_DIR}/PullRequest_5.env-unblocks")" = "1" ]
}

@test "try_auto_unblock_env_diagnosed_pr stops auto-clearing once MAX_PR_ENV_AUTO_UNBLOCKS is reached and notifies once" {
    tool_stub_answer 0 abc1234 predicate pr-env-block-image-sha
    save_env_unblock_attempts 5 "${MAX_PR_ENV_AUTO_UNBLOCKS}"
    make_stub podman 'printf "IMAGE_SHA_DEVELOPMENT_AGENT=def5678\n"'
    export GH_CALL_LOG="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "${GH_CALL_LOG}"; exit 0'

    run try_auto_unblock_env_diagnosed_pr 5 org/repo '{"comments":[{"body":"diagnosis\n<!-- orchestrator:env-block image-sha=abc1234 -->"}]}'
    [ "${status}" -ne 0 ]
    grep -q 'pr comment 5' "${GH_CALL_LOG}"
    [[ "$(cat "${GH_CALL_LOG}")" != *"remove-label Blocked"* ]]
    [ -f "${SESSION_BASE_DIR}/PullRequest_5.env-unblock-cap-notified" ]

    # A second tick while still capped must not post the notice again (no new gh calls).
    : > "${GH_CALL_LOG}"
    run try_auto_unblock_env_diagnosed_pr 5 org/repo '{"comments":[{"body":"diagnosis\n<!-- orchestrator:env-block image-sha=abc1234 -->"}]}'
    [ "${status}" -ne 0 ]
    [ ! -s "${GH_CALL_LOG}" ]
}

@test "reset_env_unblock_attempts clears both the attempts counter and the cap-notice marker" {
    save_env_unblock_attempts 5 2
    mkdir -p "${SESSION_BASE_DIR}"
    touch "${SESSION_BASE_DIR}/PullRequest_5.env-unblock-cap-notified"
    reset_env_unblock_attempts 5
    [ ! -f "${SESSION_BASE_DIR}/PullRequest_5.env-unblocks" ]
    [ ! -f "${SESSION_BASE_DIR}/PullRequest_5.env-unblock-cap-notified" ]
    load_env_unblock_attempts 5
    [ "${ENV_UNBLOCK_ATTEMPTS}" -eq 0 ]
}

# --- apply_blocked_label (#1092) ----------------------------------------------

@test "apply_blocked_label returns 0 when the label is confirmed present on first try (#1092)" {
    # shellcheck disable=SC2016
    make_stub gh 'case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    run apply_blocked_label "PullRequest" 5 "org/repo"
    [ "${status}" -eq 0 ]
}

@test "apply_blocked_label self-heals by creating the label then retries (#1092)" {
    # First view (before any create attempt) reports false; after "label create" runs, report true.
    # shellcheck disable=SC2016
    make_stub gh 'case "$*" in
        *"label create"*) printf "created\n" >> "'"${TEST_TMP}"'/created"; exit 0 ;;
        *"--json labels"*) if [ -f "'"${TEST_TMP}"'/created" ]; then printf "true\n"; else printf "false\n"; fi ;;
    esac
    exit 0'
    run apply_blocked_label "PullRequest" 5 "org/repo"
    [ "${status}" -eq 0 ]
    [ -f "${TEST_TMP}/created" ]
}

@test "apply_blocked_label returns 1 without dying when the label never verifies as present (#1092)" {
    # shellcheck disable=SC2016
    make_stub gh 'case "$*" in *"--json labels"*) printf "false\n" ;; esac; exit 0'
    run apply_blocked_label "PullRequest" 5 "org/repo"
    [ "${status}" -ne 0 ]
}

@test "apply_blocked_label uses the issue noun for Issue items (#1092)" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    run apply_blocked_label "Issue" 5 "org/repo"
    [ "${status}" -eq 0 ]
    grep -qx 'issue edit 5 --repo org/repo --add-label Blocked' "${call_log}"
}

@test "block_pr_for_idle_exhausted_failure does not post a comment when the label cannot be verified (#1092)" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "false\n" ;; esac; exit 0'
    notify_discord_blocked_item() { printf 'notified %s #%s\n' "$1" "$2" >> "${TEST_TMP}/discord_calls"; }

    run block_pr_for_idle_exhausted_failure 5 "org/repo"
    [ "${status}" -ne 0 ]
    run grep -q 'pr comment 5' "${call_log}"
    [ "${status}" -ne 0 ]
    grep -qx 'notified PullRequest #5' "${TEST_TMP}/discord_calls"
}

@test "block_pr_for_idle_exhausted_failure posts the comment once the label is verified present (#1092)" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { printf 'notified %s #%s\n' "$1" "$2" >> "${TEST_TMP}/discord_calls"; }

    run block_pr_for_idle_exhausted_failure 5 "org/repo"
    [ "${status}" -eq 0 ]
    grep -q 'pr comment 5' "${call_log}"
    grep -qx 'notified PullRequest #5' "${TEST_TMP}/discord_calls"
}

@test "block_pr_for_idle_exhausted_failure marks forgiveness immediately once the label is verified present, so an unblock before any later tick still resets the budget (#1429)" {
    # shellcheck disable=SC2016
    make_stub gh 'case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }
    save_pr_invocation_counts 5 "${MAX_PR_IDLE_INVOCATIONS}" "${MAX_PR_IDLE_INVOCATIONS}"

    run block_pr_for_idle_exhausted_failure 5 "org/repo"
    [ "${status}" -eq 0 ]
    [ -f "${SESSION_BASE_DIR}/PullRequest_5.runaway-blocked" ]
}

@test "block_pr_for_idle_exhausted_failure does not mark forgiveness when the label cannot be verified (#1429)" {
    # shellcheck disable=SC2016
    make_stub gh 'case "$*" in *"--json labels"*) printf "false\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }
    save_pr_invocation_counts 5 "${MAX_PR_IDLE_INVOCATIONS}" "${MAX_PR_IDLE_INVOCATIONS}"

    run block_pr_for_idle_exhausted_failure 5 "org/repo"
    [ "${status}" -ne 0 ]
    [ ! -f "${SESSION_BASE_DIR}/PullRequest_5.runaway-blocked" ]
}

@test "block_pr_for_idle_exhausted_merge_state posts the merge-conflict reason for a DIRTY PR once the label is verified present (#1654)" {
    save_last_diagnostic "PullRequest" "5" "- Bash: git rebase origin/main"
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { printf 'notified %s #%s reason=%s\n' "$1" "$2" "$3" >> "${TEST_TMP}/discord_calls"; }

    run block_pr_for_idle_exhausted_merge_state 5 "org/repo" "DIRTY"
    [ "${status}" -eq 0 ]
    grep -q 'pr comment 5 --repo org/repo --body This PR has merge conflicts that the automation could not resolve' "${call_log}"
    grep -q "Last session's diagnostic:" "${call_log}"
    grep -q 'notified PullRequest #5 reason=This PR has merge conflicts that the automation could not resolve' "${TEST_TMP}/discord_calls"
}

@test "block_pr_for_idle_exhausted_merge_state posts the behind-its-base reason for a BEHIND PR (#1654)" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }

    run block_pr_for_idle_exhausted_merge_state 5 "org/repo" "BEHIND"
    [ "${status}" -eq 0 ]
    grep -q "pr comment 5 --repo org/repo --body This PR's branch is behind its base and the automation could not bring it up to date" "${call_log}"
    run grep -q 'merge conflicts' "${call_log}"
    [ "${status}" -ne 0 ]
}

@test "block_pr_for_idle_exhausted_merge_state does not post a comment when the label cannot be verified (#1654)" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "false\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }

    run block_pr_for_idle_exhausted_merge_state 5 "org/repo" "DIRTY"
    [ "${status}" -ne 0 ]
    run grep -q 'pr comment 5' "${call_log}"
    [ "${status}" -ne 0 ]
}

@test "block_pr_for_idle_exhausted_review does not post a comment when the label cannot be verified (#1140 review)" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "false\n" ;; esac; exit 0'
    notify_discord_blocked_item() { printf 'notified %s #%s reason=%s\n' "$1" "$2" "$3" >> "${TEST_TMP}/discord_calls"; }

    run block_pr_for_idle_exhausted_review 5 "org/repo"
    [ "${status}" -ne 0 ]
    run grep -q 'pr comment 5' "${call_log}"
    [ "${status}" -ne 0 ]
    grep -q 'notified PullRequest #5 reason=This PR has an unaddressed review requesting changes' "${TEST_TMP}/discord_calls"
}

@test "block_pr_for_idle_exhausted_review posts the review-specific reason once the label is verified present (#1140 review)" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { printf 'notified %s #%s reason=%s\n' "$1" "$2" "$3" >> "${TEST_TMP}/discord_calls"; }

    run block_pr_for_idle_exhausted_review 5 "org/repo"
    [ "${status}" -eq 0 ]
    grep -q 'pr comment 5 --repo org/repo --body This PR has an unaddressed review requesting changes' "${call_log}"
    grep -q 'notified PullRequest #5 reason=This PR has an unaddressed review requesting changes' "${TEST_TMP}/discord_calls"
}

@test "block_pr_for_idle_exhausted_review marks forgiveness immediately once the label is verified present, so an unblock before any later tick still resets the budget (#1429)" {
    # shellcheck disable=SC2016
    make_stub gh 'case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }
    save_pr_invocation_counts 5 "${MAX_PR_IDLE_INVOCATIONS}" "${MAX_PR_IDLE_INVOCATIONS}"

    run block_pr_for_idle_exhausted_review 5 "org/repo"
    [ "${status}" -eq 0 ]
    [ -f "${SESSION_BASE_DIR}/PullRequest_5.runaway-blocked" ]
}

@test "block_pr_for_idle_exhausted_review does not mark forgiveness when the label cannot be verified (#1429)" {
    # shellcheck disable=SC2016
    make_stub gh 'case "$*" in *"--json labels"*) printf "false\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }
    save_pr_invocation_counts 5 "${MAX_PR_IDLE_INVOCATIONS}" "${MAX_PR_IDLE_INVOCATIONS}"

    run block_pr_for_idle_exhausted_review 5 "org/repo"
    [ "${status}" -ne 0 ]
    [ ! -f "${SESSION_BASE_DIR}/PullRequest_5.runaway-blocked" ]
}

@test "block_pr_for_idle_exhausted_failure includes the last session's diagnostic in the Blocked comment when one was recorded (#1448)" {
    save_last_diagnostic "PullRequest" "5" "- Bash: gh pr view 5"
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }

    run block_pr_for_idle_exhausted_failure 5 "org/repo"
    [ "${status}" -eq 0 ]
    grep -q "Last session's diagnostic:" "${call_log}"
    grep -q -- '- Bash: gh pr view 5' "${call_log}"
}

@test "block_pr_for_idle_exhausted_failure produces the existing generic-only reason when no diagnostic was recorded (#1448)" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }

    run block_pr_for_idle_exhausted_failure 5 "org/repo"
    [ "${status}" -eq 0 ]
    run grep -q "Last session's diagnostic:" "${call_log}"
    [ "${status}" -ne 0 ]
}

@test "block_pr_for_idle_exhausted_review includes the last session's diagnostic in the Blocked comment when one was recorded (#1448)" {
    save_last_diagnostic "PullRequest" "5" "- Bash: gh pr view 5"
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }

    run block_pr_for_idle_exhausted_review 5 "org/repo"
    [ "${status}" -eq 0 ]
    grep -q "Last session's diagnostic:" "${call_log}"
}

# --- block_pr_for_idle_exhausted_no_progress (#1463) -----------------------------

@test "block_pr_for_idle_exhausted_no_progress does not post a comment when the label cannot be verified (#1463)" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "false\n" ;; esac; exit 0'
    notify_discord_blocked_item() { printf 'notified %s #%s reason=%s\n' "$1" "$2" "$3" >> "${TEST_TMP}/discord_calls"; }

    run block_pr_for_idle_exhausted_no_progress 5 "org/repo"
    [ "${status}" -ne 0 ]
    run grep -q 'pr comment 5' "${call_log}"
    [ "${status}" -ne 0 ]
    grep -q 'notified PullRequest #5 reason=This PR.s automation idle-invocation budget' "${TEST_TMP}/discord_calls"
}

@test "block_pr_for_idle_exhausted_no_progress posts the no-known-blocking-reason text once the label is verified present (#1463)" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { printf 'notified %s #%s reason=%s\n' "$1" "$2" "$3" >> "${TEST_TMP}/discord_calls"; }

    run block_pr_for_idle_exhausted_no_progress 5 "org/repo"
    [ "${status}" -eq 0 ]
    grep -q "pr comment 5 --repo org/repo --body This PR's automation idle-invocation budget" "${call_log}"
    grep -q "notified PullRequest #5 reason=This PR.s automation idle-invocation budget" "${TEST_TMP}/discord_calls"
}

@test "block_pr_for_idle_exhausted_no_progress says a failed required check could not be ruled out when the required-check lookup failed (#1557)" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { return 0; }

    run block_pr_for_idle_exhausted_no_progress 5 "org/repo" "true"
    [ "${status}" -eq 0 ]
    grep -q "the lookup of which checks are required failed, so a failed required check could not be ruled out" "${call_log}"
    run grep -c "no required check has failed" "${call_log}"
    [ "${output}" = "0" ]
}

@test "block_pr_for_idle_exhausted_no_progress marks forgiveness immediately once the label is verified present, so an unblock before any later tick still resets the budget (#1463)" {
    # shellcheck disable=SC2016
    make_stub gh 'case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }
    save_pr_invocation_counts 5 "${MAX_PR_IDLE_INVOCATIONS}" "${MAX_PR_IDLE_INVOCATIONS}"

    run block_pr_for_idle_exhausted_no_progress 5 "org/repo"
    [ "${status}" -eq 0 ]
    [ -f "${SESSION_BASE_DIR}/PullRequest_5.runaway-blocked" ]
}

@test "block_pr_for_idle_exhausted_no_progress does not mark forgiveness when the label cannot be verified (#1463)" {
    # shellcheck disable=SC2016
    make_stub gh 'case "$*" in *"--json labels"*) printf "false\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }
    save_pr_invocation_counts 5 "${MAX_PR_IDLE_INVOCATIONS}" "${MAX_PR_IDLE_INVOCATIONS}"

    run block_pr_for_idle_exhausted_no_progress 5 "org/repo"
    [ "${status}" -ne 0 ]
    [ ! -f "${SESSION_BASE_DIR}/PullRequest_5.runaway-blocked" ]
}

@test "block_pr_for_idle_exhausted_no_progress includes the last session's diagnostic in the Blocked comment when one was recorded (#1463)" {
    save_last_diagnostic "PullRequest" "5" "- Bash: gh pr view 5"
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }

    run block_pr_for_idle_exhausted_no_progress 5 "org/repo"
    [ "${status}" -eq 0 ]
    grep -q "Last session's diagnostic:" "${call_log}"
}

@test "block_pr_for_idle_exhausted_no_progress gives the board status and the next phase due when there is a board (#1650)" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }
    _WF_PROJECT_ID="PVT_test"
    fetch_board_item_statuses() { return 0; }
    board_substatus_for_item() { printf 'AI Security Review'; }

    run block_pr_for_idle_exhausted_no_progress 5 "org/repo" "false" '{"statusCheckRollup":[]}'
    [ "${status}" -eq 0 ]
    grep -q "Blocking this PR until a human investigates. Board status: AI Security Review; next phase due: PHASE F (security review)." "${call_log}"
}

@test "block_pr_for_idle_exhausted_no_progress says no phase is due when the board status names none (#1650)" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }
    _WF_PROJECT_ID="PVT_test"
    fetch_board_item_statuses() { return 0; }
    board_substatus_for_item() { printf 'Complete'; }

    run block_pr_for_idle_exhausted_no_progress 5 "org/repo" "false" '{"statusCheckRollup":[]}'
    [ "${status}" -eq 0 ]
    grep -q "Board status: Complete; next phase due: none (the board status names no phase)." "${call_log}"
}

@test "block_pr_for_idle_exhausted_no_progress leaves the board out when there is no board (#1650)" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }
    _WF_PROJECT_ID=""
    board_substatus_for_item() { printf 'AI Review'; }

    run block_pr_for_idle_exhausted_no_progress 5 "org/repo" "false" '{"statusCheckRollup":[]}'
    [ "${status}" -eq 0 ]
    grep -q "pr comment 5 --repo org/repo --body This PR's automation idle-invocation budget" "${call_log}"
    run grep -c "Board status:" "${call_log}"
    [ "${output}" = "0" ]
}

@test "block_pr_for_idle_exhausted_no_progress names an unaddressed trusted comment instead of claiming there is no known blocking reason (#1977)" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }

    run block_pr_for_idle_exhausted_no_progress 5 "org/repo" "false" "" "true"
    [ "${status}" -eq 0 ]
    grep -q "pr comment 5 --repo org/repo --body This PR's automation idle-invocation budget (${MAX_PR_IDLE_INVOCATIONS}) is exhausted while a trusted comment newer than the automation's last session is still unaddressed: the sessions made no progress on it. No required check has failed. Blocking this PR until a human investigates." "${call_log}"
    run grep -c "no known blocking reason\|no unaddressed review request\|There is no unaddressed" "${call_log}"
    [ "${output}" = "0" ]

    # With the required-check lookup failed as well, neither claim is made.
    : > "${call_log}"
    run block_pr_for_idle_exhausted_no_progress 5 "org/repo" "true" "" "true"
    [ "${status}" -eq 0 ]
    grep -q "is still unaddressed: the sessions made no progress on it. The lookup of which checks are required failed, so a failed required check could not be ruled out." "${call_log}"
    run grep -c "no known blocking reason\|no unaddressed review request\|There is no unaddressed\|No required check has failed" "${call_log}"
    [ "${output}" = "0" ]
}

# --- apply_blocked_label_with_reason (#1140 review) -----------------------------

@test "apply_blocked_label_with_reason posts the reason as a comment and notifies with it on success" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    local _notif_log="${TEST_TMP}/discord_calls"
    notify_discord_blocked_item() { printf 'type=%s id=%s reason=%s\n' "$1" "$2" "$3" >> "${_notif_log}"; }

    run apply_blocked_label_with_reason "Issue" 42 "org/repo" "custom reason text"
    [ "${status}" -eq 0 ]
    grep -q "issue comment 42 --repo org/repo --body custom reason text" "${call_log}"
    grep -qx "type=Issue id=42 reason=custom reason text" "${_notif_log}"
}

@test "apply_blocked_label_with_reason still notifies but skips the comment when the label cannot be verified" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "false\n" ;; esac; exit 0'
    local _notif_log="${TEST_TMP}/discord_calls"
    notify_discord_blocked_item() { printf 'type=%s id=%s reason=%s\n' "$1" "$2" "$3" >> "${_notif_log}"; }

    run apply_blocked_label_with_reason "PullRequest" 5 "org/repo" "unverifiable reason"
    [ "${status}" -ne 0 ]
    run grep -q 'comment 5' "${call_log}"
    [ "${status}" -ne 0 ]
    grep -qx "type=PullRequest id=5 reason=unverifiable reason" "${_notif_log}"
}

@test "apply_blocked_label_with_reason still notifies and returns success when the label verifies but the comment call itself fails (#1140 review)" {
    # The label is confirmed present, but the "gh ... comment" invocation fails (e.g. a transient
    # API error) — the 2>/dev/null || true swallows that failure, so the function must still
    # report the label's own success and must still fire the Discord notification with the reason.
    # shellcheck disable=SC2016
    make_stub gh 'case "$*" in
        *"--json labels"*) printf "true\n" ;;
        *"comment"*) exit 1 ;;
    esac
    exit 0'
    local _notif_log="${TEST_TMP}/discord_calls"
    notify_discord_blocked_item() { printf 'type=%s id=%s reason=%s\n' "$1" "$2" "$3" >> "${_notif_log}"; }

    run apply_blocked_label_with_reason "Issue" 42 "org/repo" "custom reason text"
    [ "${status}" -eq 0 ]
    grep -qx "type=Issue id=42 reason=custom reason text" "${_notif_log}"
}

@test "apply_blocked_label_with_reason marks forgiveness immediately once the label is verified present, for any caller (#1429 review)" {
    # Forgiveness-marking moved from a per-caller opt-in into apply_blocked_label_with_reason
    # itself, so this exercises the primitive directly rather than through any specific block_*
    # wrapper - every blocking path gets this for free, not just the idle-exhaustion callers.
    # shellcheck disable=SC2016
    make_stub gh 'case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }
    save_pr_invocation_counts 5 "${MAX_PR_TOTAL_INVOCATIONS}" 0

    run apply_blocked_label_with_reason "PullRequest" 5 "org/repo" "any reason"
    [ "${status}" -eq 0 ]
    [ -f "${SESSION_BASE_DIR}/PullRequest_5.runaway-blocked" ]
}

@test "apply_blocked_label_with_reason does not mark forgiveness when the label cannot be verified (#1429 review)" {
    # shellcheck disable=SC2016
    make_stub gh 'case "$*" in *"--json labels"*) printf "false\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }
    save_pr_invocation_counts 5 "${MAX_PR_TOTAL_INVOCATIONS}" 0

    run apply_blocked_label_with_reason "PullRequest" 5 "org/repo" "any reason"
    [ "${status}" -ne 0 ]
    [ ! -f "${SESSION_BASE_DIR}/PullRequest_5.runaway-blocked" ]
}

# --- block_issue_for_unapplied_plan_approval (#1286) --------------------------

@test "block_issue_for_unapplied_plan_approval posts the self-heal reason once the label is verified present" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { printf 'notified %s #%s\n' "$1" "$2" >> "${TEST_TMP}/discord_calls"; }

    run block_issue_for_unapplied_plan_approval 99 "org/repo"
    [ "${status}" -eq 0 ]
    grep -q "issue comment 99 --repo org/repo --body This issue has a posted Implementation Plan" "${call_log}"
    grep -qx "notified Issue #99" "${TEST_TMP}/discord_calls"
}

@test "block_issue_for_unapplied_plan_approval also marks forgiveness once the label is verified present, closing the gap centralising left open before (#1429 review)" {
    # shellcheck disable=SC2016
    make_stub gh 'case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }
    save_issue_invocation_counts 99 "${MAX_ISSUE_TOTAL_INVOCATIONS}" 0

    run block_issue_for_unapplied_plan_approval 99 "org/repo"
    [ "${status}" -eq 0 ]
    [ -f "${SESSION_BASE_DIR}/Issue_99.runaway-blocked" ]
}

# --- sync_pr_labels_from_linked_issues (#1321) --------------------------------

@test "sync_pr_labels_from_linked_issues never copies Blocked, On Hold or On-Hold in any case, but still copies other labels" {
    set_repo_context "org/repo"
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"
    case "$*" in
        *"pr view 42 --repo org/repo --json closingIssuesReferences"*) printf "org/repo 164\n" ;;
        *"issue view 164 --repo org/repo --json labels"*) printf "Bug\nBlocked\nOn-Hold\nOn Hold\nblocked\n" ;;
        *"pr edit"*) exit 0 ;;
    esac'

    sync_pr_labels_from_linked_issues 42 '{"labels":[]}'

    grep -q -- "pr edit 42 --repo org/repo --add-label Bug" "${call_log}"
    run grep -i -- "--add-label Blocked" "${call_log}"
    [ "${status}" -ne 0 ]
    run grep -i -- "--add-label On.Hold" "${call_log}"
    [ "${status}" -ne 0 ]
}

@test "sync_pr_labels_from_linked_issues reads each closing issue's labels from that issue's own repository, once each (#252)" {
    set_repo_context "org/repo"
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"
    case "$*" in
        *"pr view 42 --repo org/repo --json closingIssuesReferences"*) printf "org/repo 164\norg/other 7\n" ;;
        *"issue view 164 --repo org/repo --json labels"*) printf "Bug\nAI-Work\n" ;;
        *"issue view 7 --repo org/other --json labels"*) printf "Bug\nEnhancement\n" ;;
        *"pr edit"*) exit 0 ;;
    esac'

    sync_pr_labels_from_linked_issues 42 '{"labels":[{"name":"AI-Work"}]}'

    [ "$(grep -c -- "pr edit" "${call_log}")" -eq 2 ]
    grep -q -- "pr edit 42 --repo org/repo --add-label Bug" "${call_log}"
    grep -q -- "pr edit 42 --repo org/repo --add-label Enhancement" "${call_log}"
}

@test "sync_pr_labels_from_linked_issues does not call gh pr edit when there is nothing new to add" {
    set_repo_context "org/repo"
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"
    case "$*" in
        *"pr view 42 --repo org/repo --json closingIssuesReferences"*) printf "org/repo 164\n" ;;
        *"issue view 164 --repo org/repo --json labels"*) printf "Blocked\nOn-Hold\n" ;;
        *"pr edit"*) exit 0 ;;
    esac'

    sync_pr_labels_from_linked_issues 42 '{"labels":[]}'

    run grep -- "pr edit" "${call_log}"
    [ "${status}" -ne 0 ]
}

# --- block_pr_for_ci_timeout (#1140 review) --------------------------------------

@test "block_pr_for_ci_timeout posts the timeout-specific reason and clears the pending-CI state once the label is verified (#1140 review)" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    local _notif_log="${TEST_TMP}/discord_calls"
    notify_discord_blocked_item() { printf 'notified %s #%s reason=%s\n' "$1" "$2" "$3" >> "${_notif_log}"; }
    CI_CHECK_TIMEOUT_MINUTES=60
    save_pr_head_oid 5 "abc123" "$(date +%s)"

    run block_pr_for_ci_timeout 5 "org/repo"
    [ "${status}" -eq 0 ]
    grep -q "pr comment 5 --repo org/repo --body CI checks have been pending for over 60 minutes" "${call_log}"
    grep -q 'notified PullRequest #5 reason=CI checks have been pending for over 60 minutes' "${_notif_log}"
    [ ! -f "$(pr_head_oid_file_path 5)" ]
}

@test "block_pr_for_ci_timeout now also marks forgiveness once the label is verified present, closing the gap centralising left open before (#1429 review)" {
    # block_pr_for_ci_timeout used to be one of the blocking paths that never opted into
    # forgiveness-marking, so a human unblocking a CI-timeout-capped PR before a later tick
    # observed it still Blocked got no fresh budget. Confirms that gap is now closed.
    # shellcheck disable=SC2016
    make_stub gh 'case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }
    save_pr_invocation_counts 5 "${MAX_PR_TOTAL_INVOCATIONS}" 0
    CI_CHECK_TIMEOUT_MINUTES=60
    save_pr_head_oid 5 "abc123" "$(date +%s)"

    run block_pr_for_ci_timeout 5 "org/repo"
    [ "${status}" -eq 0 ]
    [ -f "${SESSION_BASE_DIR}/PullRequest_5.runaway-blocked" ]
}

@test "block_pr_for_ci_timeout leaves the pending-CI state alone when the label cannot be verified (#1140 review)" {
    # If escalation itself failed, the timeout clock must NOT be cleared — otherwise the next
    # tick silently re-arms a fresh full-length wait instead of re-attempting the escalation.
    # shellcheck disable=SC2016
    make_stub gh 'case "$*" in *"--json labels"*) printf "false\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }
    CI_CHECK_TIMEOUT_MINUTES=60
    save_pr_head_oid 5 "abc123" "$(date +%s)"

    run block_pr_for_ci_timeout 5 "org/repo"
    [ "${status}" -ne 0 ]
    [ -f "$(pr_head_oid_file_path 5)" ]
}

@test "pr_should_advance_unchanged parks a terminal (auto-merge enabled) PR" {
    tool_stub_answer 0 "" predicate pr-is-terminal
    run pr_should_advance_unchanged 42 '{"autoMergeRequest":{"enabledAt":"now"}}'
    [ "${status}" -ne 0 ]
}

@test "pr_should_advance_unchanged advances a PR with auto-merge enabled but a failed required check" {
    save_pr_invocation_counts 42 4 2
    run pr_should_advance_unchanged 42 '{"autoMergeRequest":{"enabledAt":"now"},"statusCheckRollup":[{"name":"ci","status":"COMPLETED","conclusion":"FAILURE","isRequired":true}]}'
    [ "${status}" -eq 0 ]
}

@test "pr_should_advance_unchanged advances a non-terminal PR within the idle budget" {
    save_pr_invocation_counts 42 4 2
    run pr_should_advance_unchanged 42 '{"autoMergeRequest":null}'
    [ "${status}" -eq 0 ]
}

@test "pr_should_advance_unchanged parks a non-terminal PR once the idle budget is exhausted" {
    save_pr_invocation_counts 42 10 "${MAX_PR_IDLE_INVOCATIONS}"
    run pr_should_advance_unchanged 42 '{"autoMergeRequest":null}'
    [ "${status}" -ne 0 ]
}

@test "pr_should_advance_unchanged advances a terminal PR within the idle budget when has_unaddressed_comment is true (#1307 review)" {
    tool_stub_answer 0 "" predicate pr-is-terminal
    run pr_should_advance_unchanged 42 '{"autoMergeRequest":{"enabledAt":"now"}}' "true"
    [ "${status}" -eq 0 ]
}

@test "pr_should_advance_unchanged still parks a terminal PR when has_unaddressed_comment is false (#1307 review)" {
    tool_stub_answer 0 "" predicate pr-is-terminal
    run pr_should_advance_unchanged 42 '{"autoMergeRequest":{"enabledAt":"now"}}' "false"
    [ "${status}" -ne 0 ]
}

@test "pr_should_advance_unchanged parks a terminal PR with has_unaddressed_comment true once the idle budget is exhausted (#1307 review)" {
    tool_stub_answer 0 "" predicate pr-is-terminal
    # The escalation-defeating regression this guards against: an unaddressed comment must not
    # exempt a PR from the idle budget forever, or the failed-check/unaddressed-review-request
    # escalation in oneshot's caller never gets a real chance to fire.
    save_pr_invocation_counts 42 10 "${MAX_PR_IDLE_INVOCATIONS}"
    run pr_should_advance_unchanged 42 '{"autoMergeRequest":{"enabledAt":"now"}}' "true"
    [ "${status}" -ne 0 ]
}

# --- issue_should_advance_unchanged / block_issue_for_idle_exhausted_no_progress (#1264) ---
# has_plan_comment is "true" throughout this block: this predates the third (never-planned) state,
# so every one of its scenarios is a plan that was posted (approved or not); the not-approved case
# is "posted but not approved," never "posted at all." The argument became mandatory, so these now
# say what they always meant explicitly.

@test "issue_should_advance_unchanged is false when the plan is not approved, regardless of idle count" {
    run issue_should_advance_unchanged 99 "false" "true"
    [ "${status}" -ne 0 ]
}

@test "issue_should_advance_unchanged is true when the plan is approved and idle count is below budget" {
    save_issue_invocation_counts 99 4 2
    run issue_should_advance_unchanged 99 "true" "true"
    [ "${status}" -eq 0 ]
}

@test "issue_should_advance_unchanged is false when the plan is approved but the idle budget is exhausted" {
    save_issue_invocation_counts 99 10 "${MAX_ISSUE_IDLE_INVOCATIONS}"
    run issue_should_advance_unchanged 99 "true" "true"
    [ "${status}" -ne 0 ]
}

@test "issue_should_advance_unchanged is true for a fresh Issue (no guard file) that is plan-approved" {
    run issue_should_advance_unchanged 99 "true" "true"
    [ "${status}" -eq 0 ]
}

@test "block_issue_for_idle_exhausted_no_progress does not post a comment when the label cannot be verified" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "false\n" ;; esac; exit 0'
    notify_discord_blocked_item() { printf 'notified %s #%s reason=%s\n' "$1" "$2" "$3" >> "${TEST_TMP}/discord_calls"; }

    run block_issue_for_idle_exhausted_no_progress 99 "org/repo"
    [ "${status}" -ne 0 ]
    run grep -q 'issue comment 99' "${call_log}"
    [ "${status}" -ne 0 ]
    grep -q 'notified Issue #99 reason=This issue.s plan is approved' "${TEST_TMP}/discord_calls"
}

@test "block_issue_for_idle_exhausted_no_progress posts the reason once the label is verified present" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { printf 'notified %s #%s reason=%s\n' "$1" "$2" "$3" >> "${TEST_TMP}/discord_calls"; }

    run block_issue_for_idle_exhausted_no_progress 99 "org/repo"
    [ "${status}" -eq 0 ]
    grep -q "issue comment 99 --repo org/repo --body This issue's plan is approved" "${call_log}"
    grep -q "notified Issue #99 reason=This issue.s plan is approved" "${TEST_TMP}/discord_calls"
}

@test "block_issue_for_idle_exhausted_no_progress marks forgiveness immediately once the label is verified present, so an unblock before any later tick still resets the budget (#1429)" {
    # shellcheck disable=SC2016
    make_stub gh 'case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }
    save_issue_invocation_counts 99 "${MAX_ISSUE_IDLE_INVOCATIONS}" "${MAX_ISSUE_IDLE_INVOCATIONS}"

    run block_issue_for_idle_exhausted_no_progress 99 "org/repo"
    [ "${status}" -eq 0 ]
    [ -f "${SESSION_BASE_DIR}/Issue_99.runaway-blocked" ]
}

@test "block_issue_for_idle_exhausted_no_progress does not mark forgiveness when the label cannot be verified (#1429)" {
    # shellcheck disable=SC2016
    make_stub gh 'case "$*" in *"--json labels"*) printf "false\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }
    save_issue_invocation_counts 99 "${MAX_ISSUE_IDLE_INVOCATIONS}" "${MAX_ISSUE_IDLE_INVOCATIONS}"

    run block_issue_for_idle_exhausted_no_progress 99 "org/repo"
    [ "${status}" -ne 0 ]
    [ ! -f "${SESSION_BASE_DIR}/Issue_99.runaway-blocked" ]
}

@test "block_issue_for_idle_exhausted_no_progress includes the last session's diagnostic in the Blocked comment when one was recorded (#1448)" {
    save_last_diagnostic "Issue" "99" "- Bash: gh issue view 99"
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }

    run block_issue_for_idle_exhausted_no_progress 99 "org/repo"
    [ "${status}" -eq 0 ]
    grep -q "Last session's diagnostic:" "${call_log}"
}

# --- issue_should_advance_unchanged / block_issue_for_idle_exhausted_no_plan (#1427) ---
# The plan-posted-not-approved case is already covered above ("... is false when the plan is not
# approved, regardless of idle count") with the same has_plan_comment="true": that test already
# exercises exactly this combination, so it is not repeated here.

@test "issue_should_advance_unchanged is true when no plan was ever posted and idle count is below budget" {
    save_issue_invocation_counts 99 4 2
    run issue_should_advance_unchanged 99 "false" "false"
    [ "${status}" -eq 0 ]
}

@test "issue_should_advance_unchanged is false when no plan was ever posted but the idle budget is exhausted" {
    save_issue_invocation_counts 99 10 "${MAX_ISSUE_IDLE_INVOCATIONS}"
    run issue_should_advance_unchanged 99 "false" "false"
    [ "${status}" -ne 0 ]
}

@test "issue_should_advance_unchanged is true for a fresh Issue (no guard file) with no plan posted" {
    run issue_should_advance_unchanged 99 "false" "false"
    [ "${status}" -eq 0 ]
}

# --- issue_blocked_without_plan_needs_replan and the blocked-replan marker (#1718) ---

_NO_PLAN_ISSUE_JSON='{"labels":[{"name":"Blocked"}],"comments":[{"body":"Which database should this use?"}]}'
_PLAN_ISSUE_JSON='{"labels":[{"name":"Blocked"}],"comments":[{"body":"## Implementation Plan\n\n1. Do it."}]}'

@test "issue_blocked_without_plan_needs_replan is true for a Planning Issue with no plan" {
    board_substatus_for_item() { printf 'Planning\n'; }
    run issue_blocked_without_plan_needs_replan 99 "${_NO_PLAN_ISSUE_JSON}"
    [ "${status}" -eq 0 ]
}

@test "issue_blocked_without_plan_needs_replan is true for a Not Started Issue with no comments" {
    board_substatus_for_item() { printf 'Not Started\n'; }
    run issue_blocked_without_plan_needs_replan 99 '{"labels":[{"name":"Blocked"}],"comments":[]}'
    [ "${status}" -eq 0 ]
}

@test "issue_blocked_without_plan_needs_replan is false when a plan is posted" {
    board_substatus_for_item() { printf 'Planning\n'; }
    run issue_blocked_without_plan_needs_replan 99 "${_PLAN_ISSUE_JSON}"
    [ "${status}" -ne 0 ]
}

@test "issue_blocked_without_plan_needs_replan is false for any other board status" {
    local board_status
    for board_status in "Approved" "Development" "Human Review" "Unknown" ""; do
        _STUB_BOARD_STATUS="${board_status}"
        board_substatus_for_item() { printf '%s\n' "${_STUB_BOARD_STATUS}"; }
        run issue_blocked_without_plan_needs_replan 99 "${_NO_PLAN_ISSUE_JSON}"
        [ "${status}" -ne 0 ]
    done
}

@test "issue_blocked_without_plan_needs_replan is false once already re-invoked in this Blocked spell" {
    board_substatus_for_item() { printf 'Planning\n'; }
    mark_issue_blocked_replan 99
    run issue_blocked_without_plan_needs_replan 99 "${_NO_PLAN_ISSUE_JSON}"
    [ "${status}" -ne 0 ]
}

@test "issue_blocked_without_plan_needs_replan is false when the runaway caps blocked the Issue" {
    board_substatus_for_item() { printf 'Planning\n'; }
    mkdir -p "${SESSION_BASE_DIR}"
    touch "$(runaway_blocked_marker_file_path "Issue" 99)"
    run issue_blocked_without_plan_needs_replan 99 "${_NO_PLAN_ISSUE_JSON}"
    [ "${status}" -ne 0 ]
}

@test "issue_blocked_without_plan_needs_replan is false when the idle or total budget is spent" {
    board_substatus_for_item() { printf 'Planning\n'; }
    save_issue_invocation_counts 99 4 "${MAX_ISSUE_IDLE_INVOCATIONS}"
    run issue_blocked_without_plan_needs_replan 99 "${_NO_PLAN_ISSUE_JSON}"
    [ "${status}" -ne 0 ]
    save_issue_invocation_counts 99 "${MAX_ISSUE_TOTAL_INVOCATIONS}" 0
    run issue_blocked_without_plan_needs_replan 99 "${_NO_PLAN_ISSUE_JSON}"
    [ "${status}" -ne 0 ]
}

@test "the blocked-replan marker is set by mark_issue_blocked_replan and removed by clear_issue_blocked_replan_marker" {
    run issue_blocked_replan_marked 99
    [ "${status}" -ne 0 ]
    mark_issue_blocked_replan 99
    issue_blocked_replan_marked 99
    run issue_blocked_replan_marked 98
    [ "${status}" -ne 0 ]
    clear_issue_blocked_replan_marker 99
    run issue_blocked_replan_marked 99
    [ "${status}" -ne 0 ]
    run clear_issue_blocked_replan_marker 99
    [ "${status}" -eq 0 ]
}

@test "block_issue_for_idle_exhausted_no_plan does not post a comment when the label cannot be verified" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "false\n" ;; esac; exit 0'
    notify_discord_blocked_item() { printf 'notified %s #%s reason=%s\n' "$1" "$2" "$3" >> "${TEST_TMP}/discord_calls"; }

    run block_issue_for_idle_exhausted_no_plan 99 "org/repo"
    [ "${status}" -ne 0 ]
    run grep -q 'issue comment 99' "${call_log}"
    [ "${status}" -ne 0 ]
    grep -q 'notified Issue #99 reason=This issue was re-invoked' "${TEST_TMP}/discord_calls"
}

@test "block_issue_for_idle_exhausted_no_plan posts the reason once the label is verified present" {
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { printf 'notified %s #%s reason=%s\n' "$1" "$2" "$3" >> "${TEST_TMP}/discord_calls"; }

    run block_issue_for_idle_exhausted_no_plan 99 "org/repo"
    [ "${status}" -eq 0 ]
    grep -q "issue comment 99 --repo org/repo --body This issue was re-invoked ${MAX_ISSUE_IDLE_INVOCATIONS} times" "${call_log}"
    grep -q "notified Issue #99 reason=This issue was re-invoked" "${TEST_TMP}/discord_calls"
}

@test "block_issue_for_idle_exhausted_no_plan marks forgiveness immediately once the label is verified present, so an unblock before any later tick still resets the budget" {
    # shellcheck disable=SC2016
    make_stub gh 'case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }
    save_issue_invocation_counts 99 "${MAX_ISSUE_IDLE_INVOCATIONS}" "${MAX_ISSUE_IDLE_INVOCATIONS}"

    run block_issue_for_idle_exhausted_no_plan 99 "org/repo"
    [ "${status}" -eq 0 ]
    [ -f "${SESSION_BASE_DIR}/Issue_99.runaway-blocked" ]
}

@test "block_issue_for_idle_exhausted_no_plan does not mark forgiveness when the label cannot be verified" {
    # shellcheck disable=SC2016
    make_stub gh 'case "$*" in *"--json labels"*) printf "false\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }
    save_issue_invocation_counts 99 "${MAX_ISSUE_IDLE_INVOCATIONS}" "${MAX_ISSUE_IDLE_INVOCATIONS}"

    run block_issue_for_idle_exhausted_no_plan 99 "org/repo"
    [ "${status}" -ne 0 ]
    [ ! -f "${SESSION_BASE_DIR}/Issue_99.runaway-blocked" ]
}

@test "block_issue_for_idle_exhausted_no_plan includes the last session's diagnostic in the Blocked comment when one was recorded (#1448)" {
    save_last_diagnostic "Issue" "99" "- Bash: gh issue view 99"
    local call_log="${TEST_TMP}/gh_calls"
    # shellcheck disable=SC2016
    make_stub gh 'printf "%s\n" "$*" >> "'"${call_log}"'"; case "$*" in *"--json labels"*) printf "true\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }

    run block_issue_for_idle_exhausted_no_plan 99 "org/repo"
    [ "${status}" -eq 0 ]
    grep -q "Last session's diagnostic:" "${call_log}"
}
