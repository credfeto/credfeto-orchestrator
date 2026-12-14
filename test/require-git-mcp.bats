#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped

load test_helper

HOOK="${REPO_ROOT}/containers/base/development-full/claude-hooks/require-git-mcp"
SOURCE_DIR="${REPO_ROOT}/containers/base/development-full"

setup() {
    setup_isolated_env
}

teardown() {
    cleanup_stubs
}

# Asserts a fix-and-retry refusal that names mcp__git__$1.
assert_names_tool() {
    assert_retry_block
    [[ "${output}" == *'raw git is refused for agents in every directory'* ]]
    [[ "${output}" == *"mcp__git__$1"* ]]
}

assert_generic_refusal() {
    assert_outright_block
    [[ "${output}" == *'raw git is refused for agents in every directory'* ]]
    [[ "${output}" == *'is not available to agents; use the git MCP server'"'"'s tools (mcp__git__*)'* ]]
}

# --- where a git call can sit ---

@test "git as the first word is refused" {
    run_hook "git status"
    assert_names_tool status
}

@test "git after cd x && is refused" {
    run_hook "cd /workspace/repo && git status"
    assert_names_tool status
}

@test "git after ; is refused" {
    run_hook "ls; git log"
    assert_names_tool log
}

@test "git after || is refused" {
    run_hook "false || git diff"
    assert_names_tool diff
}

@test "git after a pipe is refused" {
    run_hook "printf x | git apply"
    assert_names_tool apply
}

@test "git inside \$(...) is refused" {
    # shellcheck disable=SC2016  # the literal substitution is the command under test
    run_hook 'echo "$(git rev-parse HEAD)"'
    assert_names_tool rev_parse
}

@test "git inside backticks is refused" {
    # shellcheck disable=SC2016  # the literal backticks are the command under test
    run_hook 'echo `git rev-parse HEAD`'
    assert_names_tool rev_parse
}

@test "git inside an unquoted heredoc's command substitution is refused" {
    run_hook "cat <<EOF
\$(git log)
EOF"
    assert_names_tool log
}

@test "git by absolute path is refused" {
    run_hook "/usr/bin/git status"
    assert_names_tool status
}

@test "git by relative path is refused" {
    run_hook "./git status"
    assert_names_tool status
}

@test "git spelled in static quotes or with a backslash escape is refused" {
    run_hook '"git" status'
    assert_names_tool status
    run_hook 'g\it status'
    assert_names_tool status
}

# --- behind wrappers ---

@test "git behind env with an assignment is refused" {
    run_hook "env A=b git fetch"
    assert_names_tool fetch
}

@test "git behind command is refused" {
    run_hook "command git status"
    assert_names_tool status
}

@test "git behind exec is refused" {
    run_hook "exec git status"
    assert_names_tool status
}

@test "git behind nice with its own option is refused" {
    run_hook "nice -n 5 git status"
    assert_names_tool status
}

@test "git behind timeout with a duration is refused" {
    run_hook "timeout 30 git log"
    assert_names_tool log
}

@test "git behind xargs with its own option is refused" {
    run_hook "printf 'a\\0' | xargs -0 git add"
    assert_names_tool add
}

@test "git behind sudo with an option value is refused" {
    run_hook "sudo -u developer git status"
    assert_names_tool status
}

@test "git behind nohup is refused" {
    run_hook "nohup git fetch"
    assert_names_tool fetch
}

@test "git behind time is refused" {
    run_hook "time git status"
    assert_names_tool status
}

@test "git behind an escaped or quoted time, which runs the time command rather than the keyword, is refused" {
    run_hook '\time git status'
    assert_names_tool status
    run_hook '"time" -p git log'
    assert_names_tool log
}

@test "git run by find -exec is refused" {
    run_hook "find . -name x -exec git add {} ;"
    assert_names_tool add
}

@test "a git word behind xargs is refused even when the command xargs runs is not git" {
    run_hook "xargs grep git log"
    assert_names_tool log
}

