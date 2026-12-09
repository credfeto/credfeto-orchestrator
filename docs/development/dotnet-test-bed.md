# The .NET test bed

The #252 rewrite moves `oneshot` and `lib/` into the `credfeto-orchestrator` tool one area at a time, each area behind an `ORCHESTRATOR_DOTNET_*` switch in `lib/globals` that is off by default. So that merged slices run on live work without a per-switch unit edit, one owner is a test bed (#2164):

- `ORCHESTRATOR_DOTNET_TESTBED_OWNERS` lists the test-bed owners (default `funfair-tech`). Set it to an empty string in the unit to turn the test bed off.
- `ORCHESTRATOR_DOTNET_TESTBED_DEFAULTS` in `lib/globals` lists `NAME=value` pairs. For a test-bed owner, `apply_dotnet_test_bed_defaults` (`lib/self-install`) sets each one as soon as `--owner` is parsed, before the self-install and the first tool call. Any other owner, or a run with no `--owner`, keeps the `lib/globals` defaults.
- A switch the environment sets, such as a unit's `Environment=` line, is never changed, in either direction. To keep one area in bash on the test bed, set its switch to `0` in the unit.
- A new slice's switch joins the test bed by adding it to the list, with its row in the table below.

## On by default for every owner

Switch-on (#252) moves a switch out of the test bed once it has run cleanly there: its `lib/globals` default becomes `1` for every owner, and it leaves the list below.

| Switch | Default | Notes |
| --- | --- | --- |
| `ORCHESTRATOR_DOTNET_SELF_INSTALL` | 1 | Installs the tool the other switches call. A failed install keeps the last good binary and never stops a tick. |
| `ORCHESTRATOR_DOTNET_FINGERPRINTS` | 1 | Read-only item fingerprints, covered by parity tests. |
| `ORCHESTRATOR_DOTNET_DISCORD` | 1 | Builds the webhook payloads only. Posting, URLs and dedup stay in bash. |
| `ORCHESTRATOR_DOTNET_PREDICATES` | 1 | Decisions over the JSON already read. It refuses, and bash answers, wherever the locale could decide. |
| `ORCHESTRATOR_DOTNET_GITHUB` | 1 | GitHub reads through the workflow MCP server, covered by parity tests and live checks. |
| `ORCHESTRATOR_DOTNET_PROMPTS` | 1 | Prompt text built from the same templates, with byte-for-byte parity. |
| `ORCHESTRATOR_DOTNET_DISCOVERY` | 1 | The work list and the main loop's field reads, with parity and live checks for every slice. |
| `ORCHESTRATOR_DOTNET_CHECKS` | 1 | Routing reads and the CI-check reads. It refuses, and bash answers, when the server is too old. Label writes and escalations stay in bash. |
| `ORCHESTRATOR_DOTNET_STATE` | 1 | Reads and writes of the local state files, with file-level parity: every path left under the state directory is compared. The files are local, and setting the switch to `0` hands them straight back to bash. |
| `ORCHESTRATOR_DOTNET_AGENTS` | 1 | The ssh-agent key query, and stopping the run's own agent with the same process match pkill would use. |
| `ORCHESTRATOR_DOTNET_GIT` | 1 | Read-only checkout queries. |
| `ORCHESTRATOR_DOTNET_PODMAN` | 1 | Read-only podman queries and the session-outcome text reads. |

SELF_INSTALL, FINGERPRINTS, DISCORD and PREDICATES moved in batch 1; GITHUB, PROMPTS, DISCOVERY and CHECKS in batch 2; STATE, AGENTS, GIT and PODMAN in batch 3. Every one of them except SELF_INSTALL takes its default of `1` only where `ORCHESTRATOR_CMD` is found (on the `PATH`, or the self-installed binary). Before a host's first self-install, or in a test, they fall back to `0`, so bash answers; the run after the install picks the binary up. A switch the environment sets wins either way: to keep an area in bash for one owner, set it to `0` in that owner's unit.

## What the test bed turns on

| Switch | Test bed | Why |
| --- | --- | --- |
| `ORCHESTRATOR_DOTNET_GIT_WRITES` | 1 | Only together with the area dry run below. |
| `ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN` | 1 | The tool logs the git commands it would run and bash runs them, so its plan can be compared with what bash did before it is allowed to act. |
| `ORCHESTRATOR_DOTNET_PODMAN_WRITES` | 1 | Only together with the area dry run below. |
| `ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN` | 1 | As for git: the tool logs and bash runs the podman commands. |

## What it leaves alone

The per-action dry runs that default to `1` stay at `1` everywhere: `ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN`, `ORCHESTRATOR_DOTNET_GIT_CLEAN_DRY_RUN`, `ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN`, `ORCHESTRATOR_DOTNET_PODMAN_PRUNE_DRY_RUN`, `ORCHESTRATOR_DOTNET_PODMAN_SECRET_REMOVE_DRY_RUN` and `ORCHESTRATOR_DOTNET_PODMAN_RUN_DRY_RUN`. Each one covers a write that can't be undone (a push, removing ignored files, removing a container, a secret or an image, or running a session). With the area dry runs on, the tool doesn't run those writes anyway. `ORCHESTRATOR_DOTNET_GIT_CLONE_DRY_RUN` keeps its default of `0`, because the area dry run already makes clones dry.

The next step for the write areas is to set their area dry run to `0` on the test bed, once the tool's logged plans match what bash did. That leaves the per-action dry runs above as the last guard.
