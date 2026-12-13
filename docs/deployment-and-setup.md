# How deployment and setup work

## The simplest possible explanation

The orchestrator doesn't run as one single shared program watching every repository. Instead,
each GitHub account it works on behalf of (an "owner" — e.g. `credfeto`, `funfair-tech`) gets its
own completely separate Linux user account on the host machine, with its own checkout of this
repository and its own timer that runs `oneshot --owner <that-owner>` on a fixed schedule. This
document covers the scripts that set all of that up.

## The scripts, and what each one does

| Script | What it does |
| --- | --- |
| `setup-owner` | Run as root (e.g. `sudo ./setup-owner --owner <name>`). Provisions a new Linux system user for an owner: creates the account, clones this repository into its home directory, copies in the credentials staged by the invoking admin (see below), and — as its very last step — installs a systemd **system-level** service and timer (not a user unit — it must keep running even when nobody is logged in) via `lib/systemd-units`, which runs `oneshot --owner <name>` on a fixed interval as the owner, with a startup timeout so a single network hang can never silently stop the timer from ever firing again. Re-run it to change the timer's settings (e.g. `ORCHESTRATOR_TIMER_INTERVAL`). Re-run it too after an update that changes the units: the unit text is written only here. Before each run the service fast-forwards its checkout with `self-update` to the commit the self-installed .NET tool was built from, or to `origin/main` when there is none to follow, so the shell never runs ahead of the tool (#2253); `ORCHESTRATOR_SELF_UPDATE_FOLLOW_TOOL=0` in a unit drop-in makes it follow `origin/main` instead. Idempotent — safe to re-run; already-done steps are skipped. |
| `teardown-owner` | Run as root. Reverses the unit installation for an owner: stops and disables the timer, then removes the systemd service, timer and failure units and the owner's polkit rule. Leaves the user account, home directory and checkout in place. |
| `create-project` | Provisions the "Workflow" GitHub Project (v2) board for a specific repository (see [workflow-board.md](workflow-board.md)) — must be run by the repository owner personally, since a bot account cannot create a Project under a personal GitHub account. Idempotent; seeds the board with every existing open Issue/PR only on first creation. |
| `install-claude-hooks` | Installs `development-full`'s baked-in Claude Code guardrails onto the *host*, so the same hooks (e.g. the ones that block dangerous git commands) can be exercised interactively outside a container too. The managed settings, hooks and hook data files are installed root-owned under `/etc/claude-code/` with `sudo` (the agent cannot change them, so a hook edit takes effect only when the script is run again), and the preference settings are copied to `~/.claude/settings.json`. It ignores any arguments; the host's `/etc/claude-code/hooks/allowed-dirs.local` (allowed directory roots) is maintained by hand, and the script warns when it is missing. It also installs `/etc/claude-code/managed-mcp.json`, the shipped `cfwf`, `kb`, `build-dotnet`, `build-node`, `build-python`, `changelog`, `git` and `codegraph` MCP servers merged with your own MCP servers from `~/.claude.json` (leaving out duplicates of any shipped `http` server, such as `cfwf` or `kb`, other than an entry with that server's own name and definition, which is the same server, and warning when a left-out duplicate itself holds a secret-shaped value so it can be rotated, and any server with a literal header or env secret, a url carrying userinfo or a query string, or credential-like command or args, which it names), the `cfwf-mcp-headers` helper that supplies `cfwf`'s token, and the `kb-mcp-headers` helper that supplies the `kb` knowledge-base server's token from `KB_MCP_TOKEN` or a mode-`600` `${XDG_CONFIG_HOME:-$HOME/.config}/kb-mcp/token` file (it prints a one-line note when neither exists, a different one-line note when the token file exists but is not a regular file you own with mode 0600, and never stores the token itself), and the `build-dotnet-mcp`, `build-node-mcp`, `build-python-mcp`, `changelog-mcp` and `git-mcp` wrappers, with the `dotnet-tool-mcp-launcher` they share, that start the `build-dotnet`, `build-node`, `build-python`, `changelog` and `git` servers for whichever user runs Claude Code. Re-run it after adding an MCP server. It no longer installs the `cfwf` CLI, and removes one an earlier version left in `/usr/local/bin` (via `sudo` if needed), since hosts use the `cfwf` MCP server; it also refuses to run if a tool the hooks depend on is missing. |

Setting up CodeGraph, the code knowledge graph the agent container uses, on a workstation means
installing the pinned CLI, running `codegraph install`, and re-running `install-claude-hooks`
after the agent image includes it. The steps and their rollback are in
[codegraph.md](codegraph.md#developer-workstations).

## Onboarding a new owner, roughly in order

1. **Before running anything as the new owner**: stage that owner's credentials in the
   *invoking admin's own* config directory — `setup-owner` copies them from here, it does not
   collect them interactively. This means, as the admin: `gh auth login`, a
   `~/.config/orchestrator/.env` with `GIT_USER_NAME`/`GIT_USER_EMAIL`/`GIT_SIGNING_KEY`/
   `DISCORD_WEBHOOK`, and a `~/.config/orchestrator/tokens/<owner-name>` file (mode `600`)
   holding that owner's Claude OAuth token. `setup-owner` refuses to proceed at all — before
   touching the system — if any of these are missing. `.env` can optionally also set
   `DISCORD_WEBHOOK_BLOCKED`/`DISCORD_WEBHOOK_BLOCKED_ISSUE`/`DISCORD_WEBHOOK_BLOCKED_PR`/
   `DISCORD_WEBHOOK_AWAITING_APPROVAL`/`DISCORD_WEBHOOK_PERMISSIONS`/`DISCORD_WEBHOOK_SLOW_PULL` (each may be a
   whitespace-separated list of URLs) to route those specific alert categories to their own webhook
   instead of `DISCORD_WEBHOOK` — see [discord-notifications.md](discord-notifications.md);
   `setup-owner` does not require any of these. It can also set `KB_MCP_TOKEN`, the bearer
   token for the agent container's `kb` knowledge-base MCP server, which `oneshot` passes into
   each container as a Podman secret; without it, sessions start with `kb` failing to connect. A
   malformed value is ignored with a warning that names the key but never prints the value.
   `.env` can also set `ORCHESTRATOR_SKIP_REPOS`, a list of `owner/name` repositories separated by
   spaces or commas, whose issues and pull requests the orchestrator then leaves alone entirely
   (#2137); for example `ORCHESTRATOR_SKIP_REPOS=credfeto/credfeto-orchestrator`.
2. Run `sudo ./setup-owner --owner <name>`. This creates the Linux account, clones the
   repository into it, copies the staged credentials in, **and installs the timer itself** —
   there is no separate timer-install step.
3. For each repository that owner works on: run `create-project --repo <owner>/<repo>` once, as
   the human repository owner (not the bot), so the Workflow board (and its plan-approval gate)
   exists before the orchestrator starts picking up real work there. A repository without a
   board still works — see [workflow-board.md](workflow-board.md) for the comment-based
   fallback — but loses the visible one-column approval gate. `create-project` needs `gh`, `jq`
   and the .NET tool, which reads the board: it uses `ORCHESTRATOR_CMD` when set, else the binary
   `oneshot`'s self-install keeps under `${XDG_STATE_HOME:-~/.local/state}/orchestrator/bin/current/`,
   else `credfeto-orchestrator` on the `PATH` (the `Credfeto.Orchestrator.Cmd` dotnet tool),
   and it stops before touching GitHub when the tool is missing or too old to list its board reads.

## Assumptions

- Every script here is safe to re-run: whatever's already correctly set up is detected and
  skipped, so re-running after a partial failure (or just to pick up a config change) never
  duplicates or corrupts existing state.
- `systemd` (with system-level, not user-level, units) is the process supervisor on the host —
  nothing here supports a different init system.
- Only the actual repository owner's own GitHub credentials can create a Project under their
  personal account; the bot account is expected to have write access to an *existing* project
  (granted by `create-project`), never to create one itself.
