<!-- markdownlint-disable-file -->
1. The PR is {{merge_state}} — check out the branch and rebase immediately before any other work:
   mcp__git__switch to {{branch_name}}
   mcp__git__fast_forward, then mcp__git__rebase_on_main
   CHANGELOG.md conflicts: keep entries from both sides. COVERAGE.md conflicts: take origin/main's copy (mcp__git__restore with paths [COVERAGE.md], source origin/main, and staged and worktree both true), continue the rebase, and once the build/tests pass have Code Tester re-measure coverage (the main session has no build or coverage tools, so never run test or coverage commands yourself) and commit a fresh COVERAGE.md from its figures as part of this same rebase work. Any other conflict: post the details as a PR comment and stop. {{rebase_continue_rule}}
   mcp__git__push with force_with_lease set
