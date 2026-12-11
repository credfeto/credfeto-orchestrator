# Shell Testing Instructions

[Back to Local Instructions Index](index.md)

> Load when: writing or modifying the `oneshot` or `loop` shell scripts, any `lib/*` file, or any `*.bats` test under `test/`.

## Framework

- Tests use [bats-core](https://github.com/bats-core/bats-core) (the `bats` command), which is already installed.
- Tests live in the `test/` directory as `*.bats` files, with shared setup in `test/test_helper.bash`.
- The `oneshot` tests are split by concern into `test/oneshot-<concern>.bats` files, each loading `test/test_helper.bash` and then `test/oneshot_helper.bash` (the shared `setup()`/`teardown()` and the fixture helpers more than one of those files uses). Add a test to the file for its area, and keep a helper that only one file uses in that file.
- The `cfwf` tests are split the same way, by command: `test/cfwf-help.bats`, `test/cfwf-workflow-status.bats` and `test/cfwf-plan-status.bats` load `test/test_helper.bash` and then `test/cfwf_helper.bash` (the shared `setup()` with its `gh` stand-in, `teardown()`, and the fixture helpers and constants more than one file uses). The file list is in `docs/development/scripts/cfwf.md` under Tests.
- Keep every `*.bats` file, `*.bash` helper and shell script under 200 KB: `test/shell-file-size.bats` fails past that, with no exceptions. shellcheck's memory use grows much faster than the file it checks; a 992 KB test file once ran it out of memory and took build hosts down with it. When a file nears the limit, split it as above rather than raising the limit.
- Run only the bats files that cover what you changed: `bats test/<file>.bats`, or `bats -f '<name>' test/<file>.bats` for a subset. Do this after every change and before every commit.
- Do not run the whole suite yourself: CI runs every test on each push (the `shell-tests` check), and a full run in the agent container takes 15 minutes or more, which uses up the session's time limit. If CI then fails, fix the failing tests it names.
- The exception is a change to something every test depends on and no single test file covers, such as `test/test_helper.bash`, `lib/globals` or a shared fixture. Then run the whole suite once with `bats --jobs 4 test/`, in the background with its output in a file, and wait for it with one blocking `cfwf-task-wait --output <file>`, not by polling.
- Every behaviour added to a shell script must have a corresponding bats test before committing.
- The suite covers every script in the repository (see [docs/development/README.md](../../docs/development/README.md) for the list, with a guide for each); the same conventions apply to all of them.

## `lib/` Layout (oneshot's function libraries)

`oneshot` is a thin entrypoint: it resolves its own directory, sources every file under `lib/`
in a fixed order, then defines `main()`. All of its actual logic lives in `lib/*` files (no
`.sh` extension, matching `oneshot`/`loop`/`create-project` themselves):

| File | Covers |
| --- | --- |
| `lib/globals` | Config env-var defaults and every `declare -gA` array / mutable counter. **Sourced first** - every other file reads or writes globals declared here, and bash requires an associative array to be `declare -A`'d before any assignment into it. |
| `lib/core` | `die`/`success`/`info`/`warn`/`is_ai_agent`/`hash_sha256`/`check_required_tools`, token loading, config load/validate, disk-space checks, and the legacy state migration (`migrate_legacy_orchestrator_state`). |
| `lib/git` | Repo context (`set_repo_context`) and git plumbing. |
| `lib/github` | Trust/collaborators, the priorities feed, PR/issue discovery and authorship predicates. |
| `lib/github-status` | Pure PR/issue JSON status predicates and Blocked-label application/escalation. |
| `lib/fingerprints` | PR/issue fingerprinting and the CI pending-timeout clock. |
| `lib/state` | Invocation/guard-file counters, rate limiting, blocked/closed-issue markers. |
| `lib/prompts` | CLAUDE.md/prompt building (`build_issue_claude_md`/`build_pr_claude_md`): thin callers of `credfeto-orchestrator prompt <kind>`; the agent reads the templates in `src/Credfeto.Orchestrator.Prompts/Templates/` directly, so treat any edit to their wording as a behaviour change, not a refactor. |
| `lib/workflow-board` | GitHub Projects v2 "Workflow" board GraphQL management + its disk cache. |
| `lib/secret-patterns` | The shared token-form secret patterns and `redact_secrets`. `notify-unit-failure` keeps a standalone copy, held in step by `test/secret-patterns.bats`. |
| `lib/discord` | Discord webhook notifications. |
| `lib/podman` | Container/Podman invocation: the largest, most side-effectful file. `invoke_claude` (oneshot's `--print` phase runs) refuses a launch without both an item type and an item id, before creating any temporary file or Podman secret, then uses `ensure_agent_container_ready` and `prepare_claude_container_args`. |

Add new functions to the right `lib/*` file by what they do, not to `oneshot` itself - `oneshot`
should only ever contain `main()`, its arg parsing, and the source block. When a function
touches more than one concern, put it where its dominant concern lives (e.g. `prompt_exceeds_max_chars`
lives in `lib/prompts` because it measures prompt text, although only `lib/podman` calls it).

`loop`, `create-project`, `setup-owner`, and `teardown-owner` source `lib/core` for the shared
output helpers (`die`/`success`/`info`/`warn`/`is_ai_agent`) rather than keeping their own
copies. `create-project`'s own `check_required_tools` (a different tool list to `oneshot`'s)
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

A `lib/*` file must not use `BASH_SOURCE` (or `$0`) to work out where the tree lives. `oneshot` sets `BASEDIR` from the directory it has already resolved (see above) before sourcing `lib/globals`, and any `lib/*` file that needs a path in the tree builds it from `BASEDIR`. Text stripped from a `BASH_SOURCE` path silently produces a wrong path when the file is sourced by a relative path, and one place that owns the location keeps every library in step. `lib/globals` uses `${BASEDIR:?...}` so a script that forgets to set it stops loudly.

### Fail Loudly When a `lib/*` Source Fails

Every `source "${SCRIPT_DIR}/lib/x"` line must be followed by a dependency-free failure
fallback, e.g. `|| { printf '<script>: FATAL: failed to source %s/lib/x\n' "${SCRIPT_DIR}" >&2;
exit 1; }` - never a bare `source` with no failure check. Without it, a missing/unreadable
`lib/*` file degrades silently: `source` fails but does not stop the script (there is no
`set -e` in any of these scripts except `notify-unit-failure`), so every function the failed file would have defined
(`die`, `info`, `warn`, ...) becomes a plain "command not found" no-op instead of behaving as
expected - an early `... || die "..."` guard that is SUPPOSED to stop the script on a real
failure just silently falls through into the code that follows it instead. For example, a
`test/loop.bats` fixture missing `lib/` lets a sourced `loop` fall through `main()`'s
`[ -x oneshot ] || die "..."` check into the real `while true` loop, which then runs real
`git switch main` / `git pull` against **the enclosing real repository** every 300 seconds
(see the Test Isolation section below for the other half of why that is possible).
The fallback must not itself call `die` (or any other `lib/core` function) - the whole point is
that it runs when `lib/core` failed to source, so `die` may not exist yet.

## Test Isolation

- Never touch the real filesystem outside the per-test temporary directory, and never make
  real network calls. Tests must be deterministic and runnable offline.
- Create a per-test temporary directory with `mktemp -d` rooted under `BATS_TEST_TMPDIR` so
  bats cleans it up automatically.
- Override every environment variable the scripts use to locate state, pointing each at the
  temporary directory before sourcing the script: `HOME`, `XDG_CONFIG_HOME`,
  `XDG_PROJECTS_DIR`, `XDG_STATE_HOME`, and `SESSION_BASE_DIR`. `XDG_STATE_HOME` must be set
  (not left to fall back to the isolated `HOME`) because `ORCHESTRATOR_STATE_DIR` (`lib/globals`)
  is computed from it once at source time; without an explicit override a test would still be
  isolated (the fallback resolves under the isolated `HOME`), but any assertion built from the
  literal `${XDG_STATE_HOME}` value would silently pass against the wrong path.
- Re-assign `SESSION_BASE_DIR` (and any other derived path) after sourcing, because the script
  sets it from `HOME` at source time.
- `setup_isolated_env` sets `GIT_CEILING_DIRECTORIES="${REPO_ROOT}"`. `make_repo_fixture_dir`
  creates fixtures nested INSIDE this real repo's working tree (`test/.fixture.XXXXXX`), with no
  `.git` of their own - without this guard, a git command run with `-C`/cwd inside such a
  fixture does not fail as intended; git's normal repository-discovery walks up parent
  directories until it finds a `.git`, silently escapes the fixture, and finds THIS repo's real
  `.git`, so the command operates on the real repo instead of erroring "not a git repository"
  (this is the other half of the `lib/` failure-fallback example above: without the guard, a
  stray real `git switch main` reaches this actual repo instead of failing inside an isolated
  fixture).
  `GIT_CEILING_DIRECTORIES` stops git's upward search at (and excluding) `REPO_ROOT`, so any git
  command inside a fixture that lacks its own `.git` fails fast. It does not affect fixtures
  that `git init`/`git clone` their own nested repo (e.g. `setup_local_git_remote`) - git finds
  their own `.git` before ever reaching the ceiling. `make_repo_fixture_dir` also copies `lib/`
  alongside the fixture directory, since any top-level script staged into it needs to
  source it.

## Mocking External Commands

The scripts call external commands (`curl`, `gh`, `claude`, `git`, `sleep`, and the hashing
tools). Replace these with deterministic, offline stubs using one of two techniques:

- **PATH stub directory** - use `make_stub <name> <body>` from `test_helper.bash`. The stub
  bin directory (`STUB_BIN`) is created inside the repo tree (`test/.stub.XXXXXX`), not under
  the system temp directory, because `/tmp` is mounted `noexec` in sandboxed environments and
  files there cannot be executed as subprocesses. Use this technique for commands invoked as
  subprocesses (`gh`, `git`, `claude`, `curl`, `sleep`). Tests that call `make_stub` must have
  a `teardown()` hook that calls `cleanup_stubs` to remove the stub directory.
- **Function override** - after sourcing the script, redefine a shell function with the same
  name to control its behaviour directly. Use this when you need to inspect arguments or vary
  the response per call.

Stubs must not perform real work: a `sleep` stub returns immediately, a `git` stub is a no-op,
and a `gh`/`curl` stub echoes canned JSON. This keeps the suite fast, deterministic, and free
of side effects.

`make_stub`/`make_stub_multiline` write stub content to a temp file in `STUB_BIN` first, then
`chmod +x` and `mv` it onto the final name (see `_finalize_stub`). Writing directly to the
final name and `chmod +x`-ing it afterwards leaves a window where a concurrent process (e.g. a
parallel bats job under load) can see the file mid-write or not yet executable, causing
intermittent stub-exec failures under `bats --jobs N`; `mv` within the same directory is
atomic, so no reader ever observes a partial file. Keep any new stub
helper on this same write-temp-then-rename pattern rather than writing straight to the final
path.

## Static Analysis

- `shellcheck` must pass for the top-level bash scripts (`shellcheck oneshot loop create-project
  setup-owner teardown-owner`) and for any `*.bash` test helper. Lint the top-level scripts, not
  the `lib/*` files directly - shellcheck follows a `source` line whose target has a
  `# shellcheck source=lib/x` directive automatically, so checking `oneshot` alone already
  covers every `lib/*` file it sources. Running shellcheck on a `lib/*` file standalone produces
  false-positive SC2034 ("appears unused") warnings for every variable/function it defines but
  never itself uses.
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