# --- global options before the subcommand ---

@test "git -C <dir> before the subcommand is refused and names its tool" {
    run_hook "git -C /workspace/repo status"
    assert_names_tool status
}

@test "git -c k=v before the subcommand is refused and names its tool" {
    run_hook "git -c core.pager=cat commit -m x"
    assert_names_tool commit
}

@test "git --no-pager before the subcommand is refused and names its tool" {
    run_hook "git --no-pager log"
    assert_names_tool log
}

# --- every directory ---

@test "git -C a directory outside /workspace/repo is refused" {
    run_hook "git -C /tmp/elsewhere status"
    assert_names_tool status
}

@test "git is refused when the hook runs outside any repository" {
    run_hook_in_dir "git status"
    assert_names_tool status
}

@test "git is refused when the hook runs inside a git checkout" {
    run_hook_in_dir "git status" "${REPO_ROOT}"
    assert_names_tool status
}

# --- the tool each subcommand maps to ---

@test "git commit names the commit tool" {
    run_hook "git commit -m 'feat: x'"
    assert_names_tool commit
    [[ "${output}" != *'amend_message'* ]]
}

@test "git commit --amend names the amend_message tool" {
    run_hook "git commit --amend -m x"
    assert_names_tool amend_message
}

@test "git push names the push tool and its force_with_lease parameter" {
    run_hook "git push --force-with-lease origin HEAD"
    assert_names_tool push
    [[ "${output}" == *'force_with_lease'* ]]
}

@test "git rebase names rebase_on_main" {
    run_hook "git rebase origin/main"
    assert_names_tool rebase_on_main
}

@test "git rebase --continue names rebase_continue" {
    run_hook "git rebase --continue"
    assert_names_tool rebase_continue
}

@test "git rebase --abort names rebase_abort" {
    run_hook "git rebase --abort"
    assert_names_tool rebase_abort
}

@test "git stash names the stash tools" {
    run_hook "git stash pop"
    assert_names_tool stash_push
    [[ "${output}" == *'mcp__git__stash_list'* ]]
    [[ "${output}" == *'mcp__git__stash_show'* ]]
    [[ "${output}" == *'mcp__git__stash_pop'* ]]
}

@test "git grep names the grep tool" {
    run_hook "git grep -n TODO"
    assert_names_tool grep
}

@test "git show <ref>:<path> names show_file" {
    run_hook "git show HEAD:README.md"
    assert_names_tool show_file
}

@test "git show <ref> names show_commit" {
    run_hook "git show HEAD"
    assert_names_tool show_commit
}

@test "git branch -d names delete_branch and git branch names branches" {
    run_hook "git branch -d old"
    assert_names_tool delete_branch
    run_hook "git branch --list"
    assert_names_tool branches
}

@test "git switch -c and git checkout -b name create_branch" {
    run_hook "git switch -c feat/x"
    assert_names_tool create_branch
    run_hook "git checkout -b feat/x"
    assert_names_tool create_branch
}

@test "git switch and git checkout <branch> name switch" {
    run_hook "git switch main"
    assert_names_tool switch
    run_hook "git checkout main"
    assert_names_tool switch
}

@test "git pull and git merge --ff-only to the upstream name fast_forward" {
    local command
    for command in "git pull" "git merge --ff-only" "git merge --ff-only @{u}" "git merge --ff-only @{upstream}"; do
        run_hook "${command}"
        assert_retry_block || { echo "not a retry block: ${command}: ${output}" >&2; return 1; }
        [[ "${output}" == *'use mcp__git__fast_forward from the git MCP server instead'* ]] \
            || { echo "expected mcp__git__fast_forward: ${command}: ${output}" >&2; return 1; }
    done
}

@test "git merge --ff-only to a ref other than the upstream gets the generic refusal" {
    local command
    for command in "git merge --ff-only origin/main" "git merge --ff-only @{u} extra"; do
        run_hook "${command}"
        echo "checking: ${command}: ${output}" >&2
        assert_generic_refusal
        [[ "${output}" != *'mcp__git__fast_forward'* ]]
    done
}

