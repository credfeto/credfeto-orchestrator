#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped

load test_helper

HOOK="${REPO_ROOT}/containers/base/development-full/claude-hooks/reject-obfuscated-commands"

setup() {
    setup_isolated_env
}

teardown() {
    cleanup_stubs
}

# run_hook (command, [run_in_background]) comes from the shared test_helper.bash.

@test "a plain bare command is allowed" {
    run_hook "dotnet build"
    [ "${status}" -eq 0 ]
}

@test "a non-git simple command is allowed" {
    run_hook "ls -la"
    [ "${status}" -eq 0 ]
}

# Agents reach CodeGraph only through its codegraph_explore MCP tool; the codegraph CLI is
# for the entrypoint, which runs before Claude, so no agent Bash call may run it.
@test "codegraph explore and codegraph sync are rejected as not on the allowlist" {
    run_hook 'codegraph explore "where is the allowlist parsed and who calls it"'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not on the known-good command allowlist'* ]]
    run_hook "codegraph sync"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not on the known-good command allowlist'* ]]
}

@test "the bracket test idiom is allowed (issue #1282)" {
    run_hook "[ -d /proc/2094 ]"
    [ "${status}" -eq 0 ]
}

@test "a until-loop polling with the bracket test idiom is allowed (issue #1282)" {
    run_hook 'until [ ! -d /proc/2094 ]; do sleep 5; done'
    [ "${status}" -eq 0 ]
}

@test "set -e alone at the top of a script is allowed (issue #1349)" {
    run_hook 'set -e
ls'
    [ "${status}" -eq 0 ]
}

@test "set -e followed by more statements on one line is allowed (issue #1349)" {
    run_hook 'set -e; ls'
    [ "${status}" -eq 0 ]
}

@test "bare set with no arguments is still blocked (issue #1349)" {
    run_hook "set"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not on the known-good command allowlist'* ]]
}

@test "set +e is still blocked (issue #1349)" {
    run_hook "set +e"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not on the known-good command allowlist'* ]]
}

@test "set -x is still blocked (issue #1349)" {
    run_hook "set -x"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not on the known-good command allowlist'* ]]
}

@test "set -o pipefail is still blocked (issue #1349)" {
    run_hook "set -o pipefail"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not on the known-good command allowlist'* ]]
}

@test "set -eu (combined short flags) is still blocked (issue #1349)" {
    run_hook "set -eu"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not on the known-good command allowlist'* ]]
}

@test "set -- (positional-parameter reassignment) is still blocked (issue #1349)" {
    run_hook "set -- a b c"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not on the known-good command allowlist'* ]]
}

@test "set -e -x (two separate flags) is still blocked (issue #1349)" {
    run_hook "set -e -x"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not on the known-good command allowlist'* ]]
}

@test "kill is still not on the command-allowlist and is blocked" {
    run_hook "kill -0 2094"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not on the known-good command allowlist'* ]]
}

@test "scp is not on the command-allowlist and is blocked (#1315 - removed, no legitimate need)" {
    run_hook "scp file.txt user@dns-01.lan:/tmp/"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not on the known-good command allowlist'* ]]
}

@test "a whole-token double-quoted command name is blocked" {
    run_hook '"git" push'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not a simple, obvious command'* ]]
}

@test "a whole-token single-quoted command name is blocked" {
    run_hook "'ls' -la"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not a simple, obvious command'* ]]
}

@test "a leading single-quote-spliced command name is blocked" {
    run_hook "'g'it push"
    [ "${status}" -eq 2 ]
}

@test "a leading double-quote-spliced command name is blocked" {
    run_hook '"g"it push'
    [ "${status}" -eq 2 ]
}

@test "a mid-word empty double-quote splice is blocked" {
    run_hook 'gi""t push'
    [ "${status}" -eq 2 ]
}

@test "a backslash-escaped command name is blocked" {
    run_hook 'g\it push'
    [ "${status}" -eq 2 ]
}

@test "a backslash-escaped git command name is still blocked" {
    run_hook 'g\it status'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not a simple, obvious command'* ]]
}

@test "a backslash-escaped first letter of a command name is still blocked" {
    run_hook '\dotnet --info'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not a simple, obvious command'* ]]
}

@test "a backslash-escaped inline-code flag is blocked as the flag bash actually passes" {
    run_hook "python3 -\\c 'print(1)'"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "a backslash-escaped letter inside a long inline-code flag is blocked" {
    run_hook "node --ev\\al=\"1\""
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "a backslash inside a double-quoted argument is not decoded into an inline-code flag" {
    run_hook 'python3 script.py "x\c"'
    [ "${status}" -eq 0 ]
}

@test "a command substitution used as the command name is blocked" {
    # shellcheck disable=SC2016  # literal $(...) — must reach the hook unexpanded
    run_hook '$(echo git) push'
    [ "${status}" -eq 2 ]
}

@test "a backtick substitution used as the command name is blocked" {
    # shellcheck disable=SC2016  # literal backticks — must reach the hook unexpanded
    run_hook '`echo git` push'
    [ "${status}" -eq 2 ]
}

@test "eval is rejected outright" {
    run_hook 'eval "git push"'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'eval used for indirect'* ]]
}

@test "sudo is banned outright, even with a bare command after it" {
    run_hook "sudo git push"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'sudo is not permitted'* ]]
}

@test "a quote-spliced command name after sudo is blocked" {
    run_hook 'sudo "g""it" push'
    [ "${status}" -eq 2 ]
}

@test "env is banned outright, even with a bare command after it" {
    run_hook "env FOO=bar git push"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'env is not permitted'* ]]
}

@test "chained banned wrappers are blocked at the first banned name" {
    run_hook "sudo env exec command git push"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'sudo is not permitted'* ]]
}

@test "nice is banned outright, even with a bare command after it" {
    run_hook "nice -n 19 git push"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'nice is not permitted'* ]]
}

@test "command is banned outright, even with a bare command after it" {
    run_hook "command -p git push"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'command is not permitted'* ]]
}

@test "env -i quote-spliced target is blocked (round 7 bypass)" {
    run_hook 'env -i "g""it" push --force'
    [ "${status}" -eq 2 ]
}

