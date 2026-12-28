# Development guide

How we work on this repository: what is where, how the shell scripts are written and tested,
how a change goes from an issue to a merged PR, and the GitHub API behaviour that has caught
us out. Start here, then read the guide for the script you are changing.

Back to the [repository README](../../README.md). Contributors who are new to the project
should read [CONTRIBUTING.md](../../CONTRIBUTING.md) first. That file is rewritten from a
template by an external sync (the "[Documentation] Updated CONTRIBUTING.md" commits), so edit
this guide, not `CONTRIBUTING.md`; a change made there will be overwritten.

## The guides

- General: this page.
- Per script, in [scripts/](scripts/):
  [create-project](scripts/create-project.md),
  [install-claude-hooks](scripts/install-claude-hooks.md),
  [loop](scripts/loop.md),
  [notify-unit-failure](scripts/notify-unit-failure.md),
  [oneshot](scripts/oneshot.md),
  [setup-owner](scripts/setup-owner.md),
  [teardown-owner](scripts/teardown-owner.md), and the five scripts baked into the agent image:
  [cfwf](scripts/cfwf.md),
  [cfwf-task-wait](scripts/cfwf-task-wait.md),
  [pre-commit-check](scripts/pre-commit-check.md),
  [push-keeps-remote-commits](scripts/push-keeps-remote-commits.md),
  [querydb](scripts/querydb.md).
- [The `lib/` function libraries](lib.md).
- [The Claude Code hooks and permission files](claude-hooks.md).

User-level explanations of what the orchestrator does live in the other pages under
[docs/](../): [architecture](../architecture.md), [oneshot](../oneshot.md),
[workflow-board](../workflow-board.md) and [github-integration](../github-integration.md).
The rules the AI agents themselves follow are in [ai/local](../../ai/local/index.md) (this
repository) and [ai/global](../../ai/global/index.md) (shared, maintained in `cs-template`).

Keep these guides true: a PR that changes how a script behaves, is run, or is tested updates
its guide in the same PR. `test/development-guides.bats` fails if a script has no guide or a
link in these pages is broken.

## What is where