@test "git merge-base and git rev-list --count name compare" {
    run_hook "git merge-base HEAD origin/main"
    assert_names_tool compare
    run_hook "git rev-list --count HEAD..origin/main"
    assert_names_tool compare
}

@test "git config --get of an identity key and git var of an ident name identity" {
    run_hook "git config --get user.email"
    assert_names_tool identity
    run_hook "git config --global --get user.name"
    assert_names_tool identity
    run_hook "git var GIT_AUTHOR_IDENT"
    assert_names_tool identity
}

@test "git config --get core.hooksPath names identity in any case" {
    run_hook "git config --get core.hooksPath"
    assert_names_tool identity
    run_hook "git config --get core.hookspath"
    assert_names_tool identity
}

@test "every identity key and ident variable names identity" {
    local command
    for command in \
        "git config --get commit.gpgsign" \
        "git config --get core.hooksPath" \
        "git config --get user.email" \
        "git config --get user.name" \
        "git config --get user.signingkey" \
        "git config --get USER.NAME" \
        "git config --get --global user.email" \
        "git config --get-all user.name" \
        "git var GIT_AUTHOR_IDENT" \
        "git var GIT_COMMITTER_IDENT"; do
        run_hook "${command}"
        assert_retry_block || { echo "not a retry block: ${command}: ${output}" >&2; return 1; }
        [[ "${output}" == *'use mcp__git__identity from the git MCP server instead'* ]] \
            || { echo "expected mcp__git__identity: ${command}: ${output}" >&2; return 1; }
    done
}

@test "git config without --get and git var with extra words get the generic refusal" {
    local command
    for command in \
        "git config user.email x@y" \
        "git var GIT_AUTHOR_IDENT extra" \
        "git var -l"; do
        run_hook "${command}"
        echo "checking: ${command}: ${output}" >&2
        assert_generic_refusal
        [[ "${output}" != *'mcp__git__identity'* ]] \
            || { echo "named identity: ${command}: ${output}" >&2; return 1; }
    done
}

@test "git config --get of a non-identity key gets the generic refusal" {
    run_hook "git config --get remote.origin.url"
    assert_generic_refusal
    [[ "${output}" != *'mcp__git__identity'* ]]
    run_hook "git config --get-all remote.origin.fetch"
    assert_generic_refusal
    [[ "${output}" != *'mcp__git__identity'* ]]
}

@test "git var of a non-ident variable gets the generic refusal" {
    run_hook "git var GIT_EDITOR"
    assert_generic_refusal
    [[ "${output}" != *'mcp__git__identity'* ]]
}

@test "git remote get-url origin names origin" {
    run_hook "git remote get-url origin"
    assert_retry_block
    [[ "${output}" == *'use mcp__git__origin from the git MCP server instead'* ]]
}

@test "git remote -v and --verbose alone name origin with its origin-only limit" {
    local command
    for command in "git remote -v" "git remote --verbose"; do
        run_hook "${command}"
        assert_retry_block || { echo "not a retry block: ${command}: ${output}" >&2; return 1; }
        [[ "${output}" == *'use mcp__git__origin (it reports the origin remote only) from the git MCP server instead'* ]] \
            || { echo "expected mcp__git__origin: ${command}: ${output}" >&2; return 1; }
    done
}

@test "a git remote form other than get-url origin or a lone -v gets the generic refusal" {
    local command
    # shellcheck disable=SC2016  # the literal $r is the unresolved word under test
    for command in \
        "git remote get-url upstream" \
        "git remote get-url Origin" \
        "git remote get-url" \
        "git remote get-url --push origin" \
        'git remote get-url "$r"' \
        "git remote -v show upstream" \
        "git remote"; do
        run_hook "${command}"
        echo "checking: ${command}: ${output}" >&2
        assert_generic_refusal
        [[ "${output}" != *'mcp__git__origin'* ]]
    done
}