@test "nice -n quote-spliced target is blocked (round 7 bypass)" {
    run_hook 'nice -n 19 "g""it" push --force'
    [ "${status}" -eq 2 ]
}

@test "command -p quote-spliced target is blocked (round 7 bypass)" {
    run_hook 'command -p "g""it" push'
    [ "${status}" -eq 2 ]
}

@test "a wrapper's own leading flag is not mistaken for the command name (remaining wrappers)" {
    run_hook 'stdbuf -oL "g""it" push'
    [ "${status}" -eq 2 ]
}

@test "sudo with a leading flag before a quote-spliced target is blocked" {
    run_hook 'sudo -u root "g""it" push'
    [ "${status}" -eq 2 ]
}

@test "a negated bare command is allowed" {
    run_hook "! grep -q x README.md"
    [ "${status}" -eq 0 ]
}

@test "a variable assignment prefix before a bare command is allowed" {
    run_hook 'FOO=bar dotnet build'
    [ "${status}" -eq 0 ]
}

@test "output-capturing command substitution assigned to a variable is allowed" {
    # shellcheck disable=SC2016  # literal $(...) — must reach the hook unexpanded
    run_hook 'build_output=$(dotnet build /path 2>&1) || true'
    [ "${status}" -eq 0 ]
}

@test "a command inside a variable-assigned substitution is allowed" {
    # shellcheck disable=SC2016  # literal $(...) — must reach the hook unexpanded
    run_hook 'x=$(ls -d .)'
    [ "${status}" -eq 0 ]
}

@test "a bare command piped from another bare command is allowed" {
    run_hook "true | grep x"
    [ "${status}" -eq 0 ]
}

@test "a bare command inside a for-loop do body is allowed" {
    run_hook "for i in 1; do dotnet build; done"
    [ "${status}" -eq 0 ]
}

@test "a path-qualified binary is matched by basename against the allowlist" {
    run_hook "/usr/bin/grep x README.md"
    [ "${status}" -eq 0 ]
}

@test "a relative-path binary is matched by basename against the allowlist" {
    run_hook "./ls -la"
    [ "${status}" -eq 0 ]
}

@test "a path-qualified binary with an unknown basename is blocked" {
    run_hook "/tmp/mystery-tool --run"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not on the known-good command allowlist'* ]]
}

@test "a quoted argument containing metacharacters is not falsely blocked" {
    run_hook 'grep "(WIP) git stuff" README.md'
    [ "${status}" -eq 0 ]
}

@test "a quoted message containing braces is not falsely blocked" {
    run_hook 'echo "wip {git}"'
    [ "${status}" -eq 0 ]
}

@test "a single-quoted argument containing an ampersand is not falsely blocked" {
    run_hook "echo 'stuff & things'"
    [ "${status}" -eq 0 ]
}

@test "a non-git command containing parens in a quoted argument is not falsely blocked" {
    run_hook 'echo "(git is great)"'
    [ "${status}" -eq 0 ]
}

@test "the standard heredoc message idiom is not falsely blocked" {
    # shellcheck disable=SC2016  # literal $(...) in the printf format — must reach the hook unexpanded
    run_hook "$(printf 'echo "$(cat <<%s\nCommit message here.\n%s\n)"' "'EOF'" "EOF")"
    [ "${status}" -eq 0 ]
}

@test "the standard heredoc cfwf comment-body idiom is not falsely blocked" {
    # shellcheck disable=SC2016  # literal $(...) in the printf format — must reach the hook unexpanded
    run_hook "$(printf 'cfwf pr comment --repo o/r --pr 1 --body "$(cat <<COMMENT\nhello\n%s\n)"' "COMMENT")"
    [ "${status}" -eq 0 ]
}

@test "heredoc body text that merely looks like a bare git command is not blocked" {
    run_hook "$(printf 'cat <<EOF\ngit push\nEOF')"
    [ "${status}" -eq 0 ]
}

@test "IFS word-splitting to reconstruct a bare git invocation is blocked" {
    # shellcheck disable=SC2016  # literal ${IFS} — must reach the hook unexpanded
    run_hook 'git${IFS}push'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not a simple, obvious command'* ]]
}

@test "brace-expansion to reconstruct a bare git invocation is blocked" {
    run_hook '{git,push}'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not a simple, obvious command'* ]]
}

@test "brace-expansion used as the command name after a wrapper is blocked" {
    run_hook 'sudo {git,push}'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'sudo is not permitted'* ]]
}

@test "a bare variable used as the command name is blocked" {
    # shellcheck disable=SC2016  # literal $ALIAS — must reach the hook unexpanded
    run_hook '$ALIAS push'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not a simple, obvious command'* ]]
}

@test "a compound group with no brace expansion is not falsely blocked" {
    run_hook '{ dotnet build; }'
    [ "${status}" -eq 0 ]
}

@test "brace expansion in argument position is not falsely blocked" {
    run_hook 'mkdir -p project/{src,test,docs}'
    [ "${status}" -eq 0 ]
}

@test "a brace-expansion pattern inside a quoted argument is not falsely blocked" {
    run_hook 'grep "{WIP,TODO}" README.md'
    [ "${status}" -eq 0 ]
}

@test "a redirection operator preceding a quote-spliced command name is blocked" {
    run_hook '2>/dev/null "g""it" push --force'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not a simple, obvious command'* ]]
}

@test "bash -c with an inline git invocation is blocked" {
    run_hook 'bash -c "git push"'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "sh -c with an inline git invocation is blocked" {
    run_hook 'sh -c "git push"'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "python3 -c with inline code is blocked" {
    run_hook "python3 -c \"import os; os.system('git push')\""
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "perl -e with inline code is blocked" {
    run_hook "perl -e \"system('git push')\""
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "an interpreter re-invocation after sudo is blocked (sudo ban fires first)" {
    run_hook 'sudo bash -c "git push"'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'sudo is not permitted'* ]]
}

@test "sub-shells are banned outright even without an inline-code flag" {
    run_hook "bash ./scripts/deploy.sh"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'sub-shells are banned'* ]]
}

@test "running a script file with an allowlisted interpreter and no inline-code flag is allowed" {
    run_hook "python3 script.py"
    [ "${status}" -eq 0 ]
}

