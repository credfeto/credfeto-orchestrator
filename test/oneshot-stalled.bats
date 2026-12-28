#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# --- stalled-session outcome, alert, per-day record and daily digest -----------

@test "prune_session_denials_files removes files older than the retention period and keeps the rest" {
    SESSION_DENIALS_RETENTION_DAYS=30
    local dir="${ORCHESTRATOR_STATE_DIR}/org"
    mkdir -p "${dir}"
    touch "${dir}/session-denials.2026-09-04" "${dir}/session-denials.2026-09-05" "${dir}/session-denials.2026-10-04" "${dir}/last-digest-sent"

    prune_session_denials_files "org" "2026-10-05"
    [ ! -f "${dir}/session-denials.2026-09-04" ]
    [ -f "${dir}/session-denials.2026-09-05" ]
    [ -f "${dir}/session-denials.2026-10-04" ]
    [ -f "${dir}/last-digest-sent" ]
}

# The digest's first day due and each day's summary come from the tool since slice 84 of ~107 (state digest-due and
# session-denials-summary): the digest tests below run on the tool stub's stand-ins for them (test/tool_stub.bash), and
# the reads themselves are tested in C# (test/fixtures/state-*-parity.json); test/oneshot-dotnet-state.bats covers the
# wiring.
@test "send_daily_digest_if_due sends yesterday's digest once per day, not twice" {
    orchestrator_today() { printf '2026-10-05'; }
    local digest_log="${TEST_TMP}/digest.log"
    notify_discord_daily_digest() { printf '%s %s\n' "$1" "$2" >> "${digest_log}"; }
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/org"
    touch "${ORCHESTRATOR_STATE_DIR}/org/session-denials.2026-10-04"

    send_daily_digest_if_due "org"
    send_daily_digest_if_due "org"
    [ "$(wc -l < "${digest_log}")" -eq 1 ]
    grep -q '^org 2026-10-04$' "${digest_log}"
    [ "$(cat "${ORCHESTRATOR_STATE_DIR}/org/last-digest-sent")" = "2026-10-05" ]

    orchestrator_today() { printf '2026-10-06'; }
    send_daily_digest_if_due "org"
    [ "$(wc -l < "${digest_log}")" -eq 2 ]
    grep -q '^org 2026-10-05$' "${digest_log}"
}

@test "send_daily_digest_if_due does not advance the marker when the digest fails to send, and still prunes" {
    orchestrator_today() { printf '2026-10-05'; }
    notify_discord_daily_digest() { return 1; }
    SESSION_DENIALS_RETENTION_DAYS=30
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/org"
    touch "${ORCHESTRATOR_STATE_DIR}/org/session-denials.2026-10-04" "${ORCHESTRATOR_STATE_DIR}/org/session-denials.2026-01-01"

    run send_daily_digest_if_due "org"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Daily digest for org: sending the digest for 2026-10-04 failed"* ]]
    [ ! -f "${ORCHESTRATOR_STATE_DIR}/org/last-digest-sent" ]
    [ ! -f "${ORCHESTRATOR_STATE_DIR}/org/session-denials.2026-01-01" ]
    [ -f "${ORCHESTRATOR_STATE_DIR}/org/session-denials.2026-10-04" ]
}

@test "send_daily_digest_if_due catches up one digest per missed day, oldest first, after the host was down" {
    orchestrator_today() { printf '2026-10-05'; }
    local digest_log="${TEST_TMP}/digest.log"
    notify_discord_daily_digest() { printf '%s %s %s\n' "$1" "$2" "$(printf '%s' "$4" | jq -c '.sessions // null')" >> "${digest_log}"; }
    local dir="${ORCHESTRATOR_STATE_DIR}/org"
    mkdir -p "${dir}"
    printf '2026-10-02\n' > "${dir}/last-digest-sent"
    printf '2026-10-01T01:00:00+00:00\torg/a\tIssue\t1\t0\t0\t0\t-\n' > "${dir}/session-denials.2026-10-01"
    printf '2026-10-02T01:00:00+00:00\torg/a\tIssue\t2\t0\t0\t0\t-\n%s\n' "$(printf '2026-10-02T02:00:00+00:00\torg/a\tIssue\t3\t0\t0\t0\t-')" > "${dir}/session-denials.2026-10-02"

    send_daily_digest_if_due "org"
    # 10-02 against 10-01, then 10-03 (no file) against 10-02, then nothing for 10-04: neither
    # 10-04 nor 10-03 has a file.
    [ "$(cat "${digest_log}")" = "$(printf 'org 2026-10-02 1\norg 2026-10-03 2')" ]
    [ "$(cat "${dir}/last-digest-sent")" = "2026-10-05" ]
    [ ! -f "${dir}/last-digest-sent.tmp" ]
}