@test "git ls-files, ls-remote and ls-tree name their tools" {
    run_hook "git ls-files"
    assert_names_tool ls_files
    run_hook "git ls-remote origin"
    assert_names_tool ls_remote
    run_hook "git ls-tree HEAD"
    assert_names_tool ls_tree
}

@test "git restore, rm and mv name their tools" {
    run_hook "git restore README.md"
    assert_names_tool restore
    run_hook "git rm old.txt"
    assert_names_tool rm
    run_hook "git mv a b"
    assert_names_tool mv
}

@test "each long, upper-case and pathspec form of a mapped subcommand names its exact tool" {
    local command tool
    # Sort order: alphabetical by key, ascending, case-insensitive
    local -A expected=(
        ['git branch --delete old']='delete_branch'
        ['git branch -D old']='delete_branch'
        ['git checkout -- README.md']='restore'
        ['git checkout -B feat/x']='create_branch'
        ['git config --get-all user.email']='identity'
        ['git switch --create feat/x']='create_branch'
        ['git switch -C feat/x']='create_branch'
    )
    for command in "${!expected[@]}"; do
        tool="${expected[${command}]}"
        run_hook "${command}"
        assert_retry_block || { echo "not a retry block: ${command}: ${output}" >&2; return 1; }
        [[ "${output}" == *"use mcp__git__${tool} from the git MCP server instead"* ]] \
            || { echo "expected mcp__git__${tool}: ${command}: ${output}" >&2; return 1; }
    done
}

@test "git rev-parse --abbrev-ref of HEAD or the upstream names status and git ls-tree -r names ls_files" {
    local command
    for command in "git rev-parse --abbrev-ref HEAD" "git rev-parse --abbrev-ref @{u}" "git rev-parse --abbrev-ref @{upstream}"; do
        run_hook "${command}"
        assert_retry_block || { echo "not a retry block: ${command}: ${output}" >&2; return 1; }
        [[ "${output}" == *'use mcp__git__status from the git MCP server instead'* ]] \
            || { echo "expected mcp__git__status: ${command}: ${output}" >&2; return 1; }
    done
    run_hook "git ls-tree -r HEAD"
    assert_names_tool ls_files
    [[ "${output}" == *'set its ref parameter'* ]]
    run_hook "git ls-tree HEAD src"
    assert_names_tool ls_tree
}

# One command per NO_MCP_TOOL_FORMS entry, so dropping any entry fails this test.
@test "a form the subcommand's tool cannot answer gets the generic refusal, not that tool" {
    local command
    for command in \
        "git add --interactive" "git add --patch x" "git add -i" "git add -p" \
        "git apply --reverse x.patch" "git apply -R x.patch" \
        "git branch --copy a b" "git branch --edit-description" "git branch --force a HEAD" \
        "git branch --move a b" "git branch --set-upstream-to=origin/a" "git branch --unset-upstream" \
        "git branch -C a b" "git branch -c a b" "git branch -f a HEAD" "git branch -M a b" \
        "git branch -m a b" "git branch -u origin/a" \
        "git checkout -" "git checkout --detach HEAD" "git checkout --orphan x" \
        "git checkout --patch x" "git checkout -p x" \
        "git diff --no-index a b" \
        "git fetch --all" "git fetch --multiple" "git fetch --tags" "git fetch -t" \
        "git ls-remote --tags origin" "git ls-remote -t" \
        "git pull --no-ff" "git pull --rebase" "git pull --rebase=merges" "git pull -r" \
        "git push --all" "git push origin --delete feat/x" "git push --mirror" "git push --prune" \
        "git push --tags" "git push origin -d feat/x" \
        "git rebase --edit-todo" "git rebase --exec=true" "git rebase --interactive" \
        "git rebase --onto=origin/main" "git rebase --quit" "git rebase --skip" \
        "git rebase -i" "git rebase -x" \
        "git restore --patch x" "git restore -p x" \
        "git rev-parse --abbrev-ref origin/HEAD" "git rev-parse --absolute-git-dir" "git rev-parse --git-dir" "git rev-parse --is-inside-work-tree" \
        "git rev-parse --local-env-vars" "git rev-parse --show-toplevel" \
        "git stash --patch" "git stash push -p" "git stash apply" "git stash branch x" "git stash clear" \
        "git stash create" "git stash drop" "git stash store abc" \
        "git switch -" "git switch --detach HEAD" "git switch --orphan x" "git switch -d HEAD"; do
        run_hook "${command}"
        assert_generic_refusal || { echo "not a generic refusal: ${command}: ${output}" >&2; return 1; }
        [[ "${output}" != *'from the git MCP server instead'* ]] \
            || { echo "named a tool: ${command}: ${output}" >&2; return 1; }
    done
}

