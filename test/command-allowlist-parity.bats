#!/usr/bin/env bats
# Asserts containers/base/development-full/claude-hooks/command-allowlist and
# containers/base/development-full/claude-managed-settings.json's permissions.allow stay
# in sync, per the MANDATORY rule in ai/local/claude-hooks.instructions.md
# ("Keep command-allowlist and claude-managed-settings.json in sync"). Without this,
# permissions.allow is free to silently drift behind command-allowlist - as it
# already had, by the time this test was added (#1313). Since #1331, the container
# runs under --permission-mode dontAsk rather than --dangerously-skip-permissions, so
# a missing entry is no longer inert - it is a build/test-cycle deadlock waiting to
# happen (e.g. a denied Monitor call, with every long-running command required to
# poll it). The non-Bash coverage test below (#1329) exists specifically to guard
# against exactly that.
#
# Reads static repo files only (no HOME/PATH/git interaction), so this
# intentionally skips the shared setup_isolated_env/cleanup_stubs sandbox
# other test/*.bats files use - REPO_ROOT is already set at source time by
# `load test_helper` below, independent of that sandbox.

load test_helper

ALLOWLIST="${REPO_ROOT}/containers/base/development-full/claude-hooks/command-allowlist"
BLOCKLIST="${REPO_ROOT}/containers/base/development-full/claude-hooks/command-blocklist"
SETTINGS="${REPO_ROOT}/containers/base/development-full/claude-managed-settings.json"

# Names deliberately absent from command-allowlist (so reject-obfuscated-commands rejects
# every OTHER invocation of them) but present in permissions.allow as a single narrow,
# argument-scoped exact entry (no trailing *) - a hook-level carve-out narrower than a
# blanket allowlist entry would permit. `set` is the first case (#1349): `set` generally
# is not allowlisted (would also permit `set -x` tracing, `set -o` reconfiguring shell
# options, `set --` reassigning positional parameters, bare `set` dumping every shell
# variable to stdout), but a dedicated Layer 4a check in reject-obfuscated-commands lets
# through exactly `set -e`, and claude-managed-settings.json's own permissions.allow needs its own
# matching `Bash(set -e)` entry - Claude Code's own permission layer is independent of and
# runs regardless of the hook layer, so the hook allowing a call is not sufficient on its
# own. command-allowlist's flat per-name model has no way to express "only with these exact
# arguments", so this is a deliberate exception the parity check below cannot derive
# automatically - same class of gap the #1315 NOTE above already anticipated for denies.
NARROW_ALLOW_ONLY_NAMES=(set)

