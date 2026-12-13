# self-update

Fast-forwards the orchestrator's own checkout to the commit the self-installed .NET tool was built from, or to `origin/main` when there is no such commit to follow (#2253).

Back to the [development guide](../README.md).

## Purpose

The service unit updates its checkout before every run. It used to merge `origin/main`, which moves within minutes of a merge, while the tool (`Credfeto.Orchestrator.Cmd`) moves only once the `-main` package is published and the self-install's version cache (`ORCHESTRATOR_CMD_VERSION_CACHE_MINUTES`, 60) has expired. For an hour or more after most merges the shell was newer than the tool beside it, and a shell change that needed new tool behaviour failed in that window. `self-update` keeps the shell at the tool's commit instead, so the tool is the side that is ever ahead, by at most one tick (the unit updates the shell, then `oneshot` runs the self-install, and the next tick's update brings the shell up to the new tool).

systemd runs it; `setup-owner` (via `create_service_unit` in `lib/systemd-units`) generates the unit step that calls it, right after the fetch step:

```text
ExecStartPre=-/usr/bin/timeout 30 /bin/sh -c 'if [ -x "<repo>/self-update" ]; then exec "<repo>/self-update" "<repo>"; fi; git -C "<repo>" merge --ff-only origin/main || { ...stale-lock retry... }'
```

The inline merge after the `if` runs only when the script is missing or not executable. `oneshot`'s stale-checkout check (#1298) runs it with `--print-target`, through `self_update_target` in `lib/git`.

## Running it

```bash
./self-update ~/credfeto-orchestrator
./self-update --print-target ~/credfeto-orchestrator
```

- Arguments: the checkout directory, optionally after `--print-target`. Anything else prints a usage line on stderr and exits 2.
- Inputs:
  - `ORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL`: `0` makes it merge `origin/main` as before; any other value, or unset (the default), follows the tool. The unit's `ExecStartPre` sees only the unit's environment, so set it in a drop-in (`Environment=ORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL=0`), not in `.env`; `oneshot` then sees the same value.
  - `ORCHESTRATOR_CMD`: when the environment sets it, that tool, not the self-installed one, is what runs, so the script merges `origin/main`.
  - The self-installed tool at `${XDG_STATE_HOME:-${HOME}/.local/state}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd` (`lib/globals`' `ORCHESTRATOR_CMD_INSTALL_DIR/current/ORCHESTRATOR_CMD_BINARY`), asked only for `--version`, with a 10-second timeout. Its one line must end in `+<40-character commit>`, for example `0.0.10.4223-main+476dc6262232a085ed0ce4716ea47c01f083fdc9`.
  - The checkout's git, used directly (`cat-file`, `merge-base --is-ancestor`, `rev-list --count`, `merge --ff-only`). The step before it in the unit fetches `origin`.
- Output: one `self-update: <what and why>` line on stdout, which systemd puts in the journal, then git's own output. With `--print-target` it prints only the target, the tool's commit or `origin/main`, and merges nothing.
- Exit codes: 0 when the checkout was fast-forwarded, had nothing to merge or the target was printed; git's status when the merge and its retry fail; 2 on a usage error. The unit step is `-`-prefixed, so none of them stops the run.

## How it works

1. Work out the target (`self_update_resolve`). Each fallback merges `origin/main` and logs `self-update: merging origin/main: <reason>`:
   - `ORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL is 0`;
   - `ORCHESTRATOR_CMD is set by the environment, ...`;
   - `no self-installed tool at <path>` (missing or not executable);
   - `the self-installed tool's --version names no commit` (it fails, times out, or prints no `+<commit>`);
   - `the installed tool's commit <commit> is not in this checkout` (not fetched, or not a commit);
   - `the installed tool's commit <commit> is not on origin/main`.
2. Otherwise the target is the tool's commit. When HEAD already contains it (after a manual pull, or once the shell has caught up) it logs `HEAD already contains the installed tool's commit <commit>: nothing to merge` and merges nothing, so the checkout never moves backwards. Else it logs `fast-forwarding to the installed tool's commit <commit> (origin/main is N commit(s) ahead of it)`.
3. `self_update_merge` runs `git merge --ff-only <target>`. When that fails it deletes every `*.lock` under `.git` older than a minute and tries once more (#1298); see `lib/systemd-units` for why the search is recursive and age-gated.

It sources nothing from `lib/` (like `notify-unit-failure`), because it is what repairs a broken checkout or tool, and it asks the tool nothing but `--version` for the same reason. Its logic is in functions and its closing source guard runs `main` and then `exit`; bash reads that whole `if` block before running it, so a merge that rewrites the file while it runs does not change what it does.

`oneshot`'s stale-checkout check compares HEAD with `self_update_target`'s answer rather than always with `origin/main`, so a checkout held at the tool's commit is not reported as stale. A script that is missing, fails or prints anything unexpected counts as `origin/main` there, so a broken script still gets reported.

## Existing hosts

The unit text is written only by `setup-owner`. A host installed before this script keeps the old merge step, and keeps following `origin/main`, until `setup-owner` is run again for each owner.

## Tests

`test/self-update.bats`: every path above against real git repositories and a stub tool, the opt-out, the usage error, `--print-target`, and that the tool path matches `lib/globals`. `test/systemd-units.bats` checks the unit step runs the script and that its inline fallback still recovers from a stale lock; `test/oneshot-main-branches.bats` checks the stale-checkout check against the tool's commit, and `self_update_target`.
