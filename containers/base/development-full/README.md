# development-full

Base image: `ghcr.io/credfeto/development-credfeto-tools:latest`

This is stage 6 of the development base image chain:

```text
development-tools  →  development-node  →  development-python
    →  development-dotnet-tools  →  development-credfeto-tools  →  development-full
```

It layers a curated set of Claude Code skill repositories, the `credfeto-ai-skills`
Claude Code agents, baked-in Claude Code settings/hooks, and a tamper-resistant
global pre-commit hook chain on top of `development-credfeto-tools`. The NuGet
configuration, `claude-code`, and all the .NET global tools (both stable
third-party and first-party Credfeto.*/FunFair.*) are inherited from
`development-dotnet-tools` / `development-credfeto-tools`. See those images' own
READMEs for what they install and why they're split out.

---

## What it installs

### Skill repos cloned

| Destination | Source | Notes |
| --- | --- | --- |
| `/opt/dotnet-claude-kit` | `github.com/codewithmukesh/dotnet-claude-kit` | Full shallow clone; root:root ownership |
| `/opt/wshobson-agents` | `github.com/wshobson/agents` | Sparse checkout of three plugins only: `plugins/javascript-typescript`, `plugins/python-development`, `plugins/shell-scripting`; root:root ownership |
| `/opt/cc-devops-skills` | `github.com/akin-ozer/cc-devops-skills` | Full shallow clone; root:root ownership |
| `/opt/markdown-linter-fixer` | `github.com/s2005/markdown-linter-fixer-skill` | Shallow clone pinned to the tag in `MARKDOWN_LINTER_FIXER_REF` (default `v1.5.4`); root:root ownership |
| `/opt/dotnet-skills` | `github.com/dotnet/skills` | Sparse checkout of seven plugins only: `plugins/dotnet`, `plugins/dotnet-advanced`, `plugins/dotnet-diag`, `plugins/dotnet-msbuild`, `plugins/dotnet-nuget`, `plugins/dotnet-test`, `plugins/dotnet-upgrade`; pinned to `DOTNET_SKILLS_COMMIT` (no usable tag, see pin-policy comment in the Dockerfile); root:root ownership |

### Linking skills into `~/.claude/skills`

Claude Code discovers "personal" skills as immediate subdirectories of `~/.claude/skills/`, each
containing a `SKILL.md`. The repos above nest their skills at different depths, so after cloning,
every individual skill directory is symlinked into `/home/developer/.claude/skills/<name>` (not the repo
roots themselves):

| Repo | Skills subpath | Skill count |
| --- | --- | --- |
| `/opt/dotnet-claude-kit` | `skills/<name>/` | 45 |
| `/opt/wshobson-agents` | `plugins/{javascript-typescript,python-development,shell-scripting}/skills/<name>/` | 23 |
| `/opt/cc-devops-skills` | `devops-skills-plugin/skills/<name>/` | 31 |
| `/opt/markdown-linter-fixer` | `skills/<name>/` | 1 |
| `/opt/dotnet-skills` | `plugins/{dotnet,dotnet-advanced,dotnet-diag,dotnet-msbuild,dotnet-nuget,dotnet-test,dotnet-upgrade}/skills/<name>/` | counted dynamically, see Stage 1 sanity check |