@test "every command-allowlist entry has a matching claude-managed-settings.json permissions.allow entry, and vice versa, unless blocklisted or explicitly denied" {
    local allow_names blocklist_names deny_names settings_allow_names expected missing extra

    # Fail loud, not open: a $(...) pipeline reports its LAST command's exit
    # status, not grep's, so a missing/mistyped path would otherwise make
    # grep silently produce nothing, every set below empty, and the test
    # pass vacuously instead of catching the drift it exists to catch.
    [ -s "${ALLOWLIST}" ] || { echo "ALLOWLIST not found or empty: ${ALLOWLIST}" >&2; return 1; }
    [ -s "${BLOCKLIST}" ] || { echo "BLOCKLIST not found or empty: ${BLOCKLIST}" >&2; return 1; }
    [ -s "${SETTINGS}" ] || { echo "SETTINGS not found or empty: ${SETTINGS}" >&2; return 1; }

    # Same comment-stripping convention as reject-obfuscated-commands itself
    # uses on these exact two files, so an indented comment is handled the
    # same way by both consumers.
    allow_names=$(grep -vE '^[[:space:]]*(#|$)' "${ALLOWLIST}" | awk '{ print $1 }' | sort -u)
    blocklist_names=$(grep -vE '^[[:space:]]*(#|$)' "${BLOCKLIST}" | cut -f1 | sort -u)
    # Whole-command denies only - Bash(name), Bash(name *), or the no-space
    # Bash(name*) style also used elsewhere in this same deny array. A
    # narrow, args-scoped deny like Bash(dotnet tool install*) does NOT mean
    # "dotnet" itself needs no allow entry (dotnet still needs one for its
    # other, permitted invocations); only a deny that blocks the bare command
    # outright, e.g. Bash(sqlcmd *) or Bash(git *), does.
    #
    # NOTE for whoever implements #1315 (per-tool argument scoping for
    # high-risk denied/allowed tools): a future narrow allow override
    # alongside a whole-command deny for the same tool (e.g. a scoped
    # Bash(rm -v *) allow next to a Bash(rm *) deny) will trip the "extra"
    # check below, since a wholly-denied name is excluded from `expected`.
    # That is a deliberate exception this check cannot yet express - revisit
    # this logic together with whatever scoping design #1315 lands on.
    deny_names=$(jq -r '.permissions.deny[]' "${SETTINGS}" | sed -nE 's/^Bash\(([^ )*]+)( ?\*)?\)$/\1/p' | sort -u)
    # Extraction excludes '*' from the name (so a no-space Bash(name*) allow
    # entry isn't captured as "name*") and strips any leading path (so a
    # path-qualified entry like Bash(/usr/bin/ls -la) - a form
    # command-allowlist's own header documents as legitimate, matched by
    # basename - reduces to "ls" instead of "/usr/bin/ls").
    settings_allow_names=$(jq -r '.permissions.allow[]' "${SETTINGS}" | sed -nE 's/^Bash\(([^ )*]+).*/\1/p' | sed -E 's|.*/||' | sort -u)

    # A name genuinely needs a permissions.allow entry only if command-allowlist
    # permits it AND command-blocklist doesn't shadow it into a no-op (blocklist
    # wins) AND it isn't wholly denied on purpose (e.g. sqlcmd).
    expected=$(comm -23 <(printf '%s\n' "${allow_names}") <(printf '%s\n' "${blocklist_names}"))
    expected=$(comm -23 <(printf '%s\n' "${expected}") <(printf '%s\n' "${deny_names}"))

    missing=$(comm -23 <(printf '%s\n' "${expected}") <(printf '%s\n' "${settings_allow_names}"))
    # Reverse direction: an allow entry with no corresponding expected name
    # is either stale (its command-allowlist entry was removed but this
    # wasn't) or a contradiction (a blocklisted/denied name re-added to
    # permissions.allow) - both are drift this test exists to catch, not
    # just the missing-entry direction.
    extra=$(comm -13 <(printf '%s\n' "${expected}") <(printf '%s\n' "${settings_allow_names}"))
    extra=$(comm -23 <(printf '%s\n' "${extra}") <(printf '%s\n' "${NARROW_ALLOW_ONLY_NAMES[@]}" | sort -u))

    # Report both directions in the same run - neither check short-circuits
    # the other, so simultaneous missing+extra drift is never masked behind
    # a single re-run.
    local failed=0

    if [ -n "${missing}" ]; then
        echo "command-allowlist name(s) with no matching claude-managed-settings.json permissions.allow entry - add Bash(<name> ...) there (or, if deliberately excluded, add it to command-blocklist, or to permissions.deny as a whole-command Bash(<name> *) block, and document why in ai/local/claude-hooks.instructions.md):" >&2
        echo "${missing}" >&2
        failed=1
    fi

    if [ -n "${extra}" ]; then
        echo "claude-managed-settings.json permissions.allow name(s) with no command-allowlist entry to justify them (stale after a command-allowlist removal, or a contradiction with command-blocklist/permissions.deny) - remove the entry, or add the name back to command-allowlist if it's still meant to be usable:" >&2
        echo "${extra}" >&2
        failed=1
    fi

    [ "${failed}" -eq 0 ]
}

