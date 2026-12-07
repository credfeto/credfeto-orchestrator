#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# Golden parity cases for the self-install's reads of the NuGet feed's responses in the .NET rewrite (#252, main-loop
# slice 25). The feed requests stay in the shell; with ORCHESTRATOR_DOTNET_DISCOVERY on, the installed tool reads the
# responses in place of the shell's jq filters (discovery feed-response-field, through _self_install_feed_read in
# lib/self-install): _self_install_newest_version's newest version of the channel in the version index
# (newest-prerelease-version, newest-stable-version) and _self_install_published_sha512's catalog entry URL in the
# registration leaf (catalog-entry-url) and SHA-512 package hash in the catalog entry (package-sha512).
# test/fixtures/feed-responses-parity.json holds, for each case, the response and what the shell's jq filter prints for
# it with -r and its exit status. A case marked "refuses" is one the tool must refuse (exit 3), so the shell runs its
# jq filter; every other case the tool must answer with exactly the golden. This file checks the goldens against jq and
# the shell side against the fixture, with the switch off, with a tool that refuses everything and with one that answers
# each case with its golden; Credfeto.Orchestrator.Commands.Tests (src/) asks the tool the same cases.
#
# Regenerate the goldens after a change to the cases (the fixture's cases are kept, only output and status are
# recorded again): FEED_RESPONSES_PARITY_REGENERATE=<out> bats -f regenerate test/oneshot-feed-responses-parity.bats

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

FEED_RESPONSES_FIXTURE="${BATS_TEST_DIRNAME}/fixtures/feed-responses-parity.json"
FEED_RESPONSES_ID="credfeto.orchestrator.cmd.linux-x64"

# The jq filter each field replaces, as lib/self-install runs it
declare -gA _FR_FILTERS=(
    ["newest-prerelease-version"]='
        [.versions[]? | strings | ascii_downcase | select(test($pattern))]
        | if length == 0 then empty
          else max_by(sub("-main$"; "") | split(".") | map(tonumber))
          end'
    ["newest-stable-version"]='
        [.versions[]? | strings | ascii_downcase | select(test($pattern))]
        | if length == 0 then empty
          else max_by(sub("-main$"; "") | split(".") | map(tonumber))
          end'
    ["catalog-entry-url"]='.catalogEntry | if type == "object" then .["@id"] else . end | strings'
    ["package-sha512"]='select(.packageHashAlgorithm == "SHA512") | .packageHash | strings'
)

# The $pattern argument of the version filters
declare -gA _FR_PATTERNS=(
    ["newest-prerelease-version"]='^[0-9]+([.][0-9]+){0,3}-main$'
    ["newest-stable-version"]='^[0-9]+([.][0-9]+){0,3}$'
    ["catalog-entry-url"]=''
    ["package-sha512"]=''
)

_FR_FIELDS=(newest-prerelease-version newest-stable-version catalog-entry-url package-sha512)

# Prints field $2 (a jq path) of case $1, as raw text without a trailing newline
_fr_case() {
    jq -j --argjson i "$1" ".feedResponseFields[\$i]$2" "${FEED_RESPONSES_FIXTURE}"
}

_fr_count() {
    jq '.feedResponseFields | length' "${FEED_RESPONSES_FIXTURE}"
}

# Prints the response of the case named $1
_fr_response_named() {
    jq -j --arg n "$1" '.feedResponseFields[] | select(.name == $n) | .response' "${FEED_RESPONSES_FIXTURE}"
}

# Runs the field's jq filter over the response in $2 as lib/self-install does, then prints its exit status after a dot
_fr_jq() {
    local field="$1" response="$2"
    jq -r --arg pattern "${_FR_PATTERNS[${field}]}" "${_FR_FILTERS[${field}]}" <<< "${response}" 2> /dev/null
    printf '.%s' "$?"
}

# Stands in for the feed: the version index, the registration leaf of 1.0.0-main and the catalog entry at
# https://feed.example/catalog/entry.json come from ${TEST_TMP}; any other URL fails as curl does
_fr_feed() {
    ORCHESTRATOR_CMD_FEED_URL="https://feed.example/flat/"
    ORCHESTRATOR_CMD_REGISTRATION_URL="https://feed.example/registration"
    ORCHESTRATOR_CMD_PACKAGE_ID="${FEED_RESPONSES_ID}"
    # shellcheck disable=SC2329  # called by the self-install functions under test
    _self_install_fetch() {
        case "$1" in
            "https://feed.example/flat/${FEED_RESPONSES_ID}/index.json") cat "${TEST_TMP}/index.json" ;;
            "https://feed.example/registration/${FEED_RESPONSES_ID}/1.0.0-main.json") cat "${TEST_TMP}/leaf.json" ;;
            https://feed.example/catalog/entry.json) cat "${TEST_TMP}/entry.json" ;;
            *) return 22 ;;
        esac
    }
    _fr_response_named "the catalog entry an object with @id" > "${TEST_TMP}/leaf.json"
    _fr_response_named "a SHA512 package hash" > "${TEST_TMP}/entry.json"
}

