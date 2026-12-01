# syntax=docker/dockerfile:1.7
# hadolint ignore=DL3007
FROM ghcr.io/credfeto/development-dotnet-tools:latest

# Use bash with pipefail for all subsequent RUN instructions so that pipes
# fail the step on any non-zero exit in the pipeline, not just the last command.
SHELL ["/bin/bash", "-o", "pipefail", "-c"]

# ---- Build-time arguments ----------------------------------------------------
# Resolved by build-development-credfeto-tools.yml via the nuget-latest-versions
# composite action — a hash of the latest stable (non-pre-release) version of
# every tool this image installs, so the layers below only re-run when one of
# them actually ships a new stable release (not on a blind daily schedule, and
# not on a pre-release push).
ARG CREDFETO_FUNFAIR_TOOLS_CACHE_BUST

# Bakes the same hash in as an inspectable label so check-credfeto-tools-updates.yml
# can read back "what this published image was built against" without re-running
# nuget-latest-versions against the image itself: it just compares this label to a
# fresh resolve and only dispatches a rebuild when they differ.
LABEL credfeto.tools-version-hash="${CREDFETO_FUNFAIR_TOOLS_CACHE_BUST}"

# NuGet.Config, NUGET_PACKAGES, and claude-code are already baked in by
# development-dotnet-tools (this image's base) — nothing to redo here.

# ---- .NET global tools: first-party Credfeto.*/FunFair.* packages ------------
# These are org-owned packages this project actively ships (see
# containers/base/development-dotnet-tools for the genuinely third-party ones,
# which get their own image and their own freshness-check cadence so a
# release of one set never busts the other).
#
# Each tool gets its own RUN so:
#   - per-blob layer size stays modest (any one tool fits well under
#     typical registry edge body-size caps like Cloudflare's 100 MB).
#   - failure on one tool doesn't blow away the cache for the others.
# `: ${CREDFETO_FUNFAIR_TOOLS_CACHE_BUST}` substitutes the ARG into the command
# text (no-op shell `:` discards it) so the buildkit cache key for every layer
# includes the cache-bust value — the layers re-install in lockstep when the
# ARG changes (i.e. when any one of these tools ships a new version).
# `--allow-roll-forward` writes rollForward into each tool's runtimeconfig, so
# a tool built for an older .NET runtime than the image ships (for example a tool
# that targets net8.0 when the image has no .NET 8) still starts on the newer runtimes, for
# every caller, with no extra environment.
RUN su developer -c ": ${CREDFETO_FUNFAIR_TOOLS_CACHE_BUST}; dotnet tool install -g --allow-roll-forward Credfeto.Changelog.Cmd"
# hadolint ignore=DL3059
RUN su developer -c ": ${CREDFETO_FUNFAIR_TOOLS_CACHE_BUST}; dotnet tool install -g --allow-roll-forward Credfeto.DotNet.Code.Analysis.Overrides.Cmd"
# hadolint ignore=DL3059
RUN su developer -c ": ${CREDFETO_FUNFAIR_TOOLS_CACHE_BUST}; dotnet tool install -g --allow-roll-forward FunFair.BuildCheck"
# hadolint ignore=DL3059
RUN su developer -c ": ${CREDFETO_FUNFAIR_TOOLS_CACHE_BUST}; dotnet tool install -g --allow-roll-forward FunFair.BuildVersion"
# hadolint ignore=DL3059
RUN su developer -c ": ${CREDFETO_FUNFAIR_TOOLS_CACHE_BUST}; dotnet tool install -g --allow-roll-forward Credfeto.DotNet.Repo.Formatter"
# The .NET build/test/coverage MCP server (credfeto-build-dotnet), registered for
# agent sessions as the build-dotnet server in development-full's managed-mcp.json,
# whose build-dotnet-mcp wrapper starts it from its global tool path,
# /home/developer/.dotnet/tools/credfeto-build-dotnet.
# hadolint ignore=DL3059
RUN su developer -c ": ${CREDFETO_FUNFAIR_TOOLS_CACHE_BUST}; dotnet tool install -g --allow-roll-forward Credfeto.Build.Dotnet.Server"
# The Node build/test/coverage MCP server (credfeto-build-node), registered for
# agent sessions as the build-node server in development-full's managed-mcp.json,
# whose build-node-mcp wrapper starts it from its global tool path,
# /home/developer/.dotnet/tools/credfeto-build-node.
# hadolint ignore=DL3059
RUN su developer -c ": ${CREDFETO_FUNFAIR_TOOLS_CACHE_BUST}; dotnet tool install -g --allow-roll-forward Credfeto.Build.Node.Server"
# The Python build/test/coverage MCP server (credfeto-build-python), registered
# for agent sessions as the build-python server in development-full's
# managed-mcp.json, whose build-python-mcp wrapper starts it from its global
# tool path, /home/developer/.dotnet/tools/credfeto-build-python.
# hadolint ignore=DL3059
RUN su developer -c ": ${CREDFETO_FUNFAIR_TOOLS_CACHE_BUST}; dotnet tool install -g --allow-roll-forward Credfeto.Build.Python.Server"
# The CHANGELOG.md MCP server (changelog-mcp), registered for agent sessions as
# the changelog server in development-full's managed-mcp.json, whose
# changelog-mcp wrapper starts it from its global tool path,
# /home/developer/.dotnet/tools/changelog-mcp.
# hadolint ignore=DL3059
RUN su developer -c ": ${CREDFETO_FUNFAIR_TOOLS_CACHE_BUST}; dotnet tool install -g --allow-roll-forward Credfeto.ChangeLog.Mcp"
# The git MCP server (credfeto-git-mcp), registered for agent sessions as the
# git server in development-full's managed-mcp.json, whose git-mcp wrapper
# starts it from its global tool path,
# /home/developer/.dotnet/tools/credfeto-git-mcp.
# hadolint ignore=DL3059
RUN su developer -c ": ${CREDFETO_FUNFAIR_TOOLS_CACHE_BUST}; dotnet tool install -g --allow-roll-forward Credfeto.Git.Mcp"