@test "send_daily_digest_if_due stops at a failed day during catch-up, keeps the marker there, and resumes from it" {
    orchestrator_today() { printf '2026-10-05'; }
    local digest_log="${TEST_TMP}/digest.log"
    notify_discord_daily_digest() {
        [ "$2" = "2026-10-03" ] && return 1
        printf '%s %s\n' "$1" "$2" >> "${digest_log}"
    }
    local dir="${ORCHESTRATOR_STATE_DIR}/org"
    mkdir -p "${dir}"
    printf '2026-10-02\n' > "${dir}/last-digest-sent"
    touch "${dir}/session-denials.2026-10-02" "${dir}/session-denials.2026-10-03" "${dir}/session-denials.2026-10-04"

    run send_daily_digest_if_due "org"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Daily digest for org: sending the digest for 2026-10-03 failed"* ]]
    [ "$(cat "${digest_log}")" = "org 2026-10-02" ]
    [ "$(cat "${dir}/last-digest-sent")" = "2026-10-03" ]

    notify_discord_daily_digest() { printf '%s %s\n' "$1" "$2" >> "${digest_log}"; }
    send_daily_digest_if_due "org"
    [ "$(cat "${digest_log}")" = "$(printf 'org 2026-10-02\norg 2026-10-03\norg 2026-10-04')" ]
    [ "$(cat "${dir}/last-digest-sent")" = "2026-10-05" ]
}

@test "send_daily_digest_if_due stops at a day whose day before cannot be worked out, keeps the marker there, and warns" {
    orchestrator_today() { printf '2026-10-05'; }
    local digest_log="${TEST_TMP}/digest.log"
    notify_discord_daily_digest() { printf '%s %s\n' "$1" "$2" >> "${digest_log}"; }
    date_days_before() {
        [ "$1" = "2026-10-03" ] && [ "$2" = "1" ] && return 1
        date -d "$1 -$2 day" +%Y-%m-%d
    }
    local dir="${ORCHESTRATOR_STATE_DIR}/org"
    mkdir -p "${dir}"
    printf '2026-10-02\n' > "${dir}/last-digest-sent"
    touch "${dir}/session-denials.2026-10-02" "${dir}/session-denials.2026-10-03" "${dir}/session-denials.2026-10-04"

    run send_daily_digest_if_due "org"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Daily digest for org: could not work out the day before 2026-10-03, will retry on the next tick"* ]]
    [ "$(cat "${digest_log}")" = "org 2026-10-02" ]
    [ "$(cat "${dir}/last-digest-sent")" = "2026-10-03" ]
}

@test "send_daily_digest_if_due stops at a day whose day after cannot be worked out, keeps the marker there, and warns" {
    orchestrator_today() { printf '2026-10-05'; }
    local digest_log="${TEST_TMP}/digest.log"
    notify_discord_daily_digest() { printf '%s %s\n' "$1" "$2" >> "${digest_log}"; }
    date_days_after() {
        [ "$1" = "2026-10-03" ] && return 1
        date -d "$1 +$2 day" +%Y-%m-%d
    }
    local dir="${ORCHESTRATOR_STATE_DIR}/org"
    mkdir -p "${dir}"
    printf '2026-10-02\n' > "${dir}/last-digest-sent"
    touch "${dir}/session-denials.2026-10-02" "${dir}/session-denials.2026-10-03" "${dir}/session-denials.2026-10-04"

    run send_daily_digest_if_due "org"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Daily digest for org: could not work out the day after 2026-10-03, will retry on the next tick"* ]]
    [ "$(cat "${digest_log}")" = "org 2026-10-02" ]
    [ "$(cat "${dir}/last-digest-sent")" = "2026-10-03" ]
}