@test "an interpreter invoked with unrelated flags is not falsely blocked" {
    run_hook "python3 -m venv env"
    [ "${status}" -eq 0 ]
}

@test "node --check and running a .github/actions script are both allowed (no inline-code flag)" {
    run_hook "node --check .github/actions/foo/bar.js"
    [ "${status}" -eq 0 ]
    run_hook "node .github/actions/foo/bar.js"
    [ "${status}" -eq 0 ]
}

@test "a .github/actions script with ordinary trailing arguments is allowed" {
    run_hook "node .github/actions/foo/bar.js prod --config x -refresh"
    [ "${status}" -eq 0 ]
}

# Accepted fail-closed limitation (#1545): every argument after the interpreter name is checked,
# including the script's own, so a script argument that looks like an inline-code flag is rejected.
@test "a script argument that looks like an inline-code flag is rejected (accepted limitation)" {
    run_hook "node .github/actions/foo/bar.js -config x"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
    run_hook "node .github/actions/foo/bar.js -p"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
    run_hook "python3 script.py -env prod"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
    run_hook "python3 -m pytest -pno:cacheprovider"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "node -p with inline code is blocked" {
    run_hook "node -p \"require('child_process').execSync('git push')\""
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "node --print with inline code is blocked" {
    run_hook "node --print \"require('child_process').execSync('git push')\""
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "node -e with inline code is blocked" {
    run_hook "node -e \"require('child_process').execSync('git push')\""
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "node -c is blocked even though it is node's own --check alias (fail-safe collateral, use --check)" {
    run_hook "node -c .github/actions/foo/bar.js"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "node --eval=code glued with = is blocked" {
    run_hook "node --eval=\"require('child_process').execSync('id')\""
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "node --print=code glued with = is blocked" {
    run_hook "node --print=\"1\""
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "node -ecode glued short flag with no separator is blocked" {
    run_hook "node -e\"require('child_process').execSync('id')\""
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "node -pcode glued short flag with no separator is blocked" {
    run_hook "node -p\"1\""
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "node -i is blocked (REPL is as dangerous as inline code)" {
    run_hook "node -i"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "node --interactive is blocked" {
    run_hook "node --interactive"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "nodejs -p and nodejs -i are blocked the same as node (node-only flag set)" {
    run_hook "nodejs -p \"1\""
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
    run_hook "nodejs -i"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "node -i nested under an allowlisted runner is blocked" {
    run_hook "npx node -i"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "bash -p and bash -i are not misreported as inline code (shell privileged/interactive mode)" {
    run_hook "bash -p ./scripts/deploy.sh"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'sub-shells are banned'* ]]
    [[ "${output}" != *'interpreter re-invocation'* ]]
    run_hook "bash -i"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'sub-shells are banned'* ]]
    [[ "${output}" != *'interpreter re-invocation'* ]]
}

@test "sh -p and sh --interactive are not misreported as inline code" {
    run_hook "sh -p ./scripts/deploy.sh"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'sub-shells are banned'* ]]
    [[ "${output}" != *'interpreter re-invocation'* ]]
    run_hook "sh --interactive"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'sub-shells are banned'* ]]
    [[ "${output}" != *'interpreter re-invocation'* ]]
}

@test "python3 -i with a script file is allowed (-i is only an inline-code flag for node)" {
    run_hook "python3 -i script.py"
    [ "${status}" -eq 0 ]
}

@test "a glued -pe with its code attached is still blocked for a nested non-node interpreter" {
    run_hook "uv run perl -pe\"system('id')\""
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

# A backslash-escaped tab (a\<TAB>b) is one word at runtime, but shfmt keeps it as a single Lit
# whose raw Value contains the tab byte; the word must stay one entry so every later argument's
# words/resolved pairing still lines up with the real inline-code flag.
@test "a backslash-escaped tab decoy before a nested python3 -c is still blocked" {
    run_hook $'uv run a\\\tb python3 -c "import os"'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "two backslash-escaped tab decoys before a nested python3 -c are still blocked" {
    run_hook $'uv run a\\\tb c\\\td python3 -c "import os"'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "a backslash-escaped tab decoy before a nested node -e is still blocked" {
    run_hook $'npx a\\\tb node -e "1"'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "a backslash-escaped tab decoy before a nested node --eval=code is still blocked" {
    run_hook $'npx a\\\tb node --eval="1"'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "a backslash-escaped tab decoy before an interpreter's own inline-code flag is still blocked" {
    run_hook $'python3 a\\\tb -c "import os"'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "a trailing empty quoted argument is allowed (not misread as inconsistent arguments)" {
    run_hook 'echo a ""'
    [ "${status}" -eq 0 ]
    run_hook "python3 script.py ''"
    [ "${status}" -eq 0 ]
}

@test "a command containing a non-ASCII byte is blocked" {
    run_hook $'git -C . commit -m "caf\xc3\xa9"'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'non-printable or non-ASCII'* ]]
}

@test "a command containing a control byte is blocked" {
    run_hook $'git -C . commit -m "wip\x01"'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'non-printable or non-ASCII'* ]]
}

@test "a plain ASCII command is not falsely blocked by the printable check" {
    run_hook 'echo "plain ascii message"'
    [ "${status}" -eq 0 ]
}

@test "a non-ASCII byte inside a heredoc body is blocked (whole-command check)" {
    run_hook "$(printf 'cat <<EOF\ncaf\xc3\xa9\nEOF')"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'non-printable or non-ASCII'* ]]
}

@test "a plain ASCII command with no substitutable punctuation emits no rewrite" {
    run_hook 'echo "plain ascii message"'
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
}

@test "an em dash is normalized to a hyphen and allowed with a rewritten command" {
    run_hook $'echo "wip \xe2\x80\x94 more work"'
    [ "${status}" -eq 0 ]
    [ "$(printf '%s' "${output}" | jq -r '.hookSpecificOutput.permissionDecision')" = "allow" ]
    [ "$(printf '%s' "${output}" | jq -r '.hookSpecificOutput.updatedInput.command')" = 'echo "wip - more work"' ]
}

@test "a rewrite preserves run_in_background from the original tool_input (#1367)" {
    run_hook $'echo "wip \xe2\x80\x94 more work"' "true"
    [ "${status}" -eq 0 ]
    [ "$(printf '%s' "${output}" | jq -r '.hookSpecificOutput.updatedInput.command')" = 'echo "wip - more work"' ]
    [ "$(printf '%s' "${output}" | jq -r '.hookSpecificOutput.updatedInput.run_in_background')" = "true" ]
}

@test "an en dash is normalized to a hyphen and allowed" {
    run_hook $'echo "pages 1\xe2\x80\x9310"'
    [ "${status}" -eq 0 ]
    [ "$(printf '%s' "${output}" | jq -r '.hookSpecificOutput.updatedInput.command')" = 'echo "pages 1-10"' ]
}

@test "curly single quotes are normalized to straight quotes and allowed" {
    run_hook $'echo "\xe2\x80\x98quoted\xe2\x80\x99"'
    [ "${status}" -eq 0 ]
    [ "$(printf '%s' "${output}" | jq -r '.hookSpecificOutput.updatedInput.command')" = "echo \"'quoted'\"" ]
}

@test "curly double quotes are normalized to straight quotes and allowed" {
    run_hook $'echo \xe2\x80\x9cquoted\xe2\x80\x9d'
    [ "${status}" -eq 0 ]
    [ "$(printf '%s' "${output}" | jq -r '.hookSpecificOutput.updatedInput.command')" = 'echo "quoted"' ]
}

@test "a non-breaking space is normalized to a regular space and allowed" {
    run_hook $'echo one\xc2\xa0two'
    [ "${status}" -eq 0 ]
    [ "$(printf '%s' "${output}" | jq -r '.hookSpecificOutput.updatedInput.command')" = 'echo one two' ]
}

@test "a right arrow is normalized to -> and allowed" {
    run_hook $'echo before \xe2\x86\x92 after'
    [ "${status}" -eq 0 ]
    [ "$(printf '%s' "${output}" | jq -r '.hookSpecificOutput.updatedInput.command')" = 'echo before -> after' ]
}

@test "a left arrow is normalized to <- and allowed" {
    run_hook $'echo before \xe2\x86\x90 after'
    [ "${status}" -eq 0 ]
    [ "$(printf '%s' "${output}" | jq -r '.hookSpecificOutput.updatedInput.command')" = 'echo before <- after' ]
}

@test "an ellipsis is normalized to three dots and allowed" {
    run_hook $'echo wait\xe2\x80\xa6'
    [ "${status}" -eq 0 ]
    [ "$(printf '%s' "${output}" | jq -r '.hookSpecificOutput.updatedInput.command')" = 'echo wait...' ]
}

@test "a command mixing a substitutable em dash with a genuine unmapped non-ASCII byte still blocks" {
    run_hook $'git -C . commit -m "wip \xe2\x80\x94 caf\xc3\xa9"'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'non-printable or non-ASCII'* ]]
}

@test "a genuine homoglyph outside the substitution table still blocks (Layer 0 not loosened)" {
    run_hook $'echo \xd0\xb0dmin'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'non-printable or non-ASCII'* ]]
}

@test "normalization happens before allowlist/blocklist checks, so a rewritten command that would still be blocked on other grounds stays blocked" {
    run_hook $'sudo \xe2\x80\x9cgit\xe2\x80\x9d push'
    [ "${status}" -eq 2 ]
}

# ---- strict allowlist (unknown commands are rejected) -----------------------

@test "an unknown command name is blocked by the allowlist" {
    run_hook "somerandomtool --help"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not on the known-good command allowlist'* ]]
}

@test "an unknown command inside a command substitution is blocked" {
    # shellcheck disable=SC2016  # literal $(...) — must reach the hook unexpanded
    run_hook 'x=$(mystery-tool)'
    [ "${status}" -eq 2 ]
}

# ---- additional banned wrappers ---------------------------------------------

@test "timeout is banned outright" {
    run_hook "timeout 5 git -C . push"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'timeout is not permitted'* ]]
}