# Runs the self-install read that reads case $1's response and prints its stdout, exit status and stderr, so two runs
# can be compared
_fr_run_case() {
    local i="$1" field out status
    field=$(_fr_case "${i}" .field)
    case "${field}" in
        newest-*-version) _fr_case "${i}" .response > "${TEST_TMP}/index.json" ;;
        catalog-entry-url) _fr_case "${i}" .response > "${TEST_TMP}/leaf.json" ;;
        *) _fr_case "${i}" .response > "${TEST_TMP}/entry.json" ;;
    esac
    out=$(
        case "${field}" in
            newest-prerelease-version) _self_install_newest_version prerelease 2> "${TEST_TMP}/err" ;;
            newest-stable-version) _self_install_newest_version stable 2> "${TEST_TMP}/err" ;;
            *) _self_install_published_sha512 1.0.0-main 2> "${TEST_TMP}/err" ;;
        esac
        printf '.%s' "$?"
    )
    status=${out##*.}
    printf 'stdout=%q status=%s stderr=%q' "${out%.*}" "${status}" "$(cat "${TEST_TMP}/err")"
    _fr_response_named "the catalog entry an object with @id" > "${TEST_TMP}/leaf.json"
    _fr_response_named "a SHA512 package hash" > "${TEST_TMP}/entry.json"
}

# Prints each case's run, one line a case, under the switches and tool the caller set
_fr_run_all() {
    local count i
    count=$(_fr_count)
    for ((i = 0; i < count; i++)); do
        printf '%d %s\n' "${i}" "$(_fr_run_case "${i}")"
    done
}

# A stand-in tool whose --capabilities lists the read, refusing every response (exit 3); calls go to cmd_calls
make_refusing_cmd() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        '[ "$1" = --capabilities ] && { printf "credfeto-orchestrator capabilities 1\ndiscovery feed-response-field\n"; exit 0; }' \
        'cat > /dev/null' \
        'exit 3'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

# A stand-in tool that answers with the golden output of the case whose response and field it is given, as the real
# tool must (Credfeto.Orchestrator.Commands.Tests checks that it does), and refuses the cases marked "refuses"
make_golden_cmd() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        '[ "$1" = --capabilities ] && { printf "credfeto-orchestrator capabilities 1\ndiscovery feed-response-field\n"; exit 0; }' \
        'response=$(cat; printf x); response=${response%x}' \
        'jq -e -j --arg r "${response}" --arg v "$4" '"'"'[.feedResponseFields[] | select(.response == $r and .field == $v)][0] | select(.tool == "answers") | .output'"'"' "'"${FEED_RESPONSES_FIXTURE}"'" || exit 3'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

@test "regenerate the feed responses parity goldens (only with FEED_RESPONSES_PARITY_REGENERATE set)" {
    [ -n "${FEED_RESPONSES_PARITY_REGENERATE:-}" ] || skip "set FEED_RESPONSES_PARITY_REGENERATE=<out> to regenerate"
    local count i field response out goldens="[]"
    count=$(_fr_count)
    for ((i = 0; i < count; i++)); do
        field=$(_fr_case "${i}" .field)
        response=$(
            _fr_case "${i}" .response
            printf x
        )
        out=$(_fr_jq "${field}" "${response%x}")
        goldens=$(jq -c --arg o "${out%.*}" --argjson s "${out##*.}" '. + [{output: $o, status: $s}]' <<< "${goldens}")
    done
    jq -a --indent 2 --argjson g "${goldens}" \
        '.feedResponseFields |= [to_entries[] | .value + {output: $g[.key].output, status: $g[.key].status}]' \
        "${FEED_RESPONSES_FIXTURE}" > "${FEED_RESPONSES_PARITY_REGENERATE}"
}

@test "the feed responses parity fixture has cases the tool answers and cases it refuses for every field (#252)" {
    local field
    for field in "${_FR_FIELDS[@]}"; do
        [ "$(jq --arg f "${field}" '[.feedResponseFields[] | select(.field == $f and .tool == "answers")] | length' \
            "${FEED_RESPONSES_FIXTURE}")" -gt 2 ]
        [ "$(jq --arg f "${field}" '[.feedResponseFields[] | select(.field == $f and .tool == "refuses")] | length' \
            "${FEED_RESPONSES_FIXTURE}")" -gt 2 ]
    done
    [ "$(jq '[.feedResponseFields[] | select(.tool != "answers" and .tool != "refuses")] | length' \
        "${FEED_RESPONSES_FIXTURE}")" -eq 0 ]
    # Every case the tool answers is one jq answered without failing
    [ "$(jq '[.feedResponseFields[] | select(.tool == "answers" and .status != 0)] | length' \
        "${FEED_RESPONSES_FIXTURE}")" -eq 0 ]
}

