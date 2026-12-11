#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are read by the sourced oneshot functions, where shellcheck cannot trace them
# shellcheck disable=SC2016  # stub bodies are expanded by the stub, not here

# The lib/prompts builders and the MAX_PROMPT_CHARS count (#252): ORCHESTRATOR_CMD builds every prompt, with no
# switch and no bash fallback since slice 71 of ~95. These tests cover the bash around the call: the records sent,
# what a failure does, and the one prompt text still in bash. What the tool prints is tested in C#
# (Credfeto.Orchestrator.Commands.Tests, test/fixtures/prompts-parity.json and prompts-pr-parity.json).

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# A stand-in for the tool: records its arguments and its stdin, then prints a fixed text with a blank line at the
# end (check-length: the length in ${TEST_TMP}/length with the exit status in ${TEST_TMP}/length_status), or fails
# when ${TEST_TMP}/fail exists.
make_prompt_cmd_stub() {
    make_stub_multiline fake-orchestrator \
        'printf "%s\n" "$@" > "${TEST_TMP}/cmd_args"' \
        'cat > "${TEST_TMP}/cmd_stdin"' \
        '[ -f "${TEST_TMP}/fail" ] && exit 1' \
        'if [ "$2" = check-length ]; then cat "${TEST_TMP}/length"; exit "$(cat "${TEST_TMP}/length_status")"; fi' \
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

@test "the builders ask ORCHESTRATOR_CMD whatever ORCHESTRATOR_DOTNET_PROMPTS says: the switch is gone (#252)" {
    make_prompt_cmd_stub
    _setup_prompt_globals
    ORCHESTRATOR_DOTNET_PROMPTS=0
    run build_issue_prompt 1 /ai
    [ "${status}" -eq 0 ]
    [ "${output}" = "from the tool" ]
    [ "$(cat "${TEST_TMP}/cmd_args")" = $'prompt\nissue-launch' ]
    run env -u ORCHESTRATOR_DOTNET_PROMPTS -u ORCHESTRATOR_CMD bash -c 'source "'"${REPO_ROOT}"'/oneshot"; printf "%s" "${ORCHESTRATOR_DOTNET_PROMPTS-unset}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "unset" ]
}

@test "build_issue_claude_md hands its arguments after their defaults, the board settings and the statuses to ORCHESTRATOR_CMD (#252)" {
    make_prompt_cmd_stub
    _setup_prompt_globals
    local text
    text=$(
        build_issue_claude_md 7 /ai "" "" '["me"]' dirty stale "" "PRE"$'\n'
        printf x
    )
    [ "${text}" = $'from the tool\n\nx' ]
    [ "$(cat "${TEST_TMP}/cmd_args")" = $'prompt\nissue-claude-md' ]
    [ "$(_sent_records)" = 'repo-full=org/repo
board=true
wf-status=Not Started
wf-status=Done
item=7
ai-instructions=/ai
repo-path=/work/default
plan-approved=false
trusted-logins=["me"]
dirty-branch=dirty
stale-branch=stale
background-stall=false
precheck-section=PRE' ]
}

@test "build_pr_claude_md hands the review settings and its arguments to ORCHESTRATOR_CMD, the dependency branch defaulting to the dependency flag (#252)" {
    make_prompt_cmd_stub
    _setup_prompt_globals
    _WF_PROJECT_ID=""
    run build_pr_claude_md 8 /ai BEHIND feat/x "" "" true
    [ "${status}" -eq 0 ]
    [ "${output}" = "from the tool" ]
    [ "$(cat "${TEST_TMP}/cmd_args")" = $'prompt\npr-claude-md' ]
    local records
    records=$(_sent_records)
    [[ "${records}" == *$'board=false\n'* ]]
    [[ "${records}" == *$'round-marker-simplify='"${ROUND_MARKER_SIMPLIFY}"$'\n'* ]]
    [[ "${records}" == *$'max-code-review-iterations='"${MAX_CODE_REVIEW_ITERATIONS}"$'\n'* ]]
    [[ "${records}" == *$'min-review-convergence-rounds='"${MIN_REVIEW_CONVERGENCE_ROUNDS}"$'\n'* ]]
    [[ "${records}" == *$'merge-state=BEHIND\nbranch=feat/x\nrepo-path=/work/default\n'* ]]
    [[ "${records}" == *$'dependency-pr=true\n'* ]]
    [[ "${records}" == *$'\ndependency-branch=true' ]]
    [ "$(grep -c '' <<< "${records}")" -eq 29 ]
}

@test "the launch prompts and the pre-check section hand their own records to ORCHESTRATOR_CMD (#252)" {
    make_prompt_cmd_stub
    _setup_prompt_globals
    build_issue_prompt 3 /ai > /dev/null
    [ "$(cat "${TEST_TMP}/cmd_args")" = $'prompt\nissue-launch' ]
    [ "$(_sent_records)" = $'repo-full=org/repo\nitem=3\nrepo-path=/work/default' ]
    build_pr_prompt 4 /ai CLEAN feat/y /w > /dev/null
    [ "$(cat "${TEST_TMP}/cmd_args")" = $'prompt\npr-launch' ]
    [ "$(_sent_records)" = $'repo-full=org/repo\nitem=4\nrepo-path=/w' ]
    build_precheck_section main sha1 fail "  hook" "" /log > /dev/null
    [ "$(cat "${TEST_TMP}/cmd_args")" = $'prompt\nprecheck-section' ]
    [ "$(_sent_records)" = "precheck-summary-lines=${PRECHECK_SUMMARY_LINES}
precheck-timeout-minutes=${PRECHECK_TIMEOUT_MINUTES}
kind=main
sha=sha1
status=fail
summary=  hook
error=
container-log=/log" ]
}

@test "a value holding newlines and other bytes reaches ORCHESTRATOR_CMD unchanged, each record ended by a NUL byte (#252)" {
    make_prompt_cmd_stub
    _setup_prompt_globals
    local path=$'/w/a b\n\n$x `y` é\n'
    build_issue_prompt 5 /ai "${path}" > /dev/null
    printf 'repo-full=org/repo\0item=5\0repo-path=%s\0' "${path}" > "${TEST_TMP}/expected_stdin"
    cmp "${TEST_TMP}/expected_stdin" "${TEST_TMP}/cmd_stdin"
}

@test "a builder prints nothing and fails, with a warning, when ORCHESTRATOR_CMD fails or is missing (#252)" {
    make_prompt_cmd_stub
    _setup_prompt_globals
    touch "${TEST_TMP}/fail"
    local builder
    for builder in "build_issue_claude_md 9 /ai" "build_pr_claude_md 9 /ai DIRTY feat/z /w feat/z" \
        "build_issue_prompt 9 /ai /w" "build_pr_prompt 9 /ai CLEAN feat/z /w" "build_precheck_section pr abc pass '' '' ''"; do
        eval "run --separate-stderr ${builder}"
        [ "${status}" -eq 1 ]
        [ -z "${output}" ]
        [[ "${stderr}" == *"fake-orchestrator prompt "*" failed (exit 1); the prompt was not built"* ]]
    done

    ORCHESTRATOR_CMD=no-such-orchestrator-command
    run --separate-stderr build_issue_prompt 9 /ai /w
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [[ "${stderr}" == *"no-such-orchestrator-command prompt issue-launch failed (exit 127)"* ]]
}

@test "prompt_exceeds_max_chars takes the tool's count and verdict, and returns 2 with nothing printed when the tool fails (#252)" {
    make_prompt_cmd_stub
    printf '42\n' > "${TEST_TMP}/length"
    printf '3' > "${TEST_TMP}/length_status"
    run prompt_exceeds_max_chars "abc"
    [ "${status}" -eq 0 ]
    [ "${output}" = "42" ]
    [ "$(cat "${TEST_TMP}/cmd_args")" = "$(printf 'prompt\ncheck-length\n--max\n%s' "${MAX_PROMPT_CHARS}")" ]
    [ "$(cat "${TEST_TMP}/cmd_stdin")" = "abc" ]

    printf '0' > "${TEST_TMP}/length_status"
    run prompt_exceeds_max_chars "abc"
    [ "${status}" -eq 1 ]
    [ "${output}" = "42" ]

    # A status the tool never gives for a count, or no count at all, is a failure too
    printf '1' > "${TEST_TMP}/length_status"
    run --separate-stderr prompt_exceeds_max_chars "abc"
    [ "${status}" -eq 2 ]
    [ -z "${output}" ]
    [[ "${stderr}" == *"fake-orchestrator prompt check-length failed (exit 1); the prompt's length is not known"* ]]

    : > "${TEST_TMP}/length"
    printf '0' > "${TEST_TMP}/length_status"
    run prompt_exceeds_max_chars "abc"
    [ "${status}" -eq 2 ]

    touch "${TEST_TMP}/fail"
    run prompt_exceeds_max_chars "abc"
    [ "${status}" -eq 2 ]
}

@test "invoke_claude stops before podman when the tool counts the prompt over MAX_PROMPT_CHARS (#252)" {
    make_prompt_cmd_stub
    make_stub podman 'printf "%s\n" "$@" >> "${TEST_TMP}/podman_args"'
    DISCORD_WEBHOOK_URL=""
    printf '100001\n' > "${TEST_TMP}/length"
    printf '3' > "${TEST_TMP}/length_status"
    run invoke_claude "short" "Issue" "1"
    [ "${status}" -ne 0 ]
    [[ "${output}" == *"Prompt is too long: 100001 characters exceeds limit of ${MAX_PROMPT_CHARS}"* ]]
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "invoke_claude stops before podman, telling Discord, when the tool cannot count the prompt (#252)" {
    make_prompt_cmd_stub
    make_stub podman 'printf "%s\n" "$@" >> "${TEST_TMP}/podman_args"'
    notify_discord_claude_error() { printf '%s\n' "$*" >> "${TEST_TMP}/discord"; }
    touch "${TEST_TMP}/fail"
    run invoke_claude "short" "Issue" "1"
    [ "${status}" -ne 0 ]
    [[ "${output}" == *"The prompt's length could not be checked: fake-orchestrator prompt check-length failed"* ]]
    [ "$(cat "${TEST_TMP}/discord")" = "Issue 1 The prompt's length could not be checked: fake-orchestrator prompt check-length failed" ]
    [ ! -f "${TEST_TMP}/podman_args" ]
}

@test "main skips a pull request whose CLAUDE.md the tool cannot build, with no session and no board sync, and goes on (#252)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '%s\n' '[{"id":5,"itemType":"PullRequest","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    fetch_pr_json() { printf '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","headRefName":"feat/test","comments":[],"reviews":[],"statusCheckRollup":[{"name":"ci","status":"COMPLETED","conclusion":"SUCCESS"}],"mergeable":"MERGEABLE","mergeStateStatus":"CLEAN"}\n'; }
    get_trusted_logins() { printf '["testuser"]\n'; }
    build_pr_claude_md() { return 1; }
    sync_pr_workflow_status_from_linked_issues() { printf 'called\n' >> "${TEST_TMP}/sync_log"; }
    invoke_claude() { printf 'called\n' >> "${TEST_TMP}/claude_log"; }

    run main
    [ "${status}" -eq 0 ]
    [ ! -f "${TEST_TMP}/claude_log" ]
    [ ! -f "${TEST_TMP}/sync_log" ]
    [[ "${output}" == *"Could not build the session prompt for PullRequest #5 in org/repo — skipping this item for now"* ]]
}

@test "main skips an issue whose launch prompt the tool cannot build, with no session (#252)" {
    setup_main_mocks
    fetch_all_priorities() {
        printf '%s\n' '[{"id":6,"itemType":"Issue","repository":"org/repo","priority":1,"status":"Open","isOnHold":false}]'
    }
    # No open PR of the agent's in the repository, so the Issue reaches its session
    find_open_nonblocked_pr_for_repo() { printf ''; }
    fetch_issue_json() { printf '{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}\n'; }
    get_trusted_logins() { printf '["testuser"]\n'; }
    build_issue_prompt() { return 1; }
    build_issue_claude_md() { printf 'called\n' >> "${TEST_TMP}/claude_md_log"; printf 'md\n'; }
    invoke_claude() { printf 'called\n' >> "${TEST_TMP}/claude_log"; }

    run main
    [ "${status}" -eq 0 ]
    [ ! -f "${TEST_TMP}/claude_log" ]
    [ ! -f "${TEST_TMP}/claude_md_log" ]
    [[ "${output}" == *"Could not build the session prompt for Issue #6 in org/repo — skipping this item for now"* ]]
}

@test "_build_plan_approval_instruction, the one prompt text left in bash, is word for word the tool's two templates (#252)" {
    local templates="${REPO_ROOT}/src/Credfeto.Orchestrator.Prompts/Templates"
    _WF_PROJECT_ID=PVT_x
    [ "$(_build_plan_approval_instruction)" = "$(tail -n +2 "${templates}/PlanApprovalInstructionBoard.md")" ]
    _WF_PROJECT_ID=""
    [ "$(_build_plan_approval_instruction)" = "$(tail -n +2 "${templates}/PlanApprovalInstructionComment.md")" ]
}
