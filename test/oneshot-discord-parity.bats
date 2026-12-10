#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them

# Golden parity cases for the lib/discord webhook payload builders in the .NET rewrite (#252).
# test/fixtures/discord-parity.json and test/fixtures/discord-stalled-digest-parity.json (the session-stalled masking
# and daily digest cases, kept apart for the commit hook's file size cap) each hold, under "functions", each
# build_discord_*_payload function they cover with the payload kind and the tool options its arguments become, in
# argument order ("json" names the options whose value is JSON), and under "cases" the function, its arguments
# (printf %b text: only \\, \n, \r, \t and \xHH escapes, so an argument can hold bytes that are not UTF-8), whether the
# tool answers or refuses it, and what the function printed (stdout, exact text, trailing newline included) and
# returned (status) in bash with its jq program, recorded before slice 68 of ~70 deleted that program.
# Credfeto.Orchestrator.Discord.Tests (src/) builds the same payloads with the tool and checks them against the same
# file. A case marked "refuses" is one the tool must refuse, so the builder fails and nothing is sent (its recorded
# stdout is what jq printed). lib/discord has no jq path any more, so this file runs the cases through the shell
# functions only with a real tool, given as ORCHESTRATOR_PARITY_CMD (for example a wrapper running the Release build
# of src/Credfeto.Orchestrator.Cmd), in C.UTF-8 and in en_GB.UTF-8 where the host has it; CI has none and skips them.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

DISCORD_FIXTURES=(
    "${BATS_TEST_DIRNAME}/fixtures/discord-parity.json"
    "${BATS_TEST_DIRNAME}/fixtures/discord-stalled-digest-parity.json"
)

# Prints one line per case of fixture $1: its name, function, tool and status, then its arguments, each field ended
# by \x1f (so an empty last argument survives read), as printf %b text
_discord_parity_cases() {
    jq -r '.cases[] | [.name, .function, .tool, (.status // -1 | tostring)] + .args | map(. + "\u001f") | add' "$1"
}

# Runs function $1 with the printf %b arguments that follow decoded. Prints what it printed, then a dot and its
# status; its stderr goes to DISCORD_PARITY_STDERR.
_discord_parity_call() {
    local function="$1" arg decoded args=()
    shift
    for arg in "$@"; do
        printf -v decoded '%b' "${arg}"
        args+=("${decoded}")
    done
    "${function}" "${args[@]}" 2> "${DISCORD_PARITY_STDERR}"
    printf '.%s' "$?"
}

# Runs every case of fixture $2 through ORCHESTRATOR_CMD for the locale the caller set in LC_ALL, and prints one line
# for each that differs from the fixture: an "answers" case must print and return what it records, with nothing on
# stderr, and a "refuses" case must fail, printing nothing, with the builder's warning that the tool refused it.
_check_discord_parity_cases() {
    local root="$1" fixture="$2" index=0 failures=0 fields name function tool status result expected=()
    mapfile -d '' -t expected < <(jq -j '.cases[] | .stdout + "\u0000"' "${fixture}")
    [ "${#expected[@]}" -gt 0 ] || return 1
    while IFS=$'\x1f' read -r -a fields; do
        name=${fields[0]}
        function=${fields[1]}
        tool=${fields[2]}
        status=${fields[3]}
        DISCORD_PARITY_STDERR="${root}/stderr-${index}"
        result=$(_discord_parity_call "${function}" "${fields[@]:4}")
        if [ "${tool}" = refuses ]; then
            if [ -n "${result%.*}" ] || [ "${result##*.}" = 0 ] \
                || ! grep -q "discord payload [a-z-]* failed (exit 3)" "${DISCORD_PARITY_STDERR}"; then
                printf 'case %d (%s): printed [%s] status %s, stderr [%s]; expected the tool to refuse it\n' "${index}" \
                    "${name}" "${result%.*}" "${result##*.}" "$(cat "${DISCORD_PARITY_STDERR}")"
                failures=$((failures + 1))
            fi
        elif [ "${result%.*}" != "${expected[index]}" ] || [ "${result##*.}" != "${status}" ] \
            || [ -s "${DISCORD_PARITY_STDERR}" ]; then
            printf 'case %d (%s): printed [%s] status %s, stderr [%s], expected [%s] status %s\n' "${index}" "${name}" \
                "${result%.*}" "${result##*.}" "$(cat "${DISCORD_PARITY_STDERR}")" "${expected[index]}" "${status}"
            failures=$((failures + 1))
        fi
        index=$((index + 1))
    done < <(_discord_parity_cases "${fixture}")
    [ "${index}" -eq "${#expected[@]}" ] || return 1
    [ "${failures}" -eq 0 ]
}

# The locales the cases run in: C.UTF-8, and en_GB.UTF-8 as well where the host has it
_discord_parity_locales() {
    printf 'C.UTF-8\n'
    if locale -a 2> /dev/null | grep -qix 'en_GB.utf-\?8'; then
        printf 'en_GB.UTF-8\n'
    fi
}

# Runs every case of every fixture in every locale through ORCHESTRATOR_CMD
_check_every_discord_parity_case() {
    local fixture locale
    for fixture in "${DISCORD_FIXTURES[@]}"; do
        while IFS= read -r locale; do
            LC_ALL="${locale}" run _check_discord_parity_cases "${BATS_TEST_TMPDIR}" "${fixture}"
            if [ "${status}" -ne 0 ]; then
                printf '%s, %s: %s\n' "${fixture##*/}" "${locale}" "${output}"
            fi
            [ "${status}" -eq 0 ]
        done < <(_discord_parity_locales)
    done
}

# The cases through the freshly built tool, given as ORCHESTRATOR_PARITY_CMD (for example a wrapper running the Release
# build of src/Credfeto.Orchestrator.Cmd). Skipped when it is not set, as in CI, which has no tool on PATH.
@test "every discord parity case prints and returns what the fixture records through ORCHESTRATOR_CMD (#252)" {
    [ -n "${ORCHESTRATOR_PARITY_CMD:-}" ] || skip "ORCHESTRATOR_PARITY_CMD is not set"
    ORCHESTRATOR_CMD="${ORCHESTRATOR_PARITY_CMD}"
    _check_every_discord_parity_case
}

@test "the discord parity fixtures cover every lib/discord payload builder once, each answered (#252)" {
    local fixture function builders
    builders=$(grep -o '^build_discord_[a-z_]*_payload()' "${REPO_ROOT}/lib/discord" | tr -d '()' | sort)
    [ -n "${builders}" ]
    [ "$(jq -r '.functions | keys[]' "${DISCORD_FIXTURES[@]}" | sort)" = "${builders}" ]
    for fixture in "${DISCORD_FIXTURES[@]}"; do
        for function in $(jq -r '.functions | keys[]' "${fixture}"); do
            [ "$(jq --arg f "${function}" '[.cases[] | select(.function == $f and .tool == "answers")] | length' "${fixture}")" -gt 0 ]
        done
        [ "$(jq '[.cases[] | select(.stdout == null or .status == null)] | length' "${fixture}")" -eq 0 ]
        [ "$(jq '[.cases[] | select((.args | length) != ($fixture[0].functions[.function].options | length))] | length' \
            --slurpfile fixture "${fixture}" "${fixture}")" -eq 0 ]
    done
}
