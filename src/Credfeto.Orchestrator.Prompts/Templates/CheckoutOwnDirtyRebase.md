<!-- markdownlint-disable-file -->
1. The working tree is on this PR's own branch '{{dirty_branch}}' with uncommitted changes AND the PR is {{merge_state}}. The changes are very likely unfinished work on this PR from an earlier session: do NOT discard them (never use mcp__git__restore to discard them; the COVERAGE.md conflict step below is the only restore allowed here):
   a. mcp__git__status   (inspect what is there)
   b. mcp__git__diff with base unstaged     (review the uncommitted changes)
   c. mcp__git__stash_push
      Before every "stop" below, until step f, put this work back: mcp__git__rebase_abort if a rebase is in progress, then mcp__git__stash_pop, so the PR's unfinished work is never left in a stash that no later cycle pops.
   d. mcp__git__fast_forward, then mcp__git__rebase_on_main
      origin/{{dirty_branch}} is the PR's head on GitHub, which mcp__git__fast_forward fetches. The local branch can be older than it (this tree was left dirty, so it was not updated), and others may have pushed to the PR since: fast-forwarding to origin/{{dirty_branch}} first brings their commits in, so the push below does not throw them away. If it cannot fast-forward, post the details as a PR comment and stop. Never rebase onto origin/main or force-push without that step.
      CHANGELOG.md conflicts: keep entries from both sides. COVERAGE.md conflicts: take origin/main's copy (mcp__git__restore with paths [COVERAGE.md], source origin/main, and staged and worktree both true), continue the rebase, and once the build/tests pass have Code Tester re-measure coverage (the main session has no build or coverage tools, so never run test or coverage commands yourself) and commit a fresh COVERAGE.md from its figures as part of this same rebase work. Any other conflict: post the details as a PR comment and stop. {{rebase_continue_rule}}
   e. mcp__git__push with force_with_lease set
   f. mcp__git__stash_pop, so the next cycle finds the work and finishes it in PHASE C. If the pop conflicts, leave the stash in place (it is not lost) and say so in your status comment.