@test "send_daily_digest_if_due warns when the marker cannot be written, leaves it unmoved, and stops the catch-up there until the next tick (#252)" {
    orchestrator_today() { printf '2026-10-05'; }
    local digest_log="${TEST_TMP}/digest.log"
    notify_discord_daily_digest() { printf '%s %s\n' "$1" "$2" >> "${digest_log}"; }
    local dir="${ORCHESTRATOR_STATE_DIR}/org"
    mkdir -p "${dir}"
    printf '2026-10-03\n' > "${dir}/last-digest-sent"
    touch "${dir}/session-denials.2026-10-03" "${dir}/session-denials.2026-10-04"
    # A directory in the way of the temporary file makes the marker write fail.
    mkdir "${dir}/last-digest-sent.tmp"

    run send_daily_digest_if_due "org"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Failed to write the daily digest marker ${dir}/last-digest-sent: the digest may be sent again, stopping here until the next tick"* ]]
    # Since slice 86 of ~108 no later day goes out with the marker behind it
    [ "$(cat "${digest_log}")" = "org 2026-10-03" ]
    [ "$(cat "${dir}/last-digest-sent")" = "2026-10-03" ]
}

@test "send_daily_digest_if_due catches up no further back than SESSION_DENIALS_RETENTION_DAYS" {
    orchestrator_today() { printf '2026-10-05'; }
    SESSION_DENIALS_RETENTION_DAYS=3
    local days_log="${TEST_TMP}/days.log"
    local digest_log="${TEST_TMP}/digest.log"
    send_daily_digest_for_day() { printf '%s\n' "$3" >> "${days_log}"; }
    notify_discord_daily_digest() { printf '%s %s\n' "$1" "$2" >> "${digest_log}"; }
    local dir="${ORCHESTRATOR_STATE_DIR}/org"
    mkdir -p "${dir}"
    printf '2026-08-01\n' > "${dir}/last-digest-sent"

    run send_daily_digest_if_due "org"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"catching up from 2026-10-02 only"* ]]
    [ "$(cat "${days_log}")" = "$(printf '2026-10-02\n2026-10-03\n2026-10-04')" ]
}

@test "send_daily_digest_if_due with no marker sends only yesterday's digest, not older days" {
    orchestrator_today() { printf '2026-10-05'; }
    local digest_log="${TEST_TMP}/digest.log"
    notify_discord_daily_digest() { printf '%s %s\n' "$1" "$2" >> "${digest_log}"; }
    local dir="${ORCHESTRATOR_STATE_DIR}/org"
    mkdir -p "${dir}"
    touch "${dir}/session-denials.2026-10-01" "${dir}/session-denials.2026-10-02" "${dir}/session-denials.2026-10-04"

    send_daily_digest_if_due "org"
    [ "$(cat "${digest_log}")" = "org 2026-10-04" ]
    [ "$(cat "${dir}/last-digest-sent")" = "2026-10-05" ]
}

@test "send_daily_digest_if_due sends nothing when neither yesterday nor the day before has a record, but still advances the marker" {
    orchestrator_today() { printf '2026-10-05'; }
    local digest_log="${TEST_TMP}/digest.log"
    notify_discord_daily_digest() { printf '%s %s\n' "$1" "$2" >> "${digest_log}"; }
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/org"
    touch "${ORCHESTRATOR_STATE_DIR}/org/session-denials.2026-10-01"

    send_daily_digest_if_due "org"
    [ ! -f "${digest_log}" ]
    [ "$(cat "${ORCHESTRATOR_STATE_DIR}/org/last-digest-sent")" = "2026-10-05" ]
}

@test "send_daily_digest_if_due skips the digest while another run holds the owner's digest lock" {
    orchestrator_today() { printf '2026-10-05'; }
    local digest_log="${TEST_TMP}/digest.log"
    notify_discord_daily_digest() { printf '%s %s\n' "$1" "$2" >> "${digest_log}"; }
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/org"
    touch "${ORCHESTRATOR_STATE_DIR}/org/session-denials.2026-10-04"
    # A second open of the lock file is a separate open file description, so this flock
    # conflicts with the function's own even within one process.
    exec 8>"${ORCHESTRATOR_STATE_DIR}/org/.digest.lock"
    flock --exclusive 8

    send_daily_digest_if_due "org"
    [ ! -f "${digest_log}" ]
    [ ! -f "${ORCHESTRATOR_STATE_DIR}/org/last-digest-sent" ]

    exec 8>&-
    send_daily_digest_if_due "org"
    [ "$(cat "${digest_log}")" = "org 2026-10-04" ]
}

@test "send_daily_digest_if_due re-reads the marker once it holds the lock, so a digest just sent by another run is not sent again" {
    orchestrator_today() { printf '2026-10-05'; }
    local digest_log="${TEST_TMP}/digest.log"
    notify_discord_daily_digest() { printf '%s %s\n' "$1" "$2" >> "${digest_log}"; }
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/org"
    touch "${ORCHESTRATOR_STATE_DIR}/org/session-denials.2026-10-04"
    # Stands in for a run that sent today's digest while this one waited for the lock.
    flock() { printf '2026-10-05\n' > "${ORCHESTRATOR_STATE_DIR}/org/last-digest-sent"; return 0; }

    send_daily_digest_if_due "org"
    [ ! -f "${digest_log}" ]
}

