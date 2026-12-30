# The lib/ function libraries

The sourced-only files in `lib/` hold the bash the root scripts share. Since slice 128 of 128 of #252 the whole tick is the .NET tool's `run tick`, so only four remain: `oneshot` (the launcher, [scripts/oneshot.md](scripts/oneshot.md)) sources `lib/globals`, `lib/core` and `lib/self-install`; `loop` sources `lib/core`; and `setup-owner` and `teardown-owner` source `lib/core` and `lib/systemd-units`.

Back to the [development guide](README.md).

## How the libraries are loaded

Each script resolves its own directory from `${BASH_SOURCE[0]}` (never `$0`, which is the bats runner when a test sources it) and sources its libraries from `lib/` below it. Each source line is followed by a dependency-free `|| { printf ...; exit 1; }` (or `|| die` once `lib/core` is loaded), so a missing library stops the script with a message. In `oneshot`, `lib/globals` comes first: it holds the launcher's settings, which `lib/self-install` reads.

The `if [ "${BASH_SOURCE[0]}" = "${0}" ]; then main "$@"; fi` source guard lives only in the top-level script. A `lib/` file starts with `# shellcheck shell=bash` and has no shebang and no guard. See [shell-testing.instructions.md](../../ai/local/shell-testing.instructions.md) for the reasoning and the shellcheck rules.

## The modules

### globals

The launcher's settings, declarations only: `ORCHESTRATOR_STATE_DIR` (`${XDG_STATE_HOME:-~/.local/state}/orchestrator`), the self-install's directory (`ORCHESTRATOR_CMD_INSTALL_DIR`), binary name and package id, its feed (`ORCHESTRATOR_CMD_FEED_URL`, `ORCHESTRATOR_CMD_REGISTRATION_URL`), channel (`ORCHESTRATOR_CMD_CHANNEL`, default `prerelease`), pinned version (`ORCHESTRATOR_CMD_VERSION`) and version cache (`ORCHESTRATOR_CMD_VERSION_CACHE_MINUTES`, default 60; 0 turns it off; anything that is not a whole number up to 999999 is 60), and `ORCHESTRATOR_CMD`: the environment's when set (`ORCHESTRATOR_CMD_FROM_ENVIRONMENT=1`), else the installed `current` binary, else `credfeto-orchestrator`. Everything the tick reads is the tool's own settings.

### core