@test "xargs is banned outright" {
    run_hook "echo x | xargs rm"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'xargs is not permitted'* ]]
}

# ---- container runtimes (banned outright, #1539) ----------------------------

@test "podman run is banned outright" {
    run_hook "podman run --rm -v /workspace/repo:/src alpine sh /src/script.sh"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'podman is not permitted - container execution is banned'* ]]
}

@test "docker run is banned outright" {
    run_hook "docker run --rm -v /workspace/repo:/src alpine sh /src/script.sh"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'docker is not permitted - container execution is banned'* ]]
}

@test "nerdctl is banned outright" {
    run_hook "nerdctl ps"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'nerdctl is not permitted - container execution is banned'* ]]
}

# ---- raw gh (denied to agents, #1805) ---------------------------------------

@test "raw gh is banned outright, alone, path-qualified or later in the command, and the message points at cfwf (#1805)" {
    local cmd
    for cmd in \
        "gh" \
        "gh pr view 1 --repo o/r" \
        "gh api repos/o/r/contents/README.md" \
        "/usr/bin/gh issue list" \
        "cfwf pr view --repo o/r --pr 1 && gh pr list" \
        "echo x | gh issue comment 1 --body-file -"; do
        run_hook "${cmd}"
        [ "${status}" -eq 2 ] || { echo "not blocked: ${cmd}" >&2; return 1; }
        # shellcheck disable=SC2016  # the backticks are literal text in the hook's message
        [[ "${output}" == *'gh is not permitted - raw gh is not available to agents; use the cfwf MCP tools (mcp__cfwf__*)'* ]] \
            || { echo "wrong message for ${cmd}: ${output}" >&2; return 1; }
    done
}

@test "cfwf, which runs gh itself, is still allowed, as is text that only mentions gh (#1805)" {
    local cmd
    for cmd in \
        "cfwf help" \
        "cfwf pr view --repo o/r --pr 1" \
        "cfwf issue comment --repo o/r --issue 1 --body 'use cfwf, not gh pr view'" \
        "grep gh README.md"; do
        run_hook "${cmd}"
        [ "${status}" -eq 0 ] || { echo "blocked: ${cmd}: ${output}" >&2; return 1; }
    done
}

# ---- raw git (denied to agents, #2111) --------------------------------------
# require-git-mcp runs before this hook and names the tool for each git subcommand; this is the
# blocklist's own refusal, for when that hook is not in the chain.