| Path | What it is |
| --- | --- |
| `oneshot`, `loop` | The orchestrator's entry point (a launcher for the tool's `run tick`, one work item per run), and the loop that drives it. |
| `create-project`, `setup-owner`, `teardown-owner`, `install-claude-hooks`, `notify-unit-failure` | Setup, install and support scripts. |
| `lib/` | The function libraries the root scripts source (see [lib.md](lib.md)). |
| `containers/base/` | The agent container image chain and, in `development-full`, the scripts and Claude Code hooks baked into it. |
| `containers/agent/` | The agent image itself: its `Dockerfile` and `entrypoint.sh` (tested by `test/entrypoint.bats`). |
| `tasks/` | Task notes (`healthcheck.md`). |
| `test/` | The bats suites, one per script plus the hook and parity tests, and `test_helper.bash`. |
| `docs/` | User-level documentation and these guides. |
| `ai/local/`, `ai/global/` | Instructions for AI agents working on this repository; local ones are ours, global ones come from `cs-template`. |
| `scripts/prompts/` | `regenerate`, which rewrites the expected texts of the prompt parity fixtures with the tool after a template change (see [The .NET tool](#the-net-tool)). |
| `src/` | The .NET tool, `Credfeto.Orchestrator.Cmd`, which runs the tick; see [The .NET tool](#the-net-tool). |

## Writing the shell scripts

- Scripts are bash (`#!/bin/bash`), run by a shebang line, and have no file extension, except
  `pre-commit-check`, which is POSIX `#! /bin/sh` (so it is also checked with `checkbashisms`).
  They are checked with `shellcheck`, locally by the global pre-commit hooks and in CI; keep
  them clean rather than adding disables, and explain any disable that is unavoidable.
- Only `notify-unit-failure` uses `set -e`. Everywhere else errors are handled where they can
  happen, with an explicit `|| die "message"`, so a failure always says what failed. Quote every
  expansion and prefer `local` variables in functions.
- Every script except `notify-unit-failure`, `pre-commit-check` and `querydb` puts its logic in
  functions and ends with a source guard, so a test can `source` it without running it:

  ```bash
  if [ "${BASH_SOURCE[0]}" = "${0}" ]; then
      main "$@"
  fi
  ```

- Shared helpers live in `lib/` and are only available to scripts that source it. A script that
  is copied on its own into a container image (`cfwf`, `cfwf-task-wait`, `pre-commit-check`,
  `querydb`) cannot source `lib/`, so anything it shares with the orchestrator exists twice and needs a parity test
  that fails when the copies drift. `cfwf`'s list of the ten workflow states (`WORKFLOW_STATES`,
  checked against `lib/project-status`) is the example:
  `test/status-mapping-parity.bats`.
- Prefer native `gh <noun> <verb>` subcommands to `gh api graphql`. The exceptions are
  documented where they are made, for example the read-only single-item query in `cfwf`
  (see [cfwf](scripts/cfwf.md)). A GraphQL mutation typed as a command is blocked by the agent
  sandbox (the shared rules in `ai/global/agent-roles.instructions.md` say so; it is the outer
  sandbox, not `claude-managed-settings.json`), and long hand-built `gh` pipelines are the kind of thing
  its command checks reject:
  put a recurring multi-step `gh` pattern behind a tool on the cfwf MCP server rather than
  asking agents to compose it each time.
- Help text, README text and the guides describe behaviour; when the behaviour changes, change
  all of them and the tests together.

## Testing

- Tests are [bats](https://github.com/bats-core/bats-core) files in `test/`, one per script, all
  loading `test/test_helper.bash`. The framework rules, the source-guard convention and the
  external-command mocking rules are in
  [ai/local/shell-testing.instructions.md](../../ai/local/shell-testing.instructions.md); the
  guide for each script says which helpers and stubs its tests use.
- Every behaviour has a test, written with the change. Tests run offline and in isolation:
  `setup_isolated_env` redirects `HOME`, the XDG directories and the session directory into a
  temporary directory and puts an empty stub directory first on `PATH`; each test then stubs the
  external commands it uses (`gh`, `podman`, `git`, `sleep`, `sudo`) with `make_stub`. A few tests
  use the real `git` against a local `file://` remote, and `GIT_ALLOW_PROTOCOL=file` stops any
  network transport. A test must never reach the network or the real machine.
- Fake `gh` faithfully. The `cfwf` suite uses a `gh` stand-in that applies each call's `--jq`
  filter to a fixture with the real `jq`, so the filters the script hands to `gh` are exercised
  against real-shaped JSON instead of only being recorded.
- Mutation-check every new test: break the code (or the one line the test is about), see the
  test fail, then put the code back. A test that passes on broken code proves nothing, and a
  glue mistake such as a missing space between two arguments is exactly what this catches.
- Run one file with `bats test/<name>.bats`, or a subset of one with `bats -f '<pattern>'`. The
  `cfwf` tests are split by command (`test/cfwf-help.bats`,
  `test/cfwf-workflow-status.bats`, `test/cfwf-plan-status.bats`) that share
  `test/cfwf_helper.bash`, so run the one for the area you changed. Keep each test file and
  script under 200 KB (`test/shell-file-size.bats`, with no exceptions): shellcheck runs out of
  memory on much bigger files (#1982). The whole suite takes
  minutes; CI runs it as `shell-tests`. The global pre-commit hooks (the hooks are not in this
  repository; they come from the developer's global `core.hooksPath`) also run it when a `.bats`
  file is staged, and always under `pre-commit-check`, so such a commit takes minutes.
- Run `git commit` in the background when it will run the suite, and do not edit files while it
  runs: pre-commit stashes unstaged changes for the duration, and an edit made meanwhile can
  make its linters fail. `git push` runs no tests.

## The .NET tool

`oneshot` was rewritten as a .NET 11 tool, `Credfeto.Orchestrator.Cmd` (command `credfeto-orchestrator`), one area at a time (#252). Since slice 128 of 128 the tool runs the whole tick (`run tick`, `TickCommand` in `src/Credfeto.Orchestrator.Run`), and `oneshot` is only its launcher: it self-installs the tool and `exec`s `run tick` (see [oneshot](scripts/oneshot.md)).

- The solution is `src/Credfeto.Orchestrator.slnx`. `Credfeto.Orchestrator.Cmd` is only the entry point; the logic lives in libraries, each with a `.Tests` project: `Credfeto.Orchestrator.Commands` (argument parsing and dispatch), `Credfeto.Orchestrator.Config` (the settings read from the environment), `Credfeto.Orchestrator.Jq` (the jq 1.7+ semantics the ported filters rely on: value ordering, number formatting, `@tsv`, `join` and the builtins' failures), `Credfeto.Orchestrator.Fingerprints` (the pull request and Issue fingerprints and the fingerprint state files), `Credfeto.Orchestrator.GitHub` (the GitHub reads, made as tool calls to the cfwf MCP server, the same server the agent uses), `Credfeto.Orchestrator.Discovery` (work discovery: the priorities feed read over HTTPS with its retries and filter, the trusted logins with the collaborators read through the cfwf MCP server, and the githubstatus.com health gate), `Credfeto.Orchestrator.Git` (the read-only checkout queries, including the porcelain status and stash reads, answered by running the `git` command line, and the checkout writes, the clones and the rules checkout's update, run the same way) `Credfeto.Orchestrator.Prompts` (the prompt and CLAUDE.md texts, from embedded Markdown templates) and `Credfeto.Orchestrator.Run` (the `run` commands that take the pull request and Issue paths, the Work block's steps and the agent session, since slice 127 of 128).
- The tool is packed as a trimmed Native AOT dotnet tool, like the other credfeto tools. It builds and tests with `dotnet build` and `dotnet test` in `src/`; a Native AOT publish needs `clang` and `zlib1g-dev`.
- The tool runs git as a process, the `git` on `PATH`, with the caller's environment, so it reads the same config, ssh setup and credential helpers as the shell version, and git's stderr goes straight through. A library such as LibGit2Sharp is not used: it is not trim or Native AOT safe, it does not honour that config the same way, and parity is identical output and exit status, which running the same git commands gives by construction. `credfeto-orchestrator git <query>` exits with the shell function's own status (0, 1, 128 or 129); 2 is a usage error, 3 a query it will not answer because bash's answer depends on something it does not reproduce (an issue id that is not a number, a `--ctype`/`--collate` locale it does not know, without `--ctype` a branch name bash matches by the locale or a stash list that is not UTF-8, an autostash prefix that is not plain letters, digits, `-` and `_`, a keep that is not a decimal number, or git output with a NUL byte or a count that is not a number), and 125 means git could not be run. On any of those, or a missing tool, `_git_tool_answers` warns, naming the query and the exit status, and the query returns its own "no answer" result, which its caller treats as a failed read (since slice 79 of ~100 there is no bash version to run instead). Since slice 127 of 128 of #252 the only query left in bash is `git_commits_behind`, for the self-update gate, which returns 1 (inconclusive) on no answer; the checkout queries the Issue path and the Work block made (the current branch, whether the checkout is dirty, origin's branches, the head commit, the stale issue branch, the porcelain status, the changed file count, the stash head and the autostashes beyond the keep) are made inside the tool's `run` steps. Each Work block step is handed the caller's locale as `ctype` (`LC_ALL`, else `LC_CTYPE`, else `LANG`) and `collate` (`LC_ALL`, else `LC_COLLATE`, else `LANG`), so the tool matches a branch name or stash subject that is not ASCII as bash would in that locale.
- The tool never runs `gh`. Its GitHub reads go to the cfwf MCP server at `ORCHESTRATOR_CFWF_MCP_URL` (default `https://workflow-mcp.markridgwell.com/mcp`, the agent's `cfwf` server) over Streamable HTTP, one session per command, with the `Authorization: Bearer` header the agent's `cfwf-mcp-headers` helper sends, built from `GH_ENTERPRISE_TOKEN`, then `GH_TOKEN`, which `oneshot` exports from `.env`. A read the server does not offer yet stays on `gh` until the server gains it; it is not worked around. The work-discovery commands (`credfeto-orchestrator discovery priorities|trusted-logins|github-incident`) read the priorities feed and the githubstatus.com summary (or a `file://` URL, as the tests use) themselves, with curl's timeouts, `--fail` rule (an HTTP status of 400 or more fails) and redirect choice, and exit with a code the shell branch maps to the function's own return code; the GitHub health gate still fails open when the status cannot be read, but since slice 100 of ~110 `main` asks the tool for the gate's decision (`discovery github-gate`), and a tool that gives no answer stops the run.
- Parity is held by shared golden cases in `test/fixtures/*-parity.json`, recorded from the bash functions before they were deleted; the C# test projects embed them (see each `.Tests` project's `EmbeddedResource` lines), so a change to the tool that alters an answer fails its suite until the fixture is regenerated on purpose. `scripts/prompts/regenerate` rewrites the prompt fixtures' expected texts after a template change.
- `oneshot` installs the tool itself (`lib/self-install`, #252 phase 10). It reads the version index of the `credfeto.orchestrator.cmd.linux-x64` package from the flat container at `ORCHESTRATOR_CMD_FEED_URL` (default nuget.org's). `ORCHESTRATOR_CMD_CHANNEL` picks the version: `prerelease` (the default) takes the newest version whose pre-release tag is exactly `-main`, never a branch or pull request build, and `stable` takes the newest with no pre-release tag. `ORCHESTRATOR_CMD_VERSION` pins one. The package must match the SHA-512 the feed publishes, and the binary must pass `--version` and `--self-test`, before the `current` link moves to it (see [lib.md](lib.md#self-install)).
- The checkout updates itself within minutes of a merge, but the self-installed binary only once a newer package is on the feed and the version cache has expired (#2095). The tool's `--capabilities` prints `credfeto-orchestrator capabilities 1`, then one line per command it accepts; `oneshot` checks it for `run tick` and skips the tick with a warning (exit 0) while the installed tool predates it. A change that adds a command must regenerate `src/Credfeto.Orchestrator.Install/capabilities.txt` (`dotnet run --project src/Credfeto.Orchestrator.Cmd -- --capabilities > src/Credfeto.Orchestrator.Install/capabilities.txt`); `ToolCapabilitiesTests` fails until it does.
- A commit that touches `.cs`, `.csproj`, `.slnx` or `.props` files runs the global hook's `buildcheck` and `buildtest` (format, build and test); one that touches shell files runs the bats tests they affect. Keep the .NET and shell parts of a change in separate commits where they can be, so each commit runs only one of them.
- CI builds and tests the solution through the shared build action, which finds it from `src/global.json` and the `.slnx`.

## Making a change

1. An issue describes the goal. The plan (files to change, approach, tests, assumptions, open
   questions) is posted on the issue and work starts when it is approved.
2. Work on a branch, never on `main`. Run the pre-commit checks before starting so you know the
   baseline is green.
3. Add a placeholder changelog entry and correct it once there is a real diff. Use
   `dotnet changelog -f CHANGELOG.md -a <Type> -m "<message>"` to add and
   `dotnet changelog -f CHANGELOG.md -r <Type> -m "<exact message>"` to remove (types: Added,
   Changed, Deprecated, Removed, Fixed, Security, Deployment Changes); never edit `CHANGELOG.md`
   by hand. There is no in-place edit: remove the old entry and add the corrected one.
4. Open a draft PR and keep the Workflow board status in step as the work moves through it.
5. Once CI is green, run the review passes: simplify, code review, security review, and the
   coverage ratchet (skipped when every changed file is a dependency manifest or version pin, a
   workflow, SQL, a shell script, a Dockerfile or documentation). Fix what they find in separate
   commits and re-run each pass until it finds nothing new, its round cap is reached, or its
   convergence rule ends it (see
   [PR Workflow: AI Review Loop](../../ai/global/agent-roles.instructions.md#pr-workflow-ai-review-loop)).
6. Mark the PR ready and enable auto-merge; a human reviews before it merges.

A session you drive by hand follows the same lifecycle, as set out in
[agent-roles.instructions.md](../../ai/global/agent-roles.instructions.md).

## GitHub API behaviour to allow for

These have all been seen in practice. Where a script has to cope with one, its guide says how.

- **Reads lag writes.** After a write, a read can return the old value for seconds, and a
  listing can leave out a newly added item for minutes. That includes the project board
  (`gh project item-list`), PR lists just after a push, an issue body just after an edit, and
  issue timelines. A read straight after a write therefore cannot tell a lost write from lag.
  The shared rule
  ([GitHub State Lags Behind Writes](../../ai/global/github-cli.instructions.md#github-state-lags-behind-writes-mandatory))
  applies: a write whose call succeeded is done, so do not read it back to confirm
  (`cfwf workflow-status --set` deliberately does not), do not poll or repeat a write because a
  read has not caught up, and treat a read that disagrees with a write just made as lag: carry
  on, check again at a later step, and repeat the write only if the value is still wrong then.
- **`gh project` cannot read one item.** There is no command for a single project item, so
  finding one means listing the whole board. Listing pages at 100 items per request and stops
  at the `-L` limit (30 by default), so a board larger than the limit silently loses items.
  `cfwf workflow-status --check` reads the single item with a read-only GraphQL query instead
  (the one documented use of `gh api graphql` there) and falls back to a listing with a raised
  limit.
- **Writes can be idempotent.** `gh project item-add` for an item already on the board returns
  the existing item, so "add then set" is safe to repeat.
- **Default Workflows target an option by id.** The board's workflow lives in the project's
  built-in `Status` field, whose Todo, In Progress and Done options are renamed to Not Started,
  Development and Complete. GitHub's Default Workflows keep working after the rename because they
  point at the option id, not its name. The "Pull request linked to issue" workflow is deleted,
  because it would move a card backwards. A board not yet converted still has a custom
  `Workflow Status` field, and `cfwf` uses that field until the board is converted; see
  [the workflow-board page](../workflow-board.md).
- **Ids are per project.** Field and option ids are looked up from the board each time (or from
  a cache with a time limit, `PROJECT_CACHE_TTL`, that is cleared only when adding the item to
  the board is rejected), never hard-coded.
- **Project owner is not always the repository owner.** Read the owner from the project's own
  path. Repository names compare case-insensitively.
- **Auth and scopes.** Project reads and writes need the `project` scope on the token. Only the
  orchestrator's project discovery reports a scope, permission or authorisation failure with a
  `gh auth refresh -s project` hint; `cfwf` and the board writes pass `gh`'s error through.

## Adding a script

1. Put it at the repository root (or in `containers/base/development-full/scripts/` if it ships
   in the agent image), executable, with a shebang and no extension.
2. Write `test/<name>.bats` and a `source_<name>` helper if it needs one in
   `test/test_helper.bash`.
3. Write its guide at `docs/development/scripts/<name>.md` in the same shape as the others
   (purpose, running it, how it works, tests, changing it safely, gotchas) and link it from
   the list above.
4. Update the README and any `docs/` page that describes what the scripts do, and add the
   changelog entry.
5. If it ships in the agent image, add it to the `Dockerfile`, its sanity checks, the command
   allowlist and `claude-managed-settings.json` (see [claude-hooks.md](claude-hooks.md)).