# Raw gh is denied to the agent's Bash tool (#1805), and so is the cfwf CLI apart from the two
# commands with no MCP tool yet (#2174, #2176): every GitHub operation goes through the cfwf MCP
# tools. The permission rules allow only those two, never Bash(cfwf *), and the command-allowlist
# hook refuses the rest, so cfwf stays a writer there.
@test "raw gh is denied to the agent by both layers, and the cfwf CLI only for its two commands (#1805, #2174, #2176)" {
    [ -s "${SETTINGS}" ] || { echo "SETTINGS not found or empty: ${SETTINGS}" >&2; return 1; }

    local deny_entries allow_entries gh_allow
    deny_entries=$(jq -r '.permissions.deny[]' "${SETTINGS}")
    allow_entries=$(jq -r '.permissions.allow[]' "${SETTINGS}")
    printf '%s\n' "${deny_entries}" | grep -qxF 'Bash(gh)'
    printf '%s\n' "${deny_entries}" | grep -qxF 'Bash(gh *)'
    gh_allow=$(printf '%s\n' "${allow_entries}" | grep -E '^Bash\(([^ )]*/)?gh([ )*]|$)' || true)
    [ -z "${gh_allow}" ] || { echo "permissions.allow still allows raw gh:" >&2; echo "${gh_allow}" >&2; return 1; }
    run grep -qxF 'Bash(cfwf *)' <<< "${allow_entries}"
    [ "${status}" -ne 0 ]
    local entry
    for entry in 'Bash(cfwf workflow-status *)' 'Bash(cfwf issue plan-status *)'; do
        printf '%s\n' "${allow_entries}" | grep -qxF "${entry}"
    done
    [ "$(printf '%s\n' "${allow_entries}" | grep -c '^Bash(cfwf ')" -eq 2 ]
    printf '%s\n' "${allow_entries}" | grep -qxF 'mcp__cfwf__*'

    run grep -E '^[[:space:]]*gh[[:space:]]' "${ALLOWLIST}"
    [ "${status}" -ne 0 ]
    grep -qE '^[[:space:]]*cfwf[[:space:]]+writer$' "${ALLOWLIST}"
    grep -qxF "$(printf 'gh\t%s' 'is not permitted - raw gh is not available to agents; use the cfwf MCP tools (mcp__cfwf__*)')" "${BLOCKLIST}"
    run grep -E '^cfwf([[:space:]]|$)' "${BLOCKLIST}"
    [ "${status}" -ne 0 ]
}

# Raw git is denied to the agent's Bash tool the way raw gh is (#2111): every git operation goes
# through the git MCP tools. require-git-mcp names the tool for each subcommand; the blocklist
# entry is the hook layer's own refusal, naming mcp__git__*.
@test "raw git is denied to the agent by both layers, and the git MCP tools are allowed (#2111)" {
    [ -s "${SETTINGS}" ] || { echo "SETTINGS not found or empty: ${SETTINGS}" >&2; return 1; }

    local deny_entries allow_entries git_allow
    deny_entries=$(jq -r '.permissions.deny[]' "${SETTINGS}")
    allow_entries=$(jq -r '.permissions.allow[]' "${SETTINGS}")
    printf '%s\n' "${deny_entries}" | grep -qxF 'Bash(git)'
    printf '%s\n' "${deny_entries}" | grep -qxF 'Bash(git *)'
    git_allow=$(printf '%s\n' "${allow_entries}" | grep -E '^Bash\(([^ )]*/)?git([ )*]|$)' || true)
    [ -z "${git_allow}" ] || { echo "permissions.allow still allows raw git:" >&2; echo "${git_allow}" >&2; return 1; }
    printf '%s\n' "${allow_entries}" | grep -qxF 'mcp__git__*'

    run grep -E '^[[:space:]]*git[[:space:]]' "${ALLOWLIST}"
    [ "${status}" -ne 0 ]
    grep -qxF "$(printf 'git\t%s' 'is not permitted - raw git is not available to agents; use the git MCP tools (mcp__git__*)')" "${BLOCKLIST}"
}

# enforce-allowed-dirs treats a command with no valid classification as unclassified and blocks
# it, so an entry added without deciding whether the command writes files fails at runtime; this
# fails the build first, naming the entries, so the decision is made when the entry is added. The
# pattern is enforce-allowed-dirs' own CLASSIFIED_LINE_RE, read from the hook so the two cannot
# drift apart.
ENFORCE_ALLOWED_DIRS="${REPO_ROOT}/containers/base/development-full/claude-hooks/enforce-allowed-dirs"
CLASSIFIED_ENTRY_RE=$(sed -n "s/^CLASSIFIED_LINE_RE='\(.*\)'$/\1/p" "${ENFORCE_ALLOWED_DIRS}")