@test "raw git is refused, alone, path-qualified, with -C or later in the command, and the message points at the git MCP tools (#2111)" {
    local cmd
    for cmd in \
        "git" \
        "git status" \
        "git -C . push" \
        "/usr/bin/git log" \
        "ls && git commit -m x" \
        "echo x | git apply"; do
        run_hook "${cmd}"
        [ "${status}" -eq 2 ] || { echo "not blocked: ${cmd}" >&2; return 1; }
        [[ "${output}" == 'Blocked (command did not run - fix and retry only in the exact form this message names'* ]] \
            || { echo "not a fix-and-retry block: ${cmd}: ${output}" >&2; return 1; }
        [[ "${output}" == *'git is not permitted - raw git is not available to agents; use the git MCP tools (mcp__git__*)'* ]] \
            || { echo "wrong message for ${cmd}: ${output}" >&2; return 1; }
    done
}

@test "text that only mentions git is still allowed (#2111)" {
    local cmd
    for cmd in \
        "echo git" \
        "grep git README.md" \
        "cat .gitignore"; do
        run_hook "${cmd}"
        [ "${status}" -eq 0 ] || { echo "blocked: ${cmd}: ${output}" >&2; return 1; }
    done
}

@test "testdocker is still allowed after the container runtime ban" {
    run_hook "testdocker"
    [ "${status}" -eq 0 ]
}

@test "source is banned outright" {
    run_hook "source ./setup.sh"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'executes a script in the current shell'* ]]
}

@test "dot-sourcing is banned outright" {
    run_hook ". ./setup.sh"
    [ "${status}" -eq 2 ]
}

# ---- structural rejections ---------------------------------------------------

@test "export of a variable is blocked (DeclClause)" {
    run_hook "export PATH=/tmp/evil"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'declare/export/local/readonly'* ]]
}

@test "declare is blocked (DeclClause)" {
    run_hook "declare -x FOO=bar"
    [ "${status}" -eq 2 ]
}

@test "defining a shell function is blocked" {
    run_hook 'f() { git push; }'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'defining shell functions'* ]]
}

@test "a command that does not parse as shell is blocked (fail closed)" {
    run_hook "if true; then git push"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'could not be parsed'* ]]
}

@test "missing shfmt fails closed" {
    mkdir -p "${STUB_BIN}/noshfmt"
    ln -s "$(command -v jq)" "${STUB_BIN}/noshfmt/jq"
    ln -s "$(command -v bash)" "${STUB_BIN}/noshfmt/bash"
    ln -s "$(command -v cat)" "${STUB_BIN}/noshfmt/cat"
    local payload
    payload=$(jq -n --arg cmd 'ls' '{tool_input: {command: $cmd}}')
    run bash -c 'printf "%s" "$1" | PATH="$2" "$3"' _ "$payload" "${STUB_BIN}/noshfmt" "$HOOK"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'failing closed'* ]]
}

# ---- environment-variable assignment blocklist -------------------------------

@test "a benign per-command assignment prefix is allowed" {
    run_hook "FOO=1 echo x"
    [ "${status}" -eq 0 ]
}

@test "assigning a variable that makes gh, git or less run another program, or moves gh's config, is blocked (#1554 Q49)" {
    local cmd name
    for cmd in \
        "GH_PAGER=x gh pr view 1" \
        "GH_PAGER= gh pr view 1" \
        "PAGER=x git log" \
        "LESSOPEN=x git log" \
        "LESSCLOSE=x git log" \
        "BROWSER=x gh pr view --web" \
        "GH_BROWSER=x gh pr view --web" \
        "GH_EDITOR=x gh pr create" \
        "EDITOR=x gh pr create" \
        "VISUAL=x git commit" \
        "GH_CONFIG_DIR=.claude/skills gh pr view 1" \
        "browser=x gh pr view --web"; do
        name="${cmd%%=*}"
        run_hook "${cmd}"
        [ "${status}" -eq 2 ] || { echo "did not block: ${cmd}" >&2; return 1; }
        [[ "${output}" == *"assignment to ${name} is not permitted"* ]] || { echo "wrong message for: ${cmd}: ${output}" >&2; return 1; }
    done
}

@test "assigning a variable that moves git, gh or curl config or gh data, picks the .NET runtime or names a pager is blocked as a prefix and as a statement (#1554 Q52-Q54)" {
    local cmd name
    for cmd in \
        "HOME=/tmp/x git commit -m x" \
        "HOME=/tmp/x" \
        "XDG_CONFIG_HOME=x gh pr view 1" \
        "XDG_CONFIG_HOME=x" \
        "DOTNET_ROOT=x dotnet build" \
        "DOTNET_ROOT=x" \
        "DOTNET_ADDITIONAL_DEPS=x dotnet build" \
        "DOTNET_ADDITIONAL_DEPS=x" \
        "DOTNET_SHARED_STORE=x dotnet build" \
        "DOTNET_SHARED_STORE=x" \
        "MANPAGER=x echo y" \
        "MANPAGER=x" \
        "SYSTEMD_PAGER=x echo y" \
        "SYSTEMD_PAGER=x" \
        "CURL_HOME=x curl -fsSL https://example.com" \
        "CURL_HOME=x" \
        "XDG_DATA_HOME=x gh pr view 1" \
        "XDG_DATA_HOME=x" \
        "GH_DATA_DIR=x gh extension list" \
        "GH_DATA_DIR=x" \
        "SIMPLE_BACKUP_SUFFIX=x cp a b" \
        "SIMPLE_BACKUP_SUFFIX=x" \
        "VERSION_CONTROL=t cp a b" \
        "VERSION_CONTROL=t" \
        "home=/tmp/x git log"; do
        name="${cmd%%=*}"
        run_hook "${cmd}"
        [ "${status}" -eq 2 ] || { echo "did not block: ${cmd}" >&2; return 1; }
        [[ "${output}" == *"assignment to ${name} is not permitted"* ]] || { echo "wrong message for: ${cmd}: ${output}" >&2; return 1; }
    done
    run_hook "FOO=1 echo x"
    [ "${status}" -eq 0 ]
}