# dotnet- subcommand aliases. Several tools install only as `<name>` but
# agents invoke them via `dotnet <name>` subcommand syntax — which makes
# the dotnet CLI look for `dotnet-<name>` on PATH. Without the alias the
# call fails with "Could not execute because the specified command or
# file was not found". Bake them into the image. Idempotent: ln -sf overwrites.
# hadolint ignore=DL3059
RUN su developer -c '\
    ln -sf cscleanup     /home/developer/.dotnet/tools/dotnet-cscleanup && \
    ln -sf buildcheck    /home/developer/.dotnet/tools/dotnet-buildcheck && \
    ln -sf buildversion  /home/developer/.dotnet/tools/dotnet-buildversion && \
    ln -sf changelog     /home/developer/.dotnet/tools/dotnet-changelog && \
    ln -sf code-analysis /home/developer/.dotnet/tools/dotnet-code-analysis'

# ---- Installed-versions report ------------------------------------------------
# Overwrites (not appends) the report inherited from development-dotnet-tools,
# so this stage's report covers only what development-credfeto-tools itself
# adds. Tool versions come straight from `dotnet tool list -g`, which already
# reports the exact version NuGet resolved at install time. Read back
# post-build by .github/actions/report-installed-versions.
RUN su developer -c "dotnet tool list -g" > /tmp/dotnet-tools-list.txt \
    && { \
      for tool in credfeto.changelog.cmd credfeto.dotnet.code.analysis.overrides.cmd funfair.buildcheck funfair.buildversion credfeto.dotnet.repo.formatter credfeto.build.dotnet.server credfeto.build.node.server credfeto.build.python.server credfeto.changelog.mcp credfeto.git.mcp; do \
        awk -v t="$tool" '{if (tolower($1)==t) print $1": "$2}' /tmp/dotnet-tools-list.txt; \
      done; \
    } > /opt/installed-versions.txt \
    && rm /tmp/dotnet-tools-list.txt \
    && chown root:root /opt/installed-versions.txt \
    && chmod 0444 /opt/installed-versions.txt

