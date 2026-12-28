# Shell Testing Instructions

[Back to Local Instructions Index](index.md)

> Load when: writing or modifying the root shell scripts, any `lib/*` file, or any `*.bats` test under `test/`.

## Framework

- Tests use [bats-core](https://github.com/bats-core/bats-core) (the `bats` command), which is already installed.
- Tests live in the `test/` directory as `*.bats` files, with shared setup in `test/test_helper.bash`.
- The `oneshot` launcher's tests are `test/oneshot.bats`, and `lib/self-install`'s are `test/oneshot-self-install.bats`; `test/tool_stub.bash` is the .NET tool's stand-in for the bash that still calls it.
- The `cfwf` tests are split by command: `test/cfwf-help.bats`, `test/cfwf-workflow-status.bats` and `test/cfwf-plan-status.bats` load `test/test_helper.bash` and then `test/cfwf_helper.bash` (the shared `setup()` with its `gh` stand-in, `teardown()`, and the fixture helpers and constants more than one file uses). The file list is in `docs/development/scripts/cfwf.md` under Tests.
- Keep every `*.bats` file, `*.bash` helper and shell script under 200 KB: `test/shell-file-size.bats` fails past that, with no exceptions. shellcheck's memory use grows much faster than the file it checks; a 992 KB test file once ran it out of memory and took build hosts down with it. When a file nears the limit, split it as above rather than raising the limit.
- Run only the bats files that cover what you changed: `bats test/<file>.bats`, or `bats -f '<name>' test/<file>.bats` for a subset. Do this after every change and before every commit.
- Do not run the whole suite yourself: CI runs every test on each push (the `shell-tests` check), and a full run in the agent container takes 15 minutes or more, which uses up the session's time limit. If CI then fails, fix the failing tests it names.
- The exception is a change to something every test depends on and no single test file covers, such as `test/test_helper.bash`, `lib/globals` or a shared fixture. Then run the whole suite once with `bats --jobs 4 test/`, in the background with its output in a file, and wait for it with one blocking `cfwf-task-wait --output <file>`, not by polling.
- Every behaviour added to a shell script must have a corresponding bats test before committing.
- The suite covers every script in the repository (see [docs/development/README.md](../../docs/development/README.md) for the list, with a guide for each); the same conventions apply to all of them.

## `lib/` Layout

Since slice 128 of 128 of #252 the tick is the .NET tool's `run tick`, and `oneshot` is a launcher. The `lib/*` files left (no `.sh` extension, matching the scripts themselves):

| File | Covers |
| --- | --- |
| `lib/globals` | The launcher's settings: the state directory, `ORCHESTRATOR_CMD` and the self-install's feed, channel, version and cache. **Sourced first** by `oneshot`. |
| `lib/core` | `die`/`success`/`info`/`warn`/`is_ai_agent`/`check_required_tools`, `token_file_problem` and the legacy state migration (`migrate_legacy_orchestrator_state`). |
| `lib/self-install` | The tool's self-install and the `--capabilities` check. |
| `lib/project-status` | The ten workflow states and the board conversion (`create-project`). |
| `lib/systemd-units` | The systemd units (`setup-owner`, `teardown-owner`). |

New tick logic goes in the tool (`src/`), not in `lib/` or `oneshot`.

`loop`, `create-project`, `setup-owner`, and `teardown-owner` source `lib/core` for the shared
output helpers (`die`/`success`/`info`/`warn`/`is_ai_agent`) rather than keeping their own
copies. `create-project`'s own `check_required_tools` (a different tool list to `lib/core`'s)
is likewise never deduped - same function name, intentionally different bodies per script.

## Source-Guard Convention

`oneshot`, `loop`, and `create-project` define all of their logic in functions and end with a
source-guard:

```sh
if [ "${BASH_SOURCE[0]}" = "${0}" ]; then
    main "$@"
fi
```

This means the script runs `main` only when executed directly. When a test `source`s the
script, the guard is skipped, so all functions become available for unit testing without the
script driving a Claude session or entering the infinite loop. New top-level scripts must
follow the same pattern: factor work into functions and gate execution behind this guard.
The guard stays ONLY in the top-level script (e.g. `oneshot`), never in a `lib/*` file - those
are sourced-only, with no top-level executable code beyond `lib/globals`'s declarations.