`die`, `success`, `info`, `warn`, `is_ai_agent`, `check_required_tools` (asks the tool, `config required-tools`, whether the tools the orchestrator needs are on the `PATH`), `token_file_problem` (the token file check `setup-owner` runs) and `migrate_legacy_orchestrator_state` (the one-off move of `~/.orchestrator` to `ORCHESTRATOR_STATE_DIR`, #52, run by `oneshot` before anything else can create that directory).

### self-install

The .NET tool's self-install (#252 phase 10). `self_install_orchestrator_cmd` (called by `oneshot`'s `main`) works out the wanted version (`_self_install_wanted_version`: the pin, the cached resolved version while it is younger than `_self_install_cache_minutes` (never when that is 0), or `_self_install_newest_version` from the flat container's index, which is then cached). When that version is not the one `current` names, it downloads the package, checks it against `_self_install_published_sha512` (the registration leaf's catalog entry), unpacks only the binary (`_self_install_extract_binary`) and runs `_self_install_check_binary` (`--version` and `--self-test`). It then moves the version into `ORCHESTRATOR_CMD_INSTALL_DIR`, renames a new `current` link over the old one, keeps the old target as `previous` and prunes the rest. It runs under its own `flock` on `install.lock`, so a run that finds the lock held skips. It always returns 0: each failure warns once with "keeping the installed tool" and records the version in `failed-version`, which is not downloaded again for `_self_install_failed_minutes` (the cache period, or 60 when the cache is off, so `oneshot`'s same-run retry with the cache off never downloads it twice, #2349). Afterwards it points `ORCHESTRATOR_CMD` at `current`'s binary unless the environment set it (`ORCHESTRATOR_CMD_FROM_ENVIRONMENT`, from `lib/globals`). `_self_install_feed_read` asks the installed tool to read the feed responses (`discovery feed-response-field --field newest-prerelease-version|newest-stable-version|catalog-entry-url|package-sha512`, #252), but only when the tool's own `--capabilities` lists that read. No binary, one that cannot run, one without the read, a refusal (exit 3), a failure or an answer the shell cannot read (the last two with a warning) falls back to three jq filters. They are the deliberate bootstrap reader: the self-install is how a missing or broken tool is replaced, so it must not depend on that tool, and the SHA-512, `--version` and `--self-test` checks are the trust boundary, not the parser.

`check_orchestrator_cmd_capabilities` (#2095) asks the self-installed binary for `--capabilities` when `ORCHESTRATOR_CMD` is that binary, and keeps the list in `ORCHESTRATOR_CMD_CAPABILITIES` (`ORCHESTRATOR_CMD_CHECKED=1`). `orchestrator_cmd_supports <verb> <command>` returns 0 when the binary was not checked or lists the command, 1 otherwise, and prints nothing; `oneshot` uses it to check for `run tick`. Tests are in `test/oneshot-self-install.bats`.

### systemd-units

The orchestrator's systemd units, written straight into the system unit directory. `setup-owner` sources it to install an owner's units and `teardown-owner` to name the units it removes, so both derive the unit name from the same `systemd_service_name`. It expects to run as root and never calls `sudo`; `write_unit_file` writes the file directly. `UNIT_DIR` (default `/etc/systemd/system`) is overridable so tests can write into a temporary directory, and the unit settings are environment-backed defaults: `ORCHESTRATOR_TIMER_INTERVAL` (`30sec`), `ORCHESTRATOR_TIMEOUT_START_SEC` (`7800`: the agent's 90 minutes plus the pre-check's 20 and a margin, #1785; units installed before that keep their old 6300 until `setup-owner` is run again), `ORCHESTRATOR_TIMEOUT_STOP_SEC` (`90`) and `ORCHESTRATOR_NOTIFY_TIMEOUT_START_SEC` (`60`).

`systemd_service_name <user> [owner_filter]` gives `credfeto-orchestrator-<user>[-<owner_filter>]`, each part checked by `validate_unit_name_part` (`^[a-zA-Z0-9][a-zA-Z0-9._-]*$`). `create_service_unit`, `create_failure_unit` and `create_timer_unit` write the three units (`validate_repo_dir` rejects an empty path or one with a newline; `get_owner_home` and `id -u` supply the absolute home and UID baked into the service). `install_systemd_units <user> <repo_dir> <owner_filter>` writes all three, then runs `systemctl daemon-reload`, `enable <name>.timer` and `start <name>.timer`, each with `|| die`. Tests: `test/systemd-units.bats`. Depends on: `core`.

Things that have caught us out in the unit text:

- Each unit body is one double-quoted bash string. Literal `"`, `$` and backticks inside it (including in comments) must be escaped, or they expand at install time or vanish. The tests grep for the exact resulting text.
- Ordering is tested: the `-+` `.local` heal must be the first `ExecStartPre` and the `+-` repository heal must precede the fetch. The two prefixes are deliberately textually different so greps cannot confuse them.
- Use absolute paths and values baked in at install time: `%h`, `%U` and `%u` resolve to root, the user that launched systemd.
- `ExecStop` fires at the end of every timer tick as well as at shutdown, and must name the container `orchestrator-<owner_filter>` (the GitHub owner, as the tool names it), not the Unix user.
- Do not add `KillMode=`, `StartLimitIntervalSec=` or `StartLimitBurst=` (the tests assert their absence), nor `PrivateTmp` or `NoNewPrivileges=yes` on the main unit; the strict settings belong only to the failure unit.
- Lock deletion in the merge step is age-gated (`-mmin +1`), because units sharing a checkout could otherwise delete a lock another run still holds.
- The repository path is unquoted in both `ExecStart=` lines, and systemd splits them on whitespace, so a path containing spaces would make the unit fail. The `ExecStartPre` lines do quote it.
- A re-run issues `daemon-reload`, `enable` and `start`, never `restart`.

## Adding to a module

- The tick's logic belongs in the tool (`src/`), not in `lib/`. Keep bash to what has to run before the tool can: the launcher and the host setup scripts.
- Sourcing a library must have no side effects: no function calls, no I/O, no `gh`, `git` or network calls. Only function definitions (and, in `globals`, declarations and default computation).
- Lint each library on its own with `shellcheck -s bash lib/<file>`, as the commit hook does; a variable only another file reads takes a `# shellcheck disable=SC2034  # read by lib/<file> after sourcing` comment. Lint the scripts with `shellcheck -x --check-sourced --source-path=SCRIPTDIR <script>`, and run `shellcheck test/*.bats` when you add or change a test.
- Test a library by sourcing it (or the script that sources it) in a bats test: `load test_helper`, then `setup_isolated_env` in `setup()` and `cleanup_stubs` in `teardown()`. `source_oneshot` sources `oneshot` (the guard skips `main`) and installs the tool stand-in (`test/tool_stub.bash`) as `ORCHESTRATOR_CMD`. Stub `gh`, `curl` and the like with `make_stub`, or redefine the function after sourcing.
- Mutation-check each new test: break the line the test is about, watch it fail, restore it. See the [development guide](README.md).
- A script copied alone into a container image cannot source `lib/`. Anything it shares with the libraries is written twice and needs a parity test: `test/secret-patterns.bats` checks the secret patterns `notify-unit-failure` carries.