# Prints every entry of allowlist file $1 that is not a name followed by exactly one valid
# classification. An empty pattern would match every line and report nothing, so it fails.
unclassified_entries() {
    [ -n "${CLASSIFIED_ENTRY_RE}" ] || { echo "could not read CLASSIFIED_LINE_RE from ${ENFORCE_ALLOWED_DIRS}" >&2; return 1; }
    grep -vE '^[[:space:]]*(#|$)' "$1" | grep -vE "${CLASSIFIED_ENTRY_RE}" || true
}

@test "every command-allowlist entry is classified as exactly one of writer or read-only" {
    [ -s "${ALLOWLIST}" ] || { echo "ALLOWLIST not found or empty: ${ALLOWLIST}" >&2; return 1; }

    local unclassified
    [ "$(grep -cvE '^[[:space:]]*(#|$)' "${ALLOWLIST}")" -gt 0 ]
    unclassified=$(unclassified_entries "${ALLOWLIST}")

    if [ -n "${unclassified}" ]; then
        echo "command-allowlist entries without exactly one writer/read-only classification - add one (writer when in doubt):" >&2
        echo "${unclassified}" >&2
        return 1
    fi
}

@test "the classification check reports an unclassified, misspelt or over-long entry" {
    local fixture="${BATS_TEST_TMPDIR}/command-allowlist"
    printf '%s\n' '# comment' '' 'ls read-only' 'sed    writer' 'cat' 'grep reader' 'tee writer extra' > "${fixture}"
    run unclassified_entries "${fixture}"
    [ "${output}" = "cat
grep reader
tee writer extra" ]
}

# Non-Bash tool names the agent's mandated workflow provably needs (#1329), independent
# of the parity check above - that check only ever compares Bash(...) entries, so a bare
# non-Bash entry (Monitor, Edit, ...) is invisible to it in either direction. Confirmed
# via #1330's compat spike that no tool is read-only-exempt from an explicit allow entry
# under --permission-mode dontAsk (the one tool tested there without an entry, WebFetch,
# was denied outright) - so every one of these is required, not a
# defensive guess. EnterWorktree is deliberately absent: block-git-worktree already gates
# it via a PreToolUse hook (claude-managed-settings.json's own hooks.PreToolUse), and omitting an
# allow entry here reinforces that rather than letting the permission layer approve what
# the hook is meant to block.
EXPECTED_NON_BASH_TOOLS=(
    Agent
    BashOutput
    Edit
    Glob
    Grep
    KillShell
    Monitor
    NotebookEdit
    Read
    SlashCommand
    Task
    TodoWrite
    WebFetch
    WebSearch
    Write
)

@test "claude-managed-settings.json permissions.allow contains every non-Bash tool the mandated workflow needs" {
    [ -s "${SETTINGS}" ] || { echo "SETTINGS not found or empty: ${SETTINGS}" >&2; return 1; }

    local settings_bare_names missing tool
    settings_bare_names=$(jq -r '.permissions.allow[] | select(test("^[A-Za-z]+$"))' "${SETTINGS}" | sort -u)

    missing=""
    for tool in "${EXPECTED_NON_BASH_TOOLS[@]}"; do
        printf '%s\n' "${settings_bare_names}" | grep -qxF "${tool}" \
            || missing="${missing}${tool}
"
    done

    if [ -n "${missing}" ]; then
        echo "claude-managed-settings.json permissions.allow is missing bare (non-Bash) entries required by #1329:" >&2
        printf '%s' "${missing}" >&2
        return 1
    fi
}

# A Read/Edit deny with a ** glob makes the permission checker escalate every Bash command
# that names a directory (grep -r, find, cd) to the user, since it cannot prove no matching
# file is under that directory: dozens of prompts per session (#1419). Known secret files are
# denied by their real path instead, and the Bash text-match denies for them must require a
# slash before the name so the cs-template search-exclusion form (--exclude='.database') does
# not trip them.
@test "claude-managed-settings.json permissions.deny has no Read/Edit entry beginning with **/ and keeps the ~/.database rules (#1419)" {
    [ -s "${SETTINGS}" ] || { echo "SETTINGS not found or empty: ${SETTINGS}" >&2; return 1; }

    local deny_entries
    deny_entries=$(jq -r '.permissions.deny[]' "${SETTINGS}")
    run grep -E '^(Read|Edit)\(\*\*/' <<< "${deny_entries}"
    [ "${status}" -ne 0 ]
    printf '%s\n' "${deny_entries}" | grep -qxF 'Read(~/.database)'
    printf '%s\n' "${deny_entries}" | grep -qxF 'Edit(~/.database)'
    printf '%s\n' "${deny_entries}" | grep -qxF 'Bash(sqlcmd *)'
    local cmd
    for cmd in cat grep find; do
        printf '%s\n' "${deny_entries}" | grep -qxF "Bash(${cmd} */.database*)"
        run grep -xF "Bash(${cmd} *.database*)" <<< "${deny_entries}"
        [ "${status}" -ne 0 ]
    done
}

# Agents bump a transitive dependency in package-lock.json with `npm update <pkg> --package-lock-only`
# (#1921), so npm update is allowed in the same plain shape as npm install: one entry with the
# subcommand as the literal first word. A blanket Bash(npm *) or an entry with an option before the
# subcommand (such as npm --prefix <dir> update) is the wildcard-before-the-subcommand shape the
# subcommand rule forbids, so --prefix goes after the subcommand, where enforce-allowed-dirs checks
# it, and the later-position config-option denies cover npm update as they do every subcommand.
@test "npm update is allowed in the same plain-subcommand shape as npm install, with no wider npm entry (#1921)" {
    local allow_entries deny_entries wide opt
    if [ ! -s "${SETTINGS}" ]; then
        echo "SETTINGS not found or empty: ${SETTINGS}" >&2
        return 1
    fi
    allow_entries=$(jq -r '.permissions.allow[]' "${SETTINGS}")
    deny_entries=$(jq -r '.permissions.deny[]' "${SETTINGS}")

    printf '%s\n' "${allow_entries}" | grep -qxF 'Bash(npm install *)'
    printf '%s\n' "${allow_entries}" | grep -qxF 'Bash(npm update *)'

    wide=$(printf '%s\n' "${allow_entries}" | grep -E '^Bash\(npm( \*|\*| -)' | grep -vxF 'Bash(npm --version)' || true)
    if [ -n "${wide}" ]; then
        echo "permissions.allow has an npm entry wider than one plain subcommand:" >&2
        echo "${wide}" >&2
        return 1
    fi

    for opt in globalconfig script-shell userconfig; do
        printf '%s\n' "${deny_entries}" | grep -qxF "Bash(npm * --${opt}*)"
        printf '%s\n' "${deny_entries}" | grep -qxF "Bash(npm * -${opt}*)"
    done
}

# The build-dotnet MCP server runs these as jobs, so the raw commands are denied (plain and after
# cd), and nothing in permissions.allow names them. block-dotnet-tool-install refuses the same
# subcommands whatever shape the command takes; these entries are the permission-layer half.
@test "the dotnet commands the build-dotnet MCP server covers are denied, and the others stay allowed" {
    local allow_entries deny_entries sub prefix tool covered_allow
    if [ ! -s "${SETTINGS}" ]; then
        echo "SETTINGS not found or empty: ${SETTINGS}" >&2
        return 1
    fi
    allow_entries=$(jq -r '.permissions.allow[]' "${SETTINGS}")
    deny_entries=$(jq -r '.permissions.deny[]' "${SETTINGS}")

    for prefix in "" "cd * && "; do
        for sub in build buildcheck clean cscleanup format "package search" reportgenerator restore test; do
            printf '%s\n' "${deny_entries}" | grep -qxF "Bash(${prefix}dotnet ${sub})"
            printf '%s\n' "${deny_entries}" | grep -qxF "Bash(${prefix}dotnet ${sub} *)"
        done
        for tool in buildcheck cscleanup csharpier reportgenerator; do
            printf '%s\n' "${deny_entries}" | grep -qxF "Bash(${prefix}dotnet tool run ${tool}*)"
            printf '%s\n' "${deny_entries}" | grep -qxF "Bash(${prefix}dotnet tool run dotnet-${tool}*)"
        done
        printf '%s\n' "${deny_entries}" | grep -qxF "Bash(${prefix}dotnet tool run dotnet-format*)"
        printf '%s\n' "${deny_entries}" | grep -qxF "Bash(${prefix}dotnet tool exec*)"
        printf '%s\n' "${deny_entries}" | grep -qxF "Bash(${prefix}dotnet csharpier)"
        printf '%s\n' "${deny_entries}" | grep -qxF "Bash(${prefix}dotnet csharpier *)"
    done

    # The bare buildcheck command runs the same check, so it is denied by both layers too.
    printf '%s\n' "${deny_entries}" | grep -qxF 'Bash(buildcheck)'
    printf '%s\n' "${deny_entries}" | grep -qxF 'Bash(buildcheck *)'
    run grep -E '^[[:space:]]*buildcheck[[:space:]]' "${ALLOWLIST}"
    [ "${status}" -ne 0 ]
    grep -qxF "$(printf 'buildcheck\t%s' "is not permitted - use the build-dotnet MCP server's buildcheck tool (mcp__build-dotnet__buildcheck) instead")" "${BLOCKLIST}"

    covered_allow=$(printf '%s\n' "${allow_entries}" | grep -E '^Bash\(((cd \* && )?dotnet (build|buildcheck|clean|cscleanup|csharpier|format|package|reportgenerator|restore|test)|buildcheck)( |\)|\*)' || true)
    if [ -n "${covered_allow}" ]; then
        echo "permissions.allow still allows a dotnet command the build-dotnet MCP server covers:" >&2
        echo "${covered_allow}" >&2
        return 1
    fi

    for sub in "--*" "buildversion *" "changelog *" "code-analysis *" "dotnet-script *" "nuget *" "pack *" "publish *" "run *" "tool *" "tsqllint *"; do
        printf '%s\n' "${allow_entries}" | grep -qxF "Bash(dotnet ${sub})"
        printf '%s\n' "${allow_entries}" | grep -qxF "Bash(cd * && dotnet ${sub})"
    done
    printf '%s\n' "${allow_entries}" | grep -qxF 'Bash(dotnet nuget list source)'
    printf '%s\n' "${allow_entries}" | grep -qxF 'mcp__build-dotnet__*'
}

# cfwf-task-wait replaced cfwf task wait (#2176). It is a command of its own: allowed by both
# layers, classified read-only (it only reads the output file it waits on), and never matched by a
# cfwf permission rule, whose patterns all need the word cfwf followed by a space.
@test "cfwf-task-wait is allowed by both layers, read-only, and no cfwf deny rule matches it (#2176)" {
    local entry pattern call='cfwf-task-wait --output /tmp/claude-1000/tasks/b1.output --timeout 570'
    jq -r '.permissions.allow[]' "${SETTINGS}" | grep -qxF 'Bash(cfwf-task-wait *)'
    grep -qE '^cfwf-task-wait[[:space:]]+read-only$' "${ALLOWLIST}"

    # Each Bash(...) deny rule as Claude Code matches it: a prefix with * as a wildcard.
    while IFS= read -r entry; do
        [[ "${entry}" == 'Bash('*')' ]] || continue
        pattern="${entry#Bash(}"
        pattern="${pattern%)}"
        # shellcheck disable=SC2053  # the right side is a glob on purpose
        if [[ "${call}" == ${pattern} ]]; then
            echo "the deny rule ${entry} matches ${call}" >&2
            return 1
        fi
    done < <(jq -r '.permissions.deny[]' "${SETTINGS}")
    # The cfwf deny rules exist, so the loop above checked something.
    [ "$(jq -r '.permissions.deny[]' "${SETTINGS}" | grep -c '^Bash(cfwf ')" -gt 0 ]
}