Every top-level script resolves its own directory via `${BASH_SOURCE[0]}`, not `$0`: when a test
does `source "${REPO_ROOT}/oneshot"` (or `source_loop`/`source_create_project`/
`source_setup_owner` in `test_helper.bash`), `$0` is the bats runner, not the script itself, so a
`$0`-based `source "${SCRIPT_DIR}/lib/core"` would resolve to the wrong directory and fail under
test. This applies to all four scripts that source a `lib/*` file (`oneshot`, `loop`,
`create-project` and `setup-owner`), including `loop`, even though most of its own tests
(`run_loop_in`) exercise it as a real subprocess rather than sourcing it: `test_helper.bash`'s
`source_loop` still sources it directly for the handful of tests that unit-test `update_scripts`/
`is_ai_agent` in isolation, so `$0`-based resolution silently breaks under that path too - do not
assume a script is exempt just because most of its coverage runs it as a subprocess.

### `lib/*` Files Never Locate Themselves

A `lib/*` file must not use `BASH_SOURCE` (or `$0`) to work out where the tree lives: the script that sources it has already resolved its own directory (see above), and text stripped from a `BASH_SOURCE` path silently produces a wrong path when the file is sourced by a relative path. None of the libraries left needs a path in the tree.

## Static Analysis

- `shellcheck` must pass for the top-level bash scripts (`shellcheck oneshot loop create-project
  setup-owner teardown-owner`) and for any `*.bash` test helper. The commit hook also lints each
  `lib/*` file standalone (`shellcheck -s bash lib/<file>`), so a variable a library defines for
  another file to read takes a `# shellcheck disable=SC2034  # read by lib/<file> after sourcing`
  comment.
- Each `source "${SCRIPT_DIR}/lib/x"` line needs both a `# shellcheck source=lib/x` directive
  (so shellcheck knows which file it points to) and `disable=SC1091` on the same comment,
  because the path is runtime-computed (`${SCRIPT_DIR}` from `${BASH_SOURCE[0]}`) and shellcheck
  cannot statically resolve it without `-x`/`external-sources=true` - which the pre-commit
  hook's shellcheck invocation does not pass, and `.shellcheckrc` cannot be edited to add it (a
  guardrail hook blocks changes to shared linter config files). Once a file has an unfollowed
  `source`, shellcheck also stops flagging "possible misspelling" (SC2153) for globals assigned
  only in that source - if a *followed* rename ever reintroduces that check, disable SC2153
  file-wide with a one-line comment rather than renaming every local/global pair that collides.
- `checkbashisms` does not apply to the scripts that use `#!/bin/bash`; it does apply to `pre-commit-check`, which is a POSIX `/bin/sh` script.
- The commit-time pre-commit hook lints staged `*.bats` files with `shellcheck` too, separately
  from the top-level-scripts invocation above - a plain `shellcheck oneshot loop create-project
  setup-owner teardown-owner` run does **not** cover `test/*.bats`, so a `.bats`-only issue (e.g.
  SC2314, "In Bats, `!` will not fail the test if it is not the last command") can pass local
  verification and only surface at commit time. Before committing a test change, shellcheck each
  `.bats` file you changed alongside the top-level-scripts check: `shellcheck -s bash
  test/<file>.bats`, one file per run and never several in parallel, because each run can use
  gigabytes on a large file. CI checks every `test/*.bats` and `test/*.bash` file in the
  `shell-tests` workflow, one file per run, each capped with `prlimit --as=2147483648 timeout
  120`, so a file that makes shellcheck run away fails that check instead of the runner. On a
  developer machine use the same cap. Prefer the repo's existing bare
  `! cmd` idiom (see the `apply_blocked_label`-style `if [ -f ... ]; then ! grep ...; fi` guard)
  over `run ! cmd` for a negative assertion inside a `@test` - `run !` only asserts non-zero on
  bats >= 1.5.0, and this repo does not pin a minimum bats version, so it can silently no-op on
  an older bats. A count-based assertion (`[ "$(grep -c ... )" -eq 0 ]`) sidesteps both the
  shellcheck rule and the version question and is the preferred form.
