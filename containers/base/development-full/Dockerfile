# syntax=docker/dockerfile:1.7
# hadolint ignore=DL3007
FROM ghcr.io/credfeto/development-credfeto-tools:latest

# Use bash with pipefail for all subsequent RUN instructions so that pipes
# fail the step on any non-zero exit in the pipeline, not just the last command.
SHELL ["/bin/bash", "-o", "pipefail", "-c"]

# ---- Build-time arguments ----------------------------------------------------
ARG CREDFETO_PRECOMMIT_CACHE_BUST
ARG CREDFETO_AI_SKILLS_CACHE_BUST
ARG PRECOMMIT_UPSTREAM=https://github.com/credfeto/credfeto-global-pre-commit.git
ARG MARKDOWN_LINTER_FIXER_REF=v1.5.4
ARG CC_DEVOPS_SKILLS_REF=v1.0.0
# Pins for external GitHub repo clones so upstream cannot silently change what
# is baked into the image. Policy per repo (re-evaluate the choice, not just
# the value, whenever bumping):
#   - Third-party repos with a current, compatible tagged release: pin to
#     that tag (REF) and verify the commit it resolves to (COMMIT) — a tag
#     mutation is caught immediately. See cc-devops-skills / markdown-linter-fixer.
#   - Third-party repos with no usable tag: pin to an exact commit SHA,
#     fetched directly (`git fetch <url> <sha>`) rather than cloned from the
#     moving default-branch tip — this only fails the build if that commit
#     becomes unreachable (a force-push/history rewrite), not merely because
#     main has advanced. dotnet-claude-kit's only tag (v0.7.0) is stale and
#     predates a skill-catalog refactor this image depends on, so it is
#     pinned this way instead of to that tag. wshobson/agents publishes no
#     tags at all, so it is pinned this way too. dotnet/skills' only tag
#     (v1.0.0) predates the dotnet-advanced plugin entirely, so it is pinned
#     to a commit rather than that tag for the same reason as dotnet-claude-kit.
#   - credfeto-owned repos are implicitly trusted: credfeto-global-pre-commit
#     always tracks live main HEAD with no pinned-commit assertion.
ARG DOTNET_CLAUDE_KIT_COMMIT=cbad34af27faf94b52a86694925b91ba49f3d10c
ARG WSHOBSON_AGENTS_COMMIT=5cc2549a50fc672230efd0a0307e2fd27ffba792
ARG CC_DEVOPS_SKILLS_COMMIT=7fe7595e4512f8ce43dcf956aa5190b96d627dd1
ARG MARKDOWN_LINTER_FIXER_COMMIT=72aedc7915a0918d897b63b28d935989c054585e
ARG DOTNET_SKILLS_COMMIT=874ff14cff1015104cf343ed480a6879020b4820

# NuGet.Config, NUGET_PACKAGES, claude-code, all the .NET global tools and their
# dotnet-* subcommand aliases are already baked in by development-dotnet-tools /
# development-credfeto-tools (this image's base chain) — nothing to redo here.

# ---- dotnet-claude-kit repo (cloned for the Claude Code plugin side) ---------
# Fetches the exact pinned commit directly (not the moving default-branch
# tip), so this only fails if that commit becomes unreachable upstream.
RUN git init -q /opt/dotnet-claude-kit \
    && git -C /opt/dotnet-claude-kit fetch -q --depth 1 \
        https://github.com/codewithmukesh/dotnet-claude-kit.git "${DOTNET_CLAUDE_KIT_COMMIT}" \
    && git -C /opt/dotnet-claude-kit checkout -q FETCH_HEAD \
    && chown -R root:root /opt/dotnet-claude-kit

# ---- wshobson/agents marketplace — sparse-checkout three plugins -------------
# The full repo is ~78 plugins; we only want javascript-typescript, python-
# development, and shell-scripting. `--filter=blob:none` pulls only the
# metadata up front, then sparse-checkout materialises just those subtrees.
# Upstream publishes no tags, so this fetches the exact pinned commit
# directly (not the moving default-branch tip) — see dotnet-claude-kit above.
# hadolint ignore=DL3059
RUN git init -q /opt/wshobson-agents \
    && git -C /opt/wshobson-agents sparse-checkout init --cone \
    && git -C /opt/wshobson-agents fetch -q --depth 1 --filter=blob:none \
        https://github.com/wshobson/agents.git "${WSHOBSON_AGENTS_COMMIT}" \
    && git -C /opt/wshobson-agents sparse-checkout set \
        plugins/javascript-typescript \
        plugins/python-development \
        plugins/shell-scripting \
    && git -C /opt/wshobson-agents checkout -q FETCH_HEAD \
    && chown -R root:root /opt/wshobson-agents

# ---- dotnet/skills: sparse-checkout seven plugins ----------------------------
# The full repo covers many more plugins than this image needs; only the
# seven named in issue #1333 are pulled in. `--filter=blob:none` pulls only
# the metadata up front, then sparse-checkout materialises just those
# subtrees. Pinned to an exact commit rather than the repo's only tag; see
# the pin-policy comment block above.
# hadolint ignore=DL3059
RUN git init -q /opt/dotnet-skills \
    && git -C /opt/dotnet-skills sparse-checkout init --cone \
    && git -C /opt/dotnet-skills fetch -q --depth 1 --filter=blob:none \
        https://github.com/dotnet/skills.git "${DOTNET_SKILLS_COMMIT}" \
    && git -C /opt/dotnet-skills sparse-checkout set \
        plugins/dotnet \
        plugins/dotnet-advanced \
        plugins/dotnet-diag \
        plugins/dotnet-msbuild \
        plugins/dotnet-nuget \
        plugins/dotnet-test \
        plugins/dotnet-upgrade \
    && git -C /opt/dotnet-skills checkout -q FETCH_HEAD \
    && chown -R root:root /opt/dotnet-skills

# ---- akin-ozer/cc-devops-skills (GitHub Actions et al) ----------------------
# CC_DEVOPS_SKILLS_REF is the git tag used for the shallow clone.
# CC_DEVOPS_SKILLS_COMMIT is the full commit SHA that tag currently resolves
# to; the build verifies the two match so a tag mutation is caught immediately.
# hadolint ignore=DL3059
RUN git clone --depth 1 --branch "${CC_DEVOPS_SKILLS_REF}" \
        https://github.com/akin-ozer/cc-devops-skills.git /opt/cc-devops-skills \
    && test "$(git -C /opt/cc-devops-skills rev-parse HEAD)" = "${CC_DEVOPS_SKILLS_COMMIT}" \
    && chown -R root:root /opt/cc-devops-skills

# ---- s2005/markdown-linter-fixer-skill (pinned) -----------------------------
# MARKDOWN_LINTER_FIXER_REF is the git tag used for the shallow clone.
# MARKDOWN_LINTER_FIXER_COMMIT is the full commit SHA that tag currently resolves
# to; the build verifies the two match so a tag mutation is caught immediately.
# hadolint ignore=DL3059
RUN git clone --depth 1 --branch "${MARKDOWN_LINTER_FIXER_REF}" \
        https://github.com/s2005/markdown-linter-fixer-skill.git /opt/markdown-linter-fixer \
    && test "$(git -C /opt/markdown-linter-fixer rev-parse HEAD)" = "${MARKDOWN_LINTER_FIXER_COMMIT}" \
    && chown -R root:root /opt/markdown-linter-fixer

