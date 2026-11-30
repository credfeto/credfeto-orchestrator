#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped

load test_helper

HOOK="${REPO_ROOT}/containers/base/development-full/claude-hooks/block-git-worktree"

setup() {
    setup_isolated_env
}

teardown() {
    cleanup_stubs
}

# Pipes a raw Claude Code PreToolUse hook payload into the hook under test.
# status 0 = allowed, 2 = blocked (matches the hook's own contract).
run_hook_payload() {
    local payload="$1"
    run bash -c 'printf "%s" "$1" | "$2"' _ "$payload" "$HOOK"
}

# Pipes a Claude Code PreToolUse hook payload for the given Bash command into
# the hook under test.
run_hook() {
    local command="$1"
    local payload
    payload=$(jq -n --arg cmd "$command" '{tool_input: {command: $cmd}}')
    run_hook_payload "$payload"
}

# Pipes a Claude Code PreToolUse hook payload for the native EnterWorktree
# tool into the hook under test - name/path are omitted from tool_input
# entirely when not given (not passed as empty strings), matching how the
# real tool call payload looks.
run_hook_enter_worktree() {
    local name="$1" path="$2"
    local payload
    payload=$(jq -n --arg name "$name" --arg path "$path" \
        '{tool_name: "EnterWorktree", tool_input: ((if $name != "" then {name: $name} else {} end) + (if $path != "" then {path: $path} else {} end))}')
    run_hook_payload "$payload"
}

@test "git worktree add is blocked" {
    run_hook "git worktree add ../foo -b feature/x"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'git worktree add is prohibited'* ]]
}

@test "git -C . worktree add is blocked" {
    run_hook "git -C . worktree add ../foo -b feature/x"
    [ "${status}" -eq 2 ]
}

@test "-c flags before -C are still checked for worktree add" {
    run_hook "git -c core.pager=cat -C . worktree add ../foo"
    [ "${status}" -eq 2 ]
}

@test "--config-env in both spellings before -C is still checked for worktree add" {
    run_hook "git --config-env core.pager=PAGER -C . worktree add ../foo"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'git worktree add is prohibited'* ]]
    run_hook "git --config-env=core.pager=PAGER -C . worktree add ../foo"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'git worktree add is prohibited'* ]]
}

@test "git worktree remove is allowed" {
    run_hook "git worktree remove ../foo"
    [ "${status}" -eq 0 ]
}

@test "git worktree list is allowed" {
    run_hook "git worktree list"
    [ "${status}" -eq 0 ]
}

@test "git worktree prune is allowed" {
    run_hook "git worktree prune"
    [ "${status}" -eq 0 ]
}

@test "git worktree lock is allowed" {
    run_hook "git worktree lock ../foo"
    [ "${status}" -eq 0 ]
}

@test "git worktree unlock is allowed" {
    run_hook "git worktree unlock ../foo"
    [ "${status}" -eq 0 ]
}

@test "git worktree move is blocked" {
    run_hook "git worktree move ../foo ../bar"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'git worktree move is prohibited'* ]]
}

@test "git worktree move with a double-quoted subcommand is blocked" {
    run_hook 'git -C . worktree "move" a b'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'git worktree move is prohibited'* ]]
}

@test "git worktree move with a single-quoted subcommand is blocked" {
    run_hook "git worktree 'move' a b"
    [ "${status}" -eq 2 ]
}

@test "git -C . worktree add with a double-quoted subcommand is blocked" {
    run_hook 'git -C . worktree "add" x'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'git worktree add is prohibited'* ]]
}

@test "git worktree add with a single-quoted subcommand is blocked" {
    run_hook "git worktree 'add' x"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'git worktree add is prohibited'* ]]
}

@test "git worktree add with no further arguments is blocked" {
    run_hook "git worktree add"
    [ "${status}" -eq 2 ]
}

@test "a double-quoted worktree word ahead of add is blocked" {
    run_hook 'git -C . "worktree" add x'
    [ "${status}" -eq 2 ]
}

@test "a double-quoted git command name running worktree add is blocked" {
    run_hook '"git" worktree add x'
    [ "${status}" -eq 2 ]
}

@test "git worktree list with a quoted subcommand is allowed" {
    run_hook 'git worktree "list"'
    [ "${status}" -eq 0 ]
}

@test "a double-quoted subcommand containing an expansion stays opaque" {
    # shellcheck disable=SC2016  # literal $x — must reach the hook unexpanded
    run_hook 'git worktree "a$x" ../foo'
    [ "${status}" -eq 0 ]
}

@test "an ANSI-C quoted subcommand stays opaque (reject-obfuscated-commands blocks it upstream)" {
    run_hook "git worktree \$'add' ../foo"
    [ "${status}" -eq 0 ]
}

@test "git worktree repair is allowed" {
    run_hook "git worktree repair"
    [ "${status}" -eq 0 ]
}

@test "git worktree with no subcommand is allowed" {
    run_hook "git worktree"
    [ "${status}" -eq 0 ]
}

@test "a normal git -C . push is allowed" {
    run_hook "git -C . push"
    [ "${status}" -eq 0 ]
}

