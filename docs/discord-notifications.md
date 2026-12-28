# How Discord notifications work

## The simplest possible explanation

The orchestrator runs unattended, often overnight, with nobody watching a terminal. Discord
notifications are how it says "hey, something you'd want to know about just happened" without
anyone needing to be actively watching. A message gets posted to a configured Discord webhook
URL whenever something notable happens - starting real work, finding nothing to do, running low
on disk space, or hitting an error a human should know about.

## What triggers a notification, and how repeats are suppressed

There is no single shared dedup mechanism - each notification type has its own suppression
rule, matched to what actually makes sense for that alert:

| Event | Notified when | Repeat suppression |
| --- | --- | --- |
| Work started/resumed | An agent invocation is about to begin on an Issue or Pull Request. Sub-status is enriched with round-progress detail for the four bounded-loop phases (Simplify/code-review/security-review/coverage - e.g. "AI Review (round 2 of 15)", or "AI Coverage (round 2 of 6, .NET 82%, Node 91%)"), Priority reflects the priorities feed's own numeric rank rather than an approximation from labels, a Progress field reads "Running", and an Overall field shows the item's total invocation count against its cap (#1375). | None - fires every time, every tick, same as before #1375. |
| Item observed waiting | A PR is skipped this tick because a required CI check is still pending, or because it's "settled" (auto-merge armed, nothing failed/pending) but stuck on `reviewDecision: REVIEW_REQUIRED` (#1375). Same embed shape as work started/resumed, but Progress reads "Waiting on CI" or "Waiting on human review" and the colour is grey rather than green/gold. Distinct from the dedicated "PR needs approval" alert below - both can fire for the same PR. | Content-hash latch (substatus+progress+priority) - silent on every tick nothing about that content has changed, sent again immediately the moment it does. Not time-based: unlike the rolling-window alerts below, a PR can sit "Waiting on CI" for hours without a heartbeat repeat. |
| No work found | An entire tick found nothing actionable to do. The embed title carries the same count breakdown as before (how many were unchanged, blocked, already-active, not-open, errored, or standing off for a human); the embed description now also lists every skipped item individually - `<Type> #<id> in <repo>` as a link to the Issue/PR, followed by the same status text already used in the run's own log for that item (see [oneshot.md](oneshot.md)). The per-item list is truncated (with a stated count of how many more were dropped) if it would otherwise exceed Discord's embed-description size limit. | At most one per hour per owner, but only while the content (title and item breakdown) stays identical - any change is always sent immediately regardless of timing. |
| Low disk space | Available disk space drops below a configured threshold before launching a container. | At most one per hour, per owner. |
| Slow image pull (#1400) | A `podman pull` of `ORCHESTRATOR_IMAGE` takes longer than `PULL_DURATION_THRESHOLD_MULTIPLIER` times the owner's own rolling median pull duration (last `PULL_DURATION_HISTORY_SIZE` successful pulls). Skipped entirely until at least `PULL_DURATION_MIN_SAMPLES` pulls have been recorded for that owner; there is no fixed "normal" duration, since it legitimately varies with how many image layers actually changed. | At most one per hour, per owner. |
| Priorities API unreachable | The priorities feed itself could not be reached after retrying (see [oneshot.md](oneshot.md)) - distinct from the feed answering with something that failed to parse, which is not treated as a connectivity problem. | At most one per hour, shared across all owners (see below). |
| Item blocked | An Issue or Pull Request was just marked `Blocked` (see [github-integration.md](github-integration.md)). | Once per "blocked spell" - silent on every subsequent tick the item stays blocked, then re-armed the moment the item is next observed open and un-blocked. Not time-based at all. |
| Blocked Issue re-planning (#1718) | A `Blocked` Issue in `Not Started` or `Planning` with no `## Implementation Plan` comment is re-invoked with the planning prompt instead of skipped (see [oneshot.md](oneshot.md)). The embed names the Issue and links to it. | Once per "blocked spell", through the Issue's `.blocked-replan` marker: the recovery itself runs at most once per spell, so this alert does too. Re-armed when the Issue is next observed un-blocked. |
| PR needs approval | A Pull Request is "settled" (auto-merge armed, nothing failed/pending) but GitHub's `reviewDecision` is `REVIEW_REQUIRED` - it cannot merge purely because no approving review exists, whether one was dismissed by a later force-push or never requested at all. | At most one per hour, per repo-and-PR (not per owner, so the same PR number in two different repos never suppresses each other's alert). |
| Self-update stale | Only when systemd-invoked (gated on `ORCHESTRATOR_SELF_UPDATE_MANAGED`, a variable the service unit `lib/systemd-units` generates declares explicitly - not systemd's generic `INVOCATION_ID`, which would also wrongly catch a manual shell descended from an unrelated systemd session - so `loop` and manual runs are unaffected): the checkout's own `HEAD` is behind `origin/main` - the systemd unit's self-update `ExecStartPre` steps did not converge. In a run re-run from a worktree of the self-installed tool's commit (#2253) it is still the checkout that is checked, not that worktree, which is behind `origin/main` on purpose (a stalled/unreachable remote is tolerated by design, but a permanently wedged merge, e.g. a stale git lock left by a killed process, previously had nothing surfacing it). The run refuses to continue this tick and exits non-zero, so `systemctl`/`journalctl` also show the unit as failed. | At most one per hour, per owner. |
| Workflow board conversion failed (#1519) | Converting a repository's Workflow board to the built-in Status field was refused at some step (see [workflow-board.md](workflow-board.md)). The embed names the repository and the step; the repository is skipped until the conversion succeeds, and its Workflow Status field is kept. | At most one per hour, per repository. |
| Claude error | The agent session itself returned an application-level error. | None - fires every time, every tick. |
| Rate limited | The Claude API rate-limited the current owner; work pauses until the reported reset time. | None - fires every time, every tick. |
| Permission denials | A session's result lists one or more denied tool calls (`permission_denials`). The embed lists each denied call. | At most one per hour, per repository. |
| Session stalled | A session stalled: its final message says it stopped because a tool (usually Bash) was denied or disabled, on an Issue or a PR whatever progress it made; or it hit at least one denial and its PR made no progress (the branch that charges the idle budget). Issues have no per-session progress check, so for them only the first case applies. The embed carries the repository, a link to the item, the denial count, the denied command *names* (the program each denied Bash command runs, after skipping leading `NAME=value` assignments and wrapper words such as `env` or `sudo` together with their options (and the value of an option such as `sudo -u`), basename only; or the tool name for any other tool; `(other)` for anything that is not a plain short name; never arguments, values or paths) and the first 240 characters of the session's final message, after every secret form the tool redacts (`SecretRedaction`) is replaced by a marker naming its kind (for example `[REDACTED-GH-TOKEN]`, or `Bearer [REDACTED]`) and then GitHub tokens, long hex or token-like runs (shown as `[token]`) and anything containing a `/`, such as a path or URL (shown as `[path]`), are masked. Errored sessions are judged on the first case only, before the run dies; a session cut off by the agent timeout has no result to judge, so it is recorded in the per-day file but never alerted. | At most one per hour, **per item**, under its own key, so a permission-denials alert elsewhere in the same repository never swallows it. |
| Daily session digest | The first tick of a new day, per owner, sends the digest for the day before: sessions, denials and stalled sessions (each with the change against the day before, or "no record" when that day has no file), sessions that quit after a tool denial, per-repository totals and the five most often denied command names. Built from the per-day `session-denials.YYYY-MM-DD` files (see [oneshot.md](development/scripts/oneshot.md)). There is no timer of its own: whichever tick first sees the new day sends it, including a tick with no work. When the host was down across one or more midnights, the first tick back sends one digest for each day not yet reported, oldest first, each compared with the day before it, reaching back at most `SESSION_DENIALS_RETENTION_DAYS` (30) days; with no marker yet (a fresh install) only yesterday is due. Nothing is sent for a day when neither it nor the day before has a file (an owner with no sessions for two days). A run with no `--owner` sends one digest for each owner directory that holds a `session-denials` file. | Once per day, per owner: the `last-digest-sent` marker moves past a day only once that day's post succeeds (or no webhook is configured, or there was nothing to send), so a failed post stops the catch-up there and retries on the next tick, and no day is sent twice. A per-owner digest lock stops an `--owner` run and a no-owner run overlapping on the same owner from both sending it. |
| Image pull failed (#1400) | A `podman pull` of `ORCHESTRATOR_IMAGE` fails outright with no cached local image to fall back to. Distinct from "Claude error": the two used to share the same misleadingly-titled alert, which read "Claude Error" for a registry/pull failure that has nothing to do with Claude itself erroring. | None: fires every time, every tick; the caller dies immediately after, so this is already self-limiting the same way Claude error/rate limited are. |

Four different suppression shapes are in play, not one universal rule:

1. **No suppression** (work started, Claude error, rate limited, image pull failed): these are
   expected to be rare or already self-limiting (a rate limit, once hit, stops further work, and
   further alerts, until it clears; a pull failure kills the run immediately after), so nothing
   extra is layered on top.
2. **A rolling one-hour window** (low disk space, slow image pull, priorities unreachable, Workflow board conversion failed, PR
   needs approval, self-update stale, permission denials, session stalled, and no-work *when the content is unchanged*): a small
   state file records the last time this alert actually sent, and a repeat within the hour is
   dropped. The no-work alert compares a hash of its title and item breakdown rather than the raw
   text, since the breakdown can now be long and multi-line.
3. **A persistent latch** (item blocked; Blocked Issue re-planning; item observed waiting, since #1375) - not time-based at
   all: exactly one notification per *episode* the underlying condition holds, however long that
   episode lasts. Item blocked re-arms only when the item is later seen open and un-blocked again;
   item observed waiting re-arms the moment its content (substatus, progress reason, or priority)
   actually changes - including simply advancing to a later round of the same phase, since that
   changes the enriched substatus text too.
4. **Once per calendar day** (daily session digest): a per-owner marker holds the date the last
   digest went out, and a digest is only sent when that date is older than today: one per day
   from that date up to and including yesterday, moving the marker after each.

For the rolling-window alerts, whether a **failed** attempt to reach Discord counts as "sent"
differs by alert, and this is a real, known gap rather than a settled guarantee: low disk space,
priorities-unreachable, board-conversion-failed, PR-needs-approval, self-update-stale, permission-denials and session-stalled all use a shared helper that
only records the send after a *successful* POST, so a Discord outage at the exact moment any of
them fires means the next tick retries immediately. The no-work and item-blocked alerts do
**not** have this protection - both
write their state/marker file unconditionally, even when the `curl` call itself failed - so a
Discord outage at the exact moment either of those fires can silently suppress the next
occurrence for up to an hour (no-work) or for the rest of that blocked episode (item-blocked).

The board-conversion alert is deduplicated **per repository**, since each board fails or converts on its own. Some alerts are deduplicated **per owner** (disk space and slow image pulls are each a genuinely
separate concern for each machine/owner running the orchestrator); the priorities-unreachable
alert instead uses a **single shared key** across all owners (the priorities API is one global
endpoint everyone shares: if it goes down, every owner running concurrently would otherwise
flood the same channel with one identical alert each, right when the channel's signal-to-noise
matters most).

## Routing specific categories to their own webhook (#1456)

By default every notification goes to the single webhook configured in `DISCORD_WEBHOOK_URL`
(the internal variable `load_env_config` sets from `.env`'s own `DISCORD_WEBHOOK` key). Four
categories can each be routed to their own separate webhook instead, so (for example) "Blocked"
alerts land in a different channel than everything else. As with the base pair, set the `.env`
key without the `_URL` infix; `load_env_config` sets the matching internal variable
the tool actually reads:

| Category | `.env` key | Internal variable | Covers |
| --- | --- | --- | --- |
| Blocked | `DISCORD_WEBHOOK_BLOCKED` | `DISCORD_WEBHOOK_URL_BLOCKED` | Item blocked, Blocked Issue re-planning (when the two below are unset) |
| Blocked issue | `DISCORD_WEBHOOK_BLOCKED_ISSUE` | `DISCORD_WEBHOOK_URL_BLOCKED_ISSUE` | A blocked Issue, Blocked Issue re-planning (#2167) |
| Blocked pull request | `DISCORD_WEBHOOK_BLOCKED_PR` | `DISCORD_WEBHOOK_URL_BLOCKED_PR` | A blocked pull request (#2167) |
| Awaiting Approval | `DISCORD_WEBHOOK_AWAITING_APPROVAL` | `DISCORD_WEBHOOK_URL_AWAITING_APPROVAL` | PR needs approval |
| Permissions | `DISCORD_WEBHOOK_PERMISSIONS` | `DISCORD_WEBHOOK_URL_PERMISSIONS` | A run denying one or more tool calls (parsed from Claude Code's own `permission_denials`), a stalled session, and the daily session digest |
| Slow image pull | `DISCORD_WEBHOOK_SLOW_PULL` | `DISCORD_WEBHOOK_URL_SLOW_PULL` | Slow image pull |

Each is opt-in and independent: set none, some, or all of them. A blocked Issue tries
`DISCORD_WEBHOOK_URL_BLOCKED_ISSUE` and a blocked pull request `DISCORD_WEBHOOK_URL_BLOCKED_PR` first, then
both fall back to `DISCORD_WEBHOOK_URL_BLOCKED`, then to `DISCORD_WEBHOOK_URL`, so a setup with only
`DISCORD_WEBHOOK_BLOCKED` routes both exactly as before. Whichever category vars are left
unset (or empty) fall back to `DISCORD_WEBHOOK_URL`, so this is fully backward compatible with a
single-webhook setup: nothing changes for a deployment that only ever configured
`DISCORD_WEBHOOK_URL`. Every other notification category (work started/resumed, item observed
waiting, no work found, low disk space, priorities API unreachable, self-update stale, Claude
error, rate limited, image pull failed) always uses `DISCORD_WEBHOOK_URL` directly and is not
affected by these four vars.

## Sending to more than one webhook (#2167)

Every webhook variable above, including `DISCORD_WEBHOOK` itself, can hold a whitespace-separated list of
URLs instead of one, for example to send each notification to Discord and to a monitoring agent's inbound
webhook:

```text
DISCORD_WEBHOOK="https://discord.com/api/webhooks/1/abc https://agent.example.com/hooks/xyz"
```

Quote the value when it holds more than one URL. A single URL is a one-item list, so an existing `.env` needs
no change. Each notification is posted with the identical payload to every URL in turn, each with its own
5-second timeout; a failure on one target is logged as `Discord webhook notification failed (target N of M)`
and doesn't stop the others. URLs are never logged, because a webhook URL carries its own token. Dedup markers
are per message, not per target: a message counts as sent, and its marker is recorded, when at least one
target accepted it. `notify-unit-failure` reads `DISCORD_WEBHOOK` the same way, and refuses the whole list if
any entry isn't an `https://` URL.

## Assumptions

- `DISCORD_WEBHOOK_URL` is optional - every notification function checks for it first and
  silently does nothing at all if it isn't configured, rather than failing the run.
- The four category-specific webhook vars above are likewise optional, checked before falling
  back to `DISCORD_WEBHOOK_URL`: a category alert is silent only when both its own var and
  `DISCORD_WEBHOOK_URL` are unset/empty.
- A failed Discord POST is logged as a warning but never allowed to fail (or even delay) the
  actual work the orchestrator was doing - a notification is a nice-to-have on top of the real
  job, never a dependency of it.
- One hour is an acceptable dedup window for the alerts that use a rolling window; nothing here
  supports a different window per alert kind.
- The alerts with no suppression at all (work started, Claude error, rate limited, image pull
  failed) are assumed to fire rarely enough in practice that flooding isn't a real concern; this
  hasn't been true in every historical incident (a persistently erroring agent could, in
  principle, alert every single tick), so treat this as a known trade-off, not a guarantee.
- "Normal" pull duration is calculated dynamically per owner (the median of that owner's last
  `PULL_DURATION_HISTORY_SIZE` successful pulls) rather than a fixed constant, since pull time
  legitimately varies with how many layers actually changed upstream; a fixed threshold multiplier
  (`PULL_DURATION_THRESHOLD_MULTIPLIER`) and minimum sample count (`PULL_DURATION_MIN_SAMPLES`)
  are still hardcoded starting defaults, open to adjustment.