# ---- credfeto/credfeto-ai-skills (Claude Code skill definitions) ------------
# credfeto-owned, so — like credfeto-global-pre-commit — this always tracks
# live main HEAD with no pinned-commit assertion. Unlike the pinned
# third-party sources above, the skill set here is explicitly expected to
# grow and shrink over time, so it is not counted against a fixed number.
# hadolint ignore=DL3059
RUN : "${CREDFETO_AI_SKILLS_CACHE_BUST}"; \
    git clone --depth 1 https://github.com/credfeto/credfeto-ai-skills.git /opt/credfeto-ai-skills \
    && test -d /opt/credfeto-ai-skills/ai/skills \
    && test -d /opt/credfeto-ai-skills/ai/agents \
    && chown -R root:root /opt/credfeto-ai-skills

# ---- Link cloned skill repos into ~/.claude/skills --------------------------
# Claude Code discovers "personal" skills as immediate subdirectories of
# ~/.claude/skills/, each containing a SKILL.md. The repos above are cloned to
# /opt/* but their skills/ subtrees are nested at different depths per repo, so
# symlink each individual skill dir in rather than the repo root. Symlink
# targets are root:root 0755 (read/execute only), so the links stay
# non-writable by developer even though the symlink itself is created under
# ~/.claude. Driven by `find -maxdepth 1` over each repo's skills/ subtree
# (rather than a hardcoded name list) so newly added upstream skills are
# picked up automatically as long as they still land under a skills/ folder —
# credfeto-ai-skills in particular is expected to gain/lose skills over time.
# The resulting count is recorded to /opt/.claude-skill-count (rather than
# hardcoded in the sanity check below) so the check stays correct as any
# source's skill set changes, while still catching a broken symlink pass.
# The duplicate check's `exit 1` runs in the `find | while` subshell, so the
# pipeline's status is checked after each root; otherwise a duplicate under
# any root but the last would be ignored.
# Root ownership of ~/.claude only stops developer writing into it directly:
# developer owns /home/developer, so a process running as developer can
# rename ~/.claude away and recreate it. The guarantee that matters is the
# root-owned /etc/claude-code (with root-owned ancestors), whose
# allowManaged*Only locks still stop permissions, hooks and MCP servers being
# added; a replaced ~/.claude could still add skills or agents, which is the
# accepted "code run by a writer" gap.
# hadolint ignore=DL3059,SC3045
RUN mkdir -p /home/developer/.claude/skills \
    && chown root:root /home/developer/.claude \
    && chmod 0755 /home/developer/.claude \
    && for skills_root in \
        /opt/dotnet-claude-kit/skills \
        /opt/wshobson-agents/plugins/javascript-typescript/skills \
        /opt/wshobson-agents/plugins/python-development/skills \
        /opt/wshobson-agents/plugins/shell-scripting/skills \
        /opt/cc-devops-skills/devops-skills-plugin/skills \
        /opt/markdown-linter-fixer/skills \
        /opt/dotnet-skills/plugins/dotnet/skills \
        /opt/dotnet-skills/plugins/dotnet-advanced/skills \
        /opt/dotnet-skills/plugins/dotnet-diag/skills \
        /opt/dotnet-skills/plugins/dotnet-msbuild/skills \
        /opt/dotnet-skills/plugins/dotnet-nuget/skills \
        /opt/dotnet-skills/plugins/dotnet-test/skills \
        /opt/dotnet-skills/plugins/dotnet-upgrade/skills \
        /opt/credfeto-ai-skills/ai/skills; do \
        test -d "${skills_root}" || { echo "FATAL: skills root ${skills_root} is missing" >&2; exit 1; }; \
        prefix=""; \
        case "${skills_root}" in \
            /opt/credfeto-ai-skills/*) prefix="credfeto-" ;; \
        esac; \
        find "${skills_root}" -mindepth 1 -maxdepth 1 -type d -print0 \
            | while IFS= read -r -d '' skill_dir; do \
                skill_name="${prefix}$(basename "${skill_dir}")"; \
                target="/home/developer/.claude/skills/${skill_name}"; \
                test ! -e "${target}" \
                    || { echo "FATAL: duplicate skill name '${skill_name}' (from ${skill_dir})" >&2; exit 1; }; \
                ln -s "${skill_dir}" "${target}"; \
              done || exit 1; \
    done \
    && find /home/developer/.claude/skills -mindepth 1 -maxdepth 1 -type l | wc -l > /opt/.claude-skill-count \
    && chown -R root:root /home/developer/.claude/skills /opt/.claude-skill-count \
    && chmod 0444 /opt/.claude-skill-count

# ---- Link credfeto-ai-skills agents into ~/.claude/agents -------------------
# Claude Code discovers "personal" subagents as *.md files directly under
# ~/.claude/agents/. credfeto-ai-skills keeps each agent at
# ai/agents/<name>/AGENT.md alongside non-agent files (config.yaml, install),
# so only subdirectories containing an AGENT.md are linked, each as
# credfeto-<name>.md, matching the name upstream's install script would give
# it. Symlinked rather than copied so the link targets stay root:root and
# non-writable by developer. The count is recorded to
# /opt/.claude-agent-count for the sanity check below, for the same reason as
# the skill count above. Link names cannot collide: they all come from one
# directory's subdirectory names with a fixed prefix. A glob loop (not
# find | while) keeps `exit 1` in the current shell, so a failed link aborts
# the build.
# hadolint ignore=DL3059
RUN mkdir -p /home/developer/.claude/agents \
    && chmod 0755 /home/developer/.claude/agents \
    && for agent_file in /opt/credfeto-ai-skills/ai/agents/*/AGENT.md; do \
        test -f "${agent_file}" || continue; \
        agent_name="credfeto-$(basename "$(dirname "${agent_file}")")"; \
        ln -s "${agent_file}" "/home/developer/.claude/agents/${agent_name}.md" || exit 1; \
    done \
    && find /home/developer/.claude/agents -mindepth 1 -maxdepth 1 -type l | wc -l > /opt/.claude-agent-count \
    && chown -R root:root /home/developer/.claude/agents /opt/.claude-agent-count \
    && chmod 0444 /opt/.claude-agent-count

