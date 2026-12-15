<!-- markdownlint-disable-file -->
1. The working tree is on branch '{{dirty_branch}}' with uncommitted changes AND the PR is {{merge_state}} — resolve both before any other work:
   a. mcp__git__status   (inspect what is there)
   b. If changes belong to this PR: mcp__git__stash_push, then mcp__git__switch to {{branch_name}}, then mcp__git__stash_pop
      Otherwise: mcp__git__restore with only the tracked paths mcp__git__status listed (modified, staged or deleted entries; leave untracked files out, because restoring an untracked path fails the whole restore), staged and worktree both set, then mcp__git__switch to {{branch_name}}
   c. mcp__git__fast_forward, then mcp__git__rebase_on_main
      origin/{{branch_name}} is the PR's head on GitHub, which mcp__git__fast_forward fetches. The local branch can be older than it (this tree was left dirty, so it was not updated), and others may have pushed to the PR since: fast-forwarding to origin/{{branch_name}} first brings their commits in, so the push below does not throw them away. If it cannot fast-forward, post the details as a PR comment and stop. Never rebase onto origin/main or force-push without that step.
      CHANGELOG.md conflicts: keep entries from both sides. COVERAGE.md conflicts: take origin/main's copy (mcp__git__restore with paths [COVERAGE.md], source origin/main, and staged and worktree both true), continue the rebase, and once the build/tests pass have Code Tester re-measure coverage (the main session has no build or coverage tools, so never run test or coverage commands yourself) and commit a fresh COVERAGE.md from its figures as part of this same rebase work. Any other conflict: post the details as a PR comment and stop. {{rebase_continue_rule}}
   d. mcp__git__push with force_with_lease set
