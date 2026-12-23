# syntax=docker/dockerfile:1.7
# development-tools base image — CI/CD and linting toolchain, no entrypoint or
# workspace setup.
#
# This image packages the full suite of development and linting tools used by
# the credfeto orchestrator: static analysers, linters, the GitHub CLI, .NET
# SDK, and various language-specific tooling. It intentionally contains no
# application source, entrypoint scripts, or user workspace — those belong in
# the customisation layer that FROMs this image.
#
# Built and pushed daily by .github/workflows/build-development-tools.yml as
#   ghcr.io/<owner>/development-tools:latest
#
# Multi-stage build: a throwaway Go stage compiles composite-action-lint (no
# published release binaries) so the final image doesn't carry the ~500 MB Go
# toolchain.

# ---- composite-action-lint builder (Go multi-stage) -------------------------
# bettermarks/composite-action-lint ships no GitHub releases — it's a Go CLI
# meant to be `go install`d. We build it once in a throwaway Go stage so the
# final image doesn't carry the ~500 MB Go toolchain. Pinned to upstream
# master with a daily/SHA cache-bust below; HEAD is captured for the .env.
ARG COMPOSITE_ACTION_LINT_UPSTREAM=https://github.com/bettermarks/composite-action-lint.git
ARG COMPOSITE_ACTION_LINT_REF=master
ARG COMPOSITE_ACTION_LINT_CACHE_BUST
FROM golang:1.27-bookworm AS composite-action-lint-builder
ARG COMPOSITE_ACTION_LINT_UPSTREAM
ARG COMPOSITE_ACTION_LINT_REF
ARG COMPOSITE_ACTION_LINT_CACHE_BUST
WORKDIR /src
RUN : "${COMPOSITE_ACTION_LINT_CACHE_BUST}"; \
    git clone --depth 1 --branch "$COMPOSITE_ACTION_LINT_REF" \
        "$COMPOSITE_ACTION_LINT_UPSTREAM" . \
    && CGO_ENABLED=0 go build -trimpath -ldflags='-s -w' \
        -o /out/composite-action-lint ./cmd/composite-action-lint \
    && git rev-parse HEAD > /out/HEAD \
    && /out/composite-action-lint -h >/dev/null 2>&1 \
        || /out/composite-action-lint --help >/dev/null 2>&1 \
        || test -x /out/composite-action-lint

# ---- Final image -------------------------------------------------------------
FROM debian:trixie-slim

# Use bash with pipefail for all subsequent RUN instructions so that pipes
# fail the step on any non-zero exit in the pipeline, not just the last command.
SHELL ["/bin/bash", "-o", "pipefail", "-c"]