# ---- Bake in Claude Code settings, policy-limits, and hooks -----------------
# Version-controlled here so they are reproducible. Everything that governs
# what the agent may do (the managed settings, the hook scripts and their data
# files) lives root-owned under /etc/claude-code: Claude Code reads
# /etc/claude-code/managed-settings.json ahead of every user and project
# settings file, and its allowManaged*Only locks stop a repo's
# .claude/settings*.json adding permissions, hooks or MCP servers. Only the
# preferences half stays in ~/.claude/settings.json. All root:root so the
# developer user cannot write to them directly at runtime; /etc/claude-code
# and its ancestors are root-owned, so that is the real guarantee, whereas the
# ~/.claude copies can be replaced along with ~/.claude itself (see the skills
# link step above). oneshot does not (and must not) bind-mount over these
# paths - see containers/agent/Dockerfile.
# managed-mcp.json pins the only MCP servers Claude Code loads and is
# world-readable, so it holds no token. The sanity check requires the six the
# image depends on: cfwf and kb, whose Authorization headers come at connect
# time from their own root-owned headersHelpers (mcp/cfwf-mcp-headers and
# mcp/kb-mcp-headers, which ask the token broker below for the header while it
# runs, and otherwise read the GitHub token or KB_MCP_TOKEN from the
# environment), and build-dotnet, the .NET
# build/test/coverage server installed by development-credfeto-tools, started
# through the root-owned mcp/build-dotnet-mcp wrapper with no env: the wrapper
# picks the user's tool at start time, and the BUILD_MCP_REPO_ROOT image ENV
# below keeps its root at the repo mount wherever Claude Code is started.
# BUILD_MCP_TOOL=global tells the wrapper to skip its git and dotnet tool list
# probes and run the global tool directly, because in the image the tool, HOME
# and the root are all fixed. build-node, the Node build/test/coverage server
# installed by development-credfeto-tools, is started the same way through the
# root-owned mcp/build-node-mcp wrapper, which reads the same BUILD_MCP_REPO_ROOT
# and BUILD_MCP_TOOL, and so is build-python, the Python build/test/coverage
# server, through mcp/build-python-mcp.
# changelog, the CHANGELOG.md server installed by
# development-credfeto-tools, is started the same way through the root-owned
# mcp/changelog-mcp wrapper, with CHANGELOG_MCP_REPO_ROOT and
# CHANGELOG_MCP_TOOL=global in place of BUILD_MCP_REPO_ROOT and BUILD_MCP_TOOL.
# git, the git status/diff/log/fetch server installed by
# development-credfeto-tools, is started the same way through the root-owned
# mcp/git-mcp wrapper, with GIT_MCP_REPO_ROOT and GIT_MCP_TOOL=global.
# The five wrappers are thin entries that only name their tool and source the
# shared, root-owned mcp/dotnet-tool-mcp-launcher beside them, which holds the
# logic for all of them.
# codegraph, the code knowledge graph server
# installed by development-tools (this image's base chain), is pinned to the
# exact entry `codegraph install` writes for Claude Code, so a host's own entry
# merges as the same server in install-claude-hooks rather than colliding.
# Any other server (such as the JetBrains IDEs' rider and webstorm) is allowed
# and not checked.
COPY --chown=root:root --chmod=0444 claude-user-settings.json /home/developer/.claude/settings.json
COPY --chown=root:root --chmod=0444 claude-policy-limits.json /home/developer/.claude/policy-limits.json
COPY --chown=root:root --chmod=0444 claude-managed-settings.json /etc/claude-code/managed-settings.json
COPY --chown=root:root --chmod=0444 claude-managed-mcp.json /etc/claude-code/managed-mcp.json
COPY --chown=root:root --chmod=0755 claude-mcp/cfwf-mcp-headers /etc/claude-code/mcp/cfwf-mcp-headers
COPY --chown=root:root --chmod=0755 claude-mcp/kb-mcp-headers /etc/claude-code/mcp/kb-mcp-headers
COPY --chown=root:root --chmod=0755 claude-mcp/dotnet-tool-mcp-launcher /etc/claude-code/mcp/dotnet-tool-mcp-launcher
COPY --chown=root:root --chmod=0755 claude-mcp/build-dotnet-mcp /etc/claude-code/mcp/build-dotnet-mcp
COPY --chown=root:root --chmod=0755 claude-mcp/build-node-mcp /etc/claude-code/mcp/build-node-mcp
COPY --chown=root:root --chmod=0755 claude-mcp/build-python-mcp /etc/claude-code/mcp/build-python-mcp
ENV BUILD_MCP_REPO_ROOT=/workspace/repo
ENV BUILD_MCP_TOOL=global
COPY --chown=root:root --chmod=0755 claude-mcp/changelog-mcp /etc/claude-code/mcp/changelog-mcp
ENV CHANGELOG_MCP_REPO_ROOT=/workspace/repo
ENV CHANGELOG_MCP_TOOL=global
COPY --chown=root:root --chmod=0755 claude-mcp/git-mcp /etc/claude-code/mcp/git-mcp
ENV GIT_MCP_REPO_ROOT=/workspace/repo
ENV GIT_MCP_TOOL=global
COPY --chown=root:root --chmod=0755 claude-hooks/enforce-git-policy /etc/claude-code/hooks/enforce-git-policy
COPY --chown=root:root --chmod=0755 claude-hooks/enforce-git-identity /etc/claude-code/hooks/enforce-git-identity
COPY --chown=root:root --chmod=0755 claude-hooks/reject-obfuscated-commands /etc/claude-code/hooks/reject-obfuscated-commands
COPY --chown=root:root --chmod=0755 claude-hooks/enforce-allowed-dirs /etc/claude-code/hooks/enforce-allowed-dirs
COPY --chown=root:root --chmod=0755 claude-hooks/block-config-skills /etc/claude-code/hooks/block-config-skills
COPY --chown=root:root --chmod=0755 claude-hooks/block-git-worktree /etc/claude-code/hooks/block-git-worktree
COPY --chown=root:root --chmod=0755 claude-hooks/require-git-mcp /etc/claude-code/hooks/require-git-mcp
COPY --chown=root:root --chmod=0755 claude-hooks/block-dotnet-tool-install /etc/claude-code/hooks/block-dotnet-tool-install
COPY --chown=root:root --chmod=0755 claude-hooks/block-github-mcp-write-tools /etc/claude-code/hooks/block-github-mcp-write-tools
COPY --chown=root:root --chmod=0755 claude-hooks/enforce-ssh-host-and-key /etc/claude-code/hooks/enforce-ssh-host-and-key
COPY --chown=root:root --chmod=0755 claude-hooks/enforce-curl-host /etc/claude-code/hooks/enforce-curl-host
COPY --chown=root:root --chmod=0755 claude-hooks/enforce-background-for-long-running-commands /etc/claude-code/hooks/enforce-background-for-long-running-commands
COPY --chown=root:root --chmod=0755 claude-hooks/cache-gh-lookups /etc/claude-code/hooks/cache-gh-lookups
COPY --chown=root:root --chmod=0755 claude-hooks/block-secret-file-reads /etc/claude-code/hooks/block-secret-file-reads
COPY --chown=root:root --chmod=0444 claude-hooks/command-allowlist /etc/claude-code/hooks/command-allowlist
COPY --chown=root:root --chmod=0444 claude-hooks/command-blocklist /etc/claude-code/hooks/command-blocklist
COPY --chown=root:root --chmod=0444 claude-hooks/env-var-blocklist /etc/claude-code/hooks/env-var-blocklist
COPY --chown=root:root --chmod=0444 claude-hooks/allowed-dirs /etc/claude-code/hooks/allowed-dirs
COPY --chown=root:root --chmod=0444 claude-hooks/secret-files /etc/claude-code/hooks/secret-files
RUN chown root:root /etc/claude-code /etc/claude-code/hooks /etc/claude-code/mcp \
    && chmod 0755 /etc/claude-code /etc/claude-code/hooks /etc/claude-code/mcp

