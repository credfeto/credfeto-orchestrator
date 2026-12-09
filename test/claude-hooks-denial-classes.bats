#!/usr/bin/env bats
# The two denial classes every blocking claude-hook prints (#1538): block() for an outright
# block (stop and report the message verbatim, never reach the same outcome another way) and
# block_retry() for a block whose reason names the exact form to retry in.

load test_helper

HOOKS_DIR="${REPO_ROOT}/containers/base/development-full/claude-hooks"
OUTRIGHT_LINE="  printf 'Blocked outright (command did not run - stop and report this message verbatim, do not wait for it; do not reach the same outcome by another tool, language, container or file rewrite): %s\\n' \"\$1\" >&2"
RETRY_LINE="  printf 'Blocked (command did not run - fix and retry only in the exact form this message names, do not wait for it): %s\\n' \"\$1\" >&2"

# Prints the line after "<name>() {" in the hook file $2, or nothing when $2 has no such function.
function_first_line() {
    awk -v fn="$1() {" '$0 == fn { getline; print; exit }' "$2"
}

@test "every hook's block() prints the outright wording (#1538)" {
    local hook line count=0
    for hook in "${HOOKS_DIR}"/*; do
        line=$(function_first_line block "${hook}")
        [ -n "${line}" ] || continue
        count=$((count + 1))
        if [ "${line}" != "${OUTRIGHT_LINE}" ]; then
            echo "${hook##*/} block() prints: ${line}" >&2
            return 1
        fi
    done
    [ "${count}" -eq 12 ]
}

@test "every hook's block_retry() prints the fix-and-retry wording (#1538)" {
    local hook line count=0
    for hook in "${HOOKS_DIR}"/*; do
        line=$(function_first_line block_retry "${hook}")
        [ -n "${line}" ] || continue
        count=$((count + 1))
        if [ "${line}" != "${RETRY_LINE}" ]; then
            echo "${hook##*/} block_retry() prints: ${line}" >&2
            return 1
        fi
    done
    [ "${count}" -eq 10 ]
}

@test "no hook prints the old fix-and-retry-for-everything wording (#1538)" {
    if grep -l 'fix and retry, do not wait for it' "${HOOKS_DIR}"/*; then
        return 1
    fi
}