# ---- Build-time arguments ----------------------------------------------------
# Pin CLI versions for reproducibility. Bump deliberately — unpinned installs
# silently pick up the latest and can break in lockstep across all users.
ARG HADOLINT_VERSION=v2.17.0
ARG HADOLINT_SHA256_AMD64=f6b18723466c74b16396a3d9a7018a7822592978a7246ddb6f4e2de1357706b3
ARG HADOLINT_SHA256_ARM64=10253e832d05a2a0abeae267260d2b046517b7e6249340f55672b6eb300f6ecf
ARG DOTENV_LINTER_VERSION=v4.0.0
ARG DOTENV_LINTER_SHA256_AMD64=9e2f1f6eb88a71ac15ef209f78f5a68644db82f132d2677112b4f80ec2bd2127
ARG DOTENV_LINTER_SHA256_ARM64=c4113aafd35e5f9095b2f757061d07cc8eb5cc0bcd755249877af08b7ffafb9a
ARG SQLCMD_VERSION=v1.11.0
ARG SQLCMD_SHA256_AMD64=2e41111d2e00782d50b9f8887bf603890af1e85e308708703e4ce27dc3c410e7
ARG SQLCMD_SHA256_ARM64=9e8540e7d8e6d9941a73846b7cf9bbbe20d20b2abb9b0f0fa43fdc35ea9f157f
# actionlint: pinned to a specific release for reproducible, verifiable builds.
# Update ACTIONLINT_VERSION and both SHA256 ARGs together when bumping.
ARG ACTIONLINT_VERSION=1.7.12
ARG ACTIONLINT_SHA256_AMD64=8aca8db96f1b94770f1b0d72b6dddcb1ebb8123cb3712530b08cc387b349a3d8
ARG ACTIONLINT_SHA256_ARM64=325e971b6ba9bfa504672e29be93c24981eeb1c07576d730e9f7c8805afff0c6
# zizmor: pinned to a specific release for reproducible, verifiable builds.
# Update ZIZMOR_VERSION and both SHA256 ARGs together when bumping.
ARG ZIZMOR_VERSION=1.33.1
ARG ZIZMOR_SHA256_AMD64=3e6a301c7a820a2501915f5a9de8c0486da82bdec7965f068477538a98743d43
ARG ZIZMOR_SHA256_ARM64=aa487c792a7cbbe86e4f8dccd3b66de33b3b51813c090aaa0842d7ea08a3fc35
# trufflehog: pinned to a specific release for reproducible, verifiable builds.
# Update TRUFFLEHOG_VERSION and both SHA256 ARGs together when bumping.
ARG TRUFFLEHOG_VERSION=3.100.2
ARG TRUFFLEHOG_SHA256_AMD64=95768c11ecada399e88df145e9ea00fee3a83f473a63498892b492b168b06ee6
ARG TRUFFLEHOG_SHA256_ARM64=50c31206b9a4e8db118b673af3085d5b4d326d73e472219232724bf0a2685a63
# trivy: pinned to a specific release for reproducible, verifiable builds.
# Update TRIVY_VERSION and both SHA256 ARGs together when bumping.
ARG TRIVY_VERSION=0.77.0
ARG TRIVY_SHA256_AMD64=c9504e6ff8184b91e8e7266c84ad8538f76347f1e5488e07cb083855883cd9a6
ARG TRIVY_SHA256_ARM64=fd74c0251b136a68532f1cdbe38c3a52c2da1b4f11b0b81f643babfbc36ca595
# codegraph: pinned to a specific release for reproducible, verifiable builds.
# Update CODEGRAPH_VERSION and both SHA256 ARGs together when bumping.
ARG CODEGRAPH_VERSION=1.6.7
ARG CODEGRAPH_SHA256_AMD64=55910bef8053997c5ffd0224e87d6543a498f0ad7ac320458fb33df662217a16
ARG CODEGRAPH_SHA256_ARM64=bc1628a1c1aed58db08976fcbf7f297c9a166b6a112c09ca08c588549c4e4dec
# bats: bats-core publishes no release assets or checksums, so it is pinned to a
# release tag plus the commit that tag resolves to (the peeled commit, not the
# annotated tag object). Update BATS_REF and BATS_COMMIT together when bumping.
ARG BATS_REF=v1.14.0
ARG BATS_COMMIT=eb7f42f8d608ac693d7a4b67474f6714ea68cfc5
# composite-action-lint: built from source in the Go stage above. The
# UPSTREAM and CACHE_BUST ARGs are re-declared here so they can be baked into
# the .env provenance file alongside the HEAD SHA captured in the builder.
ARG COMPOSITE_ACTION_LINT_UPSTREAM=https://github.com/bettermarks/composite-action-lint.git
ARG COMPOSITE_ACTION_LINT_CACHE_BUST
# Daily-changing value (build-development-tools.yml) so the apt dist-upgrade layer below
# actually re-executes on every cron run, rather than replaying a stale GHA-cached layer
# forever whenever the debian:trixie-slim base digest itself hasn't moved (same class of
# problem #1441 fixed for the .NET SDK layer below).
ARG APT_UPGRADE_CACHE_BUST
# .NET SDK: installed by exact version (not --channel LTS/STS), resolved in
# build-development-tools.yml from the same releases-index.json dotnet-version.yml
# already queries. Passing the exact version means the ARG value itself - not a
# separate cache-bust token - is what changes whenever a new SDK ships, so Docker
# naturally rebuilds this layer instead of replaying a stale cache forever (#1441).
ARG DOTNET_LTS_VERSION
ARG DOTNET_STS_VERSION
# Whichever SDK release currently carries a Microsoft go-live licence (empty when
# none is current - resolved dynamically since which release that is changes over
# time) and the channel number it belongs to, kept only for the installed-versions
# report and FATAL messages. See #1441.
ARG DOTNET_RELEASE_CANDIDATE_VERSION
ARG DOTNET_RELEASE_CANDIDATE_CHANNEL

# ---- Temporary directory -----------------------------------------------------
# Explicitly set TMPDIR so anything that does literal `mktemp -p "$TMPDIR"` or
# `cd "$TMPDIR"` works rather than failing on an empty expansion. /tmp is
# already drwxrwxrwt on the overlay so every user can write.
ENV TMPDIR=/tmp

# ---- Unprivileged user -------------------------------------------------------
# All tools run as root during the build; runtime consumers should switch to
# the `developer` user. Created here so downstream customisation layers and
# tool installers that need a real home directory under /home/developer can
# rely on its presence.
RUN useradd -m -s /bin/bash developer