# ---- /opt/pre-commit (global pre-commit config) + hook shims ----------------
# Clone the upstream config repo, record provenance in .env, strip git
# metadata, then wire up shims in /opt/git-global-hooks (referenced by
# core.hooksPath in /etc/gitconfig). credfeto/credfeto-global-pre-commit is
# credfeto-owned, so this always tracks live main HEAD — no pinned-commit
# assertion, unlike the third-party clones above.
# install, install-deps-arch, install-deps-debian and lib/ are kept here and
# only pruned once the upstream acceptance suite below has passed, because that
# suite's own tests source lib/common.sh and exercise the install scripts.
# hadolint ignore=DL3059
RUN : "${CREDFETO_PRECOMMIT_CACHE_BUST}"; \
    git clone --depth 1 "$PRECOMMIT_UPSTREAM" /opt/pre-commit \
    && test -f /opt/pre-commit/src/.pre-commit-config.yaml \
    && HEAD_SHA="$(git -C /opt/pre-commit rev-parse HEAD)" \
    && rm -rf /opt/pre-commit/.git \
              /opt/pre-commit/.github \
              /opt/pre-commit/.ai-instructions \
              /opt/pre-commit/ai \
              /opt/pre-commit/CLAUDE.md \
    && printf 'SHA=%s\n' "$HEAD_SHA" > /opt/pre-commit/.env \
    && mkdir -p /opt/git-global-hooks \
    && printf '#!/bin/bash\nexec /opt/pre-commit/src/hooks/pre-commit "$@"\n' \
        > /opt/git-global-hooks/pre-commit \
    && chmod 0755 /opt/git-global-hooks/pre-commit \
    && chown -R root:root /opt/pre-commit /opt/git-global-hooks

# The pre-push shim refuses a push that would throw away commits the remote branch has (#2142), then runs the
# global pre-commit repository's pre-push hook. It covers raw git pushes and the git MCP's push tool alike.
COPY --chown=root:root --chmod=0755 scripts/push-keeps-remote-commits /usr/local/bin/push-keeps-remote-commits
COPY --chown=root:root --chmod=0755 git-hooks/pre-push /opt/git-global-hooks/pre-push

# Make pre-commit helper scripts available on PATH so pre-commit hooks that
# invoke them (e.g. run-bats, buildcheck) can be found without a full path.
# The directory is root-owned (traversable but not writable by the agent user).
ENV PATH="/opt/pre-commit/src/scripts:${PATH}"

# The hook's shellcheck step (run-shellcheck) caps each shellcheck process's
# address space (prlimit --as), 2 GiB by default. shellcheck -x on a large
# script such as oneshot (about 11,000 lines) runs out of memory at 2 GiB and
# at 4 GiB, so the commit fails or looks hung; it passes at 6 GiB (#2118). Set
# here, in the image that ships the hook, so the agent image and the pre-commit
# pre-check (which runs the same image) both inherit it. The cap is on address
# space, not resident memory, so it sits within the container's --memory limit.
ENV SHELLCHECK_MEMORY_LIMIT_BYTES=6442450944

# ---- Repo-local scripts (scripts/) -------------------------------------------
# Small standalone wrapper scripts maintained in this repo, installed next to
# every other custom binary this image bakes in (agent-entrypoint, sqlcmd,
# composite-action-lint all land under /usr/local/bin/ too). root:root 0755
# per the Lock-Down Requirements. None of these scripts supports a --version
# probe, so the Stage 1 sanity check below verifies presence + executable bit
# instead. Every name is on this image's command-allowlist; agents may run only
# the two cfwf commands claude-managed-settings.json lists (#2174, #2176), and
# cfwf-task-wait, which waits for a background Bash command to finish.
COPY --chown=root:root --chmod=0755 scripts/pre-commit-check /usr/local/bin/pre-commit-check
COPY --chown=root:root --chmod=0755 scripts/querydb /usr/local/bin/querydb
COPY --chown=root:root --chmod=0755 scripts/cfwf /usr/local/bin/cfwf
COPY --chown=root:root --chmod=0755 scripts/cfwf-task-wait /usr/local/bin/cfwf-task-wait

# ---- Token broker -------------------------------------------------------------
# The GitHub and kb tokens reach the container as root-only files under
# /run/secrets. The agent image's entrypoint starts token-broker as root before
# dropping to developer, and it alone reads them: the MCP header helpers ask it
# for their header, and gh goes through it. The real gh moves to
# /usr/libexec/token-broker/gh, mode 0711, so the developer user can run it but
# not read it, which keeps the gh process the broker starts non-dumpable and its
# environment (holding the token) unreadable to the agent. /usr/bin/gh becomes a
# wrapper that sends each call through the broker while it runs. The broker
# gives the real gh the root-owned config below and an empty directory as PATH.
# hadolint ignore=DL3059
RUN mkdir -p /usr/libexec/token-broker/empty /etc/token-broker/gh \
    && mv /usr/bin/gh /usr/libexec/token-broker/gh \
    && chown -R root:root /usr/libexec/token-broker /etc/token-broker \
    && chmod 0755 /usr/libexec/token-broker /usr/libexec/token-broker/empty /etc/token-broker /etc/token-broker/gh \
    && chmod 0711 /usr/libexec/token-broker/gh
COPY --chown=root:root --chmod=0755 token-broker/token-broker /usr/local/sbin/token-broker
COPY --chown=root:root --chmod=0755 token-broker/gh /usr/bin/gh
COPY --chown=root:root --chmod=0444 token-broker/gh-config.yml /etc/token-broker/gh/config.yml

# ---- System-wide gitconfig (tamper-resistant) --------------------------------
# Baked in at /etc/gitconfig as root:root mode 0444. The unprivileged
# `developer` user the agent runs as has no way to modify it.
# Build context must be containers/base/development-full so this COPY path resolves correctly.
COPY system-gitconfig /etc/gitconfig
RUN chown root:root /etc/gitconfig \
    && chmod 0444 /etc/gitconfig \
    && git config --file /etc/gitconfig --list >/dev/null

# gpg2 symlink — Debian's convention; gitconfigs that pin gpg.program=/usr/bin/gpg2
# work without an env override.
# hadolint ignore=DL3059
RUN ln -sf /usr/bin/gpg /usr/bin/gpg2

# ---- Installed-versions report ------------------------------------------------
# Overwrites (not appends) the report inherited from development-credfeto-tools,
# so this stage's report covers only what development-full itself adds: the
# pinned/resolved refs for each cloned repo (ARGs for the pinned third-party
# ones) plus the linked skill count. credfeto-ai-skills and
# credfeto-global-pre-commit are deliberately not repeated here — on the
# push path, the workflow's "Summarise" step already prints both from the
# pre-build git ls-remote resolution, and showing both there risks
# confusing readers if the two (independently resolved, moments apart)
# values ever disagree. (pull_request runs don't print them either way —
# that step is push-only, matching every other pre-build-resolved value
# in this repo's build-development-*.yml workflows.) Read back post-build
# by .github/actions/report-installed-versions.
RUN { \
      echo "dotnet-claude-kit: ${DOTNET_CLAUDE_KIT_COMMIT}"; \
      echo "wshobson-agents: ${WSHOBSON_AGENTS_COMMIT}"; \
      echo "cc-devops-skills: ${CC_DEVOPS_SKILLS_REF} @ ${CC_DEVOPS_SKILLS_COMMIT}"; \
      echo "markdown-linter-fixer: ${MARKDOWN_LINTER_FIXER_REF} @ ${MARKDOWN_LINTER_FIXER_COMMIT}"; \
      echo "dotnet-skills: ${DOTNET_SKILLS_COMMIT}"; \
      echo "claude skills linked: $(cat /opt/.claude-skill-count || echo 'unknown')"; \
      echo "claude agents linked: $(cat /opt/.claude-agent-count || echo 'unknown')"; \
      echo "pre-commit-check: present-only, no --version support"; \
      echo "querydb: present-only, no --version support"; \
      echo "cfwf: present-only, no --version support"; \
      echo "cfwf-task-wait: present-only, no --version support"; \
      echo "token-broker: present-only, no --version support"; \
    } > /opt/installed-versions.txt \
    && chown root:root /opt/installed-versions.txt \
    && chmod 0444 /opt/installed-versions.txt