@test "a normal bare git push (not this hook's concern) is allowed" {
    run_hook "git push"
    [ "${status}" -eq 0 ]
}

@test "git alone with no subcommand is allowed" {
    run_hook "git"
    [ "${status}" -eq 0 ]
}

@test "a hardened invocation followed by a bare worktree add via && is blocked" {
    run_hook "git -C . status && git worktree add ../foo"
    [ "${status}" -eq 2 ]
}

@test "a hardened invocation followed by a bare worktree remove via && is allowed" {
    run_hook "git -C . status && git worktree remove ../foo"
    [ "${status}" -eq 0 ]
}

@test "a bare worktree add prefixed with sudo is blocked" {
    run_hook "sudo git worktree add ../foo"
    [ "${status}" -eq 2 ]
}

@test "a path-qualified git worktree add invocation is blocked" {
    run_hook "/usr/bin/git worktree add ../foo"
    [ "${status}" -eq 2 ]
}

@test "a command substitution invoking worktree add is blocked" {
    # shellcheck disable=SC2016  # literal $(...) — must reach the hook unexpanded
    run_hook 'x=$(git worktree add ../foo)'
    [ "${status}" -eq 2 ]
}

@test "an unrelated command mentioning the word worktree in an argument is allowed" {
    run_hook 'git -C . log --grep="worktree cleanup"'
    [ "${status}" -eq 0 ]
}

@test "a non-git command mentioning worktree add is allowed" {
    run_hook 'echo "please avoid git worktree add"'
    [ "${status}" -eq 0 ]
}

@test "eval wrapping a worktree add command is opaque to this hook (eval is already blocked upstream by enforce-git-policy)" {
    run_hook 'eval "git worktree add ../foo"'
    [ "${status}" -eq 0 ]
}

@test "a non-git command is allowed" {
    run_hook "ls -la"
    [ "${status}" -eq 0 ]
}

@test "heredoc body text that merely looks like a worktree add command is not blocked" {
    run_hook "$(printf 'cat <<EOF\ngit worktree add ../foo\nEOF')"
    [ "${status}" -eq 0 ]
}

@test "an obfuscated worktree add argument is opaque to this hook (reject-obfuscated-commands blocks it upstream)" {
    run_hook 'git "work""tree" add ../foo'
    [ "${status}" -eq 0 ]
}

@test "a backslash-escaped letter inside the worktree word is blocked" {
    run_hook 'git work\tree add x'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'git worktree add is prohibited'* ]]
}

@test "a backslash-escaped first letter of the worktree word is blocked" {
    run_hook 'git \worktree add x'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'git worktree add is prohibited'* ]]
}

@test "a backslash-escaped letter inside the add word is blocked" {
    run_hook 'git worktree a\dd x'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'git worktree add is prohibited'* ]]
}

@test "a backslash-escaped letter inside the git command name is blocked" {
    run_hook 'g\it worktree add x'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'git worktree add is prohibited'* ]]
}

@test "a backslash-escaped letter inside an allowed worktree subcommand is allowed" {
    run_hook 'git worktree li\st'
    [ "${status}" -eq 0 ]
}

@test "a backslash inside a double-quoted word is not decoded" {
    run_hook 'git worktree "a\dd" x'
    [ "${status}" -eq 0 ]
}

@test "a command that does not parse as shell is blocked (fail closed)" {
    run_hook "if true; then git worktree add"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'could not be parsed'* ]]
}

@test "the denial message states the command never ran (#1281)" {
    run_hook "git worktree add"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'command did not run'* ]]
}

# EnterWorktree - the native tool (#1322). No shell command string involved,
# so these exercise the tool_name dispatch branch directly instead of run_hook.

@test "EnterWorktree with no name or path is blocked (random-name create)" {
    run_hook_enter_worktree "" ""
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'EnterWorktree creates a new linked worktree'* ]]
}

@test "EnterWorktree with only a name is blocked (create)" {
    run_hook_enter_worktree "my-feature" ""
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'EnterWorktree creates a new linked worktree'* ]]
}

@test "EnterWorktree with only a path is allowed (entering an existing worktree)" {
    run_hook_enter_worktree "" "/repo/.claude/worktrees/my-feature"
    [ "${status}" -eq 0 ]
}

@test "EnterWorktree with an empty-string path is blocked" {
    run_hook_payload '{"tool_name":"EnterWorktree","tool_input":{"path":""}}'
    [ "${status}" -eq 2 ]
}

@test "EnterWorktree with both name and path set is blocked (malformed, fail closed)" {
    run_hook_enter_worktree "my-feature" "/repo/.claude/worktrees/my-feature"
    [ "${status}" -eq 2 ]
}

@test "EnterWorktree with name set to JSON false is blocked, not treated as absent" {
    run_hook_payload '{"tool_name":"EnterWorktree","tool_input":{"name":false,"path":"/repo/.claude/worktrees/x"}}'
    [ "${status}" -eq 2 ]
}