@test "send_daily_digest_if_due warns with the owner and the failing step instead of failing silently" {
    orchestrator_today() { return 1; }

    run send_daily_digest_if_due "org"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Daily digest for org: could not work out today's date"* ]]
}

# Replaces curl with a stub that writes the JSON body it was given with -d to the named file.
stub_curl_capturing_payload() {
    local payload_file="$1"
    cat > "${STUB_BIN}/curl" << STUBEOF
#!/usr/bin/env bash
while [ "\$#" -gt 0 ]; do
    if [ "\$1" = "-d" ]; then printf '%s' "\$2" > '${payload_file}'; fi
    shift
done
STUBEOF
    chmod +x "${STUB_BIN}/curl"
    hash -r
}

# The digest's text is the tool's (test/fixtures/discord-stalled-digest-parity.json); bash hands it the owner, the day
# and each day's summary, which these check through the stub's stand-in payload.
@test "send_daily_digest_if_due hands the tool null for the day before when that file is missing" {
    orchestrator_today() { printf '2026-10-05'; }
    DISCORD_WEBHOOK_URL="https://discord.example.com/hook"
    local payload_file="${TEST_TMP}/payload.json"
    stub_curl_capturing_payload "${payload_file}"
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/org"
    printf '2026-10-04T01:00:00+00:00\torg/a\tPullRequest\t1\t3\t1\t0\tgit\n' > "${ORCHESTRATOR_STATE_DIR}/org/session-denials.2026-10-04"

    send_daily_digest_if_due "org"
    [ "$(jq -r .stub "${payload_file}")" = "discord payload daily-digest" ]
    [ "$(jq -r '.owner + " " + .day' "${payload_file}")" = "org 2026-10-04" ]
    [ "$(jq -r .summary "${payload_file}")" = '{"sessions":1,"denials":3,"stalled":1,"quits":0,"repos":[{"repo":"org/a","sessions":1,"denials":3,"stalled":1}],"top_commands":[{"name":"git","count":1}]}' ]
    [ "$(jq -r .previous "${payload_file}")" = null ]
}

@test "send_daily_digest_if_due hands the tool the day before's summary" {
    orchestrator_today() { printf '2026-10-05'; }
    DISCORD_WEBHOOK_URL="https://discord.example.com/hook"
    local payload_file="${TEST_TMP}/payload.json"
    stub_curl_capturing_payload "${payload_file}"
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/org"
    printf '2026-10-04T01:00:00+00:00\torg/a\tPullRequest\t1\t3\t1\t0\tgit\n' > "${ORCHESTRATOR_STATE_DIR}/org/session-denials.2026-10-04"
    printf '2026-10-03T01:00:00+00:00\torg/a\tPullRequest\t1\t1\t1\t0\tgit\n' > "${ORCHESTRATOR_STATE_DIR}/org/session-denials.2026-10-03"

    send_daily_digest_if_due "org"
    [ "$(jq -r .summary "${payload_file}")" = '{"sessions":1,"denials":3,"stalled":1,"quits":0,"repos":[{"repo":"org/a","sessions":1,"denials":3,"stalled":1}],"top_commands":[{"name":"git","count":1}]}' ]
    [ "$(jq -r .previous "${payload_file}")" = '{"sessions":1,"denials":1,"stalled":1,"quits":0,"repos":[{"repo":"org/a","sessions":1,"denials":1,"stalled":1}],"top_commands":[{"name":"git","count":1}]}' ]
}

@test "send_daily_digest_if_due counts every session of the day in the summary it hands the tool" {
    orchestrator_today() { printf '2026-10-05'; }
    DISCORD_WEBHOOK_URL="https://discord.example.com/hook"
    local payload_file="${TEST_TMP}/payload.json"
    stub_curl_capturing_payload "${payload_file}"
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/org"
    printf '2026-10-04T01:00:00+00:00\torg/a\tPullRequest\t1\t3\t1\t0\tgit\n2026-10-04T02:00:00+00:00\torg/a\tIssue\t2\t0\t0\t0\t-\n' > "${ORCHESTRATOR_STATE_DIR}/org/session-denials.2026-10-04"
    printf '2026-10-03T01:00:00+00:00\torg/a\tPullRequest\t1\t1\t1\t0\tgit\n' > "${ORCHESTRATOR_STATE_DIR}/org/session-denials.2026-10-03"

    send_daily_digest_if_due "org"
    [ "$(jq -r .summary "${payload_file}")" = '{"sessions":2,"denials":3,"stalled":1,"quits":0,"repos":[{"repo":"org/a","sessions":2,"denials":3,"stalled":1}],"top_commands":[{"name":"git","count":1}]}' ]
}