# ---- System dependencies -----------------------------------------------------
# Debian contrib component: required for ttf-mscorefonts-installer, which
# downloads the real Microsoft TrueType core fonts (Arial, Times New Roman,
# Courier New, etc.) from SourceForge under their EULA. The EULA is preseeded
# via debconf so the install is fully non-interactive.
#
# Package notes:
#   bubblewrap — provides bwrap; required for Claude Code's own Linux Bash-tool
#                      sandbox (bwrap-based unprivileged-namespace sandboxing) to
#                      initialize inside the agent container. Absent, the sandbox
#                      fails closed and denies every command needing an escape from
#                      it (redirect/write outside the registered directories,
#                      dangerouslyDisableSandbox) regardless of path or flags —
#                      see credfeto-orchestrator#1351.
#   tini       — correct PID 1 / signal forwarding
#   shfmt      — shell formatter and parser. From Debian rather than the
#                      upstream mvdan/sh release binary, whose bundled Go
#                      standard library can carry CVEs until upstream rebuilds;
#                      Debian's package is rebuilt and patched with the
#                      distribution. The Claude Code hooks parse every Bash
#                      command with `shfmt --tojson` and handle both the
#                      pre-3.14 and 3.14+ AST encodings.
#   parallel   — parrallel task execution e.g. with bats
#   libicu76   — ICU Unicode library (required by .NET)
#   libxml2-utils — provides xmllint (used by the credfeto pre-commit chain)
#   ttf-mscorefonts-installer — real MS fonts needed by tools (e.g.
#                      SixLabors.Fonts) that match by internal family-name
#                      records rather than fontconfig aliases
#   procps     — provides ps/pkill/free; needed by .NET benchmark tooling
#                      (BenchmarkDotNet process-priority/affinity handling),
#                      e.g. funfair-server-code-analysis#463
#   python3-venv — provides ensurepip/the venv module, which python3-pip alone does
#                      not; without it `python3 -m venv` fails outright (#1289)
#   shellcheck, devscripts (checkbashisms) — from trixie-backports: trixie's
#                      shellcheck lags the version developer machines and
#                      super-linter run, so the findings differ. Backports
#                      has apt pin priority 100, so only the -t trixie-backports
#                      install (and any dependency it adds that the main list
#                      has not already installed) comes from it.
# dist-upgrade below refreshes this whole apt layer daily (every package installed by this
# RUN, not just the ones Debian bakes pre-installed into debian:trixie-slim itself), so it
# avoids needing a dedicated fix for each future Trivy-flagged base-package CVE individually;
# see docker-images.instructions.md's "Workflow Build Chain" for why this stage specifically
# carries the daily cron. --force-confdef/--force-confold make the upgrade fully unattended:
# without them, a package shipping a changed default conffile would otherwise try to prompt,
# get EOF on this build's non-interactive stdin, and abort.
# hadolint ignore=DL3008
RUN --mount=type=cache,target=/var/cache/apt,sharing=locked \
    --mount=type=cache,target=/var/lib/apt,sharing=locked \
    : "${APT_UPGRADE_CACHE_BUST}"; \
    printf 'Types: deb\nURIs: http://deb.debian.org/debian\nSuites: trixie\nComponents: contrib\nSigned-By: /usr/share/keyrings/debian-archive-keyring.pgp\n' \
        > /etc/apt/sources.list.d/debian-contrib.sources \
    && printf 'Types: deb\nURIs: http://deb.debian.org/debian\nSuites: trixie-backports\nComponents: main\nSigned-By: /usr/share/keyrings/debian-archive-keyring.pgp\n' \
        > /etc/apt/sources.list.d/debian-backports.sources \
    && echo 'ttf-mscorefonts-installer msttcorefonts/accepted-mscorefonts-eula select true' \
        | debconf-set-selections \
    && apt-get update \
    && DEBIAN_FRONTEND=noninteractive apt-get dist-upgrade -y --no-install-recommends \
        -o Dpkg::Options::="--force-confdef" \
        -o Dpkg::Options::="--force-confold" \
    && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
        bubblewrap \
        ca-certificates \
        clang \
        curl \
        dash \
        git \
        gnupg \
        jq \
        libicu76 \
        openssh-client \
        parallel \
        procps \
        python3 \
        python3-pip \
        python3-venv \
        shfmt \
        sqlite3 \
        tini \
        unzip \
        fontconfig \
        ttf-mscorefonts-installer \
        libxml2-utils \
        zlib1g-dev \
    && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
        -t trixie-backports \
        devscripts \
        shellcheck \
    && fc-cache -f \
    && rm -rf /var/lib/apt/lists/*

# ---- Python linters (pip) ----------------------------------------------------
# Deliberately unpinned: trixie's apt versions lag the ones developer machines
# and super-linter run, so the findings differ. Tying the layer to
# APT_UPGRADE_CACHE_BUST makes it pick up the latest releases on the same daily
# rebuild as the apt dist-upgrade above.
# --break-system-packages acknowledges pip's PEP 668 marker (the image is a
# sealed environment). --ignore-installed is required because the dependency
# tree upgrades packaging, which apt installed for python3-wheel without the
# RECORD file pip needs to uninstall it (`uninstall-no-record-file`); the new
# copies land in /usr/local, which takes priority over apt's /usr/lib at import.
# hadolint ignore=DL3013
RUN : "${APT_UPGRADE_CACHE_BUST}"; \
    pip3 install --break-system-packages --no-cache-dir --ignore-installed \
        ansible-lint \
        flake8 \
        pre-commit \
        pylint \
        yamllint

# ---- GitHub CLI --------------------------------------------------------------
# Added via the upstream apt source so we track gh releases automatically
# (within the version range the keyring covers). The repo ships a signed
# Release file so no --allow-unauthenticated is needed.
# hadolint ignore=DL3008
RUN curl -fsSL https://cli.github.com/packages/githubcli-archive-keyring.gpg -o /usr/share/keyrings/githubcli-archive-keyring.gpg \
    && echo "deb [arch=$(dpkg --print-architecture) signed-by=/usr/share/keyrings/githubcli-archive-keyring.gpg] https://cli.github.com/packages stable main" > /etc/apt/sources.list.d/github-cli.list \
    && apt-get update && apt-get install -y --no-install-recommends gh \
    && rm -rf /var/lib/apt/lists/*

# Route gh CLI traffic through the local credfeto/github-api-proxy by default.
# The proxy validates a fake "proxy token" (held in OneCLI's vault), swaps
# it for the real GitHub PAT (which lives only in the proxy's .env), and
# forwards to api.github.com — blocking all git-write operations on the way.
# The real PAT NEVER enters this container.
#
# GH_ENTERPRISE_TOKEN is a sentinel placeholder. gh sends it in the
# Authorization header; OneCLI's egress middleware substitutes it for the
# actual fake-proxy-token before the request reaches the proxy. Any non-empty
# string works here — gh doesn't validate the token format upfront. The
# "ghp_PLACEHOLDER…" shape makes accidental leaks visually obvious as a
# placeholder rather than confused with a real PAT.
#
# Override per-spawn by exporting GH_HOST / GH_ENTERPRISE_TOKEN in the host
# env — those take precedence over these defaults.
ENV GH_HOST=github-api.markridgwell.com
# hadolint ignore=DL3064
ENV GH_ENTERPRISE_TOKEN=ghp_PLACEHOLDER_OneCLI_substitutes_this_at_egress

# Force gh to use SSH for git operations on every host (including the proxy).
# GH_HOST routes API calls through github-api.markridgwell.com, but gh also
# uses GH_HOST when constructing git remote URLs for commands like
# `gh pr checkout`. Without this setting gh may write
# git@github-api.markridgwell.com: into .git/config rather than git@github.com:.
# Setting git_protocol=ssh globally means the URL will be SSH-form (which the
# system-gitconfig insteadOf rule then rewrites to git@github.com:) instead of
# an HTTPS URL that bypasses the SSH key entirely.
RUN mkdir -p /home/developer/.config/gh \
    && printf 'git_protocol: ssh\n' > /home/developer/.config/gh/config.yml \
    && chown -R developer:developer /home/developer/.config/gh

# ---- hadolint — Dockerfile linter -------------------------------------------
# Static binary; arch suffix differs (x86_64 / arm64). Downloaded from the
# GitHub releases page for the pinned HADOLINT_VERSION.
# SHA256 verified against the per-file .sha256 published alongside each release.
RUN ARCH=$(dpkg --print-architecture) \
    && case "$ARCH" in \
         amd64) HL_ARCH=x86_64; SHA256="${HADOLINT_SHA256_AMD64}" ;; \
         arm64) HL_ARCH=arm64;  SHA256="${HADOLINT_SHA256_ARM64}" ;; \
         *) echo "unsupported arch: $ARCH" >&2; exit 1 ;; \
       esac \
    && curl -fsSL "https://github.com/hadolint/hadolint/releases/download/${HADOLINT_VERSION}/hadolint-Linux-${HL_ARCH}" \
        -o /usr/local/bin/hadolint \
    && echo "${SHA256}  /usr/local/bin/hadolint" | sha256sum -c - \
    && chmod 0755 /usr/local/bin/hadolint \
    && hadolint --version

# ---- dotenv-linter — .env file linter ----------------------------------------
# Static binary shipped as a .tar.gz archive. Arch suffix follows the dotenv-
# linter release naming convention (x86_64 / aarch64 — note: Linux arm64 assets
# are named aarch64, not arm64).
# SHA256 verified against the downloaded archive before extraction.
RUN ARCH=$(dpkg --print-architecture) \
    && case "$ARCH" in \
         amd64) DL_ARCH=x86_64;  SHA256="${DOTENV_LINTER_SHA256_AMD64}" ;; \
         arm64) DL_ARCH=aarch64; SHA256="${DOTENV_LINTER_SHA256_ARM64}" ;; \
         *) echo "unsupported arch: $ARCH" >&2; exit 1 ;; \
       esac \
    && curl -fsSL "https://github.com/dotenv-linter/dotenv-linter/releases/download/${DOTENV_LINTER_VERSION}/dotenv-linter-linux-${DL_ARCH}.tar.gz" \
        -o /tmp/dotenv-linter.tgz \
    && echo "${SHA256}  /tmp/dotenv-linter.tgz" | sha256sum -c - \
    && tar -xzf /tmp/dotenv-linter.tgz -C /usr/local/bin dotenv-linter \
    && chmod 0755 /usr/local/bin/dotenv-linter \
    && rm /tmp/dotenv-linter.tgz \
    && dotenv-linter --version

# ---- sqlcmd (microsoft/go-sqlcmd) — modern SQL Server CLI -------------------
# Static Go binary; replaces the legacy mssql-tools sqlcmd. Asset name is
# unversioned (sqlcmd-linux-<arch>.tar.bz2) — version comes from the URL path.
# SHA256 verified against the downloaded archive before extraction.
RUN ARCH=$(dpkg --print-architecture) \
    && case "$ARCH" in \
         amd64) SC_ARCH=amd64; SHA256="${SQLCMD_SHA256_AMD64}" ;; \
         arm64) SC_ARCH=arm64; SHA256="${SQLCMD_SHA256_ARM64}" ;; \
         *) echo "unsupported arch: $ARCH" >&2; exit 1 ;; \
       esac \
    && curl -fsSL "https://github.com/microsoft/go-sqlcmd/releases/download/${SQLCMD_VERSION}/sqlcmd-linux-${SC_ARCH}.tar.bz2" \
        -o /tmp/sqlcmd.tar.bz2 \
    && echo "${SHA256}  /tmp/sqlcmd.tar.bz2" | sha256sum -c - \
    && tar -xjf /tmp/sqlcmd.tar.bz2 -C /usr/local/bin sqlcmd \
    && chmod 0755 /usr/local/bin/sqlcmd \
    && rm /tmp/sqlcmd.tar.bz2 \
    && sqlcmd --version

# ---- actionlint — GitHub Actions workflow linter ----------------------------
# Static binary; downloaded directly from GitHub releases and verified against
# the pinned SHA256 checksum. Replaces the former curl|bash installer to avoid
# executing remotely-fetched code without integrity verification.
RUN ARCH=$(dpkg --print-architecture) \
    && case "$ARCH" in \
         amd64) AL_ARCH=amd64; SHA256="${ACTIONLINT_SHA256_AMD64}" ;; \
         arm64) AL_ARCH=arm64; SHA256="${ACTIONLINT_SHA256_ARM64}" ;; \
         *) echo "unsupported arch: $ARCH" >&2; exit 1 ;; \
       esac \
    && curl -fsSL \
        "https://github.com/rhysd/actionlint/releases/download/v${ACTIONLINT_VERSION}/actionlint_${ACTIONLINT_VERSION}_linux_${AL_ARCH}.tar.gz" \
        -o /tmp/actionlint.tar.gz \
    && echo "${SHA256}  /tmp/actionlint.tar.gz" | sha256sum -c - \
    && tar -xzf /tmp/actionlint.tar.gz -C /usr/local/bin actionlint \
    && rm /tmp/actionlint.tar.gz \
    && chmod 0755 /usr/local/bin/actionlint \
    && actionlint -version

# ---- zizmor — GitHub Actions security scanner --------------------------------
# Static binary; downloaded directly from GitHub releases and verified against
# the pinned SHA256 checksum. actionlint checks workflow syntax; zizmor checks
# workflow security (template injection, credential persistence, permissions).
RUN ARCH=$(dpkg --print-architecture) \
    && case "$ARCH" in \
         amd64) ZZ_ARCH=x86_64; SHA256="${ZIZMOR_SHA256_AMD64}" ;; \
         arm64) ZZ_ARCH=aarch64; SHA256="${ZIZMOR_SHA256_ARM64}" ;; \
         *) echo "unsupported arch: $ARCH" >&2; exit 1 ;; \
       esac \
    && curl -fsSL \
        "https://github.com/zizmorcore/zizmor/releases/download/v${ZIZMOR_VERSION}/zizmor-${ZZ_ARCH}-unknown-linux-gnu.tar.gz" \
        -o /tmp/zizmor.tar.gz \
    && echo "${SHA256}  /tmp/zizmor.tar.gz" | sha256sum -c - \
    && tar -xzf /tmp/zizmor.tar.gz -C /usr/local/bin zizmor \
    && rm /tmp/zizmor.tar.gz \
    && chmod 0755 /usr/local/bin/zizmor \
    && zizmor --version

# ---- trufflehog — secret scanner --------------------------------------------
# Static binary; downloaded directly from GitHub releases and verified against
# the pinned SHA256 checksum. Replaces the former curl|bash installer to avoid
# executing remotely-fetched code without integrity verification.
RUN ARCH=$(dpkg --print-architecture) \
    && case "$ARCH" in \
         amd64) TH_ARCH=amd64; SHA256="${TRUFFLEHOG_SHA256_AMD64}" ;; \
         arm64) TH_ARCH=arm64; SHA256="${TRUFFLEHOG_SHA256_ARM64}" ;; \
         *) echo "unsupported arch: $ARCH" >&2; exit 1 ;; \
       esac \
    && curl -fsSL \
        "https://github.com/trufflesecurity/trufflehog/releases/download/v${TRUFFLEHOG_VERSION}/trufflehog_${TRUFFLEHOG_VERSION}_linux_${TH_ARCH}.tar.gz" \
        -o /tmp/trufflehog.tar.gz \
    && echo "${SHA256}  /tmp/trufflehog.tar.gz" | sha256sum -c - \
    && tar -xzf /tmp/trufflehog.tar.gz -C /usr/local/bin trufflehog \
    && rm /tmp/trufflehog.tar.gz \
    && chmod 0755 /usr/local/bin/trufflehog \
    && trufflehog --version

# ---- trivy — dependency vulnerability scanner -------------------------------
# Static binary; downloaded directly from GitHub releases and verified against
# the pinned SHA256 checksum. Asset naming uses "64bit"/"ARM64" rather than the
# amd64/arm64 convention the other tools above use.
RUN ARCH=$(dpkg --print-architecture) \
    && case "$ARCH" in \
         amd64) TV_ARCH=64bit; SHA256="${TRIVY_SHA256_AMD64}" ;; \
         arm64) TV_ARCH=ARM64; SHA256="${TRIVY_SHA256_ARM64}" ;; \
         *) echo "unsupported arch: $ARCH" >&2; exit 1 ;; \
       esac \
    && curl -fsSL \
        "https://github.com/aquasecurity/trivy/releases/download/v${TRIVY_VERSION}/trivy_${TRIVY_VERSION}_Linux-${TV_ARCH}.tar.gz" \
        -o /tmp/trivy.tar.gz \
    && echo "${SHA256}  /tmp/trivy.tar.gz" | sha256sum -c - \
    && tar -xzf /tmp/trivy.tar.gz -C /usr/local/bin trivy \
    && rm /tmp/trivy.tar.gz \
    && chmod 0755 /usr/local/bin/trivy \
    && trivy --version

# ---- codegraph - code knowledge graph CLI (colbymchenry/codegraph) ----------
# The standalone release is a directory, not a single binary: a launcher in
# bin/, its own bundled Node runtime and the app under lib/. It is unpacked
# whole into /opt/codegraph and the launcher, which resolves its own symlink,
# is linked onto PATH. The archive is verified against the pinned SHA256
# before extraction; upstream's install.sh does no verification, so it is not
# used. Asset naming uses "x64"/"arm64". Telemetry is on by default upstream,
# so it is switched off here, before the first `codegraph` run below.
ENV CODEGRAPH_TELEMETRY=0

RUN ARCH=$(dpkg --print-architecture) \
    && case "$ARCH" in \
         amd64) CG_ARCH=x64;   SHA256="${CODEGRAPH_SHA256_AMD64}" ;; \
         arm64) CG_ARCH=arm64; SHA256="${CODEGRAPH_SHA256_ARM64}" ;; \
         *) echo "unsupported arch: $ARCH" >&2; exit 1 ;; \
       esac \
    && curl -fsSL \
        "https://github.com/colbymchenry/codegraph/releases/download/v${CODEGRAPH_VERSION}/codegraph-linux-${CG_ARCH}.tar.gz" \
        -o /tmp/codegraph.tar.gz \
    && echo "${SHA256}  /tmp/codegraph.tar.gz" | sha256sum -c - \
    && mkdir -p /opt/codegraph \
    && tar -xzf /tmp/codegraph.tar.gz -C /opt/codegraph --strip-components=1 --no-same-owner \
    && rm /tmp/codegraph.tar.gz \
    && chmod -R go-w /opt/codegraph \
    && ln -s /opt/codegraph/bin/codegraph /usr/local/bin/codegraph \
    && codegraph --version

# ---- bats (bats-core) — Bash Automated Testing System -----------------------
# Cloned at the pinned tag and checked against the pinned commit, so a moved
# or re-pointed tag fails the build. install.sh copies bin/bats, libexec/ and
# lib/bats-core into /usr/local; the clone is removed so no .git is left for an
# agent to pull from.
RUN git clone --depth 1 --branch "${BATS_REF}" \
        https://github.com/bats-core/bats-core.git /tmp/bats-core \
    && { test "$(git -C /tmp/bats-core rev-parse HEAD)" = "${BATS_COMMIT}" \
         || { echo "FATAL: bats-core ${BATS_REF} does not resolve to the pinned commit ${BATS_COMMIT}" >&2; exit 1; }; } \
    && /tmp/bats-core/install.sh /usr/local \
    && rm -rf /tmp/bats-core \
    && bats --version

# ---- composite-action-lint --------------------------------------------------
# Built upstream-from-source by the multi-stage Go builder above (no release
# binaries are published). Lives at /opt/composite-action-lint/ alongside an
# .env recording HEAD + UPSTREAM (mirrors the /opt/pre-commit pattern: no .git
# anywhere, so an agent walking the FS can't `git pull` to update it).
# Symlinked into /usr/local/bin so it's on PATH like the other linters.
ARG COMPOSITE_ACTION_LINT_UPSTREAM
RUN mkdir -p /opt/composite-action-lint
COPY --from=composite-action-lint-builder /out/composite-action-lint /opt/composite-action-lint/composite-action-lint
COPY --from=composite-action-lint-builder /out/HEAD /tmp/composite-action-lint-head
RUN printf 'HEAD=%s\nUPSTREAM=%s\n' \
        "$(cat /tmp/composite-action-lint-head)" "$COMPOSITE_ACTION_LINT_UPSTREAM" \
        > /opt/composite-action-lint/.env \
    && rm /tmp/composite-action-lint-head \
    && chmod 0755 /opt/composite-action-lint/composite-action-lint \
    && ln -s /opt/composite-action-lint/composite-action-lint /usr/local/bin/composite-action-lint \
    && chown root:root /opt/composite-action-lint \
    && composite-action-lint -h >/dev/null 2>&1 \
        || composite-action-lint --help >/dev/null 2>&1 \
        || test -x /usr/local/bin/composite-action-lint

# ---- Claude Code apt source (keyring only — package installed in development-full) ----
# The keyring and sources list entry are added here (stable, rarely changes)
# so they are baked into the earliest base image. The actual claude-code
# package is installed in development-full where it can be refreshed
# independently on each daily/hourly build.
RUN install -d -m 0755 /etc/apt/keyrings \
    && curl -fsSL https://downloads.claude.ai/keys/claude-code.asc \
        -o /etc/apt/keyrings/claude-code.asc \
    && echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/claude-code.asc] https://downloads.claude.ai/claude-code/apt/stable stable main" \
        > /etc/apt/sources.list.d/claude-code.list

# ---- .NET SDK (LTS + STS [+ go-live] side-by-side) ----------------------------
# Both channels installed because repos in this fork target multiple TFMs
# (e.g. net9.0 + net10.0). Without the STS channel, builds against net9.0
# fail with "framework not found" at restore/build time.
# dotnet tools are installed per-user into /home/developer/.dotnet/tools via
# `su developer -c "dotnet tool install -g --allow-roll-forward ..."` so the developer user can
# invoke them without root. The PATH ENV below and the profile.d snippet
# ensure the tools directory is visible to login shells and non-login shells
# started by the entrypoint.
# Installed by exact version (`dotnet-install.sh --version`) rather than
# `--channel`, so the target directory name is already known - no need to diff
# the sdk/ listing before/after each install to find which one is new, and no
# separate cache-bust ARG is needed: Docker already busts this layer whenever
# one of the version ARGs below changes. The go-live install is conditional:
# DOTNET_RELEASE_CANDIDATE_VERSION is empty whenever no release currently
# carries a Microsoft go-live licence. See #1441, #1443.
RUN curl -fsSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh \
    && chmod +x /tmp/dotnet-install.sh \
    && /tmp/dotnet-install.sh --version "${DOTNET_LTS_VERSION}" --install-dir /usr/share/dotnet \
    && test -d "/usr/share/dotnet/sdk/${DOTNET_LTS_VERSION}" \
        || { echo "FATAL: LTS SDK directory not found after install (expected '${DOTNET_LTS_VERSION}')" >&2; exit 1; } \
    && /tmp/dotnet-install.sh --version "${DOTNET_STS_VERSION}" --install-dir /usr/share/dotnet \
    && test -d "/usr/share/dotnet/sdk/${DOTNET_STS_VERSION}" \
        || { echo "FATAL: STS SDK directory not found after install (expected '${DOTNET_STS_VERSION}')" >&2; exit 1; } \
    && if [ -n "${DOTNET_RELEASE_CANDIDATE_VERSION}" ]; then \
         /tmp/dotnet-install.sh --version "${DOTNET_RELEASE_CANDIDATE_VERSION}" --install-dir /usr/share/dotnet \
         && test -d "/usr/share/dotnet/sdk/${DOTNET_RELEASE_CANDIDATE_VERSION}" \
             || { echo "FATAL: go-live SDK directory not found after install (channel '${DOTNET_RELEASE_CANDIDATE_CHANNEL}', expected '${DOTNET_RELEASE_CANDIDATE_VERSION}')" >&2; exit 1; }; \
       fi \
    && printf 'dotnet SDK (LTS): %s\ndotnet SDK (STS): %s\ndotnet SDK (go-live, channel %s): %s\n' \
        "${DOTNET_LTS_VERSION}" "${DOTNET_STS_VERSION}" "${DOTNET_RELEASE_CANDIDATE_CHANNEL:-none}" "${DOTNET_RELEASE_CANDIDATE_VERSION:-none}" > /opt/installed-versions.txt \
    && ln -s /usr/share/dotnet/dotnet /usr/bin/dotnet \
    && rm /tmp/dotnet-install.sh

ENV DOTNET_ROOT=/usr/share/dotnet
ENV PATH="${PATH}:/home/developer/.dotnet/tools"

# Disable .NET telemetry, multi-level lookup (ensures only /usr/share/dotnet is
# searched), suppress logo output, and tune JIT for better CI throughput.
ENV DOTNET_MULTILEVEL_LOOKUP="false"
ENV DOTNET_NOLOGO="true"
ENV DOTNET_PRINT_TELEMETRY_MESSAGE="false"
ENV DOTNET_JitCollect64BitCounts="1"
ENV DOTNET_ReadyToRun="0"
ENV DOTNET_TC_QuickJitForLoops="1"
ENV DOTNET_TC_CallCountingDelayMs="0"
ENV DOTNET_TieredPGO="1"
ENV MSBUILDTERMINALLOGGER="auto"

# Login-shell PATH augmentation. The ENV PATH above propagates to processes
# spawned by the container entrypoint, but anything that runs through
# /etc/profile (login shells, husky's `bash --login`, some pre-commit
# invocations, sshd sessions) rebuilds PATH from scratch via
# /etc/login.defs ENV_PATH and wipes /home/developer/.dotnet/tools —
# making every dotnet tool invisible exactly when the pre-commit hook tries
# to run them. This profile.d snippet re-augments PATH for login shells.
# Idempotent (uses `case` guard so sourcing multiple times is harmless).
# hadolint ignore=SC2016
RUN { \
      echo 'case ":$PATH:" in *":/home/developer/.dotnet/tools:"*) ;; *) PATH="$PATH:/home/developer/.dotnet/tools" ;; esac'; \
      echo 'export PATH'; \
    } > /etc/profile.d/development-tools-paths.sh \
    && chmod 644 /etc/profile.d/development-tools-paths.sh

# ---- Installed-versions report ------------------------------------------------
# Appends this stage's remaining explicitly-installed tool versions to the
# report started by the dotnet SDK install above. Read back post-build by
# .github/actions/report-installed-versions for the workflow job summary.
# composite-action-lint's version is deliberately not repeated here — on
# the push path, the workflow's "Summarise" step already prints it from
# the pre-build git ls-remote resolution, and showing both there risks
# confusing readers if the two (independently resolved, moments apart)
# values ever disagree. (pull_request runs don't print it either way —
# that step is push-only, matching every other pre-build-resolved value
# in this repo's build-development-*.yml workflows.)
# Locked down root:root 0444 once complete, matching other baked-in artefacts.
RUN { \
      echo "hadolint: $(hadolint --version || echo 'version unknown')"; \
      echo "dotenv-linter: $(dotenv-linter --version || echo 'version unknown')"; \
      echo "sqlcmd: $(sqlcmd --version | grep '^Version:' | sed 's/^Version: *//' || echo 'version unknown')"; \
      echo "actionlint: $(actionlint -version | head -n1 || echo 'version unknown')"; \
      echo "zizmor: $(zizmor --version | sed 's/^zizmor *//' || echo 'version unknown')"; \
      echo "trufflehog: $(trufflehog --version || echo 'version unknown')"; \
      echo "trivy: $(trivy --version | head -n1 | sed 's/^Version: *//' || echo 'version unknown')"; \
      echo "codegraph: $(codegraph --version || echo 'version unknown')"; \
      echo "gh: $(gh --version | head -n1 || echo 'version unknown')"; \
      echo "bwrap: $(bwrap --version || echo 'version unknown')"; \
      echo "shellcheck: $(dpkg-query -W -f='${Version}' shellcheck || echo 'version unknown')"; \
      echo "devscripts: $(dpkg-query -W -f='${Version}' devscripts || echo 'version unknown')"; \
      echo "shfmt: $(dpkg-query -W -f='${Version}' shfmt || echo 'version unknown')"; \
      echo "bats: ${BATS_REF} (${BATS_COMMIT})"; \
      echo "ansible-lint: $(pip3 show ansible-lint | sed -n 's/^Version: //p' || echo 'version unknown')"; \
      echo "flake8: $(pip3 show flake8 | sed -n 's/^Version: //p' || echo 'version unknown')"; \
      echo "pre-commit: $(pip3 show pre-commit | sed -n 's/^Version: //p' || echo 'version unknown')"; \
      echo "pylint: $(pip3 show pylint | sed -n 's/^Version: //p' || echo 'version unknown')"; \
      echo "yamllint: $(pip3 show yamllint | sed -n 's/^Version: //p' || echo 'version unknown')"; \
    } >> /opt/installed-versions.txt \
    && chown root:root /opt/installed-versions.txt \
    && chmod 0444 /opt/installed-versions.txt

