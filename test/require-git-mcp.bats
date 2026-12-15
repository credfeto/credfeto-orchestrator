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

# Runs the hook on the command $1 and asserts a fix-and-retry refusal whose message contains
# "use $2"; pass the hint's full text (`mcp__git__x from the git MCP server instead`) to tell a
# tool apart from a longer hint that starts with the same name. Each check returns on its own,
# with the command in the failure message, so a failure inside a loop names its command. The
# status is checked here because under || only assert_retry_block's last check counts.
assert_command_names() {
    run_hook "$1"
    [ "${status}" -eq 2 ] || { echo "status ${status}, not 2: $1: ${output}" >&2; return 1; }
    assert_retry_block || { echo "not a retry block: $1: ${output}" >&2; return 1; }
    [[ "${output}" == *'raw git is refused for agents in every directory'* ]] || { echo "no raw-git refusal: $1: ${output}" >&2; return 1; }
    [[ "${output}" == *"use $2"* ]] || { echo "expected $2: $1: ${output}" >&2; return 1; }
}

# Runs the hook on the command $1 and asserts the generic outright refusal; when $2 is given, also
# asserts the output does not contain $2. The command is echoed first so a failure inside a loop
# names it. assert_generic_refusal is called bare, never under ||, so every one of its checks
# counts; call this helper bare too.
assert_command_refused_generically() {
    run_hook "$1"
    echo "checking: $1: ${output}" >&2
    assert_generic_refusal
    [[ -z "${2-}" || "${output}" != *"$2"* ]] || { echo "unexpected $2: $1: ${output}" >&2; return 1; }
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

@test "git push names the push tool and its force_with_lease parameter" {
    run_hook "git push --force-with-lease origin HEAD"
    assert_names_tool push
    [[ "${output}" == *'force_with_lease'* ]]
}

@test "git stash names the stash tools" {
    run_hook "git stash pop"
    assert_names_tool stash_push
    [[ "${output}" == *'mcp__git__stash_list'* ]]
    [[ "${output}" == *'mcp__git__stash_show'* ]]
    [[ "${output}" == *'mcp__git__stash_pop'* ]]
}

@test "each mapped subcommand names its exact tool" {
    local command
    # Sort order: alphabetical by key, ascending, case-insensitive
    local -A expected=(
        ['git branch --list']='branches'
        ['git branch -d old']='delete_branch'
        ['git checkout -b feat/x']='create_branch'
        ['git checkout main']='switch'
        ['git grep -n TODO']='grep'
        ['git ls-files']='ls_files'
        ['git ls-remote origin']='ls_remote'
        ['git ls-tree HEAD']='ls_tree'
        ['git merge-base HEAD origin/main']='compare'
        ['git mv a b']='mv'
        ['git rebase --abort']='rebase_abort'
        ['git rebase --continue']='rebase_continue'
        ['git rebase origin/main']='rebase_on_main'
        ['git remote get-url origin']='origin'
        ['git restore README.md']='restore'
        ['git rev-list --count HEAD..origin/main']='compare'
        ['git rm old.txt']='rm'
        ['git show HEAD']='show_commit'
        ['git show HEAD:README.md']='show_file'
        ['git switch -c feat/x']='create_branch'
        ['git switch main']='switch'
    )
    for command in "${!expected[@]}"; do
        assert_command_names "${command}" "mcp__git__${expected[${command}]} from the git MCP server instead"
    done
}

@test "git pull and git merge --ff-only to the upstream name fast_forward" {
    local command
    for command in "git pull" "git merge --ff-only" "git merge --ff-only @{u}" "git merge --ff-only @{upstream}"; do
        assert_command_names "${command}" 'mcp__git__fast_forward from the git MCP server instead'
    done
}

@test "git merge --ff-only to a ref other than the upstream gets the generic refusal" {
    local command
    for command in "git merge --ff-only origin/main" "git merge --ff-only @{u} extra"; do
        assert_command_refused_generically "${command}" 'mcp__git__fast_forward'
    done
}

@test "every identity key and ident variable names identity, in any case and option order" {
    local command
    for command in \
        "git config --get commit.gpgsign" \
        "git config --get core.hooksPath" \
        "git config --get core.hookspath" \
        "git config --get user.email" \
        "git config --get user.name" \
        "git config --get user.signingkey" \
        "git config --get USER.NAME" \
        "git config --get --global user.email" \
        "git config --get-all user.name" \
        "git config --global --get user.name" \
        "git var GIT_AUTHOR_IDENT" \
        "git var GIT_COMMITTER_IDENT"; do
        assert_command_names "${command}" 'mcp__git__identity from the git MCP server instead'
    done
}

@test "git config without --get and git var with extra words get the generic refusal" {
    local command
    for command in \
        "git config user.email x@y" \
        "git var GIT_AUTHOR_IDENT extra" \
        "git var -l"; do
        assert_command_refused_generically "${command}" 'mcp__git__identity'
    done
}

@test "git config --get of a non-identity key gets the generic refusal" {
    assert_command_refused_generically "git config --get remote.origin.url" 'mcp__git__identity'
    assert_command_refused_generically "git config --get-all remote.origin.fetch" 'mcp__git__identity'
}

@test "git var of a non-ident variable gets the generic refusal" {
    assert_command_refused_generically "git var GIT_EDITOR" 'mcp__git__identity'
}

@test "git remote -v and --verbose alone name origin with its origin-only limit" {
    local command
    for command in "git remote -v" "git remote --verbose"; do
        assert_command_names "${command}" 'mcp__git__origin (it reports the origin remote only) from the git MCP server instead'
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
        assert_command_refused_generically "${command}" 'mcp__git__origin'
    done
}

@test "each long, upper-case and pathspec form of a mapped subcommand names its exact tool" {
    local command
    # Sort order: alphabetical by key, ascending, case-insensitive
    local -A expected=(
        ['git branch --delete old']='delete_branch'
        ['git checkout -- README.md']='restore'
        ['git config --get-all user.email']='identity'
        ['git switch --create feat/x']='create_branch'
    )
    for command in "${!expected[@]}"; do
        assert_command_names "${command}" "mcp__git__${expected[${command}]} from the git MCP server instead"
    done
}

@test "git rev-parse --abbrev-ref of HEAD or the upstream names status and git ls-tree -r names ls_files" {
    local command
    for command in "git rev-parse --abbrev-ref HEAD" "git rev-parse --abbrev-ref @{u}" "git rev-parse --abbrev-ref @{upstream}"; do
        assert_command_names "${command}" 'mcp__git__status from the git MCP server instead'
    done
    run_hook "git ls-tree -r HEAD"
    assert_names_tool ls_files
    [[ "${output}" == *'set its ref parameter'* ]]
    assert_command_names "git ls-tree HEAD src" 'mcp__git__ls_tree from the git MCP server instead'
}

# One command per NO_MCP_TOOL_FORMS entry, so dropping any entry fails this test.
@test "a form the subcommand's tool cannot answer gets the generic refusal, not that tool" {
    local command
    for command in \
        "git add --interactive" "git add --patch x" "git add -i" "git add -p" \
        "git apply --reverse x.patch" "git apply -R x.patch" \
        "git branch --copy" "git branch --edit-description" "git branch --force" \
        "git branch --move" "git branch --set-upstream-to=origin/a" "git branch --unset-upstream" \
        "git branch -C" "git branch -c" "git branch -f" "git branch -M" \
        "git branch -m" "git branch -u" "git branch -D" \
        "git checkout -" "git checkout --detach HEAD" "git checkout --orphan x" \
        "git checkout --patch x" "git checkout -p x" \
        "git checkout -- ." "git checkout ./" "git checkout HEAD -- :/" \
        "git diff --no-index a b" \
        "git fetch --all" "git fetch --multiple" "git fetch --tags" "git fetch -t" \
        "git grep --after-context=3 x" "git grep --all-match -e x -e y" "git grep -e x --and -e y" \
        "git grep --before-context 3 x" "git grep --cached x" "git grep --column x" \
        "git grep --context=3 x" "git grep --count x" "git grep --file patterns.txt" \
        "git grep --file=patterns.txt" "git grep --files-without-match x" \
        "git grep --function-context x" "git grep --invert-match x" "git grep --max-count=1 x" \
        "git grep --max-depth=1 x" "git grep --no-index x" "git grep --no-recursive x" \
        "git grep -e x --not -e y" "git grep --only-matching x" "git grep --open-files-in-pager x" \
        "git grep -e x --or -e y" "git grep --perl-regexp x" "git grep --recurse-submodules x" \
        "git grep --show-function x" "git grep --text x" "git grep --textconv x" \
        "git grep --untracked x" "git grep --word-regexp x" \
        "git grep -A 3 x" "git grep -B 3 x" "git grep -B3 x" "git grep -C 3 x" "git grep -3 x" "git grep -nA2 x" \
        "git grep -L x" "git grep -O x" "git grep -P x" "git grep -W x" "git grep -a x" \
        "git grep -c x" "git grep -ic x" "git grep -f patterns.txt" "git grep -m 1 x" \
        "git grep -o x" "git grep -p x" "git grep -v x" "git grep -w x" \
        "git ls-remote --tags origin" "git ls-remote -t" \
        "git pull --no-ff" "git pull --rebase" "git pull --rebase=merges" "git pull -r" \
        "git push --all" "git push origin --delete HEAD" "git push --mirror" "git push --prune" \
        "git push --tags" "git push origin -d HEAD" \
        "git rebase --edit-todo" "git rebase --exec=true" "git rebase --interactive" \
        "git rebase --onto=origin/main" "git rebase --quit" "git rebase --skip" \
        "git rebase -i" "git rebase -x" \
        "git restore --patch x" "git restore -p x" \
        "git rev-parse --abbrev-ref origin/HEAD" "git rev-parse --absolute-git-dir" "git rev-parse --git-dir" "git rev-parse --is-inside-work-tree" \
        "git rev-parse --local-env-vars" "git rev-parse --show-toplevel" \
        "git stash --patch" "git stash push -p" "git stash apply" "git stash branch x" "git stash clear" \
        "git stash create" "git stash drop" "git stash store abc" \
        "git switch -" "git switch --detach HEAD" "git switch --orphan x" "git switch -d HEAD" \
        "git add --dry-run ." "git add --force x" "git add --intent-to-add x" "git add --update" \
        "git add -Af x" "git add -u" "git add -N x" "git add -n ." \
        "git apply --3way x.patch" "git apply --cached x.patch" "git apply --numstat x.patch" \
        "git apply --reject x.patch" "git apply --stat x.patch" "git apply --summary x.patch" "git apply -3 x.patch" \
        "git branch --contains=HEAD" "git branch --merged" "git branch --no-contains=HEAD" \
        "git branch --no-merged" "git branch --points-at=HEAD" "git branch -rd" "git branch -df" \
        "git checkout --conflict=diff3 x" "git checkout --force main" "git checkout --merge main" \
        "git checkout --ours -- x" "git checkout --theirs -- x" "git checkout -B feat/x" "git checkout -f main" \
        "git checkout -m main" \
        "git diff --color-words" "git diff --diff-filter=A" "git diff --function-context" \
        "git diff --ignore-all-space" "git diff --ignore-blank-lines" "git diff --ignore-space-at-eol" \
        "git diff --ignore-space-change" "git diff --word-diff" "git diff -b" "git diff -Gfoo" "git diff -R" \
        "git diff -Sfoo" "git diff -W" "git diff -w" \
        "git fetch --dry-run" \
        "git log --after=2026-01-01" "git log --all" "git log --ancestry-path" "git log --author=x" \
        "git log --before=2026-01-01" "git log --branches" "git log --cherry-pick" "git log --committer=x" \
        "git log --diff-filter=A" "git log --first-parent" "git log --follow x" "git log --grep=x" \
        "git log --left-right" "git log --max-parents=1" "git log --merges" "git log --min-parents=2" \
        "git log --name-only" "git log --name-status" "git log --no-merges" "git log --numstat" \
        "git log --patch" "git log --remotes" "git log --reverse" "git log --shortstat" "git log --since=1.week" \
        "git log --skip=5" "git log --stat" "git log --tags" "git log --until=1.week" "git log --walk-reflogs" \
        "git log -g" "git log -Gfoo" "git log -L1,2:x" "git log -p" "git log -Sfoo" "git log -u" \
        "git ls-files --deleted" "git ls-files --eol" "git ls-files --killed" "git ls-files --modified" \
        "git ls-files --stage" "git ls-files --unmerged" "git ls-files --with-tree=HEAD" "git ls-files -om" "git ls-files -s" \
        "git ls-remote --get-url" "git ls-remote --symref origin" \
        "git ls-tree --long HEAD" "git ls-tree -d HEAD" "git ls-tree -l HEAD" \
        "git merge-base --all a b" "git merge-base --fork-point origin/main" "git merge-base --independent a b" \
        "git merge-base --octopus a b c" \
        "git mv --dry-run a b" "git mv --force a b" "git mv -vf a b" "git mv -k a b" \
        "git pull --all" "git pull --allow-unrelated-histories" "git pull --autostash" "git pull --no-commit" \
        "git pull --squash" "git pull --strategy=ours" "git pull -s" "git pull -Xours" \
        "git push --dry-run" "git push --follow-tags" "git push --no-verify" "git push --push-option=x" \
        "git push --recurse-submodules=check" "git push --signed" "git push -n" "git push -o" \
        "git rebase --autosquash" "git rebase --autostash" "git rebase --committer-date-is-author-date" \
        "git rebase --force-rebase" "git rebase --ignore-date" "git rebase --keep-base" "git rebase --no-ff" \
        "git rebase --no-verify" "git rebase --rebase-merges" "git rebase --reset-author-date" "git rebase --root" \
        "git rebase --signoff" "git rebase --strategy=ort" "git rebase --update-refs" "git rebase -f" "git rebase -r" \
        "git rebase -s" "git rebase -Xours" \
        "git restore --conflict=diff3 x" "git restore --merge x" "git restore --ours x" "git restore --theirs x" \
        "git restore -m x" "git restore ." "git restore --staged ./" "git restore :/" \
        "git rev-parse --after=1.week" "git rev-parse --all" "git rev-parse --before=1.week" "git rev-parse --branches" \
        "git rev-parse --disambiguate=abc" "git rev-parse --glob=x" "git rev-parse --parseopt" "git rev-parse --path-format=absolute" \
        "git rev-parse --remotes" "git rev-parse --resolve-git-dir x" "git rev-parse --shared-index-path" \
        "git rev-parse --since=1.week" "git rev-parse --sq-quote x" "git rev-parse --symbolic-full-name HEAD" \
        "git rev-parse --tags" "git rev-parse --until=1.week" \
        "git rm --dry-run x" "git rm --force x" "git rm -r ." "git rm -r ./" "git rm -r :/" "git rm -rf x" "git rm -n x" \
        "git show :README.md" \
        "git stash --all" "git stash pop --index" "git stash --keep-index" "git stash push --pathspec-from-file=x" \
        "git stash --staged" "git stash -a" "git stash -k" "git stash -S" \
        "git switch --conflict=diff3 main" "git switch --discard-changes main" "git switch --force main" \
        "git switch --force-create feat/x" "git switch --merge main" "git switch -C feat/x" "git switch -f main" \
        "git switch -m main"; do
        assert_command_refused_generically "${command}" 'from the git MCP server instead'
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
        assert_command_refused_generically "${command}" 'from the git MCP server instead'
    done
}

@test "a pull naming a ref after origin gets the generic refusal, since fast_forward only moves to the upstream" {
    local command
    for command in \
        "git pull origin main" \
        "git pull origin feat/x" \
        "git pull --ff-only origin main"; do
        assert_command_refused_generically "${command}" 'mcp__git__fast_forward'
    done
}

@test "git commit --amend with only a message names amend_message and its limits" {
    local command
    for command in \
        "git commit --amend -m x" \
        "git commit -m x --amend" \
        "git commit --amend --message=x" \
        "git commit --amend --message x" \
        "git commit --amend -mx"; do
        assert_command_names "${command}" 'mcp__git__amend_message (it replaces only the message, and is refused while anything is staged) from the git MCP server instead'
    done
}

@test "git commit --amend with anything but a message gets the generic refusal" {
    local command
    for command in \
        "git commit --amend" \
        "git commit --amend --no-edit" \
        "git commit --amend -am x" \
        "git commit --amend -a -m x" \
        "git commit --amend -m x README.md" \
        "git commit --amend -C HEAD" \
        "git commit --amend -m"; do
        assert_command_refused_generically "${command}" 'mcp__git__amend_message'
    done
}

@test "a fetch, ls-remote, pull, push or rebase naming origin or origin/main still names its tool" {
    local command
    # Sort order: alphabetical by key, ascending, case-insensitive
    local -A expected=(
        ['git fetch --prune origin']='fetch'
        ['git ls-remote origin']='ls_remote'
        ['git pull origin']='fast_forward'
        ['git push -u origin HEAD']='push'
        ['git rebase origin/main']='rebase_on_main'
    )
    for command in "${!expected[@]}"; do
        assert_command_names "${command}" "mcp__git__${expected[${command}]}"
    done
}

@test "the plain forms of subcommands with unanswerable variants still name their tools" {
    local command
    # Sort order: alphabetical by key, ascending, case-insensitive
    local -A expected=(
        ['git -c core.quotePath=false grep x']='grep'
        ['git add -A']='add'
        ['git apply x.patch']='apply'
        ['git checkout -- .gitignore']='restore'
        ['git checkout -- x']='restore'
        ['git diff --stat']='diff'
        ['git grep --files-with-matches x']='grep'
        ['git grep --fixed-strings --ignore-case --line-number x']='grep'
        ['git grep --name-only x HEAD']='grep'
        ['git grep -E -G -r x']='grep'
        ['git grep -e x -e y origin/main']='grep'
        ['git grep -Fil x -- src']='grep'
        ['git grep -I -h -H -z -q x']='grep'
        ['git ls-remote origin feat/x']='ls_remote'
        ['git pull --ff-only']='fast_forward'
        ['git push --force-with-lease']='push'
        ['git restore --staged x']='restore'
        ['git rev-parse --verify HEAD']='rev_parse'
        ['git switch -c feat/x']='create_branch'
    )
    for command in "${!expected[@]}"; do
        assert_command_names "${command}" "mcp__git__${expected[${command}]}"
    done
}

@test "an unmapped git subcommand gets the generic outright refusal" {
    assert_command_refused_generically "git bisect start"
    [[ "${output}" == *'git bisect has no git MCP tool'* ]]
    [[ "${output}" != *'this form of'* ]]
}

@test "a push, fetch, rebase or ls-remote whose arguments after origin ask for more than its tool gets the generic refusal" {
    local command
    for command in \
        "git push origin HEAD:feat/x" \
        "git push origin +feat/x" \
        "git push origin refs/heads/feat/x" \
        "git push origin feat/a feat/b" \
        "git push -u origin HEAD extra" \
        "git fetch origin main:main" \
        "git fetch origin +main" \
        "git fetch origin refs/pull/1/head" \
        "git fetch origin tag v1" \
        "git rebase origin/main feat/x" \
        "git ls-remote origin a b" \
        "git ls-remote origin refs/tags/v1" \
        "git ls-remote origin 'feat/*'"; do
        assert_command_refused_generically "${command}" 'from the git MCP server instead'
    done
}

@test "a push of HEAD or one plain branch and a fetch of a plain branch from origin still name their tools" {
    local command
    for command in "git push origin HEAD" "git push origin feat/x" "git push -u origin feat/x" "git push --force-with-lease origin feat/x"; do
        assert_command_names "${command}" 'mcp__git__push (it pushes only the current branch to origin; set force_with_lease for a force push) from the git MCP server instead'
    done
    assert_command_names "git fetch origin main" 'mcp__git__fetch from the git MCP server instead'
}

@test "git commit with only a message, signing or quiet option names the commit tool" {
    local command
    for command in \
        "git commit" \
        "git commit -m x" \
        "git commit --message=x" \
        "git commit -F msg.txt" \
        "git commit --file=msg.txt" \
        "git commit -Fmsg.txt" \
        "git commit -S -m x" \
        "git commit --gpg-sign=KEY -m x" \
        "git commit -q -m x"; do
        assert_command_names "${command}" 'mcp__git__commit from the git MCP server instead'
    done
    assert_command_names "git commit --amend -F msg.txt" 'mcp__git__amend_message'
}

@test "git commit with anything the commit tool lacks gets the generic refusal" {
    local command
    for command in \
        "git commit -a -m x" \
        "git commit -am x" \
        "git commit -m x README.md" \
        "git commit -m x -- README.md" \
        "git commit --no-verify -m x" \
        "git commit -n -m x" \
        "git commit --fixup HEAD" \
        "git commit -C HEAD" \
        "git commit --allow-empty -m x" \
        "git commit -m x --author=a" \
        "git commit -m"; do
        assert_command_refused_generically "${command}" 'from the git MCP server instead'
    done
}

@test "git branch gets the generic refusal for a non-option argument when listing and for any other option when deleting" {
    local command
    for command in "git branch feat/x" "git branch feat/x origin/main" "git branch --list 'feat/*'"; do
        assert_command_refused_generically "${command}" 'mcp__git__branches'
    done
    for command in "git branch -d -r origin/a" "git branch --delete --remotes origin/a" "git branch -d -f a"; do
        assert_command_refused_generically "${command}" 'mcp__git__delete_branch'
    done
    assert_command_names "git branch -d a b" 'mcp__git__delete_branch from the git MCP server instead'
    for command in "git branch" "git branch -a" "git branch -r -v"; do
        assert_command_names "${command}" 'mcp__git__branches from the git MCP server instead'
    done
}

@test "the generic refusal says only this form has no equivalent when the subcommand has a tool" {
    local command
    # Sort order: alphabetical by key, ascending, case-insensitive
    local -A expected=(
        ['git config user.email x@y']='config'
        ['git merge feature']='merge'
        ['git push --mirror']='push'
        ['git remote']='remote'
        ['git rev-list HEAD']='rev-list'
        ['git var GIT_EDITOR']='var'
    )
    for command in "${!expected[@]}"; do
        assert_command_refused_generically "${command}"
        [[ "${output}" == *"this form of git ${expected[${command}]} has no git MCP equivalent"* ]] || { echo "no form wording: ${command}: ${output}" >&2; return 1; }
        [[ "${output}" != *'has no git MCP tool'* ]] || { echo "subcommand wording: ${command}: ${output}" >&2; return 1; }
    done
}

@test "an unmapped form of a mapped subcommand gets the generic refusal" {
    assert_command_refused_generically "git rev-list HEAD"
    assert_command_refused_generically "git merge feature"
}

@test "git with no subcommand, only an option, or an unresolved subcommand gets the generic refusal" {
    assert_command_refused_generically "git"
    assert_command_refused_generically "git --version"
    # shellcheck disable=SC2016  # the literal $sub is the unresolved word under test
    assert_command_refused_generically 'git "$sub"'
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