@test "send_daily_digest_if_due prunes old per-day files on rollover" {
    orchestrator_today() { printf '2026-10-05'; }
    notify_discord_daily_digest() { return 0; }
    SESSION_DENIALS_RETENTION_DAYS=30
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/org"
    touch "${ORCHESTRATOR_STATE_DIR}/org/session-denials.2026-01-01"

    send_daily_digest_if_due "org"
    [ ! -f "${ORCHESTRATOR_STATE_DIR}/org/session-denials.2026-01-01" ]
}

@test "notify_discord_daily_digest is silent and succeeds when no webhook is configured" {
    DISCORD_WEBHOOK_URL=""
    DISCORD_WEBHOOK_URL_PERMISSIONS=""
    local args_log="${TEST_TMP}/curl_args"
    make_stub curl "printf '%s\n' \"\$@\" >> '${args_log}'"

    run notify_discord_daily_digest "org" "2026-10-04" "null" "null"
    [ "${status}" -eq 0 ]
    [ ! -f "${args_log}" ]
}

@test "notify_discord_daily_digest posts to DISCORD_WEBHOOK_URL_PERMISSIONS when set" {
    DISCORD_WEBHOOK_URL="https://discord.example.com/general"
    DISCORD_WEBHOOK_URL_PERMISSIONS="https://discord.example.com/permissions"
    local args_log="${TEST_TMP}/curl_args"
    make_stub curl "printf '%s\n' \"\$@\" >> '${args_log}'"

    run notify_discord_daily_digest "org" "2026-10-04" "null" "null"
    [ "${status}" -eq 0 ]
    grep -q "https://discord.example.com/permissions" "${args_log}"
    [ "$(grep -c "https://discord.example.com/general" "${args_log}")" -eq 0 ]
}

@test "notify_discord_daily_digest returns 1 when the post fails" {
    DISCORD_WEBHOOK_URL="https://discord.example.com/hook"
    make_stub curl 'exit 22'

    run notify_discord_daily_digest "org" "2026-10-04" "null" "null"
    [ "${status}" -eq 1 ]
}

@test "run_daily_digest_rollover with no owner covers every owner that has recorded a session" {
    local digest_log="${TEST_TMP}/digest.log"
    send_daily_digest_if_due() { printf '%s\n' "$1" >> "${digest_log}"; }
    mkdir -p "${ORCHESTRATOR_STATE_DIR}/org-a" "${ORCHESTRATOR_STATE_DIR}/org-b" "${ORCHESTRATOR_STATE_DIR}/locks"
    touch "${ORCHESTRATOR_STATE_DIR}/org-a/session-denials.2026-10-04"

    run_daily_digest_rollover ""
    [ "$(cat "${digest_log}")" = "org-a" ]

    run_daily_digest_rollover "org-b"
    [ "$(sed -n 2p "${digest_log}")" = "org-b" ]
}

@test "notify_discord_session_stalled is silent when no webhook is configured" {
    DISCORD_WEBHOOK_URL=""
    DISCORD_WEBHOOK_URL_PERMISSIONS=""
    set_repo_context "org/repo"
    local args_log="${TEST_TMP}/curl_args"
    make_stub curl "printf '%s\n' \"\$@\" >> '${args_log}'"

    run notify_discord_session_stalled "Issue" "42" "1" "git" "Bash is now denied"
    [ "${status}" -eq 0 ]
    [ ! -f "${args_log}" ]
}

# The masking and the 240-character cut are the tool's (test/fixtures/discord-stalled-digest-parity.json); bash hands it
# the repository, the item, its link, the count, the command names and the final message with every
# lib/secret-patterns form redacted, which these check through the stub's stand-in payload.
@test "notify_discord_session_stalled hands the tool the repo, item, link, count, command names and the whole final message" {
    DISCORD_WEBHOOK_URL="https://discord.example.com/hook"
    DISCORD_WEBHOOK_URL_PERMISSIONS="https://discord.example.com/permissions"
    set_repo_context "org/repo"
    local args_log="${TEST_TMP}/curl_args"
    make_stub curl "printf '%s\n' \"\$@\" >> '${args_log}'"
    local final_message
    final_message="$(printf 'word %.0s' $(seq 1 48))TAILMARKER"

    run notify_discord_session_stalled "PullRequest" "7" "3" "gh,git" "${final_message}"
    [ "${status}" -eq 0 ]
    grep -q "https://discord.example.com/permissions" "${args_log}"
    [ "$(tool_stub_calls)" = "discord payload session-stalled --repository org/repo --item PullRequest #7 --url https://github.com/org/repo/pull/7 --count 3 --commands gh,git --message ${final_message}" ]
}

@test "notify_discord_session_stalled redacts every secret form in the final message before handing it to the tool" {
    DISCORD_WEBHOOK_URL="https://discord.example.com/hook"
    set_repo_context "org/repo"
    local payload_file="${TEST_TMP}/payload.json"
    stub_curl_capturing_payload "${payload_file}"
    local final_message="Bash is now denied. Token ghp_AbC123secretXYZ, github_pat_11ABCDEF_secret, sha 0123456789abcdef0123456789abcdef01234567 and key QUJDREVGR0hJSktMTU5PUFFSU1RVVldYWVphYmNkZWZnaGlqa2xtbm9w; file /home/someone/private-repo/notes.txt and https://example.com/private/path."

    run notify_discord_session_stalled "Issue" "42" "1" "git" "${final_message}"
    [ "${status}" -eq 0 ]
    [ "$(jq -r .message "${payload_file}")" = "${final_message/ghp_AbC123secretXYZ/[REDACTED]}" ]
}

# Each lib/secret-patterns form must be named by its own marker rather than collapsed into a
# generic "[path]" or "[token]", and the words either side of it must survive.
assert_session_stalled_form_redacted() {
    local secret="$1"
    local marker="$2"
    DISCORD_WEBHOOK_URL="https://discord.example.com/hook"
    set_repo_context "org/repo"
    local payload_file="${TEST_TMP}/payload.json"
    stub_curl_capturing_payload "${payload_file}"

    run notify_discord_session_stalled "Issue" "42" "1" "git" "before ${secret} after"
    [ "${status}" -eq 0 ]
    [ "$(jq -r .message "${payload_file}")" = "before ${marker} after" ]
}

@test "notify_discord_session_stalled names a discord.com webhook in the final message" {
    assert_session_stalled_form_redacted 'https://discord.com/api/webhooks/123456/abcDEF_-x' '[REDACTED-DISCORD-WEBHOOK]'
}

@test "notify_discord_session_stalled names a discordapp.com webhook in the final message" {
    assert_session_stalled_form_redacted 'https://discordapp.com/api/webhooks/123456/abcDEF_-x' '[REDACTED-DISCORD-WEBHOOK]'
}

@test "notify_discord_session_stalled names an OpenAI project key in the final message" {
    assert_session_stalled_form_redacted 'sk-proj-ABCDEFGHIJKLMNOPQRST' '[REDACTED-OPENAI-KEY]'
}

@test "notify_discord_session_stalled names a Bearer token in the final message" {
    assert_session_stalled_form_redacted 'Bearer abcdefghij0123456789klmn' 'Bearer [REDACTED]'
}

@test "notify_discord_session_stalled names an AWS access key ID in the final message" {
    assert_session_stalled_form_redacted 'AKIAIOSFODNN7EXAMPLE' '[REDACTED-AWS-KEY-ID]' # gitleaks:allow
}

@test "notify_discord_session_stalled names a GitHub token in the final message" {
    assert_session_stalled_form_redacted 'ghp_ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789' '[REDACTED-GH-TOKEN]'
}

@test "notify_discord_session_stalled deduplicates per item, apart from the per-repo permission-denials alert" {
    DISCORD_WEBHOOK_URL="https://discord.example.com/hook"
    set_repo_context "org/repo"
    local args_log="${TEST_TMP}/curl_args"
    make_stub curl "printf 'post\n' >> '${args_log}'"

    notify_discord_permission_denials "PullRequest" "7" "- Bash: git status" "1"
    notify_discord_session_stalled "PullRequest" "7" "1" "git" "stopped"
    notify_discord_session_stalled "PullRequest" "7" "1" "git" "stopped"
    notify_discord_session_stalled "PullRequest" "8" "1" "git" "stopped"
    [ "$(grep -c post "${args_log}")" -eq 3 ]
}
