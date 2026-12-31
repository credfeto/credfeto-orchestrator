# oneshot

`oneshot` is the orchestrator's entry point: a launcher for the .NET tool, which runs the whole tick (`run tick`). Each tick picks at most one work item and drives one fresh, single-phase agent session for it, then exits.

Back to the [development guide](../README.md).

## Purpose

Since slice 128 of 128 of #252 nothing of the tick is left in bash. `oneshot` checks its arguments, moves a legacy state directory, self-installs the tool and then replaces itself (`exec`) with the tool's `run tick`. The tick itself (the work queue, the PR and Issue paths, the Work block, the agent session, the board, Discord and the state files) is `TickCommand` and the classes around it in `src/Credfeto.Orchestrator.Run`.

The tick runs no `gh` (#2348): each GitHub read or write is the tool's own `github-api` call, which keeps the argument shapes of the `gh` call it replaced and prints what `gh` printed. It goes through the cfwf MCP server where a cfwf tool does exactly what `gh` did (labels, comments, label create, invitations, the auto-merge setting, arming auto-merge or merging), and otherwise through GitHub's REST or GraphQL API (`src/Credfeto.Orchestrator.GitHub/Api`), with the host and token `gh` used: `GH_HOST`, `GH_ENTERPRISE_TOKEN` or `GH_TOKEN`, then `hosts.yml`. The start-up check no longer requires `gh`.

## Running it

- Invocation: `oneshot [--owner <owner>]`. `--owner` is the only option; its value is validated against `^[a-zA-Z0-9][a-zA-Z0-9._-]*$`, and any other argument calls `die` (exit 1).
- Who runs it: the systemd service `setup-owner` installs via `lib/systemd-units` (`ExecStart=<repo>/oneshot --owner <owner>`), and [loop](loop.md). The unit's text did not change with the move to the tool: its `ExecStartPre` still fast-forwards the checkout to `origin/main` and starts the run's ssh-agent.
- Environment: the settings in `lib/globals` ([lib.md](../lib.md#globals)): `XDG_STATE_HOME` (`ORCHESTRATOR_STATE_DIR`), `ORCHESTRATOR_CMD` and the self-install's `ORCHESTRATOR_CMD_*` feed, channel, version and cache settings. Everything else is read by the tool.

## How it works

1. Source `lib/globals`, `lib/core` and `lib/self-install`; each `source` has a dependency-free `|| exit 1` fallback because `die` may not exist yet.
2. Trap `stop_ssh_agent` on `EXIT`, which asks the tool (`agent stop-ssh-agent --socket "${SSH_AUTH_SOCK}" --user <user>`) to stop the ssh-agent the unit started, when `SSH_AUTH_SOCK` is set (#1103). It only runs when the launcher ends before the `exec`; once the tool runs, it stops the agent itself.
3. `migrate_legacy_orchestrator_state` (lib/core), before anything can create `ORCHESTRATOR_STATE_DIR`, then parse `--owner`.
4. `self_install_orchestrator_cmd` and `check_orchestrator_cmd_capabilities` (lib/self-install). When the installed tool does not list `run tick` (the checkout updates within minutes of a merge, the tool only once its package reaches the feed), the self-install runs again with `ORCHESTRATOR_CMD_VERSION_CACHE_MINUTES=0`, which skips the resolved-version cache and asks the feed for the newest version (#2349); a version that failed its checks still waits out its 60-minute back-off, so the retry never downloads a broken package twice. If the tool still lacks it, `oneshot` warns once, naming the installed version and its path, and exits 0, so the unit's `OnFailure=` alert does not fire for a package that is on its way. An `ORCHESTRATOR_CMD` from the environment is never checked.
5. Clear the trap and `exec "${ORCHESTRATOR_CMD}" run tick --checkout-dir <oneshot's directory> [--owner <owner>]`. From here the exit status is the tool's.

## Tests

- `test/oneshot.bats` covers the launcher, with a stand-in tool and the self-install mocked: the argument checks, the `run tick` capability check, the second self-install and its single warning, the `exec` and its arguments, an `ORCHESTRATOR_CMD` from the environment, the `EXIT` trap and the legacy state move.
- `test/oneshot-self-install.bats` covers `lib/self-install` against a local `file://` feed, with the tool stand-in from `test/tool_stub.bash` for the feed reads, and the launcher's retry end to end against that feed (#2349).
- The tick is tested in C# (`src/Credfeto.Orchestrator.Run.Tests` and the other test projects).

## Changing it safely

1. Put tick logic in the tool, not in `oneshot`.
2. `shellcheck -x --check-sourced --source-path=SCRIPTDIR oneshot` must be clean, and `shellcheck -s bash lib/<file>` for each library you change.
3. Write the test with the change and mutation-check it (break the code, watch it fail, restore).
4. Update `README.md`, this guide and the affected `docs/` pages, and add the changelog entry with `dotnet changelog`, never by hand.
