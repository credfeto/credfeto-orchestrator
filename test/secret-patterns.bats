#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped

# Covers the secret redaction expressions notify-unit-failure carries inline. It runs when the
# orchestrator itself is broken, so it cannot source anything: these tests check that every form it
# lists is redacted and that a sample exercises each expression.

bats_require_minimum_version 1.5.0

load test_helper

NOTIFY_SCRIPT="${REPO_ROOT}/notify-unit-failure"

# One sample of every form the list redacts. Each is long enough to pass every copy's
# minimum length, so a test failure means a missing form rather than a too-short sample.
SECRET_SAMPLES=(
    'ghp_ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789'
    'github_pat_ABCDEFGHIJ0123456789xyz'
    'sk-ant-ABCDEFGHIJKLMNOPQRST'
    'sk-proj-ABCDEFGHIJKLMNOPQRST'
    'xoxb-1234567890-abcdefghij'
    'https://discord.com/api/webhooks/123456/abcDEF_-x'
    'https://discordapp.com/api/webhooks/123456/abcDEF_-x'
    'AKIAIOSFODNN7EXAMPLE' # gitleaks:allow
    'Bearer abcdefghij0123456789klmn'
)

setup() {
    setup_isolated_env
    mapfile -t SECRET_REDACTION_SED_EXPRESSIONS < <(sed -n -E "s/^    -e '(.*)'( \\\\|\))$/\1/p" "${NOTIFY_SCRIPT}")
}

# Runs stdin through every expression, as notify-unit-failure's sed does
redact_secrets() {
    local -a args=()
    local expression
    for expression in "${SECRET_REDACTION_SED_EXPRESSIONS[@]}"; do
        args+=(-e "${expression}")
    done
    sed -E "${args[@]}"
}

@test "secret-patterns: notify-unit-failure carries the eight secret forms" {
    [ "${#SECRET_REDACTION_SED_EXPRESSIONS[@]}" -eq 8 ]
}

@test "secret-patterns: redact_secrets removes every sample and keeps the surrounding text" {
    local sample
    local output_text
    for sample in "${SECRET_SAMPLES[@]}"; do
        output_text=$(printf 'before %s after' "${sample}" | redact_secrets)
        if [[ "${output_text}" == *"${sample}"* ]]; then
            printf 'not redacted: %s\n' "${sample}" >&2
            return 1
        fi
        [[ "${output_text}" == "before "*"[REDACTED"*"] after" ]]
    done
}

@test "secret-patterns: a sample exercises every expression" {
    [ "${#SECRET_SAMPLES[@]}" -ge "${#SECRET_REDACTION_SED_EXPRESSIONS[@]}" ]
    local expression
    local sample
    local matched
    for expression in "${SECRET_REDACTION_SED_EXPRESSIONS[@]}"; do
        matched=false
        for sample in "${SECRET_SAMPLES[@]}"; do
            if [ "$(printf '%s' "${sample}" | sed -E -e "${expression}")" != "${sample}" ]; then
                matched=true
                break
            fi
        done
        if [ "${matched}" != true ]; then
            printf 'no sample exercises: %s\n' "${expression}" >&2
            return 1
        fi
    done
}
