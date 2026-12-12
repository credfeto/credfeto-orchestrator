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
| `ORCHESTRATOR_DOTNET_PREDICATES` | 1 | Now only the two plan-approval predicates; the other predicates always use the tool. |
| `ORCHESTRATOR_DOTNET_STATE` | 1 | Reads and writes of the local state files, with file-level parity: every path left under the state directory is compared. The files are local, and setting the switch to `0` hands them straight back to bash. |
| `ORCHESTRATOR_DOTNET_PODMAN` | 1 | Now only the Claude result reads (the permission denials and the result's fields); the podman queries and the session-outcome text reads always use the tool. |
| `ORCHESTRATOR_DOTNET_GIT_WRITES` | 1 | The checkout writes, run by the tool with the same git commands. Its area dry run (`ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN`) defaults to `0`; the push and the clean keep their own dry runs. |
| `ORCHESTRATOR_DOTNET_PODMAN_WRITES` | 1 | The podman writes, run by the tool with the same podman commands. Its area dry run (`ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN`) defaults to `0`; container removal, the prune, secret removal and the container run keep their own dry runs. |

SELF_INSTALL, FINGERPRINTS, DISCORD and PREDICATES moved in batch 1; GITHUB, PROMPTS, DISCOVERY and CHECKS in batch 2; STATE, AGENTS, GIT and PODMAN in batch 3; GIT_WRITES and PODMAN_WRITES in slice 66 of ~70, after the test bed's dry-run plans matched what bash ran (6,390 logged commands over about 20 hours, every git and podman command shape the same). Slice 67 of ~70 deleted SELF_INSTALL and FINGERPRINTS, and the bash fallbacks of every predicate but the two plan-approval ones: the self-install, the fingerprints and those predicates always use the tool. Slice 68 of ~70 deleted DISCORD, slice 69 of ~95 GITHUB, slice 70 of ~95 CHECKS, slice 71 of ~95 PROMPTS and slice 75 of ~98 DISCOVERY, so the Discord payloads, the GitHub reads, the routing, label and CI-check reads, the prompts and every discovery read always use the tool too (the self-install keeps three jq filters as its bootstrap reader, for a host with no working tool). Slice 76 of ~99 deleted `stop_ssh_agent`'s pkill: stopping the run's ssh-agent always asks the tool, and signals nothing when the tool cannot stop it (AGENTS stayed, for the key query). Slice 78 of ~100 deleted AGENTS and `ssh_agent_key_state`'s `ssh-add` fallback: the key query always asks the tool, and `preload_ssh_keys` dies when the tool gives no answer. Slice 79 of ~100 deleted GIT and the bash versions of the read-only checkout queries: they always ask the tool, and a query it does not answer is a failed read, which each caller fails closed on (skipping the item for the tick, or leaving the checkout as it is). Slice 80 of ~101 deleted the bash versions of the read-only podman queries and the session-outcome text heuristics: they always ask the tool, and an answer it does not give is unknown, which each caller fails closed on (a heuristic is taken as not matching; an unknown agent container stops the launch, an unknown pre-check container is left alone, an unknown cached image counts as none and an unknown image SHA changes nothing). Every switch left takes its default of `1` only where `ORCHESTRATOR_CMD` is found (on the `PATH`, or the self-installed binary). Before a host's first self-install, or in a test, they fall back to `0`, so bash answers; the run after the install picks the binary up. A switch the environment sets wins either way: to keep an area in bash for one owner, set it to `0` in that owner's unit.

## What the test bed turns on

Nothing at the moment: every switch so far has moved to on by default. A new slice's switch joins by being added to `ORCHESTRATOR_DOTNET_TESTBED_DEFAULTS`, with its row here.

## What it leaves alone

The per-action dry runs that default to `1` stay at `1` everywhere: `ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN`, `ORCHESTRATOR_DOTNET_GIT_CLEAN_DRY_RUN`, `ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN`, `ORCHESTRATOR_DOTNET_PODMAN_PRUNE_DRY_RUN`, `ORCHESTRATOR_DOTNET_PODMAN_SECRET_REMOVE_DRY_RUN` and `ORCHESTRATOR_DOTNET_PODMAN_RUN_DRY_RUN`. Each one covers a write that can't be undone (a push, removing ignored files, removing a container, a secret or an image, or running a session). They are the last guard now that the area dry runs default to `0`, and are lifted one at a time once each write's logged plan has been watched. `ORCHESTRATOR_DOTNET_GIT_CLONE_DRY_RUN` keeps its default of `0`, so the clones and the rules checkout's pull run through the tool; set it to `1` to watch them first.