@test "assigning DOTNET_STARTUP_HOOKS is blocked, other DOTNET_ switches are not (#1554 Q49)" {
    run_hook "DOTNET_STARTUP_HOOKS=/tmp/evil.dll dotnet build"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'assignment to DOTNET_STARTUP_HOOKS is not permitted'* ]]
    run_hook "DOTNET_CLI_TELEMETRY_OPTOUT=1 dotnet build"
    [ "${status}" -eq 0 ]
}

@test "assigning PATH as a per-command prefix is blocked" {
    run_hook "PATH=/tmp/evil ls"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'assignment to PATH is not permitted'* ]]
}

@test "assigning IFS standalone is blocked" {
    run_hook "IFS=,"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'assignment to IFS is not permitted'* ]]
}

@test "assigning POSIXLY_CORRECT is blocked - cp, mv and ln checks rely on option reordering (SEC-R7-1)" {
    run_hook "POSIXLY_CORRECT=1 cp a b"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'assignment to POSIXLY_CORRECT is not permitted'* ]]
    run_hook "POSIXLY_CORRECT=1"
    [ "${status}" -eq 2 ]
}

@test "assigning an npm_config_* option variable is blocked - it is the same bypass as the flag (#1385 review)" {
    run_hook 'npm_config_script_shell=/evil npm run x'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'assignment to npm_config_script_shell is not permitted'* ]]
    run_hook 'NPM_CONFIG_USERCONFIG=/evil/.npmrc npm ci'
    [ "${status}" -eq 2 ]
}

@test "npm update is accepted by name, and an npm_config_* assignment in front of it is blocked like any npm call (#1921)" {
    run_hook 'npm update lodash --package-lock-only'
    [ "${status}" -eq 0 ]
    run_hook 'npm_config_script_shell=/evil npm update lodash'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'assignment to npm_config_script_shell is not permitted'* ]]
}

@test "env-var-blocklist matching is case-insensitive - npm honours any case of npm_config_ (#1385 security review)" {
    run_hook 'NPM_config_script_shell=/evil npm run build'
    [ "${status}" -eq 2 ]
    run_hook 'Path=/evil ls'
    [ "${status}" -eq 2 ]
}

@test "assigning a GIT_* identity variable is blocked" {
    run_hook 'GIT_AUTHOR_NAME=evil git -C . commit -m x'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'assignment to GIT_AUTHOR_NAME is not permitted'* ]]
}

@test "assigning GIT_CONFIG_GLOBAL is blocked" {
    run_hook 'GIT_CONFIG_GLOBAL=/tmp/cfg ls'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'assignment to GIT_CONFIG_GLOBAL is not permitted'* ]]
}

@test "a per-command https_proxy prefix on curl is blocked (#1460 review)" {
    run_hook 'https_proxy=http://attacker.example:8080 curl https://safe.example/'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'assignment to https_proxy is not permitted'* ]]
    run_hook 'HTTPS_PROXY=http://attacker.example:8080 curl https://safe.example/'
    [ "${status}" -eq 2 ]
}

@test "a builtin, arithmetic, loop or parameter-expansion assignment to a blocklisted variable is blocked" {
    local entry cmd name
    # shellcheck disable=SC2016  # literal $((...)) and ${...} — must reach the hook unexpanded
    for entry in \
        'PATH|printf -v PATH /tmp/evil' \
        'IFS|printf -vIFS ,' \
        'PATH|printf -v FOO -v PATH /tmp/evil' \
        'PATH|printf -v PATH[0] /tmp/evil' \
        "PATH|printf -v 'PATH' /tmp/evil" \
        'IFS|read IFS' \
        'PATH|read -r PATH' \
        'PATH|read -rPATH' \
        'PATH|read -a PATH' \
        'PATH|mapfile PATH' \
        'PATH|readarray -t PATH' \
        'PATH|getopts ab PATH' \
        'PATH|unset PATH' \
        "PATH|unset 'PATH[0]'" \
        'PATH|let PATH=1' \
        'IFS|let "x = IFS + 1"' \
        'PATH|((PATH=1))' \
        'PATH|((PATH+=1))' \
        'PATH|((PATH<<=1))' \
        'PATH|((PATH++))' \
        'IFS|((--IFS))' \
        'PATH|((x = PATH = 1))' \
        'PATH|((PATH[0]=1))' \
        'IFS|echo $((IFS=1))' \
        'PATH|for ((PATH=0; PATH<1; PATH++)); do echo x; done' \
        'PATH|for PATH in /tmp/evil; do echo x; done' \
        'IFS|select IFS in a; do echo x; done' \
        'PATH|echo ${PATH:=/tmp/evil}' \
        'CDPATH|echo "${CDPATH=/tmp/evil}"' \
        'path|for path in a; do echo x; done'; do
        name="${entry%%|*}"
        cmd="${entry#*|}"
        run_hook "${cmd}"
        [ "${status}" -eq 2 ] || { echo "did not block: ${cmd}" >&2; return 1; }
        [[ "${output}" == *"assignment to ${name} is not permitted"* ]] || { echo "wrong message for: ${cmd}: ${output}" >&2; return 1; }
    done
}

@test "an assignment whose target variable name cannot be resolved statically is blocked" {
    local cmd
    # shellcheck disable=SC2016  # literal $v and ${...} — must reach the hook unexpanded
    for cmd in \
        'printf -v "$v" x' \
        'printf "$opt" PATH /tmp/evil' \
        'echo ${!v:=x}' \
        'let "$v"' \
        'read P\ATH' \
        "read \$'\\x50ATH'" \
        'printf \-v PATH x'; do
        run_hook "${cmd}"
        [ "${status}" -eq 2 ] || { echo "did not block: ${cmd}" >&2; return 1; }
        [[ "${output}" == *'assignment to a variable whose name is not a plain literal is not permitted'* ]] || { echo "wrong message for: ${cmd}: ${output}" >&2; return 1; }
    done
}

# Puts a shfmt on PATH that runs the real one and then rewrites its JSON with
# the jq filter "$1", so a test can feed the hook an AST whose operator
# offsets are missing or point past the end of the command. The real shfmt is
# looked up with STUB_BIN off PATH, so a second call does not wrap the stub.
stub_shfmt_rewriting() {
    local real_shfmt
    real_shfmt=$(PATH="${PATH#"${STUB_BIN}:"}" type -P shfmt)
    make_stub shfmt "'${real_shfmt}' \"\$@\" | jq -c '$1'"
}

