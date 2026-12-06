#!/usr/bin/env bats
# shellcheck disable=SC2154  # stderr is set by run --separate-stderr

bats_require_minimum_version 1.5.0

load test_helper
load cfwf_helper

# --- help and usage ------------------------------------------------------------

@test "help, --help and -h print the usage listing the two commands left and exit 0" {
    local flag
    for flag in help --help -h; do
        run "${SCRIPT}" "${flag}"
        [ "${status}" -eq 0 ]
        [[ "${output}" == "Usage: cfwf <command> [options]"* ]]
        [[ "${output}" == *$'\n'"  workflow-status --set    Move an issue or PR to a Workflow board status"$'\n'* ]]
        [[ "${output}" == *$'\n'"  workflow-status --check  Print the current Workflow board status of an issue or PR"$'\n'* ]]
        [[ "${output}" == *$'\n'"  issue plan-status        Print whether an issue has a plan and is Blocked"* ]]
        [[ "${output}" == *"cfwf MCP tool (mcp__cfwf__*)"* ]]
        [[ "${output}" == *"use cfwf-task-wait"* ]]
        [ "$(grep -c '^  [a-z]' <<< "${output}")" -eq 4 ]
    done
}

@test "help <command> prints the usage of that command, and the general usage for any other" {
    run "${SCRIPT}" help workflow-status
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"--repo <owner/repo> (--pr <n> | --issue <n>) --status <name>"* ]]

    local topic
    for topic in issue "issue plan-status"; do
        # shellcheck disable=SC2086  # each topic is split into its words on purpose
        run "${SCRIPT}" help ${topic}
        [ "${status}" -eq 0 ]
        [[ "${output}" == "Usage: cfwf issue plan-status --repo <owner/repo> --issue <n> [--approval]"* ]]
    done

    for topic in closing-issue-labels "issue create" "task wait" frobnicate; do
        # shellcheck disable=SC2086  # each topic is split into its words on purpose
        run "${SCRIPT}" help ${topic}
        [ "${status}" -eq 0 ]
        [[ "${output}" == "Usage: cfwf <command> [options]"* ]]
    done
    [ ! -f "${GH_LOG}" ]
}

@test "every command the cfwf MCP server took over is unknown (exit 2), calling no gh" {
    local args
    for args in "closing-issue-labels --repo ${REPO} --pr 1" "issue create --repo ${REPO}" "issue view --repo ${REPO} --issue 1" \
        "issue post-plan --repo ${REPO} --issue 1" "issue approve --repo ${REPO} --issue 1" "pr create --repo ${REPO}" \
        "pr hand-off --repo ${REPO} --pr 1" "pr finalise-dependency --repo ${REPO} --pr 1" "pr checks --repo ${REPO} --pr 1" \
        "comment add --repo ${REPO} --pr 1" "label add --repo ${REPO} --pr 1" "body check --repo ${REPO}" \
        "run log --repo ${REPO} --run 1" "task wait --output x" "repo view --repo ${REPO}" "auth status"; do
        # shellcheck disable=SC2086  # each case is split into its words on purpose
        run --separate-stderr "${SCRIPT}" ${args}
        if [ "${status}" -ne 2 ] || [ -n "${output}" ]; then
            echo "${args}: ${status}" >&2
            return 1
        fi
        [[ "${stderr}" == "cfwf: unknown "* ]]
    done
    [ ! -f "${GH_LOG}" ]
}

@test "the workflow-status help states that --set does not read back, the fallback listing limit and the GraphQL exception" {
    run "${SCRIPT}" help workflow-status
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"The fallback listing reads at most 10000 items."* ]]
    [[ "${output}" == *"does not"*"read the value back"* ]]
    [[ "${output}" == *"Do not poll or repeat the write"* ]]
    [[ "${output}" == *"read-only GraphQL query for the single item"* ]]
    [[ "${output}" == *"write uses native gh project commands"* ]]
}

@test "a command's --help prints its usage and exits 0 without calling gh" {
    run "${SCRIPT}" workflow-status --help
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"cfwf workflow-status --set"* ]]
    [ ! -f "${GH_LOG}" ]
}