@test "a fetch, ls-remote, pull, push or rebase naming another remote or base gets the generic refusal" {
    local command
    # shellcheck disable=SC2016  # the literal $r is the unresolved word under test
    for command in \
        "git fetch upstream" \
        "git fetch --prune upstream main" \
        "git ls-remote upstream" \
        "git pull upstream main" \
        "git push upstream HEAD" \
        "git push --force-with-lease upstream" \
        'git push "$r"' \
        "git rebase main" \
        "git rebase upstream/main"; do
        run_hook "${command}"
        assert_generic_refusal || { echo "not a generic refusal: ${command}: ${output}" >&2; return 1; }
        [[ "${output}" != *'from the git MCP server instead'* ]] \
            || { echo "named a tool: ${command}: ${output}" >&2; return 1; }
    done
}

@test "a fetch, ls-remote, pull, push or rebase naming origin or origin/main still names its tool" {
    local command tool
    # Sort order: alphabetical by key, ascending, case-insensitive
    local -A expected=(
        ['git fetch --prune origin']='fetch'
        ['git ls-remote origin']='ls_remote'
        ['git pull origin feat/x']='fast_forward'
        ['git push -u origin HEAD']='push'
        ['git rebase origin/main']='rebase_on_main'
    )
    for command in "${!expected[@]}"; do
        tool="${expected[${command}]}"
        run_hook "${command}"
        assert_retry_block || { echo "not a retry block: ${command}: ${output}" >&2; return 1; }
        [[ "${output}" == *"use mcp__git__${tool}"* ]] \
            || { echo "expected mcp__git__${tool}: ${command}: ${output}" >&2; return 1; }
    done
}

@test "the plain forms of subcommands with unanswerable variants still name their tools" {
    local command tool
    # Sort order: alphabetical by key, ascending, case-insensitive
    local -A expected=(
        ['git add -A']='add'
        ['git apply x.patch']='apply'
        ['git checkout -- x']='restore'
        ['git diff --stat']='diff'
        ['git ls-remote origin feat/x']='ls_remote'
        ['git pull --ff-only']='fast_forward'
        ['git push --force-with-lease']='push'
        ['git rebase origin/main']='rebase_on_main'
        ['git restore --staged x']='restore'
        ['git rev-parse --verify HEAD']='rev_parse'
        ['git switch -c feat/x']='create_branch'
    )
    for command in "${!expected[@]}"; do
        tool="${expected[${command}]}"
        run_hook "${command}"
        assert_retry_block || { echo "not a retry block: ${command}: ${output}" >&2; return 1; }
        [[ "${output}" == *"use mcp__git__${tool}"* ]] \
            || { echo "expected mcp__git__${tool}: ${command}: ${output}" >&2; return 1; }
    done
}

@test "an unmapped git subcommand gets the generic outright refusal" {
    run_hook "git bisect start"
    assert_generic_refusal
    [[ "${output}" == *'git bisect has no git MCP tool'* ]]
}

