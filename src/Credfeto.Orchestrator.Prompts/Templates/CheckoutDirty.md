<!-- markdownlint-disable-file -->
1. The working tree is on branch '{{dirty_branch}}' with uncommitted changes — clean up before checking out the PR branch:
   a. mcp__git__status   (inspect what is there)
   b. If changes belong to this PR: mcp__git__stash_push, then mcp__git__switch to {{branch_name}}, then mcp__git__stash_pop
      Otherwise: mcp__git__restore with only the tracked paths mcp__git__status listed (modified, staged or deleted entries; leave untracked files out, because restoring an untracked path fails the whole restore), staged and worktree both set, then mcp__git__switch to {{branch_name}}