@test "running with no arguments prints the usage to stderr and exits 2" {
    run "${SCRIPT}"
    [ "${status}" -eq 2 ]
    run bash -c '"$1" 2>&1 >/dev/null' _ "${SCRIPT}"
    [[ "${output}" == *"Usage: cfwf <command>"* ]]
    run bash -c '"$1" 2>/dev/null' _ "${SCRIPT}"
    [ -z "${output}" ]
}

@test "an unknown command exits 2 with the usage on stderr" {
    run bash -c '"$1" frobnicate 2>&1 >/dev/null; exit "${PIPESTATUS[0]}"' _ "${SCRIPT}"
    [[ "${output}" == *"unknown command (argument 1; its value is not shown)"* && "${output}" != *frobnicate* ]]
    [[ "${output}" == *"Usage: cfwf <command>"* ]]
    run "${SCRIPT}" frobnicate
    [ "${status}" -eq 2 ]
}

@test "workflow-status --set refuses Approved in an agent session (exit 10), in any case, with no gh call and nothing written" {
    local spelling
    for spelling in Approved approved APPROVED; do
        rm -f "${GH_LOG}"
        CLAUDECODE=1 run --separate-stderr "${SCRIPT}" workflow-status --set --repo "${REPO}" --issue 1346 --status "${spelling}"
        [ "${status}" -eq 10 ] || { echo "${spelling}: ${status}" >&2; return 1; }
        [ -z "${output}" ]
        [ "${stderr}" = "cfwf: workflow-status refused: only a human can move an item to Approved" ]
        [ ! -f "${GH_LOG}" ]
    done
}

@test "workflow-status --set still sets every other status in an agent session" {
    local status_name
    for status_name in Development "Human Review"; do
        rm -f "${GH_LOG}"
        CLAUDECODE=1 run "${SCRIPT}" workflow-status --set --repo "${REPO}" --issue 1346 --status "${status_name}"
        [ "${status}" -eq 0 ] || { echo "${status_name}: ${status} ${output}" >&2; return 1; }
        [[ "${output}" == *"Set https://github.com/${REPO}/issues/1346 to ${status_name}"* ]]
    done
}

@test "workflow-status --set still sets Approved outside an agent session, and with CLAUDECODE other than 1" {
    set_args
    run "${SCRIPT}" "${SET_ARGS[@]}"
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"Set https://github.com/${REPO}/issues/1346 to Approved"* ]]
    CLAUDECODE=0 run "${SCRIPT}" "${SET_ARGS[@]}"
    [ "${status}" -eq 0 ]
}

@test "workflow-status help names the agent restriction and exit 10" {
    run "${SCRIPT}" workflow-status --help
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"In an AI agent session (CLAUDECODE=1), --set --status Approved is refused with exit 10"* ]]
}

@test "workflow-status without --set or --check exits 2" {
    run "${SCRIPT}" workflow-status --repo "${REPO}"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *"needs --set or --check"* ]]
}

@test "workflow-status rejects --set together with --check" {
    run "${SCRIPT}" workflow-status --set --check
    [ "${status}" -eq 2 ]
    [[ "${output}" == *"mutually exclusive"* ]]
}

@test "an unknown option and an option missing its value exit 2" {
    run "${SCRIPT}" workflow-status --set --bogus
    [ "${status}" -eq 2 ]
    [[ "${output}" == *"unknown option (argument 3; its value is not shown)"* && "${output}" != *--bogus* ]]

    run "${SCRIPT}" workflow-status --set --repo
    [ "${status}" -eq 2 ]
    [[ "${output}" == *"--repo needs a value"* ]]
}

@test "the board ids and the URL are not options any more: they are derived from --repo and --status" {
    local flag
    for flag in --owner --project-number --project-id --field-id --option-id --url; do
        run "${SCRIPT}" workflow-status --set --repo "${REPO}" --issue 1346 --status Approved "${flag}" value
        [ "${status}" -eq 2 ] || { echo "${flag} was accepted" >&2; return 1; }
        [[ "${output}" == *"unknown option (argument 9; its value is not shown)"* ]]
    done
    [ ! -f "${GH_LOG}" ]
}
