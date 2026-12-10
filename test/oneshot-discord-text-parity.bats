#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them

# Golden parity cases for the lib/discord text functions in the .NET rewrite (#252): record_item_status,
# serialize_item_status_log, _build_no_work_item_breakdown, truncate_for_display, discord_text_slice and
# discord_item_field. test/fixtures/discord-text-parity.json
# holds, for each case, the function, its arguments (printf %b text: only \\, \n, \r, \t and \xHH escapes, so an
# argument can hold bytes that are not UTF-8), REPO_FULL when the case sets it (unset otherwise), the locale when the
# case needs one (C, where bash counts bytes; otherwise it runs in C.UTF-8, and in en_GB.UTF-8 where the host has it),
# whether the tool answers, refuses or is not asked, and what the function printed (stdout, exact text) and returned
# (status) in bash with its jq program, recorded before slice 68 of ~70 deleted that program.
# Credfeto.Orchestrator.Discord.Tests (src/) runs the tool on the same cases, given what lib/discord hands it, and
# checks it against the same file. A case the tool refuses now makes the function fail with the tool's status and
# print nothing. lib/discord has no jq path any more, so this file runs the cases through the shell functions only
# with a real tool, given as ORCHESTRATOR_PARITY_CMD; CI has none and skips them.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

DISCORD_TEXT_FIXTURE="${BATS_TEST_DIRNAME}/fixtures/discord-text-parity.json"

# Prints one line per case: its name, function, tool, status, locale, whether REPO_FULL is set and its value, then its
# arguments, each field ended by \x1f (so an empty last argument survives read), as printf %b text
_discord_text_parity_cases() {
    jq -r '.cases[] | [.name, .function, .tool, (.status // -1 | tostring), (.locale // ""),
        (if has("repo_full") then "set" else "unset" end), (.repo_full // "")] + .args | map(. + "\u001f") | add' \
        "${DISCORD_TEXT_FIXTURE}"
}

# Runs function $3 in locale $1 with REPO_FULL set to the printf %b text $2 ("" leaves it unset, a leading "=" sets
# it to what follows) and the printf %b arguments that follow decoded. Prints what it printed, then a dot and its
# status; its stderr goes to DISCORD_TEXT_PARITY_STDERR.
_discord_text_parity_call() {
    local locale="$1" repo_full="$2" function="$3" arg decoded args=()
    shift 3
    for arg in "$@"; do
        printf -v decoded '%b' "${arg}"
        args+=("${decoded}")
    done
    # An assignment, not an environment prefix, so bash itself switches locale for ${#var}
    LC_ALL="${locale}"
    unset REPO_FULL
    if [ -n "${repo_full}" ]; then
        printf -v REPO_FULL '%b' "${repo_full#=}"
    fi
    "${function}" "${args[@]}" 2> "${DISCORD_TEXT_PARITY_STDERR}"
    printf '.%s' "$?"
}

# The locales a case runs in: its own when it names one, else C.UTF-8, and en_GB.UTF-8 as well where the host has it
_discord_text_parity_locales() {
    if [ -n "$1" ]; then
        printf '%s\n' "$1"
        return 0
    fi
    printf 'C.UTF-8\n'
    if locale -a 2> /dev/null | grep -qix 'en_GB.utf-\?8'; then
        printf 'en_GB.UTF-8\n'
    fi
}

# Runs every case in each of its locales through ORCHESTRATOR_CMD and prints one line for each that differs from the
# fixture: an "answers" or "not-called" case must print and return what it records, with nothing on stderr, and a
# "refuses" case must fail with the tool's status 3, printing nothing, with the function's warning that the tool failed.
_check_discord_text_parity_cases() {
    local root="$1" index=0 failures=0 fields name function tool status locale repo_full result expected=()
    mapfile -d '' -t expected < <(jq -j '.cases[] | .stdout + "\u0000"' "${DISCORD_TEXT_FIXTURE}")
    [ "${#expected[@]}" -gt 0 ] || return 1
    while IFS=$'\x1f' read -r -a fields; do
        name=${fields[0]}
        function=${fields[1]}
        tool=${fields[2]}
        status=${fields[3]}
        repo_full=""
        [ "${fields[5]}" = unset ] || repo_full="=${fields[6]}"
        DISCORD_TEXT_PARITY_STDERR="${root}/stderr-${index}"
        while IFS= read -r locale; do
            result=$(_discord_text_parity_call "${locale}" "${repo_full}" "${function}" "${fields[@]:7}")
            if [ "${tool}" = refuses ]; then
                if [ -n "${result%.*}" ] || [ "${result##*.}" != 3 ] \
                    || ! grep -q "discord [a-z-]* failed (exit 3)" "${DISCORD_TEXT_PARITY_STDERR}"; then
                    printf 'case %d (%s, %s): printed [%s] status %s, stderr [%s]; expected the tool to refuse it\n' \
                        "${index}" "${name}" "${locale}" "${result%.*}" "${result##*.}" \
                        "$(cat "${DISCORD_TEXT_PARITY_STDERR}")"
                    failures=$((failures + 1))
                fi
            elif [ "${result%.*}" != "${expected[index]}" ] || [ "${result##*.}" != "${status}" ] \
                || [ -s "${DISCORD_TEXT_PARITY_STDERR}" ]; then
                printf 'case %d (%s, %s): printed [%s] status %s, stderr [%s], expected [%s] status %s\n' "${index}" \
                    "${name}" "${locale}" "${result%.*}" "${result##*.}" "$(cat "${DISCORD_TEXT_PARITY_STDERR}")" \
                    "${expected[index]}" "${status}"
                failures=$((failures + 1))
            fi
        done < <(_discord_text_parity_locales "${fields[4]}")
        index=$((index + 1))
    done < <(_discord_text_parity_cases)
    [ "${index}" -eq "${#expected[@]}" ] || return 1
    [ "${failures}" -eq 0 ]
}

# The cases through the freshly built tool, given as ORCHESTRATOR_PARITY_CMD (for example a wrapper running the Release build of src/Credfeto.Orchestrator.Cmd).
# Skipped when it is not set, as in CI, which has no tool on PATH.
@test "every discord text parity case prints and returns what the fixture records through ORCHESTRATOR_CMD (#252)" {
    [ -n "${ORCHESTRATOR_PARITY_CMD:-}" ] || skip "ORCHESTRATOR_PARITY_CMD is not set"
    ORCHESTRATOR_CMD="${ORCHESTRATOR_PARITY_CMD}"
    run _check_discord_text_parity_cases "${BATS_TEST_TMPDIR}"
    printf '%s\n' "${output}"
    [ "${status}" -eq 0 ]
}

@test "the discord text parity fixture covers each text function, answered, with recorded results (#252)" {
    local function
    for function in record_item_status serialize_item_status_log _build_no_work_item_breakdown truncate_for_display \
        discord_text_slice discord_item_field; do
        [ "$(jq --arg f "${function}" '[.cases[] | select(.function == $f and .tool == "answers")] | length' "${DISCORD_TEXT_FIXTURE}")" -gt 0 ]
    done
    [ "$(jq '[.cases[] | select(.stdout == null or .status == null)] | length' "${DISCORD_TEXT_FIXTURE}")" -eq 0 ]
    [ "$(jq '[.cases[] | select(.tool == "answers" and .status != 0)] | length' "${DISCORD_TEXT_FIXTURE}")" -eq 0 ]
    [ "$(jq '[.cases[] | select(.tool == "not-called" and (.function != "serialize_item_status_log" or (.args | length) != 0))] | length' \
        "${DISCORD_TEXT_FIXTURE}")" -eq 0 ]
}