The symlinking step is driven by a `find -mindepth 1 -maxdepth 1 -type d` loop over each repo's `skills/`
subtree (not a hardcoded name list), so newly added upstream skills are picked up automatically on the
next build as long as they still land under a `skills/` folder. The build fails if two repos ever produce
a skill with the same name. `/home/developer/.claude/skills/` and every symlink in it are root:root, so
`developer` can read/execute through them (to resolve and use the skill) but cannot add, remove, or
retarget entries directly. See [Limits of the root-owned `~/.claude`](#limits-of-the-root-owned-claude)
for what this does not stop.

### Linking agents into `~/.claude/agents`

Claude Code discovers "personal" subagents as `*.md` files directly under `~/.claude/agents/`.
`/opt/credfeto-ai-skills` keeps each agent at `ai/agents/<name>/AGENT.md`, next to non-agent files such
as `config.yaml` and `install`. Every `ai/agents/<name>/` subdirectory that contains an `AGENT.md` has
that file symlinked to `/home/developer/.claude/agents/credfeto-<name>.md`; everything else under
`ai/agents/` is ignored. Upstream's `ai/agents/install` script is not run.

The build fails if `ai/agents/` is missing, if any link cannot be created, or if no agents are
linked. The number of links is recorded in `/opt/.claude-agent-count`.
`/home/developer/.claude/agents/` and every symlink in it are root:root, so `developer` can read the
agent definitions but cannot add, remove, or retarget entries directly. See
[Limits of the root-owned `~/.claude`](#limits-of-the-root-owned-claude) for what this does not stop.

### Baked-in Claude Code settings, policy-limits, and hooks

`containers/base/development-full/claude-user-settings.json`, `claude-policy-limits.json`,
`claude-managed-settings.json`, and
`claude-hooks/{reject-obfuscated-commands,enforce-allowed-dirs,block-config-skills,enforce-git-identity,enforce-git-policy,block-git-worktree,block-dotnet-tool-install,block-github-mcp-write-tools,enforce-ssh-host-and-key,enforce-curl-host,enforce-background-for-long-running-commands,cache-gh-lookups,block-secret-file-reads,command-allowlist,command-blocklist,env-var-blocklist,allowed-dirs,secret-files}` are version-controlled,
copied into the image at `/home/developer/.claude/{settings.json,policy-limits.json}` (the preferences
half only) and
`/etc/claude-code/{managed-settings.json,hooks/{reject-obfuscated-commands,enforce-allowed-dirs,block-config-skills,enforce-git-identity,enforce-git-policy,block-git-worktree,block-dotnet-tool-install,block-github-mcp-write-tools,enforce-ssh-host-and-key,enforce-curl-host,enforce-background-for-long-running-commands,cache-gh-lookups,block-secret-file-reads,command-allowlist,command-blocklist,env-var-blocklist,allowed-dirs,secret-files}}` as root:root
0444 (files) / 0755 (hook scripts and directories), read-only for `developer`. Claude Code reads
`/etc/claude-code/managed-settings.json` ahead of every user and project settings file, and its
`allowManagedPermissionRulesOnly`/`allowManagedHooksOnly`/`allowManagedMcpServersOnly` locks stop a repo's
`.claude/settings*.json` adding permissions, hooks or MCP servers. `reject-obfuscated-commands`
runs first in the `PreToolUse` hook chain, ahead of every other hook, and parses each Bash command with
`shfmt` (a real shell parser, baked into this image) rather than text-scanning: any non-printable or
non-ASCII byte, any command that fails to parse, any command name that is not a single plain literal word
(quote-splices, escapes, substitutions, brace/`${IFS}` expansion), function definitions,
`declare`/`export` clauses, and assignments to variables on `claude-hooks/env-var-blocklist` (IFS, PATH,
LD_*, GIT_*, ...) are all rejected categorically. Surviving command names are then policy-checked against
two data files baked in alongside the hook: names on `claude-hooks/command-blocklist` (eval, sub-shells,
wrapper commands like sudo/env/nice/timeout) are rejected with a per-name message, and anything not on
`claude-hooks/command-allowlist` (known-good tools, matched by basename for path-qualified invocations) is
rejected too — extending policy is a one-line data-file change, not hook logic. A data file that is
missing or unreadable (a dangling symlink into a moved checkout, say) rejects every command rather than
being read as an empty policy; the message names the file, not its host path. Known interpreters
(python3, ...) are additionally refused inline-code flags (`-c`/`-e`/...). `enforce-allowed-dirs` runs
second, on the already-normalised command: every directory- or path-taking argument of `cd`/`pushd`,
`git -C`, `npm --prefix`, `find` (starting points), `rm`/`mv`/`cp` (operands) and the `node` script
(which must also sit under `.github/actions/`) must resolve (symlinks followed) under one of the roots listed in `claude-hooks/allowed-dirs` (baked root:root 0444 with the
agent container's three mounts, `/workspace/repo`, `/workspace/rules`, `/workspace/tmp`), and the flags
that turn a path argument into code execution (`git --exec-path`/`--git-dir`/`--work-tree`/`--namespace`/
`--super-prefix`, every `git -c` key outside a short allowlist of inert display/behaviour keys,
`npm --script-shell`/`--userconfig`/`--globalconfig`, `find -exec`/`-execdir`/`-ok`/`-okdir`/`-delete`/`-D`/`-O`,
`rm --no-preserve-root`) are denied outright. It also holds every path a command writes (the writing
redirections, and the arguments of every command `claude-hooks/command-allowlist` classifies as `writer`;
an unclassified command is blocked) to the same roots and away from Claude Code's own configuration, and
checks Edit/Write/NotebookEdit paths against that configuration. This is
the check `claude-managed-settings.json`'s own rule syntax cannot express (it has only literal text and `*`, so a
`git -C <dir> ...` allow entry needs a `*` in the directory position that also matches any option injected
there, the source of Claude Code's "has a wildcard before the rest of the command" startup warning); with
the hook in place the per-subcommand wildcard entries are gone from `permissions.allow` and the same flags
are also listed in `permissions.deny` as belt-and-braces. See `claude-hooks.instructions.md` for the path
resolution rules and the host-side `allowed-dirs.local` override. `enforce-git-policy` uses the
same shfmt-parsed AST and blocks git commands that don't use `git -C <dir>` (plus `eval`/`source`, whose
arguments it cannot verify); both hooks fail closed if shfmt is missing or the command does not parse,
and `enforce-allowed-dirs` also fails closed when `command-allowlist`, or `allowed-dirs` for a check that
needs roots, is missing or unreadable.
`block-secret-file-reads` runs after `enforce-allowed-dirs`, and is also registered for
`Edit|Write|NotebookEdit` and `Read`: it blocks any tool call that reads or writes a file whose basename
matches a pattern in `claude-hooks/secret-files` (`.env`, `.env.*`, `*.env` and `.database` by default;
`.env.example` is always exempt), and fails closed if jq, shfmt or realpath is missing or the payload or
command does not parse.
`enforce-git-identity` blocks `git commit`/`fetch`/`pull`/`rebase`/`merge`/`cherry-pick`/`revert`/`am` unless
git identity and GPG signing are correctly configured, and runs before `enforce-git-policy` in the chain.
`block-git-worktree` runs after `enforce-git-policy`, and uses the same shfmt-parsed AST to block
`git worktree add` (creating a new linked worktree; `list`/`remove`/`prune`/... stay allowed) — a linked
worktree splits repo state across multiple checkouts sharing one object store, which has previously left
a primary checkout registered as bare with no work tree of its own; it also fails closed if shfmt is
missing or the command does not parse. `block-dotnet-tool-install` runs next, using the same shfmt-parsed
AST to block `dotnet tool install` (local or global; `list`/`restore`/`uninstall`/`update`/`run`/... stay
allowed), `dotnet tool exec` and `dotnet new tool-manifest` — this container's .NET global tools are pinned
and baked into the image at build time, and each would add or run an unpinned, unreviewed tool outside that
set. It also blocks the commands the build-dotnet MCP server runs (`dotnet build`, `test`, `restore`,
`clean`, `cscleanup`, `buildcheck`, `format`, `reportgenerator`, `package search`, and `dotnet tool run`
of those tools), naming the MCP tool to use, in any position in the command and behind leading options; it
also fails closed if shfmt is missing or the command does not parse. `block-github-mcp-write-tools` is
registered against a separate `mcp__github__.*` matcher, not the `Bash` chain above: it reads only
`.tool_name` (there is no command string for an MCP tool call) and blocks the five GitHub MCP tools
that write through the API directly (`create_or_update_file`, `delete_file`, `push_files`,
`merge_pull_request`, `update_pull_request_branch`), since those bypass every local git hook this repo
relies on (pre-commit, commit-msg, pre-push); it fails closed on a missing/empty `tool_name`.
`enforce-ssh-host-and-key` runs next,
restricting `ssh` to a strict `user@host.lan` grammar with a usable key already loaded in the forwarded
ssh-agent, since `claude-managed-settings.json`'s own `Bash(ssh *)` allow entry is otherwise blanket; see
`claude-hooks.instructions.md` for the full grammar/host-allowlist rules. `enforce-background-for-long-running-commands`
runs next, using the same shfmt-parsed AST to block `git commit`, a directly-invoked `pre-commit`,
`pre-commit-check`, `buildtest`, `npm test`, and `bun test` unless the tool
call sets `run_in_background: true` (a call that omits the field entirely is treated the same as `false`);
these commands have no bounded, predictable duration, and a foreground run that outlives the tool's own timeout is killed mid-run,
skipping the target process's own cleanup; it also fails closed if shfmt is missing or the command does
not parse. `cache-gh-lookups` runs last and, unlike every hook above, never blocks: it rewrites an exact,
whole-command `gh api user --jq '.login'` call into a read of a small persistent cache file instead
(populating it first if it isn't there yet); anything else (a parse failure, missing shfmt, or a
non-matching command) just passes through to the normal permission check.
Every hook command in `managed-settings.json`'s `PreToolUse` block is an absolute
`/etc/claude-code/hooks/<name>` path (`/etc/claude-code/hooks/reject-obfuscated-commands`,
`/etc/claude-code/hooks/enforce-allowed-dirs`, `/etc/claude-code/hooks/block-secret-file-reads`,
`/etc/claude-code/hooks/block-config-skills`, `/etc/claude-code/hooks/enforce-git-identity`,
`/etc/claude-code/hooks/enforce-git-policy`,
`/etc/claude-code/hooks/block-git-worktree`, `/etc/claude-code/hooks/block-dotnet-tool-install`,
`/etc/claude-code/hooks/block-github-mcp-write-tools`, `/etc/claude-code/hooks/enforce-ssh-host-and-key`,
`/etc/claude-code/hooks/enforce-curl-host`,
`/etc/claude-code/hooks/enforce-background-for-long-running-commands`, and
`/etc/claude-code/hooks/cache-gh-lookups`), with no bare command looked up on `PATH`, so the same
root-owned copies run in the container and on a host set up with `install-claude-hooks` below. The
Dockerfile's own build-time sanity check fails the build if any hook command is anything else.
`oneshot` does not bind-mount over any of these
paths at runtime (see `containers/agent/Dockerfile` for the full mount contract) — only `CLAUDE.md` and
the persistent state subdirectories (`sessions/`, `session-env/`, `plans/`, `cache/`, `backups/`) and the
per-work-item transcript directory (`projects/`) are mounted per invocation.

`claude-managed-mcp.json` is copied to `/etc/claude-code/managed-mcp.json` (root:root 0444), and
`claude-mcp/cfwf-mcp-headers`, `claude-mcp/kb-mcp-headers`, `claude-mcp/build-dotnet-mcp`, `claude-mcp/build-node-mcp`, `claude-mcp/build-python-mcp`, `claude-mcp/changelog-mcp`, `claude-mcp/git-mcp` and the shared `claude-mcp/dotnet-tool-mcp-launcher` they source to `/etc/claude-code/mcp/` (root:root 0755). The file defines
the only MCP servers Claude Code loads in the container: `cfwf`, an HTTP server at
`https://workflow-mcp.markridgwell.com/mcp`, `kb`, an HTTP server at `https://memory.markridgwell.com/dev/mcp`
(described below), `build-dotnet`, `build-node`, `build-python`, `changelog`, `git` and `codegraph` (all also described below). Those eight are required. The file
may list others, such as `rider` and `webstorm`, the JetBrains IDEs' own MCP servers on the loopback address, which are
allowed and not checked (#1850). While the file exists it has exclusive control, so no user,
project, plugin or `--mcp-config` server can be added. `mcp__cfwf__*` in `permissions.allow` lets every
agent use all of its tools. The file is world-readable, so it holds no token. Its `headersHelper`, the
root-owned `cfwf-mcp-headers`, runs at connect time and prints `{"Authorization":"Bearer <token>"}`. The
token comes from the root-owned token broker while its socket exists (the agent container), and
otherwise from `GH_ENTERPRISE_TOKEN`, then `GH_TOKEN`, then `gh auth token`. With no token it exits
non-zero and prints nothing, and the token is never written to stderr, a file or the image.
`enforce-curl-host` denies the server's host, so an agent cannot send a token there with `curl`. See
[docs/development/claude-hooks.md](../../../docs/development/claude-hooks.md#the-cfwf-mcp-server).

`kb` is the knowledge-base MCP server, and `mcp__kb__*` in `permissions.allow` allows all of its tools, with
no deny entries. Its `headersHelper`, the root-owned `kb-mcp-headers`, prints
`{"Authorization":"Bearer <token>"}` from `KB_MCP_TOKEN` or, when that is unset, from the first line of
`${XDG_CONFIG_HOME:-$HOME/.config}/kb-mcp/token`, read only when that file is a regular file owned by the
user with mode 0600. In the container it comes from the token broker instead: `oneshot` turns an optional
`KB_MCP_TOKEN=` line in `orchestrator/.env` into a per-container Podman secret, `kb-mcp-token-<container>`,
mounted as the root-only file `/run/secrets/kb-mcp-token` that only the broker reads, and removes it on exit.
With no token the helper exits non-zero and prints nothing, so the session starts
with `kb` shown as failed to connect. See
[docs/development/claude-hooks.md](../../../docs/development/claude-hooks.md#the-kb-mcp-server).

The token broker, `token-broker/token-broker` installed as `/usr/local/sbin/token-broker`, is started as root
by the agent container's entrypoint before it drops to `developer` with `setpriv`. It serves MCP headers only to
the helpers Claude Code runs, and runs `gh` (the real binary is moved to `/usr/libexec/token-broker/gh`;
`/usr/bin/gh` is a wrapper) with the GitHub token for the developer user, refusing requests that could
send the token elsewhere or print it. See
[docs/development/claude-hooks.md](../../../docs/development/claude-hooks.md#the-token-broker).

`build-dotnet` is the .NET build, test and coverage MCP server (#1818), `credfeto-build-dotnet` from the
`Credfeto.Build.Dotnet.Server` package that `development-credfeto-tools` installs. It is a stdio server
started by the root-owned wrapper `/etc/claude-code/mcp/build-dotnet-mcp`, with no `env`, and
`mcp__build-dotnet__*` in `permissions.allow` allows all of its tools. It is registered for every session,
whatever the repository's language. The wrapper is a thin entry: it names the tool and sources the shared,
root-owned `/etc/claude-code/mcp/dotnet-tool-mcp-launcher` beside it, which `build-node-mcp`,
`build-python-mcp`, `changelog-mcp` and `git-mcp` source too, so all five find and start their server the same way. The launcher keeps
`BUILD_MCP_REPO_ROOT`, which the image sets to
`/workspace/repo` as an `ENV`, or otherwise resolves it from the directory Claude Code was started in (the
git top level of `CLAUDE_PROJECT_DIR`, or of the start directory, or that directory itself outside a
repository), and starts the server with that root as its working directory. The server has a git-root
fallback of its own, but the launcher keeps this lookup because it prefers `CLAUDE_PROJECT_DIR`, which the
server does not read. The wrapper fails
rather than pass the server a root that is not an absolute path, or run with a `HOME` that is not one; the
server itself also stops at startup, with a message on stderr, when `BUILD_MCP_REPO_ROOT` or
`BUILD_MCP_LOG_DIR` is set but relative or blank. The wrapper keeps a preset `BUILD_MCP_LOG_DIR`; in this
image (`BUILD_MCP_TOOL=global`) it otherwise leaves it unset, so the server writes job logs to its per-user
default, `~/.local/state/credfeto-build-mcp/logs` (mode 0700, under `/home/developer`, not the
`/workspace/tmp` scratch mount; `job_result` reports each job's log path). On a host it points it at the
per-user `~/.local/state/credfeto-build-mcp` (or under an absolute `XDG_STATE_HOME`), so even a local tool
older than that default never logs to a shared temp folder. It
forces `DOTNET_NOLOGO=1` and `DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE=true` so neither the .NET welcome
banner nor the workload update notice reaches the MCP stream on stdout, and
`SuppressNETCoreSdkPreviewMessage=true` so a preview SDK's NETSDK1057 warning stays out of build output and
job logs. It then runs the
local tool when `dotnet tool list --local`, run from `~`, reports `credfeto-build-dotnet`: the package id and
exact version that list reports are found in the NuGet global packages folder (`NUGET_PACKAGES`, or
`~/.nuget/packages`), after one `dotnet tool restore` from `~` when they are not there yet, and the entry
point their `DotnetToolSettings.xml` names (in the runtime-specific package for a Native AOT tool) is
started from the repository root. Otherwise it runs the
global tool `.dotnet/tools/credfeto-build-dotnet` under `DOTNET_CLI_HOME`, or `~` when that is unset or empty
(`/home/developer/.dotnet/tools/credfeto-build-dotnet` here), also from the root. In the container the image `ENV`
`BUILD_MCP_TOOL=global` skips that choice and its `git` and `dotnet tool list` probes and runs the global tool
under `~` directly, from `/workspace/repo`, ignoring `DOTNET_CLI_HOME`, because the tool, `HOME` and the root are fixed there. The
same file therefore works for every user on a host. The sanity block pins that exact entry, the wrapper's
owner and mode, both `ENV` values and the global tool. See
[docs/development/claude-hooks.md](../../../docs/development/claude-hooks.md#the-build-dotnet-mcp-server).

`build-node` is the Node build, test and coverage MCP server (#1970), `credfeto-build-node` from the
`Credfeto.Build.Node.Server` package that `development-credfeto-tools` installs. It is a stdio server started by
the root-owned wrapper `/etc/claude-code/mcp/build-node-mcp`, with no `env`, and `mcp__build-node__*` in
`permissions.allow` allows all of its tools. It is registered for every session, whatever the repository's
language. The wrapper is a thin entry that sources the same shared launcher as
`build-dotnet-mcp`: the server is built on the same core, so it reads the same `BUILD_MCP_REPO_ROOT`,
`BUILD_MCP_LOG_DIR` and `BUILD_MCP_TOOL` (the image `ENV`s above) and is found and started the same way. It
forces `DOTNET_NOLOGO` and `DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE`, because the launcher still runs
`dotnet tool list` and may run a local tool's dll through `dotnet`, but not `SuppressNETCoreSdkPreviewMessage`,
as the server starts no dotnet builds. It runs `/home/developer/.dotnet/tools/credfeto-build-node` here. The sanity block pins that
exact entry, the wrapper's owner and mode and the global tool. See
[docs/development/claude-hooks.md](../../../docs/development/claude-hooks.md#the-build-node-mcp-server).

`build-python` is the Python build, test and coverage MCP server (#1812), `credfeto-build-python` from the
`Credfeto.Build.Python.Server` package that `development-credfeto-tools` installs. It is a stdio server started by
the root-owned wrapper `/etc/claude-code/mcp/build-python-mcp`, with no `env`, and `mcp__build-python__*` in
`permissions.allow` allows all of its tools. It is registered for every session, whatever the repository's
language. The wrapper is a thin entry with the same values as `build-node-mcp`: the server is built on the same
core, so it reads the same `BUILD_MCP_REPO_ROOT`, `BUILD_MCP_LOG_DIR` and `BUILD_MCP_TOOL`, and the launcher
does not set `SuppressNETCoreSdkPreviewMessage` for it. It runs
`/home/developer/.dotnet/tools/credfeto-build-python` here. The sanity block pins that exact entry and the
wrapper's owner and mode; `development-credfeto-tools` checks the global tool, because this image's
pull-request build starts from the published `development-credfeto-tools:latest`, which only gains it once
this change is on main. See
[docs/development/claude-hooks.md](../../../docs/development/claude-hooks.md#the-build-python-mcp-server).

`changelog` is the CHANGELOG.md MCP server, `changelog-mcp` from the `Credfeto.ChangeLog.Mcp` package that
`development-credfeto-tools` installs. It is a stdio server started by the root-owned wrapper
`/etc/claude-code/mcp/changelog-mcp`, with no `env`, and `mcp__changelog__*` in `permissions.allow` allows all
of its tools. It is registered for every session, whatever the repository's language. The wrapper is a thin
entry that sources the same shared launcher as `build-dotnet-mcp`, with `CHANGELOG_MCP_REPO_ROOT` and
`CHANGELOG_MCP_TOOL` (both image `ENV`s, `/workspace/repo` and `global`) in place of `BUILD_MCP_REPO_ROOT` and
`BUILD_MCP_TOOL`. Either tool, the local one from the home manifest or the global one, starts with
`CHANGELOG_MCP_REPO_ROOT` as its working directory, so a server that finds its repository from its working
directory, as every released version does, works on that repository and never on `~`. It has no log directory and does not set
`SuppressNETCoreSdkPreviewMessage`, as the server runs no child builds; it runs
`/home/developer/.dotnet/tools/changelog-mcp` here. The sanity block pins that exact entry, the wrapper's
owner and mode and both `ENV` values; `development-credfeto-tools` checks the global tool, because this
image's pull-request build starts from the published `development-credfeto-tools:latest`, which only gains it
once this change is on main. See
[docs/development/claude-hooks.md](../../../docs/development/claude-hooks.md#the-changelog-mcp-server).

`git` is the git MCP server (#2067), `credfeto-git-mcp` from the `Credfeto.Git.Mcp` package that
`development-credfeto-tools` installs at its latest stable release, like the other tools there.
So far it has the read-only `status`, `diff`, `log` and `fetch`
tools. It is a stdio server started by the root-owned wrapper `/etc/claude-code/mcp/git-mcp`, with no `env`,
and `mcp__git__*` in `permissions.allow` allows all of its tools; raw `git` stays allowed beside it. It is
registered for every session, whatever the repository's language. The wrapper is a thin entry that sources
the same shared launcher as `build-dotnet-mcp`, with `GIT_MCP_REPO_ROOT` and `GIT_MCP_TOOL` (both image
`ENV`s, `/workspace/repo` and `global`) in place of `BUILD_MCP_REPO_ROOT` and `BUILD_MCP_TOOL`. It has no log
directory and does not set `SuppressNETCoreSdkPreviewMessage`; the server's large-output folder,
`GIT_MCP_OUTPUT_DIR`, is left to its per-user default under `~/.local/state`. It runs
`/home/developer/.dotnet/tools/credfeto-git-mcp` here. The sanity block pins that exact entry, the wrapper's
owner and mode and both `ENV` values; `development-credfeto-tools` checks the global tool, because this
image's pull-request build starts from the published `development-credfeto-tools:latest`, which only gains it
once this change is on main. See
[docs/development/claude-hooks.md](../../../docs/development/claude-hooks.md#the-git-mcp-server).

`codegraph` is the code knowledge graph MCP server, a stdio server started as `codegraph serve --mcp` from
`PATH` (the `codegraph` CLI installed by `development-tools`), with `alwaysLoad` set. The entry is exactly
the one `codegraph install` writes for Claude Code, so a host's own entry merges as the same server in
`install-claude-hooks`. It has no `env`, as the image already sets `CODEGRAPH_TELEMETRY=0`, and
`mcp__codegraph__*` in `permissions.allow` allows all of its tools. Agents use only those MCP tools:
`codegraph` is not on the hook `command-allowlist` and has no `Bash(codegraph ...)` allow entry, so the hooks
reject it in an agent's shell. The entrypoint's own `codegraph init` builds a missing index before Claude
starts, outside the hooks and permissions; the MCP server catches an existing index up when Claude connects.
In a repository with no `.codegraph/` index its tools answer that the project is not indexed. See
[docs/development/claude-hooks.md](../../../docs/development/claude-hooks.md#the-codegraph-mcp-server).

The repo-root `install-claude-hooks` script installs this same layout onto the current host, so the
hooks can be exercised directly outside the container: the managed settings and every hook/data file are
copied root-owned into `/etc/claude-code` with `sudo install` (a copy, so re-run the script after a hook
changes; `CLAUDE_MANAGED_DIR` overrides the directory for tests only), the preferences from
`claude-user-settings.json` are copied to `~/.claude/settings.json` (keeping the previous file as
`settings.json.bak`), and any `~/.claude/hooks` symlinks left pointing into this checkout are removed. Any
arguments are ignored; the host directory roots in the root-owned
`/etc/claude-code/hooks/allowed-dirs.local` are maintained by hand. It installs `cfwf-mcp-headers`, `kb-mcp-headers` and a `managed-mcp.json` that
merges the shipped servers with the host's own MCP servers from `~/.claude.json` (user scope and every project scope), and the `build-dotnet-mcp`, `build-node-mcp`, `build-python-mcp`, `changelog-mcp` and `git-mcp` wrappers with the `dotnet-tool-mcp-launcher` they share.
A server at a shipped `http` server's URL, such as `cfwf`'s or `kb`'s, is left out as a duplicate, whatever its name, with a suggestion to remove it. A server with a
literal `headers` or `env` value, a `url` carrying userinfo or a query string, or a credential-like `command` or
`args` word is refused with a warning naming it, because the file is world-readable.
A name used for two different servers is fatal. The merge is a snapshot, so re-run the script after
adding a server. It also installs the `cfwf`
helper into `/usr/local/bin` (`CFWF_BIN_DIR` overrides the directory) so anyone on the host can run it
(a copy, not a symlink, so re-run the script after `cfwf` changes),
falling back to `sudo install` if the plain install fails (typically because that directory is not writable), and it aborts before changing
anything if a tool the hooks depend on (`jq`, `shfmt`, `base64`, `realpath`, `git`, `gpg`, `ssh-add`, `sed`,
`grep`) is missing, since a hook whose tool is missing blocks every command. It refuses to
run inside a live Claude Code session (it would be rewriting the very hooks/settings governing that
session mid-run) — run it from a plain host shell.

### credfeto-global-pre-commit clone

The upstream hook orchestrator is cloned from `$PRECOMMIT_UPSTREAM` (default: `https://github.com/credfeto/credfeto-global-pre-commit.git`) into `/opt/pre-commit`. After cloning:

- The `.git`, `.github`, `.ai-instructions`, `ai`, and `CLAUDE.md` directories/files are removed.
- The HEAD SHA is recorded in `/opt/pre-commit/.env` (`SHA=<sha>`) for provenance.
- The build asserts that `src/.pre-commit-config.yaml` exists; the build fails if it has been renamed or deleted upstream.

The image sets `ENV SHELLCHECK_MEMORY_LIMIT_BYTES=6442450944` (6 GiB). The hook's shellcheck step caps each
shellcheck process's address space (`prlimit --as`) at this value, 2 GiB when it is unset, and `shellcheck -x` on a
large script such as `oneshot` runs out of memory at 2 GiB and 4 GiB (#2118). Both the agent session and the
pre-commit pre-check run this image, so both inherit it. The cap is on address space, not resident memory, so it sits
within the container's `--memory` limit.

### Global hooks shim

`/opt/git-global-hooks/pre-commit` is a one-line shim that delegates to `/opt/pre-commit/src/hooks/pre-commit`. This directory is referenced by `core.hooksPath` in the system-wide gitconfig so that every repository the agent works in runs the full pre-commit chain automatically.

### System-wide gitconfig

`/etc/gitconfig` is copied from `system-gitconfig` in the build context and set to root:root mode 0444. Git validates the file at build time (`git config --file /etc/gitconfig --list`). A `/usr/bin/gpg2` symlink is created pointing to `/usr/bin/gpg` for compatibility with gitconfigs that pin `gpg.program=/usr/bin/gpg2`.

### Repo-local scripts (`scripts/`)

Standalone scripts maintained in this repo (`containers/base/development-full/scripts/`) are copied to `/usr/local/bin/`, root:root mode 0755, alongside every other custom binary this image bakes in (`agent-entrypoint`, `sqlcmd`, `composite-action-lint`). Named `scripts/` rather than `bin/` because the repo-root `.gitignore` has a blanket `[Bb]in/` rule for build output that would otherwise silently exclude it:

- `pre-commit-check`: runs the active `pre-commit` hook chain with `--all-files` against the current checkout. See [pre-commit-check](../../../docs/development/scripts/pre-commit-check.md).
- `querydb`: runs `sqlcmd` with the connection settings from `.database` files. See [querydb](../../../docs/development/scripts/querydb.md).
- `cfwf` (Credfeto WorkFlow): the agents' route to GitHub, since raw `gh` is denied to them (#1805); `cfwf` runs `gh` itself. It has one flat command for each recurring multi-step `gh` pattern, such as moving an item on the Workflow board, creating an issue, reading an issue's details or whether its plan has been answered, reading a repository's default branch, visibility, allowed merge methods and description (`cfwf repo view`), listing its collaborators and their roles (`cfwf repo collaborators`), listing an owner's repositories (`cfwf repo list`), searching an owner's repositories, a repository's pull requests or its code by words (`cfwf repo search`, `cfwf pr search`, `cfwf code search`), reading a file's exact contents or a directory's entries at a branch, tag or commit without touching a working tree (`cfwf repo file`), listing a repository's Actions workflows (`cfwf workflow list`), listing its security advisories (`cfwf repo advisories`), looking up a global security advisory and the versions it affects by its GHSA id (`cfwf advisory view`), probing the authenticated login, the host and the `gh` version without ever printing a token (`cfwf auth status`), adding a comment to a PR or an issue (`cfwf comment add`, or under the names `gh` uses, `cfwf pr comment` and `cfwf issue comment`), correcting one of the agent's own comments by its id, never deleting one (`cfwf comment edit`), judging the checks on a PR's head (with exit codes that keep a failed check apart from a failed read), judging the Actions runs on a merged PR's merge commit, on its base branch, runs started by a push or a dispatch alike (`cfwf pr post-merge-runs`), reading a PR's state and metadata as fixed `key<TAB>value` lines (`cfwf pr view`, with no `--json` or `--jq`), listing a repository's open pull requests, optionally only those with given labels (`cfwf pr list`), reading a pull request's diff, its changed files with their status or a per-file line count (`cfwf pr diff`), listing a repository's open issues by priority (`cfwf issue list`), searching one repository's issues (`cfwf issue search`), creating a draft pull request and putting it on the Workflow board as Development in one step, or getting the existing one when the branch already has one (`cfwf pr create`), handing a pull request off to human review in one step, setting its title and description, moving it to Human Review, marking it ready, recording the head it reviewed and enabling auto-merge once its checks have passed since it was marked ready (`cfwf pr hand-off`), finalising a bot dependency-update pull request with only ready and auto-merge (`cfwf pr finalise-dependency`), taking it back before new work is added, with auto-merge turned off first, then back to a draft and to Development (`cfwf pr take-back`), changing the title, body or priority of any pull request or assigning the agent to it (`cfwf pr edit`), adding the labels of the issues a pull request closes to it, skipping any its repository does not have and never adding `Blocked` or `On Hold` (`cfwf pr sync-labels`), closing or reopening any pull request without ever merging it (`cfwf pr close`, `cfwf pr reopen`), reopening an issue (`cfwf issue reopen`), closing an issue with a reason once no open pull request closes it and it is not on hold (`cfwf issue close`), posting an issue's implementation plan, then adding `Blocked` and moving it to Planning, in that order (`cfwf issue post-plan`), asking a blocking question on an issue or a pull request with a comment, then adding `Blocked`, leaving the board as it is (`cfwf issue block`, `cfwf pr block`), and, for humans only (refused with exit 10 in an AI agent session), posting a comment on an issue or a pull request that is at Approved or later on the board, then removing `Blocked`, never `On Hold` (`cfwf issue unblock`, `cfwf pr unblock`), and, for humans only too, approving an issue's implementation plan by posting the approval comment, setting the board to Approved, then removing `Blocked` unless `--keep-blocked` is given, never `On Hold` (`cfwf issue approve`), adding standard labels to an issue or PR or removing them, never removing `On Hold` and removing `Blocked` only when the agent added it (`cfwf label add`, `cfwf label remove`), listing a repository's labels (`cfwf label list`), reading an issue's or a pull request's top-level comments with their bodies (`cfwf issue comments`), changing an issue's title or body or assigning the agent to it (`cfwf issue edit`), reading a pull request's comments, reviews and review threads (`cfwf pr comments`), replying to an inline review comment (`cfwf pr reply`), posting a new inline review comment on a line or a range of lines of a pull request's diff, on the head it reads itself (`cfwf pr review-comment`), reading an issue's or PR's label history (`cfwf issue label-history`), linking an issue to a parent issue as its sub-issue (`cfwf issue add-sub-issue`), creating a standard label in a repository (`cfwf label create`), a PR's whole state in one call, from its metadata and board status to its checks verdict and comment counts (`cfwf pr status`), when a PR was last marked ready for review (`cfwf pr ready-at`) and when auto-merge was last enabled on it (`cfwf pr auto-merge-at`), or looking up a repository's latest release (`cfwf release view`), its releases (`cfwf release list`) or the commit a tag points to (`cfwf tag view`), as when pinning a GitHub Action, or listing the status checks a branch requires, from its protection and rulesets (`cfwf branch required-checks`), listing a branch's or a commit's Actions runs (`cfwf run list`), reading a run and its jobs (`cfwf run view`) and the masked tail of its failed steps' logs, a search of their whole logs for a pattern with numbered context lines, or a numbered window of them (`cfwf run log`), or rerunning the failed jobs of a pull request's run within limits (`cfwf run rerun`), and checks every body, title and label it posts for leaks (tokens, host paths, private repository names) first, and that an issue title in a repository owned by `credfeto` or `funfair-tech` has the shape `prefix: text` or `prefix(name): text` with a lower-case prefix. See [cfwf](../../../docs/development/scripts/cfwf.md).

Every name is registered on `claude-hooks/command-allowlist` and `claude-managed-settings.json`'s `permissions.allow` (`command-allowlist-parity.bats` keeps those two in step), and `pre-commit-check` is one of the commands `enforce-background-for-long-running-commands` requires `run_in_background: true` for (its `pre-commit` run has the same unbounded duration as invoking `pre-commit` directly); see `claude-hooks.instructions.md`.

---

## Users

The `developer` user, the NuGet configuration, and the .NET global tools are all inherited from
the `development-tools` / `development-python` / `development-dotnet-tools` / `development-credfeto-tools`
chain — see those images' own READMEs for details. All `dotnet tool install -g` commands upstream
are run as `developer` via `su developer -c "..."` so that the tools land in the correct per-user
profile and are executable by the agent at runtime, and all pass `--allow-roll-forward` so a tool
built for an older .NET runtime than the image ships (such as `tsqllint`) still starts on the newer
runtimes for every caller.

---

## Locked-down paths

Paths locked down by this image. NuGet.Config and the .NET tool paths are locked down by
`development-dotnet-tools` / `development-credfeto-tools` instead — see those images' READMEs.

| Path | Owner | Mode | Purpose |
| --- | --- | --- | --- |
| `/opt/pre-commit/` | root:root | 0755 | Global pre-commit orchestrator; readable and executable, not writable |
| `/opt/git-global-hooks/` | root:root | 0755 | Global hooks shim directory; executable, not writable |
| `/opt/git-global-hooks/pre-commit` | root:root | 0755 | Shim that delegates to `/opt/pre-commit/src/hooks/pre-commit` |
| `/etc/gitconfig` | root:root | 0444 | System-wide git configuration; immutable at runtime |
| `/opt/dotnet-claude-kit/` | root:root | 0755 | Claude Code .NET plugin side; agent can read/execute but not modify |
| `/opt/wshobson-agents/` | root:root | 0755 | Sparse-checkout of javascript-typescript, python-development, shell-scripting plugins; agent can read/execute but not modify |
| `/opt/cc-devops-skills/` | root:root | 0755 | GitHub Actions devops skills plugin; agent can read/execute but not modify |
| `/opt/markdown-linter-fixer/` | root:root | 0755 | Markdown linter/fixer skill (pinned to `MARKDOWN_LINTER_FIXER_REF`); agent can read/execute but not modify |
| `/opt/dotnet-skills/` | root:root | 0755 | Sparse-checkout of dotnet, dotnet-advanced, dotnet-diag, dotnet-msbuild, dotnet-nuget, dotnet-test, dotnet-upgrade plugins (pinned to `DOTNET_SKILLS_COMMIT`); agent can read/execute but not modify |
| `/home/developer/.claude/skills/` | root:root | 0755 | Symlinks into the `/opt/*` skill repos above, one per skill (count recorded at build time in `/opt/.claude-skill-count`); agent can read/execute but not add, remove, or retarget directly (see [Limits of the root-owned `~/.claude`](#limits-of-the-root-owned-claude)) |
| `/home/developer/.claude/agents/` | root:root | 0755 | Symlinks named `credfeto-<name>.md` to each `/opt/credfeto-ai-skills/ai/agents/<name>/AGENT.md` (count recorded at build time in `/opt/.claude-agent-count`); agent can read but not add, remove, or retarget directly (see [Limits of the root-owned `~/.claude`](#limits-of-the-root-owned-claude)) |
| `/home/developer/.claude/settings.json` | root:root | 0444 | Baked-in Claude Code preferences (from `claude-user-settings.json`); read-only for all users |
| `/home/developer/.claude/policy-limits.json` | root:root | 0444 | Baked-in Claude Code policy limits (from `claude-policy-limits.json`); read-only for all users |
| `/etc/claude-code/` | root:root | 0755 | Claude Code managed settings directory; agent can read but not modify |
| `/etc/claude-code/managed-settings.json` | root:root | 0444 | Baked-in Claude Code managed settings: permissions, hooks, sandbox (from `claude-managed-settings.json`); read-only for all users |
| `/etc/claude-code/managed-mcp.json` | root:root | 0444 | Baked-in MCP server list, the required `cfwf`, `kb`, `build-dotnet`, `build-node`, `build-python`, `changelog`, `git` and `codegraph` servers and any others, with no token (from `claude-managed-mcp.json`); read-only for all users |
| `/etc/claude-code/mcp/` | root:root | 0755 | MCP headers helper and wrapper directory; agent can read/execute but not modify |
| `/etc/claude-code/mcp/cfwf-mcp-headers` | root:root | 0755 | `headersHelper` printing the `cfwf` server's `Authorization` header from the token broker while its socket exists, otherwise from the GitHub token in the environment (from `claude-mcp/cfwf-mcp-headers`); read/execute only |
| `/etc/claude-code/mcp/kb-mcp-headers` | root:root | 0755 | `headersHelper` printing the `kb` server's `Authorization` header from the token broker while its socket exists, otherwise from `KB_MCP_TOKEN` or the user's 0600 token file (from `claude-mcp/kb-mcp-headers`); read/execute only |
| `/etc/claude-code/mcp/dotnet-tool-mcp-launcher` | root:root | 0755 | Shared launcher the `build-dotnet-mcp`, `build-node-mcp`, `build-python-mcp`, `changelog-mcp` and `git-mcp` wrappers source from their own directory, holding all of their logic (from `claude-mcp/dotnet-tool-mcp-launcher`); read/execute only |
| `/etc/claude-code/mcp/build-dotnet-mcp` | root:root | 0755 | Wrapper starting the `build-dotnet` server for whichever user runs Claude Code (from `claude-mcp/build-dotnet-mcp`); read/execute only |
| `/etc/claude-code/mcp/build-node-mcp` | root:root | 0755 | Wrapper starting the `build-node` server for whichever user runs Claude Code (from `claude-mcp/build-node-mcp`); read/execute only |
| `/etc/claude-code/mcp/build-python-mcp` | root:root | 0755 | Wrapper starting the `build-python` server for whichever user runs Claude Code (from `claude-mcp/build-python-mcp`); read/execute only |
| `/etc/claude-code/mcp/changelog-mcp` | root:root | 0755 | Wrapper starting the `changelog` server for whichever user runs Claude Code (from `claude-mcp/changelog-mcp`); read/execute only |
| `/etc/claude-code/mcp/git-mcp` | root:root | 0755 | Wrapper starting the `git` server for whichever user runs Claude Code (from `claude-mcp/git-mcp`); read/execute only |
| `/usr/local/sbin/token-broker` | root:root | 0755 | Token broker (from `token-broker/token-broker`), started as root by the agent entrypoint; serves MCP headers to the helpers and runs `gh` with the GitHub token |
| `/usr/bin/gh` | root:root | 0755 | Wrapper (from `token-broker/gh`) running `token-broker gh` while the broker's socket exists, otherwise the real `gh` |
| `/usr/libexec/token-broker/gh` | root:root | 0711 | The real `gh`; execute-only, so its process is not dumpable |
| `/usr/libexec/token-broker/empty/` | root:root | 0755 | Empty directory used as the broker's `gh` `PATH` and `HOME` |
| `/etc/token-broker/gh/config.yml` | root:root | 0444 | Root-owned `gh` configuration the broker runs `gh` with (from `token-broker/gh-config.yml`) |
| `/etc/claude-code/hooks/` | root:root | 0755 | Baked-in Claude Code hooks directory; agent can read/execute but not modify |
| `/etc/claude-code/hooks/reject-obfuscated-commands` | root:root | 0755 | Baked-in hook script (from `claude-hooks/reject-obfuscated-commands`); read/execute only |
| `/etc/claude-code/hooks/enforce-allowed-dirs` | root:root | 0755 | Baked-in hook script (from `claude-hooks/enforce-allowed-dirs`); read/execute only |
| `/etc/claude-code/hooks/block-config-skills` | root:root | 0755 | Baked-in hook script (from `claude-hooks/block-config-skills`); read/execute only |
| `/etc/claude-code/hooks/enforce-git-identity` | root:root | 0755 | Baked-in hook script (from `claude-hooks/enforce-git-identity`); read/execute only |
| `/etc/claude-code/hooks/enforce-git-policy` | root:root | 0755 | Baked-in hook script (from `claude-hooks/enforce-git-policy`); read/execute only |
| `/etc/claude-code/hooks/block-git-worktree` | root:root | 0755 | Baked-in hook script (from `claude-hooks/block-git-worktree`); read/execute only |
| `/etc/claude-code/hooks/block-dotnet-tool-install` | root:root | 0755 | Baked-in hook script (from `claude-hooks/block-dotnet-tool-install`); read/execute only |
| `/etc/claude-code/hooks/block-github-mcp-write-tools` | root:root | 0755 | Baked-in hook script (from `claude-hooks/block-github-mcp-write-tools`); read/execute only |
| `/etc/claude-code/hooks/enforce-ssh-host-and-key` | root:root | 0755 | Baked-in hook script (from `claude-hooks/enforce-ssh-host-and-key`); read/execute only |
| `/etc/claude-code/hooks/enforce-curl-host` | root:root | 0755 | Baked-in hook script (from `claude-hooks/enforce-curl-host`); read/execute only |
| `/etc/claude-code/hooks/enforce-background-for-long-running-commands` | root:root | 0755 | Baked-in hook script (from `claude-hooks/enforce-background-for-long-running-commands`); read/execute only |
| `/etc/claude-code/hooks/cache-gh-lookups` | root:root | 0755 | Baked-in hook script (from `claude-hooks/cache-gh-lookups`); read/execute only |
| `/etc/claude-code/hooks/block-secret-file-reads` | root:root | 0755 | Baked-in hook script (from `claude-hooks/block-secret-file-reads`); read/execute only |
| `/etc/claude-code/hooks/command-allowlist` | root:root | 0444 | Known-good command names for `reject-obfuscated-commands` (from `claude-hooks/command-allowlist`); read-only |
| `/etc/claude-code/hooks/command-blocklist` | root:root | 0444 | Known-bad command names for `reject-obfuscated-commands` (from `claude-hooks/command-blocklist`); read-only |
| `/etc/claude-code/hooks/env-var-blocklist` | root:root | 0444 | Banned environment-variable assignments for `reject-obfuscated-commands` (from `claude-hooks/env-var-blocklist`); read-only |
| `/etc/claude-code/hooks/allowed-dirs` | root:root | 0444 | Allowed directory roots for `enforce-allowed-dirs` (from `claude-hooks/allowed-dirs`); read-only |
| `/etc/claude-code/hooks/secret-files` | root:root | 0444 | Secret file-name patterns for `block-secret-file-reads` (from `claude-hooks/secret-files`); read-only |
| `/opt/composite-action-lint` | root:root | (installed by upstream) | Composite action linter binary from upstream image |
| `/usr/local/bin/pre-commit-check` | root:root | 0755 | Repo-local wrapper script (from `scripts/pre-commit-check`); read/execute only |
| `/usr/local/bin/querydb` | root:root | 0755 | Repo-local wrapper script (from `scripts/querydb`); read/execute only |
| `/usr/local/bin/cfwf` | root:root | 0755 | Repo-local workflow helper (from `scripts/cfwf`); read/execute only |

### Limits of the root-owned `~/.claude`

The guarantee is `/etc/claude-code`: the managed settings and the hooks are root-owned, as is every
ancestor directory, so nothing running as `developer` can change, replace or remove them, and the
`allowManagedPermissionRulesOnly`/`allowManagedHooksOnly`/`allowManagedMcpServersOnly` locks in
`managed-settings.json` stop any user or project settings file adding permissions, hooks or MCP servers.

`/home/developer/.claude` being root-owned only stops direct writes into it. `developer` owns
`/home/developer`, so a process running as `developer` can rename `~/.claude` away and create a new one in
its place. The managed locks still stop a replacement adding permissions, hooks or MCP servers, but it
could add skills or agents, or change the preferences in `settings.json` and the limits in
`policy-limits.json`. The hooks block a Bash command or file tool call that
names a `.claude` path, so only code run by a writer (an interpreter, npm/bun scripts, `dotnet run`,
pre-commit hooks) could do this; that is the accepted "code run by a writer" gap described in
[ai/local/claude-hooks.instructions.md](../../../ai/local/claude-hooks.instructions.md).

---

## Self-checks

The build runs two distinct verification stages.

### Stage 1 — build-time sanity check

Executed as root. Fails the build immediately if anything is missing or broken.

**Binary presence and `--version` probe** — all of the following must be on `PATH` and exit 0 for `--version`:

`git`, `gh`, `dotnet`, `python3`, `gpg`, `curl`, `sqlite3`, `shellcheck`, `bats`, `shfmt`, `checkbashisms`, `uv`, `ruff`, `sqlfluff`, `actionlint`, `markdownlint-cli2`, `pre-commit`, `trufflehog`, `hadolint`, `dotenv-linter`, `sqlcmd`, `composite-action-lint`, `yamllint`, `ansible-lint`, `flake8`, `pylint`, `cfn-lint`, `markdownlint`, `stylelint`, `eslint`, `xmllint`, `codegraph`

**dotnet global tool verification** — `dotnet tool list -g` is run as `developer` and each of the following package IDs must appear (case-insensitive):

`credfeto.changelog.cmd`, `credfeto.dotnet.code.analysis.overrides.cmd`, `tsqllint`, `funfair.buildcheck`, `funfair.buildversion`, `cwm.roslynnavigator`, `dotnet-ef`, `ilspycmd`, `microsoft.sqlpackage`, `credfeto.dotnet.repo.formatter`, `dotnet-script`, `dotnet-reportgenerator-globaltool`, `credfeto.build.dotnet.server`, `credfeto.build.node.server`

**cwm-roslyn-navigator functional probe** — `cwm-roslyn-navigator --help` is run as `developer` and must exit 0.

**tsqllint functional probe** — `dotnet tsqllint --help` is run as `developer` and must exit 0. `tsqllint` targets `net8.0`, which the image does not ship, so this fails the build if a tool was installed without `--allow-roll-forward`.

**gpg self-check** — `echo "probe" | gpg --dearmor` is piped and must not error (or `gpg --version` must exit 0 as a fallback).

**sqlite3 self-check** — `sqlite3 :memory: "SELECT 1;"` must return `1`.

**Repo-local `scripts/` scripts** — `pre-commit-check`, `querydb` and `cfwf` support no `--version` probe, so `/usr/local/bin/pre-commit-check`, `/usr/local/bin/querydb` and `/usr/local/bin/cfwf` are instead checked for presence and the executable bit only.

**HTTPS clone** — a sacrificial public repository (`github.com/dnyw4l3n13/scratch`) is cloned over HTTPS with `GIT_CONFIG_SYSTEM=/dev/null` to verify outbound TLS connectivity. The clone is removed immediately after.

**pre-commit wiring checks**:

- `/opt/pre-commit/.env` must exist.
- `/opt/pre-commit/src/.pre-commit-config.yaml` must exist.
- `/opt/git-global-hooks/pre-commit` must be executable.
- `SHELLCHECK_MEMORY_LIMIT_BYTES` must be `6442450944` (6 GiB).

**Claude Code settings/policy-limits/hooks wiring**: `/home/developer/.claude/settings.json`,
`/home/developer/.claude/policy-limits.json`, `/etc/claude-code/managed-settings.json` and
`/etc/claude-code/managed-mcp.json` must be root:root 0444, and `/etc/claude-code`, `/etc/claude-code/hooks`
and `/etc/claude-code/mcp` root:root 0755; `managed-settings.json` must set
the `allowManaged*Only` locks, disable bypass-permissions mode and allow `mcp__cfwf__*`, `mcp__kb__*`, `mcp__build-dotnet__*`, `mcp__build-node__*`, `mcp__build-python__*`, `mcp__changelog__*`, `mcp__git__*` and `mcp__codegraph__*`;
`managed-mcp.json` must hold the required servers: `cfwf`, `type` `http`, at
`https://workflow-mcp.markridgwell.com/mcp`, with `headersHelper` `/etc/claude-code/mcp/cfwf-mcp-headers`,
and `kb`, `type` `http`, at `https://memory.markridgwell.com/dev/mcp`, with `headersHelper`
`/etc/claude-code/mcp/kb-mcp-headers`, neither with `headers` or `env`, and `build-dotnet`, `build-node`, `build-python`, `changelog`, `git` and `codegraph` exactly their stdio entries,
`build-dotnet` starting `/etc/claude-code/mcp/build-dotnet-mcp`, `build-node` starting
`/etc/claude-code/mcp/build-node-mcp`, `build-python` starting `/etc/claude-code/mcp/build-python-mcp`, `changelog` starting
`/etc/claude-code/mcp/changelog-mcp` and `git` starting `/etc/claude-code/mcp/git-mcp`, all five with no `env`;
any other server is not checked, but the file must hold no `Authorization` text, both helpers, all five wrappers and
their shared `dotnet-tool-mcp-launcher` must be root:root 0755, `BUILD_MCP_REPO_ROOT`, `CHANGELOG_MCP_REPO_ROOT` and `GIT_MCP_REPO_ROOT` must be `/workspace/repo`, `BUILD_MCP_TOOL`,
`CHANGELOG_MCP_TOOL` and `GIT_MCP_TOOL` must be `global` and the global tools `/home/developer/.dotnet/tools/credfeto-build-dotnet`
and `/home/developer/.dotnet/tools/credfeto-build-node` must be executable (`/home/developer/.dotnet/tools/credfeto-build-python`, `/home/developer/.dotnet/tools/changelog-mcp` and `/home/developer/.dotnet/tools/credfeto-git-mcp` are not checked here, because the `development-credfeto-tools`
base image checks them); `~/.claude/settings.json` must hold no
permissions, hooks, sandbox or MCP configuration, and every `PreToolUse` hook command must be
under `/etc/claude-code/hooks/`; `/etc/claude-code/hooks/reject-obfuscated-commands`,
`.../enforce-allowed-dirs`, `.../block-config-skills`, `.../enforce-git-identity`, `.../enforce-git-policy`,
`.../block-git-worktree`, `.../block-dotnet-tool-install`, `.../block-github-mcp-write-tools`,
`.../enforce-ssh-host-and-key`, `.../enforce-curl-host`, `.../enforce-background-for-long-running-commands`,
`.../cache-gh-lookups` and `.../block-secret-file-reads` must each be root:root 0755; the
`/etc/claude-code/hooks/{command-allowlist,command-blocklist,env-var-blocklist,allowed-dirs,secret-files}` policy data
files must each be root:root 0444, `allowed-dirs` must list the three agent mounts, and no
`allowed-dirs.local` or `secret-files.local` may be baked in.

**Claude Code skills wiring**: the number of symlinks recorded at build time in
`/opt/.claude-skill-count` must exist directly under `/home/developer/.claude/skills/`; a spot-check of
representative skill names (one per source repo, e.g. `markdown-linter-fixer`, `tdd`, `k8s-debug`,
`python-type-safety`, `bash-defensive-patterns`, `terraform-validator`, `analyzing-dotnet-performance`)
must each resolve to a directory containing `SKILL.md`.

**Claude Code agents wiring**: the number of symlinks recorded at build time in
`/opt/.claude-agent-count` must exist directly under `/home/developer/.claude/agents/` and be greater
than zero; every `*.md` link there must resolve to a regular file readable by `developer`; and the
default `agent` set in `settings.json` must be named (`name:` frontmatter) by one of those agents, so
an upstream rename in the unpinned `credfeto-ai-skills` fails the build instead of silently dropping
the default agent.

### Stage 2 — acceptance test suite

After the sanity check passes, the upstream acceptance test suite (`/opt/pre-commit/acceptance-test`) is run as the `developer` user against the installed hook chain:

1. `/opt/pre-commit` is copied to `/tmp/pre-commit-test` and its ownership is set to developer:developer.
2. `/tmp/pre-commit-test/.env` is removed so the orchestrator's network-dependent freshness check is skipped (non-freshness tests still run).
3. `env -u SHELLCHECK_MEMORY_LIMIT_BYTES su developer -c /tmp/pre-commit-test/acceptance-test` is executed. The
   image's `SHELLCHECK_MEMORY_LIMIT_BYTES` is left out because the suite's `run-shellcheck` tests check the hook's
   own 2 GiB default.
4. The temporary copy is removed, and the upstream `install`, `install-deps-arch` and `install-deps-debian` scripts and their `lib/` helpers are pruned from `/opt/pre-commit`. The suite's own tests need them, but the image does not use them (PATH is wired directly via `ENV`).

The build fails if the acceptance suite exits non-zero.

---

## Suggestions for further lock-down

- **`chattr +i` on NuGet.Config** — if the host kernel supports it and the build tooling does not object, setting the immutable attribute (`chattr +i /home/developer/.nuget/NuGet/NuGet.Config`) prevents even root from removing or overwriting the file at runtime without explicitly clearing the attribute first. This is an additional defence in depth on top of the 0444 mode.

- **Separate `$HOME` for agent vs. tooling** — the agent process and the .NET tools currently share `/home/developer`. Giving the agent process a distinct home directory (e.g. `/home/agent`) while keeping .NET tools under `/home/developer` would further reduce the blast radius if the agent gains unexpected write access in its own home.

- **Read-only filesystem mounts for `/opt/*` at runtime** — directories such as `/opt/pre-commit`, `/opt/git-global-hooks`, `/opt/cc-devops-skills`, and `/opt/dotnet-claude-kit` could be bind-mounted read-only at container startup (`--mount type=bind,source=...,target=...,readonly` or a `tmpfs` overlay). This prevents runtime tampering even if a process escalates to root inside the container.
