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
# A pre-flight failure record "<image> <head> <failures>" for item <type> <id>, as the tool writes it (state
# record-preflight-failure, tested in C#)
_write_preflight_record() {
    mkdir -p "${SESSION_BASE_DIR}"
    printf '%s %s %s\n' "$3" "$4" "$5" > "$(preflight_failure_file_path "$1" "$2")"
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
    _write_preflight_record Issue 10 img1 head1 2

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
    _write_preflight_record Issue 10 img1 head1 1

    run preflight_failure_still_applies Issue 10 head1
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [ -f "$(preflight_failure_file_path Issue 10)" ]
}

@test "preflight_failure_still_applies retries the item once the agent image changes (#1914)" {
    pull_agent_image_once() { return 0; }
    current_agent_image_sha() { printf 'img1'; }
    _write_preflight_record Issue 10 img1 head1 1
    current_agent_image_sha() { printf 'img2'; }

    run preflight_failure_still_applies Issue 10 head1
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"agent image is now img2 (pre-flight failed on img1)"* ]]
    [ ! -f "$(preflight_failure_file_path Issue 10)" ]
}

@test "preflight_failure_still_applies retries the item once its branch head changes (#1914)" {
    pull_agent_image_once() { return 0; }
    current_agent_image_sha() { printf 'img1'; }
    _write_preflight_record PullRequest 5 img1 head1 1

    run preflight_failure_still_applies PullRequest 5 head2
    [ "${status}" -eq 1 ]
    [[ "${output}" == *"checkout head is now head2 (pre-flight failed on head1)"* ]]
    [ ! -f "$(preflight_failure_file_path PullRequest 5)" ]
}

@test "preflight_failure_still_applies retries the item when the image SHA cannot be read (#1914)" {
    pull_agent_image_once() { return 0; }
    current_agent_image_sha() { printf 'img1'; }
    _write_preflight_record Issue 10 img1 head1 1
    current_agent_image_sha() { return 1; }

    run preflight_failure_still_applies Issue 10 head1
    [ "${status}" -eq 1 ]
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
    # API error) - the 2>/dev/null || true swallows that failure, so the function must still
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
    write_invocation_counts PullRequest 5 "${MAX_PR_TOTAL_INVOCATIONS}" 0

    run apply_blocked_label_with_reason "PullRequest" 5 "org/repo" "any reason"
    [ "${status}" -eq 0 ]
    [ -f "${SESSION_BASE_DIR}/PullRequest_5.runaway-blocked" ]
}

@test "apply_blocked_label_with_reason does not mark forgiveness when the label cannot be verified (#1429 review)" {
    # shellcheck disable=SC2016
    make_stub gh 'case "$*" in *"--json labels"*) printf "false\n" ;; esac; exit 0'
    notify_discord_blocked_item() { :; }
    write_invocation_counts PullRequest 5 "${MAX_PR_TOTAL_INVOCATIONS}" 0

    run apply_blocked_label_with_reason "PullRequest" 5 "org/repo" "any reason"
    [ "${status}" -ne 0 ]
    [ ! -f "${SESSION_BASE_DIR}/PullRequest_5.runaway-blocked" ]
}