# ---- Build-time sanity check ------------------------------------------------
# Fails the build (not the agent at runtime) if any tool this image installs
# is missing — fails fast at this layer instead of surfacing two images
# downstream in development-full's full-stack check.
# hadolint ignore=DL3059
RUN set -e; \
    echo "== dotnet tools =="; \
    for tool in credfeto.changelog.cmd credfeto.dotnet.code.analysis.overrides.cmd funfair.buildcheck funfair.buildversion credfeto.dotnet.repo.formatter credfeto.build.dotnet.server credfeto.build.node.server credfeto.build.python.server credfeto.changelog.mcp credfeto.git.mcp; do \
        if ! su developer -c "dotnet tool list -g" | awk '{print tolower($1)}' | grep -Fxq "$tool"; then \
            echo "FATAL sanity: dotnet tool '$tool' is missing" >&2; exit 1; \
        fi; \
    done; \
    echo "== credfeto-build-dotnet (development-full's build-dotnet-mcp wrapper starts it by this path) =="; \
    [ -x /home/developer/.dotnet/tools/credfeto-build-dotnet ] \
        || { echo "FATAL sanity: /home/developer/.dotnet/tools/credfeto-build-dotnet is missing or not executable" >&2; exit 1; }; \
    su developer -c "command -v credfeto-build-dotnet >/dev/null 2>&1" \
        || { echo "FATAL sanity: credfeto-build-dotnet is missing from PATH" >&2; exit 1; }; \
    echo "== credfeto-build-node (development-full's build-node-mcp wrapper starts it by this path) =="; \
    [ -x /home/developer/.dotnet/tools/credfeto-build-node ] \
        || { echo "FATAL sanity: /home/developer/.dotnet/tools/credfeto-build-node is missing or not executable" >&2; exit 1; }; \
    su developer -c "command -v credfeto-build-node >/dev/null 2>&1" \
        || { echo "FATAL sanity: credfeto-build-node is missing from PATH" >&2; exit 1; }; \
    echo "== credfeto-build-python (development-full's build-python-mcp wrapper starts it by this path) =="; \
    [ -x /home/developer/.dotnet/tools/credfeto-build-python ] \
        || { echo "FATAL sanity: /home/developer/.dotnet/tools/credfeto-build-python is missing or not executable" >&2; exit 1; }; \
    su developer -c "command -v credfeto-build-python >/dev/null 2>&1" \
        || { echo "FATAL sanity: credfeto-build-python is missing from PATH" >&2; exit 1; }; \
    echo "== changelog-mcp (development-full's changelog-mcp wrapper starts it by this path) =="; \
    [ -x /home/developer/.dotnet/tools/changelog-mcp ] \
        || { echo "FATAL sanity: /home/developer/.dotnet/tools/changelog-mcp is missing or not executable" >&2; exit 1; }; \
    su developer -c "command -v changelog-mcp >/dev/null 2>&1" \
        || { echo "FATAL sanity: changelog-mcp is missing from PATH" >&2; exit 1; }; \
    echo "== credfeto-git-mcp (development-full's git-mcp wrapper starts it by this path) =="; \
    [ -x /home/developer/.dotnet/tools/credfeto-git-mcp ] \
        || { echo "FATAL sanity: /home/developer/.dotnet/tools/credfeto-git-mcp is missing or not executable" >&2; exit 1; }; \
    su developer -c "command -v credfeto-git-mcp >/dev/null 2>&1" \
        || { echo "FATAL sanity: credfeto-git-mcp is missing from PATH" >&2; exit 1; }; \
    echo "== dotnet-* alias probe =="; \
    for alias in dotnet-cscleanup dotnet-buildcheck dotnet-buildversion dotnet-changelog dotnet-code-analysis; do \
        su developer -c "command -v ${alias} >/dev/null 2>&1" \
            || { echo "FATAL sanity: alias '${alias}' is missing from PATH" >&2; exit 1; }; \
    done; \
    echo "== all build-time checks passed =="
