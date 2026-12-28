# How fingerprinting works

## The simplest possible explanation

Imagine a GitHub Issue is a photograph. Every time the orchestrator looks at
an Issue, it doesn't remember the whole photo - that would be slow and
wasteful. Instead it takes a tiny, unique "fingerprint" of the photo: a short
code that changes if even one pixel changes, but stays exactly the same if
nothing changed at all.

Each time the orchestrator checks an Issue or Pull Request, it:

1. Takes a fresh fingerprint of what the Issue/PR looks like right now.
2. Compares it to the fingerprint it saved last time.
3. If they're the same: **nothing has changed**, so there's no point doing
   any work - it skips this item and moves on.
4. If they're different: **something changed**, so it wakes up the AI agent
   to go look at it and do the next bit of work, then saves the new
   fingerprint for next time.

This is why the orchestrator can check hundreds of Issues and PRs across
dozens of repositories every few minutes without actually running an AI
agent on every single one - most of them haven't changed since last time, so
they're skipped almost instantly.

## What actually makes the fingerprint

A fingerprint is a [SHA-256](https://en.wikipedia.org/wiki/SHA-2) hash - a
one-way scrambling function that turns any amount of text into a fixed-length
code. Feed it the same text twice, get the same code twice. Change one
character, get a totally different code.

The orchestrator builds the "text" it feeds into that scrambler out of the
parts of an Issue or PR that actually matter for deciding whether to act:

- **For an Issue**: its title, body, open/closed state, labels, comments (only
  from people the orchestrator trusts - see below), who it's assigned to, and
  its milestone. Since [#1204](https://github.com/credfeto/credfeto-orchestrator/issues/1204),
  it also includes whether the Issue's plan has been **Approved** on the
  repo's Workflow board.
- **For a Pull Request**: all of the above, plus draft status, the current
  commit, its target branch, code reviews, review requests, CI check results,
  and whether it's mergeable.

The code that does this is the orchestrator's .NET tool: since slice 127 of 128
of #252 its `run issue-path` and `run pr-path` compute the fingerprints
(`lib/fingerprints` now only names the per-PR state files). See
[fingerprinting.instructions.md](../ai/local/fingerprinting.instructions.md)
for the exact, currently-maintained list of what's included.

### Why only trusted comments?

If literally anyone's comment could change the fingerprint, a random stranger
leaving a comment on a public Issue could trigger the AI agent to spend time
and money re-checking it. So untrusted comments are filtered out before the
fingerprint is computed - only comments from people the repo actually trusts
count as "something changed".

## Where the saved fingerprint lives

After the orchestrator finishes looking at an Issue or PR, it writes the
fingerprint to a small file on disk, one file per item:

```text
${XDG_STATE_HOME:-~/.local/state}/orchestrator/<owner>/<repo>/Issue_<number>.fingerprint
${XDG_STATE_HOME:-~/.local/state}/orchestrator/<owner>/<repo>/PullRequest_<number>.fingerprint
```

Next time around, it reads that file back and compares.

## The tricky bit: the Workflow board isn't part of the Issue

Here's the thing that caused a real bug ([#1204](https://github.com/credfeto/credfeto-orchestrator/issues/1204)):
approving a plan happens on a *separate* GitHub object - the repo's
"Workflow" [GitHub Project board](https://docs.github.com/en/issues/planning-and-tracking-with-projects) -
not on the Issue itself. A human can flip an Issue's card from "Planning" to
"Approved" on that board without adding any comment or label to the Issue.

Before the fix, the fingerprint had no idea the board even existed. So:

1. The AI agent posts a plan and marks the Issue `Blocked`.
2. A human reviews it, sets the board to **Approved**, and removes `Blocked`.
3. The orchestrator notices the label change, computes a fresh fingerprint,
   and saves it.
4. From that point on, if nothing about the Issue's own title/body/labels/
   comments/etc. ever changes again, the fingerprint stays exactly the same
   forever - even though the board still says "Approved" and nobody has ever
   actually started the work.
5. The Issue sits there, silently skipped as "unchanged", potentially for
   days, looking exactly like a fresh, untouched Issue to a human glancing at
   it - because nothing about it *had* changed since the last check. The
   approval was real; the fingerprint just couldn't see it.

The fix: the fingerprint now also includes a `true`/`false` flag for "is this
item's plan Approved on the board right now". So the moment a human approves
it, that flag flips, the fingerprint changes, and the orchestrator notices
and acts - exactly once, then it goes quiet again until something else
changes.

This flag (`issue_plan_approved`) is deliberately an exact-match "on Approved
right now" edge-trigger, not "has this ever been approved" - it needs to flip
exactly once, at the moment of approval, so a later change to what it means
would be indistinguishable from every other in-place fingerprint change and
would need its own [version bump](#the-version-number-how-we-change-the-recipe-safely).
A separate, ordinal-aware read (the tool's `run issue-path`, `IssueBoardRead`)
answers "at or past Approved" for
callers that need that instead. It does not feed the fingerprint at all, so
introducing it required no schema version bump (#1321).

## The version number: how we change the recipe safely

The "recipe" for what goes into a fingerprint (the list above) can change
over time - like when the board-approval flag was added. But there's a
problem: if the recipe changes and a fingerprint that was saved under the
*old* recipe gets compared against one computed with the *new* recipe, are
they supposed to match or not? There's no way to tell just by looking at the
two hashes - they're just scrambled codes.

So every fingerprint now starts with a small version number, like `1:8f2a91…`.
Whenever the recipe changes, that number goes up by one. A saved fingerprint
starting with an old number will never match a freshly computed one starting
with a new number - no matter what the rest of the text says - which forces
*every* Issue and PR, across every repository, to be freshly re-checked
exactly once after the recipe changes.

This is deliberate: it means "we changed what counts as unchanged" is always
a clear, single-line decision (bump the number), not something that happens
by accident just because someone tidied up the code that builds the
fingerprint text. See
[fingerprinting.instructions.md](../ai/local/fingerprinting.instructions.md)
for the exact rule on when to bump it.

## When "unchanged" still isn't the end of the story

An unchanged fingerprint means the Issue's own GitHub-visible state hasn't moved - but that's
not quite the same as "nothing needs to happen." Four situations bypass the skip even when the
fingerprint matches, all checked immediately after the fingerprint comparison, before oneshot
gives up on the Issue for this tick. Since slice 126 of 128 of #252 the tool makes all four
decisions and their writes (`credfeto-orchestrator run issue-path`, called by `issue_path_for_item`
in `lib/github`):

- **An orphaned local checkout.** If the orchestrator's own local clone was left checked out on
  a branch that no longer exists on origin (the tool's orphaned-branch recovery) - most often
  because a human deleted a merged or abandoned branch - the checkout is reset to `main` and the
  Issue is re-run so a fresh session can pick up cleanly.
- **A stalled Issue branch on origin ([#1262](https://github.com/credfeto/credfeto-orchestrator/issues/1262)).**
  If an earlier agent session pushed a branch for this Issue (matching the `<type>/<issue>-<slug>`
  naming convention, with commits ahead of `main`) and then died before opening the draft pull
  request, the Issue's own fields never change again - the same blind spot that caused the
  board-approval bug above, but for "work is provably in flight" instead of "a human approved
  this." The tool detects the candidate branch from local git state
  alone (no extra network cost in the common case, since it's checked right after
  the orphaned-branch recovery, which already fetches whenever the checkout isn't already on
  `main`), then makes one open-pull-request lookup for that head branch - paid only when a
  candidate exists - to confirm no pull request
  already covers it, a check the bot-authorship-based stand-offs elsewhere can't make since they
  only ever see PRs the bot itself opened. Because this whole bypass only runs when the
  fingerprint is unchanged, the same resumable-branch check also re-runs unconditionally in the
  work block (the tool's `run work-prompts`) right before the agent's `CLAUDE.md` is generated - a session that changed the Issue
  (e.g. posted a comment) after pushing the branch and dying would otherwise reach that point with
  no memory of the earlier check. Either way, the generated `CLAUDE.md` tells the agent to check
  out and continue the existing branch instead of creating a duplicate one.
- **A plan-approved Issue with no branch at all yet ([#1264](https://github.com/credfeto/credfeto-orchestrator/issues/1264)).**
  Neither of the two checks above finds anything to resume from when an earlier invocation's only
  visible effect was a comment - e.g. a status update, or a correction like "Blocked will not
  clear itself automatically" - and never pushed a branch. Once that comment lands, the Issue's
  own fields stop changing forever, exactly like the board-approval bug above, but here the plan
  *is* approved and nothing resumable exists to detect. The tool
  re-invokes a plan-approved Issue up to `MAX_ISSUE_IDLE_INVOCATIONS` tries
  (mirroring the PR-side idle budget) instead of skipping forever; once that budget is exhausted
  with still no PR opened, the Issue is marked `Blocked` for a human rather than silently
  re-attempted every tick indefinitely.
- **An Issue with no plan ever posted at all ([#1427](https://github.com/credfeto/credfeto-orchestrator/issues/1427)).**
  Distinct from the case above: here there is no plan to be approved or not, e.g. the agent was
  Blocked by an environment failure before planning ever started, and a human later unblocked it.
  The tool treats this the same as a plan-approved Issue for the idle
  budget, re-invoking it to actually produce a plan; once that budget is exhausted with still no
  plan posted, it is marked `Blocked` with a reason saying so. The one
  remaining silent case is a plan that *was* posted and is awaiting a human decision: that is the
  correct, silent "waiting on a human" behaviour, unchanged, and self-heals separately if the
  agent forgot to apply `Blocked` for it.

### Version history

Individual fields (comments, reviews, assignees, and so on) were added to the fingerprint
piecemeal over many earlier PRs before explicit versioning existed at all, so there is no
per-field version attribution for anything that predates version 1 below; version 1 simply
means "the schema as it stood the moment versioning began."

| Version | What changed | Introduced in |
| --- | --- | --- |
| 1 | Introduced `FINGERPRINT_SCHEMA_VERSION` itself, prepended to every fingerprint from this point on. Also added to the Issue fingerprint: `plan_approved` (whether the Issue's card on the Workflow board currently reads "Approved"), because a plan approved purely via the board was otherwise invisible to the fingerprint forever. | #1204 |
| 2 | Added to the PR fingerprint's status-check-rollup canonicalization: a `.state` fallback for legacy StatusContext checks (e.g. Codecov-style commit statuses) that have neither `.conclusion` nor `.status`, which previously all canonicalized to the same `none:<name>` regardless of their real result. | #1210 |

See [fingerprinting.instructions.md](../ai/local/fingerprinting.instructions.md#what-gets-hashed)
for the full current field list this version number applies to.

## Summary

| Question | Answer |
| --- | --- |
| What is a fingerprint? | A short code that changes only if the Issue/PR's important details change. |
| Why have one? | So the orchestrator can skip work on things that haven't changed, instead of re-checking everything, every time. |
| Where's it stored? | One small file per Issue/PR under `${XDG_STATE_HOME:-~/.local/state}/orchestrator/<owner>/<repo>/`. |
| What's in it? | Title, body, state, labels, trusted comments, assignees, milestone (+ reviews/CI/mergeability for PRs) - and now, board approval status for Issues. |
| What's the version number for? | A safety switch so changing the recipe always forces a fresh, deliberate re-check everywhere, instead of maybe silently doing nothing. |