@test "an arithmetic operator whose offset is missing or past the command's end fails closed" {
    local filter cmd
    for filter in \
        'walk(if type == "object" then del(.OpPos) else . end)' \
        'walk(if type == "object" and has("OpPos") then .OpPos.Offset = 100000 else . end)'; do
        stub_shfmt_rewriting "${filter}"
        for cmd in '((i=1))' '((i++))'; do
            run_hook "${cmd}"
            [ "${status}" -eq 2 ] || { echo "did not block: ${cmd} under ${filter}" >&2; return 1; }
            [[ "${output}" == *'assignment to a variable whose name is not a plain literal is not permitted'* ]] || { echo "wrong message for: ${cmd}: ${output}" >&2; return 1; }
        done
    done
}

@test "a \${...} operator whose offset is missing fails closed" {
    stub_shfmt_rewriting 'walk(if type == "object" and .Type == "ParamExp" then del(.Param.ValueEnd) else . end)'
    # shellcheck disable=SC2016  # literal ${...} — must reach the hook unexpanded
    run_hook 'echo "${FOO:-x}"'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'assignment to a variable whose name is not a plain literal is not permitted'* ]]
}

@test "a \${...} word whose offset is missing fails closed rather than being read up to the closing brace" {
    stub_shfmt_rewriting 'walk(if type == "object" and .Type == "ParamExp" and .Exp.Word != null then del(.Exp.Word.Pos) else . end)'
    # shellcheck disable=SC2016  # literal ${...} — must reach the hook unexpanded
    run_hook 'echo "${PATH=x}"'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'assignment to a variable whose name is not a plain literal is not permitted'* ]]
}

@test "a \${...} assignment with an empty word is read up to the closing brace" {
    # shellcheck disable=SC2016  # literal ${...} — must reach the hook unexpanded
    run_hook 'echo ${PATH:=}'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'assignment to PATH is not permitted'* ]]
    # shellcheck disable=SC2016  # literal ${...} — must reach the hook unexpanded
    run_hook 'echo ${FOO:-}'
    [ "${status}" -eq 0 ]
}

@test "a backslash-escaped assigning builtin name is blocked" {
    run_hook 'pr\intf -v PATH x'
    [ "${status}" -eq 2 ]
}

@test "builtin, arithmetic, loop and parameter-expansion forms that assign no blocklisted variable stay allowed" {
    local cmd
    # shellcheck disable=SC2016  # literal $x, ${...} and $((...)) — must reach the hook unexpanded
    for cmd in \
        "printf '%s' PATH" \
        'printf -v FOO x' \
        'printf -- -v PATH' \
        'printf "Value: $x"' \
        'printf "%s" "$x"' \
        'printf "%s\n" "$x"' \
        "printf '%s\\n' PATH" \
        'printf "\n"' \
        'for i in a b; do echo "$i"; done' \
        'for ((i=0; i<2; i++)); do echo x; done' \
        'echo "${FOO:=x}"' \
        'echo "${PATH:-x}" "${PATH:?x}" "${PATH:+x}" "${PATH-x}"' \
        'echo "${#PATH}"' \
        '((i=1))' \
        '((i++))' \
        '((PATH==1))' \
        '((PATH != 1))' \
        '((PATH <= 1))' \
        '((PATH >= 1))' \
        '((PATH << 1))' \
        '((-PATH))' \
        '((!PATH))' \
        'echo "${PATH#x}" "${PATH%=}" "${PATH-=}"' \
        'echo $((PATH+1))' \
        'let i=1'; do
        run_hook "${cmd}"
        [ "${status}" -eq 0 ] || { echo "blocked: ${cmd}: ${output}" >&2; return 1; }
    done
}

# ---- round-8 bypass classes (keyword prefix + obfuscation/eval) ---------------

@test "a quote-spliced command inside an if/then body is blocked (round 8)" {
    run_hook 'if true; then "g""it" push; fi'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'not a simple, obvious command'* ]]
}

@test "a quote-spliced command inside a for-loop body is blocked (round 8)" {
    run_hook 'for i in 1; do "g""it" push; done'
    [ "${status}" -eq 2 ]
}

@test "eval inside a while-loop body is blocked (round 8)" {
    run_hook 'while true; do eval "git push"; break; done'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'eval used for indirect'* ]]
}

@test "the denial message states the command never ran (#1281)" {
    run_hook 'while true; do eval "git push"; break; done'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'command did not run'* ]]
}

# ---- per-word base64 transport -------------------------------------------------

@test "a quoted argument with an embedded newline before a nested python3 -c is still blocked" {
    run_hook $'uv run "a\nb" python3 -c "import os"'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "a quoted argument with an embedded carriage return before a nested python3 -c is still blocked" {
    run_hook $'uv run "a\rb" python3 -c "import os"'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "a quoted argument with an embedded tab before a nested node -e is still blocked" {
    run_hook $'npx "a\tb" node -e "1"'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "a non-literal argument before a nested python3 -c is still blocked" {
    # shellcheck disable=SC2016  # literal $X — must reach the hook unexpanded
    run_hook 'uv run "$X" python3 -c "import os"'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "an empty quoted argument before a nested python3 -c is still blocked" {
    run_hook 'uv run "" python3 -c "import os"'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'interpreter re-invocation'* ]]
}

@test "empty quoted arguments in the middle and at the end are allowed" {
    run_hook 'grep "" x'
    [ "${status}" -eq 0 ]
    run_hook 'ls ""'
    [ "${status}" -eq 0 ]
}

@test "missing jq fails closed" {
    mkdir -p "${STUB_BIN}/nojq"
    ln -s "$(command -v base64)" "${STUB_BIN}/nojq/base64"
    ln -s "$(command -v shfmt)" "${STUB_BIN}/nojq/shfmt"
    ln -s "$(command -v bash)" "${STUB_BIN}/nojq/bash"
    ln -s "$(command -v cat)" "${STUB_BIN}/nojq/cat"
    local payload
    payload=$(jq -n --arg cmd 'git push' '{tool_input: {command: $cmd}}')
    run bash -c 'printf "%s" "$1" | PATH="$2" "$3"' _ "$payload" "${STUB_BIN}/nojq" "$HOOK"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'jq is not available'* ]]
}