@test "an unmapped form of a mapped subcommand gets the generic refusal" {
    run_hook "git rev-list HEAD"
    assert_generic_refusal
    run_hook "git merge feature"
    assert_generic_refusal
}

@test "git with no subcommand, only an option, or an unresolved subcommand gets the generic refusal" {
    run_hook "git"
    assert_generic_refusal
    run_hook "git --version"
    assert_generic_refusal
    # shellcheck disable=SC2016  # the literal $sub is the unresolved word under test
    run_hook 'git "$sub"'
    assert_generic_refusal
}

# --- commands that only mention git ---

@test "commands that mention git without running it are allowed" {
    local command
    for command in \
        "echo git" \
        "grep git file" \
        "grep -rn git .github/workflows/x.yml" \
        "cat .gitignore" \
        "cat .git/HEAD" \
        "ls .github/workflows" \
        "cfwf workflow-status --repo credfeto/credfeto-orchestrator" \
        "pre-commit run --all-files" \
        "pre-commit-check" \
        "echo 'mcp__git__status'" \
        "find . -name git" \
        "ls -la"; do
        run_hook "${command}"
        [ "${status}" -eq 0 ] || { echo "blocked: ${command}: ${output}" >&2; return 1; }
    done
}

@test "a quoted heredoc that mentions git is allowed" {
    run_hook "cat <<'EOF'
git status
\$(git log)
EOF"
    [ "${status}" -eq 0 ]
}

@test "git in a quoted string argument is allowed" {
    run_hook 'echo "run git status later"'
    [ "${status}" -eq 0 ]
}

@test "a command with no argument-bearing call, such as an assignment, is allowed" {
    run_hook "x=1"
    [ "${status}" -eq 0 ]
}

@test "an empty command is allowed" {
    run_hook ""
    [ "${status}" -eq 0 ]
}

# --- fail closed ---

@test "a tool payload that is not JSON is refused" {
    run bash -c 'printf "%s" "not json {" | "$1"' _ "${HOOK}"
    # jq's own parse error precedes the hook's message on stderr.
    output="${lines[-1]}"
    assert_outright_block
    [[ "${output}" == *'tool payload could not be parsed - failing closed'* ]]
}

@test "a command that does not parse as shell is refused" {
    run_hook "echo 'unterminated"
    assert_outright_block
    [[ "${output}" == *'could not be parsed as shell'* ]]
}

@test "a missing shfmt is refused" {
    run_hook_payload_with_path "$(hook_payload "echo hi")" "$(path_with_only jq)"
    assert_outright_block
    [[ "${output}" == *'shfmt is not available'* ]]
}

@test "a failure analysing the command's syntax tree is refused" {
    local dir
    dir=$(path_with_only shfmt)
    # A jq that fails only on the call-extraction program, so the payload read before it succeeds.
    # shellcheck disable=SC2016  # the $* and $@ belong to the stub script being written
    printf '#!/bin/sh\ncase "$*" in *literal_value*) exit 5 ;; esac\nexec %s "$@"\n' "$(command -v jq)" > "${dir}/jq"
    chmod +x "${dir}/jq"
    run_hook_payload_with_path "$(hook_payload "git status")" "${dir}"
    assert_outright_block
    [[ "${output}" == *'command AST could not be analysed - failing closed'* ]]
}

@test "a missing jq is refused" {
    run_hook_payload_with_path "$(hook_payload "echo hi")" "$(path_with_only shfmt)"
    assert_outright_block
    [[ "${output}" == *'jq is not available'* ]]
}

# --- wiring ---

@test "enforce-git-policy stays registered in the Bash chain beside require-git-mcp" {
    run jq -r '.hooks.PreToolUse[] | select(.matcher == "Bash") | .hooks[] | .command' "${SOURCE_DIR}/claude-managed-settings.json"
    [ "${status}" -eq 0 ]
    grep -qxF '/etc/claude-code/hooks/enforce-git-policy' <<< "${output}"
}