@test "each feed responses golden is what the self-install's jq filter prints (#252)" {
    local count i field response out failures=0
    count=$(_fr_count)
    for ((i = 0; i < count; i++)); do
        field=$(_fr_case "${i}" .field)
        response=$(
            _fr_case "${i}" .response
            printf x
        )
        out=$(_fr_jq "${field}" "${response%x}")
        if [ "${out%.*}x" != "$(
            _fr_case "${i}" .output
            printf x
        )" ] || [ "${out##*.}" != "$(_fr_case "${i}" .status)" ]; then
            printf 'case %d (%s): jq printed %q and exited %s\n' "${i}" "$(_fr_case "${i}" .name)" "${out%.*}" "${out##*.}"
            failures=$((failures + 1))
        fi
    done
    [ "${failures}" -eq 0 ]
}

@test "the self-install's feed reads do not ask the tool with ORCHESTRATOR_DOTNET_DISCOVERY off (#252)" {
    _fr_feed
    make_refusing_cmd
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    _fr_run_all > "${TEST_TMP}/off"
    [ ! -f "${TEST_TMP}/cmd_calls" ]
    [ "$(wc -l < "${TEST_TMP}/off")" -eq "$(_fr_count)" ]
}

@test "the self-install's feed reads give what they give switched off when the tool refuses every response (#252)" {
    _fr_feed
    make_refusing_cmd
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    _fr_run_all > "${TEST_TMP}/off"
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _fr_run_all > "${TEST_TMP}/on"
    diff "${TEST_TMP}/off" "${TEST_TMP}/on"
    grep -q '^discovery feed-response-field --field newest-prerelease-version$' "${TEST_TMP}/cmd_calls"
    grep -q '^discovery feed-response-field --field catalog-entry-url$' "${TEST_TMP}/cmd_calls"
    grep -q '^discovery feed-response-field --field package-sha512$' "${TEST_TMP}/cmd_calls"
}

@test "the self-install's feed reads give what they give switched off when the tool answers with the goldens (#252)" {
    _fr_feed
    make_golden_cmd
    ORCHESTRATOR_DOTNET_DISCOVERY=0
    _fr_run_all > "${TEST_TMP}/off"
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    _fr_run_all > "${TEST_TMP}/on"
    diff "${TEST_TMP}/off" "${TEST_TMP}/on"
}

@test "the self-install's feed reads use the tool's answer and do not run jq when it answers (#252)" {
    _fr_feed
    make_golden_cmd
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    printf '{"versions":["0.0.9-main","0.0.10-main"]}' > "${TEST_TMP}/index.json"
    jq() {
        printf 'jq\n' >> "${TEST_TMP}/jq_calls"
        command jq "$@"
    }
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        '[ "$1" = --capabilities ] && { printf "credfeto-orchestrator capabilities 1\ndiscovery feed-response-field\n"; exit 0; }' \
        'cat > /dev/null' \
        'printf "0.0.42-main\n"'
    run _self_install_newest_version prerelease
    [ "${status}" -eq 0 ]
    [ "${output}" = "0.0.42-main" ]
    [ ! -f "${TEST_TMP}/jq_calls" ]
    [ "$(cat "${TEST_TMP}/cmd_calls")" = $'--capabilities\ndiscovery feed-response-field --field newest-prerelease-version' ]
}

@test "the self-install's feed reads do not ask a tool whose capabilities lack the read, and log nothing (#252)" {
    _fr_feed
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$*" >> "${TEST_TMP}/cmd_calls"' \
        '[ "$1" = --capabilities ] && { printf "credfeto-orchestrator capabilities 1\ndiscovery github-response-field\n"; exit 0; }' \
        'cat > /dev/null' \
        'printf "9.9.9-main\n"'
    export ORCHESTRATOR_CMD=fake-orchestrator
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    printf '{"versions":["0.0.9-main","0.0.10-main"]}' > "${TEST_TMP}/index.json"
    run --separate-stderr _self_install_newest_version prerelease
    [ "${status}" -eq 0 ]
    [ "${output}" = "0.0.10-main" ]
    [ -z "${stderr}" ]
    [ "$(cat "${TEST_TMP}/cmd_calls")" = "--capabilities" ]
}

@test "the self-install's feed reads fall back to jq, logging nothing, when there is no tool installed (#252)" {
    _fr_feed
    export ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    ORCHESTRATOR_DOTNET_DISCOVERY=1
    run --separate-stderr _self_install_published_sha512 1.0.0-main
    [ "${status}" -eq 0 ]
    [[ "${output}" =~ ^[0-9a-f]{128}$ ]]
    [ -z "${stderr}" ]
}
