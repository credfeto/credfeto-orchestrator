#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# The self-install's reads of the NuGet feed's responses (#252, _self_install_feed_read in lib/self-install): the
# newest version of the channel in the version index (newest-prerelease-version, newest-stable-version), the catalog
# entry URL in the registration leaf (catalog-entry-url) and the SHA-512 package hash in the catalog entry
# (package-sha512). The installed binary reads them (discovery feed-response-field) when its own --capabilities lists
# the read; otherwise, or when it fails, three jq filters read them as the self-install's bootstrap, since the
# self-install is how a missing or broken tool is replaced. These tests cover the wiring only: the reads themselves are
# tested in C# (DiscoveryParityTests, test/fixtures/feed-responses-parity.json), and a first install with no tool at
# all in test/oneshot-self-install.bats.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

FEED_RESPONSES_ID="credfeto.orchestrator.cmd.linux-x64"

# A SHA512 catalog entry: its hash is the bytes 0x00 to 0x3f
FEED_ENTRY='{"packageHashAlgorithm":"SHA512","packageHash":"AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8gISIjJCUmJygpKissLS4vMDEyMzQ1Njc4OTo7PD0+Pw=="}'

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
    printf '%s' '{"versions":["0.0.9-main","0.0.10-main","0.0.11"]}' > "${TEST_TMP}/index.json"
    printf '%s' '{"catalogEntry":{"@id":"https://feed.example/catalog/entry.json"}}' > "${TEST_TMP}/leaf.json"
    printf '%s' "${FEED_ENTRY}" > "${TEST_TMP}/entry.json"
}

# Makes the tool stub list the feed read in its --capabilities
_fr_capable() {
    tool_stub_answer 0 $'credfeto-orchestrator capabilities 1\ndiscovery feed-response-field\n' --capabilities
}

@test "the self-install's feed reads use the tool's answer and do not run jq when it answers (#252)" {
    _fr_feed
    _fr_capable
    tool_stub_answer 0 $'0.0.42-main\n' discovery feed-response-field --field newest-prerelease-version
    jq() {
        printf 'jq\n' >> "${TEST_TMP}/jq_calls"
        command jq "$@"
    }
    run --separate-stderr _self_install_newest_version prerelease
    [ "${status}" -eq 0 ]
    [ "${output}" = "0.0.42-main" ]
    [ -z "${stderr}" ]
    [ ! -f "${TEST_TMP}/jq_calls" ]
    [ "$(tool_stub_calls)" = $'--capabilities\ndiscovery feed-response-field --field newest-prerelease-version' ]
    [ "$(tool_stub_stdin 2)" = '{"versions":["0.0.9-main","0.0.10-main","0.0.11"]}' ]
}

@test "the self-install asks the tool for each feed read: the version, the catalog entry URL and the hash (#252)" {
    _fr_feed
    _fr_capable
    run --separate-stderr _self_install_newest_version stable
    [ "${output}" = "0.0.11" ]
    run --separate-stderr _self_install_published_sha512 1.0.0-main
    [ "${status}" -eq 0 ]
    [ "${output}" = "$(printf '%s' 000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f \
        202122232425262728292a2b2c2d2e2f303132333435363738393a3b3c3d3e3f)" ]
    [ -z "${stderr}" ]
    [ "$(tool_stub_call_count discovery feed-response-field --field newest-stable-version)" -eq 1 ]
    [ "$(tool_stub_call_count discovery feed-response-field --field catalog-entry-url)" -eq 1 ]
    [ "$(tool_stub_call_count discovery feed-response-field --field package-sha512)" -eq 1 ]
}

@test "the self-install's feed reads fall back to the bootstrap jq, with a warning, when the tool fails (#252)" {
    _fr_feed
    _fr_capable
    tool_stub_answer 1 '' discovery feed-response-field
    run --separate-stderr _self_install_newest_version prerelease
    [ "${status}" -eq 0 ]
    [ "${output}" = "0.0.10-main" ]
    [[ "${stderr}" == *"discovery feed-response-field failed (exit 1) — reading the feed with jq instead"* ]]
}

@test "the self-install's feed reads fall back to the bootstrap jq, with a warning, on an answer the shell cannot read (#252)" {
    _fr_feed
    _fr_capable
    tool_stub_answer 0 $'0.0.42-main\nextra\n' discovery feed-response-field
    run --separate-stderr _self_install_newest_version prerelease
    [ "${status}" -eq 0 ]
    [ "${output}" = "0.0.10-main" ]
    [[ "${stderr}" == *"printed an answer the shell cannot read — reading the feed with jq instead"* ]]
}

@test "the self-install's feed reads fall back to the bootstrap jq quietly when the tool refuses the response (#252)" {
    _fr_feed
    _fr_capable
    tool_stub_answer 3 '' discovery feed-response-field
    run --separate-stderr _self_install_newest_version prerelease
    [ "${status}" -eq 0 ]
    [ "${output}" = "0.0.10-main" ]
    [ -z "${stderr}" ]
}

@test "the self-install's feed reads do not ask a binary whose capabilities lack the read, and log nothing (#252)" {
    _fr_feed
    tool_stub_answer 0 $'credfeto-orchestrator capabilities 1\ndiscovery github-response-field\n' --capabilities
    tool_stub_answer 0 $'9.9.9-main\n' discovery feed-response-field
    run --separate-stderr _self_install_newest_version prerelease
    [ "${status}" -eq 0 ]
    [ "${output}" = "0.0.10-main" ]
    [ -z "${stderr}" ]
    [ "$(tool_stub_calls)" = "--capabilities" ]
}

@test "the self-install's feed reads use the bootstrap jq, logging nothing, when there is no tool installed (#252)" {
    _fr_feed
    ORCHESTRATOR_CMD="${TEST_TMP}/no-such-tool"
    run --separate-stderr _self_install_published_sha512 1.0.0-main
    [ "${status}" -eq 0 ]
    [[ "${output}" =~ ^[0-9a-f]{128}$ ]]
    [ -z "${stderr}" ]
}