@test "the Dockerfile installs require-git-mcp root:root 0755 and lists it in its hook sanity-check loop" {
    local dockerfile="${SOURCE_DIR}/Dockerfile"
    grep -qxF 'COPY --chown=root:root --chmod=0755 claude-hooks/require-git-mcp /etc/claude-code/hooks/require-git-mcp' "${dockerfile}"
    sed -n '/for h in reject-obfuscated-commands/,/; do/p' "${dockerfile}" | grep -qw 'require-git-mcp'
}

@test "the Dockerfile's require-git-mcp registration check passes the shipped settings and fails without the hook or with it after a hook that reads command-allowlist" {
    local filter settings="${SOURCE_DIR}/claude-managed-settings.json" hook
    filter=$(grep -oP "jq -e '\K[^']+(?=' /etc/claude-code/managed-settings\.json)" "${SOURCE_DIR}/Dockerfile" | grep -F 'require-git-mcp')
    [ -n "${filter}" ]
    jq -e "${filter}" "${settings}" > /dev/null
    jq '(.hooks.PreToolUse[] | select(.matcher == "Bash") | .hooks) |= map(select(.command != "/etc/claude-code/hooks/require-git-mcp"))' "${settings}" > "${TEST_TMP}/settings.json"
    run jq -e "${filter}" "${TEST_TMP}/settings.json"
    [ "${status}" -ne 0 ]
    # Moved to just after either hook that reads command-allowlist, it would no longer refuse first.
    for hook in reject-obfuscated-commands enforce-allowed-dirs; do
        jq --arg after "/etc/claude-code/hooks/${hook}" '(.hooks.PreToolUse[] | select(.matcher == "Bash") | .hooks) |= (map(select(.command != "/etc/claude-code/hooks/require-git-mcp")) | (map(.command) | index($after)) as $i | .[:$i + 1] + [{"type": "command", "command": "/etc/claude-code/hooks/require-git-mcp"}] + .[$i + 1:])' "${settings}" > "${TEST_TMP}/settings.json"
        run jq -e "${filter}" "${TEST_TMP}/settings.json"
        [ "${status}" -ne 0 ]
    done
}

# git is on command-blocklist and off command-allowlist (#2111), so reject-obfuscated-commands and
# enforce-allowed-dirs refuse it too, with one message for every subcommand. require-git-mcp is
# listed first so the first refusal in the chain is its own, naming the tool for the subcommand.
@test "run in the shipped Bash chain order, the first hook to refuse raw git is require-git-mcp, naming the subcommand's tool" {
    local command name first=""
    while IFS= read -r command; do
        name="${command##*/}"
        HOOK="${SOURCE_DIR}/claude-hooks/${name}"
        run_hook "git status"
        if [ "${status}" -eq 2 ]; then
            first="${name}"
            break
        fi
    done < <(jq -r '.hooks.PreToolUse[] | select(.matcher == "Bash") | .hooks[].command' "${SOURCE_DIR}/claude-managed-settings.json")
    [ "${first}" = "require-git-mcp" ]
    assert_names_tool status
}

@test "without require-git-mcp, reject-obfuscated-commands still refuses raw git with the blocklist message naming mcp__git__*" {
    local command
    HOOK="${SOURCE_DIR}/claude-hooks/reject-obfuscated-commands"
    for command in "git status" "/usr/bin/git push" "cd /workspace/repo && git log"; do
        run_hook "${command}"
        assert_retry_block
        [[ "${output}" == *'git is not permitted - raw git is not available to agents; use the git MCP tools (mcp__git__*)' ]]
    done
}

@test "without require-git-mcp, enforce-allowed-dirs refuses raw git as an unclassified command" {
    HOOK="${SOURCE_DIR}/claude-hooks/enforce-allowed-dirs"
    run_hook "git status"
    assert_outright_block
    [[ "${output}" == *'git has no writer/read-only classification in command-allowlist - failing closed'* ]]
}