@test "EnterWorktree with a non-string (array) path is blocked, not treated as a valid path" {
    run_hook_payload '{"tool_name":"EnterWorktree","tool_input":{"path":["a","b","c"]}}'
    [ "${status}" -eq 2 ]
}

@test "EnterWorktree with a non-string (number) path is blocked" {
    run_hook_payload '{"tool_name":"EnterWorktree","tool_input":{"path":5}}'
    [ "${status}" -eq 2 ]
}

@test "EnterWorktree with a non-string (object) name is blocked" {
    run_hook_payload '{"tool_name":"EnterWorktree","tool_input":{"name":{"foo":"bar"},"path":"/repo/.claude/worktrees/x"}}'
    [ "${status}" -eq 2 ]
}

@test "a Bash call is unaffected by the EnterWorktree dispatch branch" {
    run_hook "git worktree list"
    [ "${status}" -eq 0 ]
}

@test "EnterWorktree with an explicit empty-string name is blocked, not treated as absent (#1324)" {
    run_hook_payload '{"tool_name":"EnterWorktree","tool_input":{"name":"","path":"/repo/.claude/worktrees/x"}}'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'EnterWorktree creates a new linked worktree'* ]]
}

# --- transport desync regressions (#1324) -----------------------------------

@test "an embedded tab byte inside a literal argument does not desync word positions" {
    # A backslash immediately followed by a real tab character escapes the
    # tab, so it stays part of a single unquoted literal word rather than
    # splitting it - the old tab-joined transport desynced on this exact
    # byte, shifting "worktree add" out of the position it checked and
    # silently allowing the command through.
    run_hook "$(printf 'git -c pager.log=cat\\\tx worktree add /tmp/attacker-worktree')"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'git worktree add is prohibited'* ]]
}

@test "a non-literal word ahead of worktree add does not desync word positions" {
    # "$dir" is a parameter expansion, not a plain literal, so it becomes a
    # non-literal placeholder - the old tab-joined transport emitted that
    # placeholder as an empty string, which tab word-splitting silently
    # collapsed away, shifting "worktree add" one position to the left and
    # out of where the check looked.
    # shellcheck disable=SC2016  # literal "$dir" — must reach the hook unexpanded
    run_hook 'git -C "$dir" worktree add ../foo'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'git worktree add is prohibited'* ]]
}

# --- fail-closed infrastructure (#1324) -------------------------------------

@test "a failing jq fails closed on a Bash-shaped payload" {
    make_stub jq 'exit 1'
    run bash -c 'printf "%s" "$1" | "$2"' _ '{"tool_input":{"command":"git worktree add ../foo"}}' "$HOOK"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'could not be parsed by jq'* ]]
}

@test "a failing jq fails closed on an EnterWorktree-shaped payload" {
    make_stub jq 'exit 1'
    run bash -c 'printf "%s" "$1" | "$2"' _ '{"tool_name":"EnterWorktree","tool_input":{"path":"/x"}}' "$HOOK"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'could not be parsed by jq'* ]]
}

@test "an unrecognised tool_name is blocked outright (fail closed)" {
    run_hook_payload '{"tool_name":"SomethingElse","tool_input":{"command":"git worktree list"}}'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *"unrecognised tool_name 'SomethingElse'"* ]]
}

@test "a payload with no tool_name, no command, and only name set is blocked (issue repro)" {
    run_hook_payload '{"tool_input":{"name":"my-feature"}}'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'no command to inspect'* ]]
}

@test "an empty command with tool_name Bash is blocked, not silently allowed" {
    run_hook_payload '{"tool_name":"Bash","tool_input":{"command":""}}'
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'no command to inspect'* ]]
}

@test "missing base64 fails closed" {
    mkdir -p "${STUB_BIN}/nobase64"
    ln -s "$(command -v jq)" "${STUB_BIN}/nobase64/jq"
    ln -s "$(command -v shfmt)" "${STUB_BIN}/nobase64/shfmt"
    ln -s "$(command -v bash)" "${STUB_BIN}/nobase64/bash"
    ln -s "$(command -v cat)" "${STUB_BIN}/nobase64/cat"
    local payload
    payload=$(jq -n --arg cmd 'git worktree add ../foo' '{tool_input: {command: $cmd}}')
    run bash -c 'printf "%s" "$1" | PATH="$2" "$3"' _ "$payload" "${STUB_BIN}/nobase64" "$HOOK"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'base64 is not available'* ]]
}

@test "a failing base64 decode fails closed instead of decoding literal words to empty strings (#1324)" {
    make_stub base64 'exit 1'
    run_hook "git worktree add ../foo"
    [ "${status}" -eq 2 ]
    [[ "${output}" == *'command structure could not be analyzed'* ]]
}

@test "git worktree add is fix-and-retry, naming a normal branch checkout (#1538)" {
    run_hook "git worktree add ../foo -b feature/x"
    assert_retry_block
    [[ "${output}" == *'use a normal branch checkout instead'* ]]
}

@test "git worktree move is blocked outright, not fix-and-retry (#1538)" {
    run_hook "git worktree move ../foo ../bar"
    assert_outright_block
}