# ---- Build-time sanity check -------------------------------------------------
# Fails the build (not the consumer at runtime) if:
#   - any required binary is missing from PATH
#   - HTTPS git clone is broken (cert chain, network, proxy)
#   - ssh client can't report its version
# The SSH-auth and mount-dependent tests live at runtime in the consuming
# image's startup-check script (keys aren't available here at build time).
# hadolint ignore=DL3001
RUN set -e; \
    echo "== binary presence + version probe =="; \
    for cmd in git gpg curl jq dotnet shellcheck shfmt bats sqlite3 gh \
               hadolint dotenv-linter sqlcmd actionlint zizmor trufflehog trivy codegraph \
               python3 ansible-lint flake8 pylint clang \
               yamllint pre-commit xmllint bwrap checkbashisms; do \
        if ! command -v "$cmd" >/dev/null 2>&1; then \
            echo "FATAL sanity: required binary '$cmd' is missing" >&2; exit 1; \
        fi; \
        if ! "$cmd" --version >/dev/null 2>&1; then \
            echo "FATAL sanity: '$cmd --version' did not exit 0" >&2; exit 1; \
        fi; \
    done; \
    echo "== Native AOT prerequisites (clang linker driver + zlib headers for ILCompiler) =="; \
    if [ ! -f /usr/include/zlib.h ]; then \
        echo "FATAL sanity: /usr/include/zlib.h is missing — zlib1g-dev not installed?" >&2; exit 1; \
    fi; \
    echo "== shellcheck minimum version (0.11, matching developer machines) =="; \
    shellcheck_version=$(shellcheck --version | sed -n 's/^version: //p'); \
    if ! dpkg --compare-versions "${shellcheck_version}" ge 0.11; then \
        echo "FATAL sanity: shellcheck '${shellcheck_version}' is older than 0.11 — not installed from trixie-backports?" >&2; exit 1; \
    fi; \
    echo "== Python linters come from pip, not apt =="; \
    for cmd in ansible-lint flake8 pre-commit pylint yamllint; do \
        if [ "$(command -v "$cmd")" != "/usr/local/bin/$cmd" ]; then \
            echo "FATAL sanity: '$cmd' resolves to '$(command -v "$cmd")', not the pip install in /usr/local/bin" >&2; exit 1; \
        fi; \
    done; \
    echo "== bats comes from the pinned bats-core clone, not apt =="; \
    if [ "$(command -v bats)" != "/usr/local/bin/bats" ]; then \
        echo "FATAL sanity: 'bats' resolves to '$(command -v bats)', not the bats-core install in /usr/local/bin" >&2; exit 1; \
    fi; \
    echo "== composite-action-lint check (uses -h not --version) =="; \
    if ! command -v composite-action-lint >/dev/null 2>&1; then \
        echo "FATAL sanity: required binary 'composite-action-lint' is missing" >&2; exit 1; \
    fi; \
    composite-action-lint -h >/dev/null 2>&1 \
        || composite-action-lint --help >/dev/null 2>&1 \
        || { echo "FATAL sanity: composite-action-lint is not functional" >&2; exit 1; }; \
    echo "== ssh version check (uses -V not --version) =="; \
    if ! ssh -V >/dev/null 2>&1; then \
        echo "FATAL sanity: ssh -V did not exit 0" >&2; exit 1; \
    fi; \
    echo "== HTTPS clone (dnyw4l3n13/scratch — sacrificial sanity target) =="; \
    rm -rf /tmp/sanity-clone1; \
    GIT_CONFIG_SYSTEM=/dev/null git clone --depth 1 \
        https://github.com/dnyw4l3n13/scratch.git /tmp/sanity-clone1; \
    rm -rf /tmp/sanity-clone1; \
    echo "== python3 -m venv round-trip (python3-venv provides ensurepip; #1289) =="; \
    rm -rf /tmp/sanity-venv; \
    python3 -m venv /tmp/sanity-venv; \
    /tmp/sanity-venv/bin/python3 -m pip --version >/dev/null 2>&1 \
        || { echo "FATAL sanity: venv's pip is not functional — python3-venv/ensurepip broken" >&2; exit 1; }; \
    rm -rf /tmp/sanity-venv; \
    echo "== all build-time checks passed =="

# Bake the git SHA of the orchestrator commit that built this image layer into the
# environment so entrypoint.sh can log it for debugging. Placed last so changing
# the SHA only invalidates this cheap final layer.
ARG BUILD_GIT_SHA=unknown
ENV IMAGE_SHA_DEVELOPMENT_TOOLS=${BUILD_GIT_SHA}