# ---- Build-time sanity check ------------------------------------------------
# Fails the build (not the agent at runtime) if any required binary is missing,
# HTTPS git clone is broken, dotnet tools are absent, or the pre-commit
# hook wiring is incorrect.
# hadolint ignore=DL3059,DL3001
RUN set -e; \
    echo "== binary presence + version probe (stage 1+2+3 inherited binaries) =="; \
    for cmd in git gh dotnet python3 gpg curl jq sqlite3 \
               shellcheck bats shfmt checkbashisms uv ruff sqlfluff actionlint zizmor markdownlint-cli2 pre-commit \
               trufflehog hadolint dotenv-linter sqlcmd \
               yamllint ansible-lint flake8 pylint cfn-lint \
               markdownlint stylelint eslint \
               xmllint codegraph; do \
        if ! command -v "$cmd" >/dev/null 2>&1; then \
            echo "FATAL sanity: required binary '$cmd' is missing" >&2; exit 1; \
        fi; \
        if ! "$cmd" --version >/dev/null 2>&1; then \
            echo "FATAL sanity: '$cmd --version' did not exit 0" >&2; exit 1; \
        fi; \
    done; \
    echo "== composite-action-lint check (uses -h not --version) =="; \
    if ! command -v composite-action-lint >/dev/null 2>&1; then \
        echo "FATAL sanity: required binary 'composite-action-lint' is missing" >&2; exit 1; \
    fi; \
    composite-action-lint -h >/dev/null 2>&1 \
        || composite-action-lint --help >/dev/null 2>&1 \
        || { echo "FATAL sanity: composite-action-lint is not functional" >&2; exit 1; }; \
    echo "== claude-code check (apt-installed in this stage) =="; \
    if ! command -v claude >/dev/null 2>&1; then \
        echo "FATAL sanity: required binary 'claude' is missing" >&2; exit 1; \
    fi; \
    claude --version >/dev/null 2>&1 || claude --help >/dev/null 2>&1 \
        || { echo "FATAL sanity: 'claude' is not functional" >&2; exit 1; }; \
    echo "== dotnet tools =="; \
    for tool in credfeto.changelog.cmd credfeto.dotnet.code.analysis.overrides.cmd tsqllint funfair.buildcheck funfair.buildversion cwm.roslynnavigator ilspycmd microsoft.sqlpackage credfeto.dotnet.repo.formatter dotnet-script credfeto.build.dotnet.server credfeto.build.node.server; do \
        if ! su developer -c "dotnet tool list -g" | awk '{print tolower($1)}' | grep -Fxq "$tool"; then \
            echo "FATAL sanity: dotnet tool '$tool' is missing" >&2; exit 1; \
        fi; \
    done; \
    echo "== cwm-roslyn-navigator functional probe =="; \
    su developer -c "cwm-roslyn-navigator --help >/dev/null 2>&1" \
        || { echo "FATAL sanity: cwm-roslyn-navigator --help did not exit 0" >&2; exit 1; }; \
    echo "== gpg + sqlite3 self-check =="; \
    echo "probe" | gpg --dearmor >/dev/null 2>&1 || gpg --version >/dev/null; \
    sqlite3 :memory: "SELECT 1;" | grep -q 1; \
    echo "== ssh version check (uses -V not --version) =="; \
    if ! ssh -V >/dev/null 2>&1; then \
        echo "FATAL sanity: ssh -V did not exit 0" >&2; exit 1; \
    fi; \
    echo "== ssh-add presence check (enforce-ssh-host-and-key depends on it) =="; \
    if ! command -v ssh-add >/dev/null 2>&1; then \
        echo "FATAL sanity: required binary 'ssh-add' is missing" >&2; exit 1; \
    fi; \
    echo "== repo-local bin/ scripts (no --version support, so presence + executable-bit only) =="; \
    for script in pre-commit-check querydb cfwf cfwf-task-wait; do \
        [ -x "/usr/local/bin/$script" ] \
            || { echo "FATAL sanity: /usr/local/bin/$script is missing or not executable" >&2; exit 1; }; \
    done; \
    echo "== HTTPS clone (dnyw4l3n13/scratch — sacrificial sanity target) =="; \
    rm -rf /tmp/sanity-clone; \
    GIT_CONFIG_SYSTEM=/dev/null git clone --depth 1 https://github.com/dnyw4l3n13/scratch.git /tmp/sanity-clone; \
    test -d /tmp/sanity-clone/.git; \
    rm -rf /tmp/sanity-clone; \
    echo "== pre-commit wiring checks =="; \
    test -f /opt/pre-commit/.env \
        || { echo "FATAL sanity: /opt/pre-commit/.env is missing" >&2; exit 1; }; \
    test -f /opt/pre-commit/src/.pre-commit-config.yaml \
        || { echo "FATAL sanity: /opt/pre-commit/src/.pre-commit-config.yaml is missing" >&2; exit 1; }; \
    test -x /opt/git-global-hooks/pre-commit \
        || { echo "FATAL sanity: /opt/git-global-hooks/pre-commit is not executable" >&2; exit 1; }; \
    test -x /opt/git-global-hooks/pre-push \
        || { echo "FATAL sanity: /opt/git-global-hooks/pre-push is not executable" >&2; exit 1; }; \
    test -x /usr/local/bin/push-keeps-remote-commits \
        || { echo "FATAL sanity: /usr/local/bin/push-keeps-remote-commits is not executable" >&2; exit 1; }; \
    for wrapper in run-eslint run-stylelint run-bats; do \
        command -v "$wrapper" >/dev/null 2>&1 \
            || { echo "FATAL sanity: $wrapper not on PATH — /opt/pre-commit/src/scripts/ missing from PATH?" >&2; exit 1; }; \
    done; \
    [ "${SHELLCHECK_MEMORY_LIMIT_BYTES}" = "6442450944" ] \
        || { echo "FATAL sanity: SHELLCHECK_MEMORY_LIMIT_BYTES must be 6442450944 (6 GiB), so the hook's shellcheck step can lint large scripts such as oneshot" >&2; exit 1; }; \
    echo "== Claude Code settings/policy-limits/hooks wiring =="; \
    for f in /home/developer/.claude/settings.json /home/developer/.claude/policy-limits.json /etc/claude-code/managed-settings.json /etc/claude-code/managed-mcp.json; do \
        [ "$(stat -c '%U:%G %a' "$f")" = "root:root 444" ] \
            || { echo "FATAL sanity: $f has wrong owner/perms" >&2; exit 1; }; \
    done; \
    for d in /etc/claude-code /etc/claude-code/hooks /etc/claude-code/mcp; do \
        [ "$(stat -c '%U:%G %a' "$d")" = "root:root 755" ] \
            || { echo "FATAL sanity: $d missing or wrong owner/perms (want root:root 755)" >&2; exit 1; }; \
    done; \
    jq -e '.allowManagedPermissionRulesOnly == true and .allowManagedHooksOnly == true and .allowManagedMcpServersOnly == true and .permissions.disableBypassPermissionsMode == "disable"' /etc/claude-code/managed-settings.json >/dev/null \
        || { echo "FATAL sanity: managed-settings.json does not lock out user/project permissions, hooks and MCP servers and disable bypass mode" >&2; exit 1; }; \
    jq -e 'has("permissions") or has("hooks") or has("sandbox") or has("enabledMcpjsonServers") or has("mcpServers") | not' /home/developer/.claude/settings.json >/dev/null \
        || { echo "FATAL sanity: ~/.claude/settings.json must hold preferences only - permissions, hooks, sandbox and MCP config belong in /etc/claude-code/managed-settings.json" >&2; exit 1; }; \
    ! jq -r '.hooks.PreToolUse[].hooks[].command' /etc/claude-code/managed-settings.json | grep -vxE '/etc/claude-code/hooks/[A-Za-z0-9-]+' \
        || { echo "FATAL sanity: managed-settings.json runs a hook from outside /etc/claude-code/hooks (listed above)" >&2; exit 1; }; \
    for h in reject-obfuscated-commands enforce-allowed-dirs block-config-skills enforce-git-identity enforce-git-policy \
             block-git-worktree require-git-mcp block-dotnet-tool-install block-github-mcp-write-tools enforce-ssh-host-and-key enforce-curl-host \
             enforce-background-for-long-running-commands cache-gh-lookups block-secret-file-reads; do \
        [ "$(stat -c '%U:%G %a' /etc/claude-code/hooks/$h)" = "root:root 755" ] \
            || { echo "FATAL sanity: $h hook missing or wrong owner/perms (want root:root 755)" >&2; exit 1; }; \
    done; \
    jq -e '[.hooks.PreToolUse[] | select(.matcher == "Bash") | .hooks[].command] as $c | ($c | index("/etc/claude-code/hooks/require-git-mcp")) as $g | $g != null and $g < ($c | index("/etc/claude-code/hooks/reject-obfuscated-commands")) and $g < ($c | index("/etc/claude-code/hooks/enforce-allowed-dirs"))' /etc/claude-code/managed-settings.json >/dev/null \
        || { echo "FATAL sanity: managed-settings.json must run require-git-mcp in the Bash hook chain before reject-obfuscated-commands and enforce-allowed-dirs, so a refused git command names the git MCP tool to use (#2111)" >&2; exit 1; }; \
    jq -e '.mcpServers.cfwf == {"type": "http", "url": "https://workflow-mcp.markridgwell.com/mcp", "headersHelper": "/etc/claude-code/mcp/cfwf-mcp-headers"}' /etc/claude-code/managed-mcp.json >/dev/null \
        || { echo "FATAL sanity: managed-mcp.json must hold the required cfwf server, and as the file is world-readable it must be exactly the http server at its https URL with its headers from /etc/claude-code/mcp/cfwf-mcp-headers, carrying no literal headers or env" >&2; exit 1; }; \
    jq -e '.mcpServers.kb == {"type": "http", "url": "https://memory.markridgwell.com/dev/mcp", "headersHelper": "/etc/claude-code/mcp/kb-mcp-headers"}' /etc/claude-code/managed-mcp.json >/dev/null \
        || { echo "FATAL sanity: managed-mcp.json must hold the required kb server, and as the file is world-readable it must be exactly the http server at its https URL with its headers from /etc/claude-code/mcp/kb-mcp-headers, carrying no literal headers or env" >&2; exit 1; }; \
    jq -e '.mcpServers["build-dotnet"] == {"type": "stdio", "command": "/etc/claude-code/mcp/build-dotnet-mcp"}' /etc/claude-code/managed-mcp.json >/dev/null \
        || { echo "FATAL sanity: managed-mcp.json must hold the required build-dotnet server, and as the file is world-readable it must be exactly the stdio server started by /etc/claude-code/mcp/build-dotnet-mcp, with no env" >&2; exit 1; }; \
    [ "${BUILD_MCP_REPO_ROOT}" = "/workspace/repo" ] \
        || { echo "FATAL sanity: BUILD_MCP_REPO_ROOT must be /workspace/repo, the repo mount the build-dotnet MCP server works on" >&2; exit 1; }; \
    [ "${BUILD_MCP_TOOL}" = "global" ] \
        || { echo "FATAL sanity: BUILD_MCP_TOOL must be global, so the build-dotnet MCP wrapper runs the image's global tool without probing" >&2; exit 1; }; \
    [ -x /home/developer/.dotnet/tools/credfeto-build-dotnet ] \
        || { echo "FATAL sanity: /home/developer/.dotnet/tools/credfeto-build-dotnet, the build-dotnet MCP server, is missing or not executable" >&2; exit 1; }; \
    jq -e '.mcpServers["build-node"] == {"type": "stdio", "command": "/etc/claude-code/mcp/build-node-mcp"}' /etc/claude-code/managed-mcp.json >/dev/null \
        || { echo "FATAL sanity: managed-mcp.json must hold the required build-node server, and as the file is world-readable it must be exactly the stdio server started by /etc/claude-code/mcp/build-node-mcp, with no env" >&2; exit 1; }; \
    [ -x /home/developer/.dotnet/tools/credfeto-build-node ] \
        || { echo "FATAL sanity: /home/developer/.dotnet/tools/credfeto-build-node, the build-node MCP server, is missing or not executable" >&2; exit 1; }; \
    jq -e '.mcpServers["build-python"] == {"type": "stdio", "command": "/etc/claude-code/mcp/build-python-mcp"}' /etc/claude-code/managed-mcp.json >/dev/null \
        || { echo "FATAL sanity: managed-mcp.json must hold the required build-python server, and as the file is world-readable it must be exactly the stdio server started by /etc/claude-code/mcp/build-python-mcp, with no env" >&2; exit 1; }; \
    jq -e '.mcpServers.changelog == {"type": "stdio", "command": "/etc/claude-code/mcp/changelog-mcp"}' /etc/claude-code/managed-mcp.json >/dev/null \
        || { echo "FATAL sanity: managed-mcp.json must hold the required changelog server, and as the file is world-readable it must be exactly the stdio server started by /etc/claude-code/mcp/changelog-mcp, with no env" >&2; exit 1; }; \
    [ "${CHANGELOG_MCP_REPO_ROOT}" = "/workspace/repo" ] \
        || { echo "FATAL sanity: CHANGELOG_MCP_REPO_ROOT must be /workspace/repo, the repo mount the changelog MCP server works on" >&2; exit 1; }; \
    [ "${CHANGELOG_MCP_TOOL}" = "global" ] \
        || { echo "FATAL sanity: CHANGELOG_MCP_TOOL must be global, so the changelog MCP wrapper runs the image's global tool without probing" >&2; exit 1; }; \
    jq -e '.mcpServers.git == {"type": "stdio", "command": "/etc/claude-code/mcp/git-mcp"}' /etc/claude-code/managed-mcp.json >/dev/null \
        || { echo "FATAL sanity: managed-mcp.json must hold the required git server, and as the file is world-readable it must be exactly the stdio server started by /etc/claude-code/mcp/git-mcp, with no env" >&2; exit 1; }; \
    [ "${GIT_MCP_REPO_ROOT}" = "/workspace/repo" ] \
        || { echo "FATAL sanity: GIT_MCP_REPO_ROOT must be /workspace/repo, the repo mount the git MCP server works on" >&2; exit 1; }; \
    [ "${GIT_MCP_TOOL}" = "global" ] \
        || { echo "FATAL sanity: GIT_MCP_TOOL must be global, so the git MCP wrapper runs the image's global tool without probing" >&2; exit 1; }; \
    jq -e '.mcpServers.codegraph == {"type": "stdio", "command": "codegraph", "args": ["serve", "--mcp"], "alwaysLoad": true}' /etc/claude-code/managed-mcp.json >/dev/null \
        || { echo "FATAL sanity: managed-mcp.json must hold the required codegraph server, exactly the stdio codegraph serve --mcp entry that codegraph install writes for Claude Code, carrying no env" >&2; exit 1; }; \
    ! grep -qi 'authorization' /etc/claude-code/managed-mcp.json \
        || { echo "FATAL sanity: managed-mcp.json holds a literal Authorization header" >&2; exit 1; }; \
    [ "$(stat -c '%U:%G %a' /etc/claude-code/mcp/cfwf-mcp-headers)" = "root:root 755" ] \
        || { echo "FATAL sanity: cfwf-mcp-headers missing or wrong owner/perms (want root:root 755)" >&2; exit 1; }; \
    [ "$(stat -c '%U:%G %a' /etc/claude-code/mcp/kb-mcp-headers)" = "root:root 755" ] \
        || { echo "FATAL sanity: kb-mcp-headers missing or wrong owner/perms (want root:root 755)" >&2; exit 1; }; \
    [ "$(stat -c '%U:%G %a' /etc/claude-code/mcp/dotnet-tool-mcp-launcher)" = "root:root 755" ] \
        || { echo "FATAL sanity: dotnet-tool-mcp-launcher, the shared launcher the build-dotnet, build-node, build-python, changelog and git wrappers source, missing or wrong owner/perms (want root:root 755)" >&2; exit 1; }; \
    [ "$(stat -c '%U:%G %a' /etc/claude-code/mcp/build-dotnet-mcp)" = "root:root 755" ] \
        || { echo "FATAL sanity: build-dotnet-mcp missing or wrong owner/perms (want root:root 755)" >&2; exit 1; }; \
    [ "$(stat -c '%U:%G %a' /etc/claude-code/mcp/build-node-mcp)" = "root:root 755" ] \
        || { echo "FATAL sanity: build-node-mcp missing or wrong owner/perms (want root:root 755)" >&2; exit 1; }; \
    [ "$(stat -c '%U:%G %a' /etc/claude-code/mcp/build-python-mcp)" = "root:root 755" ] \
        || { echo "FATAL sanity: build-python-mcp missing or wrong owner/perms (want root:root 755)" >&2; exit 1; }; \
    [ "$(stat -c '%U:%G %a' /etc/claude-code/mcp/changelog-mcp)" = "root:root 755" ] \
        || { echo "FATAL sanity: changelog-mcp missing or wrong owner/perms (want root:root 755)" >&2; exit 1; }; \
    [ "$(stat -c '%U:%G %a' /etc/claude-code/mcp/git-mcp)" = "root:root 755" ] \
        || { echo "FATAL sanity: git-mcp missing or wrong owner/perms (want root:root 755)" >&2; exit 1; }; \
    jq -e '.permissions.allow | index("mcp__cfwf__*")' /etc/claude-code/managed-settings.json >/dev/null \
        || { echo "FATAL sanity: managed-settings.json does not allow the cfwf MCP tools (mcp__cfwf__*)" >&2; exit 1; }; \
    jq -e '.permissions.allow | index("mcp__build-dotnet__*")' /etc/claude-code/managed-settings.json >/dev/null \
        || { echo "FATAL sanity: managed-settings.json does not allow the build-dotnet MCP tools (mcp__build-dotnet__*)" >&2; exit 1; }; \
    jq -e '.permissions.allow | index("mcp__build-node__*")' /etc/claude-code/managed-settings.json >/dev/null \
        || { echo "FATAL sanity: managed-settings.json does not allow the build-node MCP tools (mcp__build-node__*)" >&2; exit 1; }; \
    jq -e '.permissions.allow | index("mcp__build-python__*")' /etc/claude-code/managed-settings.json >/dev/null \
        || { echo "FATAL sanity: managed-settings.json does not allow the build-python MCP tools (mcp__build-python__*)" >&2; exit 1; }; \
    jq -e '.permissions.allow | index("mcp__changelog__*")' /etc/claude-code/managed-settings.json >/dev/null \
        || { echo "FATAL sanity: managed-settings.json does not allow the changelog MCP tools (mcp__changelog__*)" >&2; exit 1; }; \
    jq -e '.permissions.allow | index("mcp__git__*")' /etc/claude-code/managed-settings.json >/dev/null \
        || { echo "FATAL sanity: managed-settings.json does not allow the git MCP tools (mcp__git__*)" >&2; exit 1; }; \
    jq -e '.permissions.allow | index("mcp__kb__*")' /etc/claude-code/managed-settings.json >/dev/null \
        || { echo "FATAL sanity: managed-settings.json does not allow the kb MCP tools (mcp__kb__*)" >&2; exit 1; }; \
    jq -e '.permissions.allow | index("mcp__codegraph__*")' /etc/claude-code/managed-settings.json >/dev/null \
        || { echo "FATAL sanity: managed-settings.json does not allow the codegraph MCP tools (mcp__codegraph__*)" >&2; exit 1; }; \
    jq -e '(.permissions.deny | index("Bash(gh)") and index("Bash(gh *)")) and (.permissions.allow | index("Bash(cfwf *)") | not) and (.permissions.allow | index("Bash(cfwf-task-wait *)")) and ([.permissions.allow[] | select(test("^Bash\\(([^ )]*/)?gh([ )*]|$)"))] | length == 0)' /etc/claude-code/managed-settings.json >/dev/null \
        || { echo "FATAL sanity: managed-settings.json must deny raw gh (Bash(gh) and Bash(gh *)), allow no gh entry, allow cfwf-task-wait and not Bash(cfwf *) (#1805, #2174, #2176)" >&2; exit 1; }; \
    cut -f1 /etc/claude-code/hooks/command-blocklist | grep -qxF gh \
        || { echo "FATAL sanity: the hooks must block raw gh: it belongs on command-blocklist (#1805)" >&2; exit 1; }; \
    ! grep -qE '^[[:space:]]*gh[[:space:]]' /etc/claude-code/hooks/command-allowlist \
        || { echo "FATAL sanity: the hooks must block raw gh: it must not be on command-allowlist (#1805)" >&2; exit 1; }; \
    cut -f1 /etc/claude-code/hooks/command-blocklist | grep -qxF git \
        || { echo "FATAL sanity: the hooks must block raw git: it belongs on command-blocklist (#2111)" >&2; exit 1; }; \
    ! grep -qE '^[[:space:]]*git[[:space:]]' /etc/claude-code/hooks/command-allowlist \
        || { echo "FATAL sanity: the hooks must block raw git: it must not be on command-allowlist (#2111)" >&2; exit 1; }; \
    echo "== token broker wiring =="; \
    for f in /usr/local/sbin/token-broker /usr/bin/gh /usr/libexec/token-broker /usr/libexec/token-broker/empty /etc/token-broker /etc/token-broker/gh; do \
        [ "$(stat -c '%U:%G %a' "$f")" = "root:root 755" ] \
            || { echo "FATAL sanity: $f missing or wrong owner/perms (want root:root 755)" >&2; exit 1; }; \
    done; \
    [ "$(stat -c '%U:%G %a' /usr/libexec/token-broker/gh)" = "root:root 711" ] \
        || { echo "FATAL sanity: the real gh at /usr/libexec/token-broker/gh is missing or not root:root 711, so the agent could read the token-holding gh process's environment" >&2; exit 1; }; \
    [ "$(stat -c '%U:%G %a' /etc/token-broker/gh/config.yml)" = "root:root 444" ] \
        || { echo "FATAL sanity: /etc/token-broker/gh/config.yml missing or wrong owner/perms (want root:root 444)" >&2; exit 1; }; \
    [ -z "$(find /usr/libexec/token-broker/empty -mindepth 1 -print -quit)" ] \
        || { echo "FATAL sanity: /usr/libexec/token-broker/empty, the broker's PATH for the real gh, must be empty" >&2; exit 1; }; \
    [ "$(command -v gh)" = /usr/bin/gh ] \
        || { echo "FATAL sanity: gh on PATH is $(command -v gh), not the token broker wrapper /usr/bin/gh" >&2; exit 1; }; \
    { /usr/local/sbin/token-broker 2>&1 || true; } | grep -q '^usage: token-broker' \
        || { echo "FATAL sanity: token-broker does not run (no usage message)" >&2; exit 1; }; \
    command -v setpriv >/dev/null 2>&1 \
        || { echo "FATAL sanity: setpriv is missing; the agent entrypoint needs it to drop from root to developer" >&2; exit 1; }; \
    [ ! -e /etc/claude-code/hooks/allowed-dirs.local ] \
        || { echo "FATAL sanity: an allowed-dirs.local override must never be baked into the image" >&2; exit 1; }; \
    [ ! -e /etc/claude-code/hooks/secret-files.local ] \
        || { echo "FATAL sanity: a secret-files.local override must never be baked into the image" >&2; exit 1; }; \
    for d in /workspace/repo /workspace/rules /workspace/tmp; do \
        grep -qxF "$d" /etc/claude-code/hooks/allowed-dirs \
            || { echo "FATAL sanity: allowed-dirs does not list the agent mount $d" >&2; exit 1; }; \
    done; \
    for f in command-allowlist command-blocklist env-var-blocklist allowed-dirs secret-files; do \
        [ "$(stat -c '%U:%G %a' /etc/claude-code/hooks/$f)" = "root:root 444" ] \
            || { echo "FATAL sanity: hook policy file $f missing or wrong owner/perms" >&2; exit 1; }; \
    done; \
    echo "== Claude Code skills wiring =="; \
    skill_count=$(find /home/developer/.claude/skills -mindepth 1 -maxdepth 1 -type l | wc -l); \
    expected_skill_count=$(cat /opt/.claude-skill-count); \
    [ "$skill_count" -eq "$expected_skill_count" ] && [ "$skill_count" -gt 0 ] \
        || { echo "FATAL sanity: expected $expected_skill_count skill symlinks in ~/.claude/skills (recorded at build time), found $skill_count" >&2; exit 1; }; \
    for skill in markdown-linter-fixer tdd k8s-debug python-type-safety bash-defensive-patterns terraform-validator credfeto-git-commit analyzing-dotnet-performance; do \
        test -f "/home/developer/.claude/skills/${skill}/SKILL.md" \
            || { echo "FATAL sanity: skill '$skill' missing or has no SKILL.md" >&2; exit 1; }; \
    done; \
    echo "== Claude Code agents wiring =="; \
    agent_count=$(find /home/developer/.claude/agents -mindepth 1 -maxdepth 1 -type l | wc -l); \
    expected_agent_count=$(cat /opt/.claude-agent-count); \
    [ "$agent_count" -eq "$expected_agent_count" ] && [ "$agent_count" -gt 0 ] \
        || { echo "FATAL sanity: expected $expected_agent_count agent symlinks in ~/.claude/agents (recorded at build time), found $agent_count" >&2; exit 1; }; \
    for agent_link in /home/developer/.claude/agents/*.md; do \
        su developer -c "test -f '$agent_link' && test -r '$agent_link'" \
            || { echo "FATAL sanity: agent link '$agent_link' does not resolve to a file readable by developer" >&2; exit 1; }; \
    done; \
    default_agent=$(jq -r '.agent // empty' /home/developer/.claude/settings.json); \
    [ -n "$default_agent" ] \
        || { echo "FATAL sanity: settings.json does not set a default agent" >&2; exit 1; }; \
    grep -qxF "name: ${default_agent}" /home/developer/.claude/agents/*.md \
        || { echo "FATAL sanity: settings.json default agent '$default_agent' is not defined by any agent in ~/.claude/agents" >&2; exit 1; }; \
    echo "== all build-time checks passed =="

# ---- /opt/pre-commit acceptance suite (end-to-end hook orchestrator test) ---
# Run the upstream credfeto acceptance script against the installed hook
# chain. Placed after the sanity check so all tooling is verified first.
# Copy to /tmp and run as developer (tools are installed in developer's
# per-user profile); strip .env from the copy so the orchestrator's
# network-dependent freshness check is silently skipped for non-freshness tests.
# The suite runs without the image's SHELLCHECK_MEMORY_LIMIT_BYTES: its
# run-shellcheck tests check the hook's own 2 GiB default.
# Once the suite passes, prune the upstream install scripts and their lib/
# helpers: the suite needs them, but they describe a ~/.local/bin symlink setup
# this image does not use (PATH is wired directly via ENV).
# hadolint ignore=DL3059
RUN set -e; \
    cp -a /opt/pre-commit /tmp/pre-commit-test; \
    rm -f /tmp/pre-commit-test/.env; \
    chown -R developer:developer /tmp/pre-commit-test; \
    env -u SHELLCHECK_MEMORY_LIMIT_BYTES su developer -c /tmp/pre-commit-test/acceptance-test; \
    rm -rf /tmp/pre-commit-test \
           /opt/pre-commit/install \
           /opt/pre-commit/install-deps-arch \
           /opt/pre-commit/install-deps-debian \
           /opt/pre-commit/lib

# ---- /opt/pre-commit setup health-check (fail build if incomplete) ----------
# check-setup validates the bundled pre-commit config (`pre-commit validate-config`)
# and asserts every tool the hooks dispatch is installed and on PATH, exiting
# non-zero if the config is invalid or anything is missing. On a generic CI runner
# some tools are legitimately absent, so its non-zero exit is tolerated there — but
# this image installs the full toolchain by design, so a non-zero exit here means a
# tool or config regression and MUST fail the build. Run as the developer user so it
# sees the same PATH and per-user dotnet global tools (cscleanup, …) that exist
# at runtime; check-setup performs no network/.env access, so no /tmp copy is needed.
# hadolint ignore=DL3059
RUN su developer -c /opt/pre-commit/check-setup

# Bake the git SHA of the orchestrator commit that built this image layer into the
# environment so entrypoint.sh can log it for debugging. Placed last so changing
# the SHA only invalidates this cheap final layer.
ARG BUILD_GIT_SHA=unknown
ENV IMAGE_SHA_DEVELOPMENT_FULL=${BUILD_GIT_SHA}
