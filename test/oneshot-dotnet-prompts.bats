#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# The lib/prompts builders (#252): ORCHESTRATOR_CMD builds every prompt, with no
# switch and no bash fallback since slice 71 of ~95. These tests cover the bash around the call: the records sent,
# what a failure does, and the one prompt text still in bash. What the tool prints is tested in C#
# (Credfeto.Orchestrator.Commands.Tests, test/fixtures/prompts-parity.json and prompts-pr-parity.json).

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# A stand-in for the tool: records its arguments and its stdin, then prints a fixed text with a blank line at the
# end, or fails when ${TEST_TMP}/fail exists.
make_prompt_cmd_stub() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$@" > "${TEST_TMP}/cmd_args"' \
        'cat > "${TEST_TMP}/cmd_stdin"' \
        '[ -f "${TEST_TMP}/fail" ] && exit 1' \
        'printf "from the tool\n\n"'
    export ORCHESTRATOR_CMD=fake-orchestrator
}

# The records the stub was sent, one a line (each NUL shown as a newline)
_sent_records() {
    tr '\0' '\n' < "${TEST_TMP}/cmd_stdin"
}

_setup_prompt_globals() {
    REPO_FULL=org/repo
    REPO_WORK_DIR=/work/default
    _WF_PROJECT_ID=PVT_x
    _WF_STATUS_ORDER=("Not Started" "Done")
}