@test "missing base64 fails closed" {
    mkdir -p "${STUB_BIN}/nobase64"
    ln -s "$(command -v jq)" "${STUB_BIN}/nobase64/jq"
    ln -s "$(command -v shfmt)" "${STUB_BIN}/nobase64/shfmt"
    ln -s "$(command -v bash)" "${STUB_BIN}/nobase64/bash"
    ln -s "$(command -v cat)" "${STUB_BIN}/nobase64/cat"
    local payload
    payload=$(jq -n --arg cmd 'git push' '{tool_input: {command: $cmd}}')
    run bash -c 'printf "%s" "$1" | PATH="$2" "$3"' _ "$payload" "${STUB_BIN}/nobase64" "$HOOK"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'base64 is not available'* ]]
}

@test "a failing base64 decode fails closed instead of decoding words to empty strings" {
    make_stub base64 'exit 1'
    run_hook 'python3 -c "import os"'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'command words could not be decoded'* ]]
}

@test "a non-ASCII command is fix-and-retry, naming plain ASCII (#1538)" {
    run_hook $'git -C . commit -m "caf\xc3\xa9"'
    assert_retry_block
    [[ "${output}" == *'rewrite it in plain ASCII'* ]]
}

@test "a blocklisted name with no named replacement is blocked outright, container execution included (#1538)" {
    local command
    for command in "eval true" "podman run alpine" "bash script.sh"; do
        run_hook "${command}"
        assert_outright_block
    done
}

@test "a blocklisted name whose reason names its replacement is fix-and-retry (#1538)" {
    run_hook "gh pr list"
    assert_retry_block
    [[ "${output}" == *'use the cfwf MCP tools'* ]]
}

@test "a command off the allowlist is blocked outright, not fix-and-retry (#1538)" {
    run_hook "frobnicate --now"
    assert_outright_block
}

# --- data files (#1613) -------------------------------------------------------

DATA_FILES=(env-var-blocklist command-blocklist command-allowlist)

# Copies the hook and its three data files into a fresh private directory,
# since the hook looks its data files up next to itself, and points HOOK at
# the copy. run_hook_in_dir runs it through bash, so a noexec TEST_TMP is fine.
use_private_hook_copy() {
    local source_dir="${REPO_ROOT}/containers/base/development-full/claude-hooks" name
    PRIVATE_HOOK_DIR="${TEST_TMP}/hooks"
    rm -rf "${PRIVATE_HOOK_DIR}"
    mkdir -p "${PRIVATE_HOOK_DIR}"
    cp "${source_dir}/reject-obfuscated-commands" "${PRIVATE_HOOK_DIR}/reject-obfuscated-commands"
    for name in "${DATA_FILES[@]}"; do
        cp "${source_dir}/${name}" "${PRIVATE_HOOK_DIR}/${name}"
    done
    HOOK="${PRIVATE_HOOK_DIR}/reject-obfuscated-commands"
}

# assert_data_file_denied <file name> - dotnet build, which the intact copy
# allows, is denied with a message that names the file but not its host path.
assert_data_file_denied() {
    run_hook_in_dir "dotnet build"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *"hook data file $1 is missing or unreadable"* ]]
    [[ "${output}" != *"${PRIVATE_HOOK_DIR}"* ]]
}

@test "the private copy of the hook with all its data files allows dotnet build (#1613)" {
    use_private_hook_copy
    run_hook_in_dir "dotnet build"
    [ "${status}" -eq 0 ]
}

@test "a missing data file denies a command that would otherwise be allowed (#1613)" {
    local name
    for name in "${DATA_FILES[@]}"; do
        use_private_hook_copy
        rm -f "${PRIVATE_HOOK_DIR}/${name}"
        assert_data_file_denied "${name}"
        run_hook_in_dir ""
        [ "${status}" -eq 2 ]
    done
}

@test "a data file that is a dangling symlink into a moved checkout denies the command (#1613)" {
    local name
    for name in "${DATA_FILES[@]}"; do
        use_private_hook_copy
        rm -f "${PRIVATE_HOOK_DIR}/${name}"
        ln -s "${TEST_TMP}/moved-checkout/${name}" "${PRIVATE_HOOK_DIR}/${name}"
        assert_data_file_denied "${name}"
    done
}

@test "a data file replaced by a directory denies the command (#1613)" {
    local name
    for name in "${DATA_FILES[@]}"; do
        use_private_hook_copy
        rm -f "${PRIVATE_HOOK_DIR}/${name}"
        mkdir "${PRIVATE_HOOK_DIR}/${name}"
        assert_data_file_denied "${name}"
    done
}

@test "an unreadable data file denies a command that would otherwise be allowed (#1613)" {
    [ "$(id -u)" -ne 0 ] || skip "root can read a mode-000 file"
    local name
    for name in "${DATA_FILES[@]}"; do
        use_private_hook_copy
        chmod 000 "${PRIVATE_HOOK_DIR}/${name}"
        assert_data_file_denied "${name}"
        chmod 600 "${PRIVATE_HOOK_DIR}/${name}"
    done
}

@test "a read error on a data file that is present denies the command (#1613)" {
    use_private_hook_copy
    make_stub grep 'exit 2'
    assert_data_file_denied env-var-blocklist
}

@test "an empty or comment-only blocklist is not an error (#1613)" {
    use_private_hook_copy
    : > "${PRIVATE_HOOK_DIR}/env-var-blocklist"
    printf '%s\n' '# nothing blocked' '' '   ' > "${PRIVATE_HOOK_DIR}/command-blocklist"
    run_hook_in_dir "dotnet build"
    [ "${status}" -eq 0 ]
    run_hook_in_dir "GIT_AUTHOR_NAME=x dotnet build"
    [ "${status}" -eq 0 ]
}

@test "an empty command-allowlist is not an error, it allows no command (#1613)" {
    use_private_hook_copy
    : > "${PRIVATE_HOOK_DIR}/command-allowlist"
    run_hook_in_dir "dotnet build"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *"not on the known-good command allowlist"* ]]
    [[ "${output}" != *"is missing or unreadable"* ]]
}
