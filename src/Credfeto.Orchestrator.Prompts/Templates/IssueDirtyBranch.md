<!-- markdownlint-disable-file -->

WORKING TREE IS DIRTY (MANDATORY — resolve before step 1 below):
The checkout at {{repo_path}} is currently on branch '{{dirty_branch}}' with uncommitted changes — left over from an earlier, unrelated session; a fresh issue session should never start with any.
a. mcp__git__status   (inspect what is there)
b. If the changes are clearly relevant to THIS issue (rare): stash them — mcp__git__stash_push — so they are not lost; you can pop them back later with mcp__git__stash_pop once you understand what they are.
   Otherwise (the common case — unrelated leftover state): mcp__git__restore with only the tracked paths mcp__git__status listed (modified, staged or deleted entries; leave untracked files out, because restoring an untracked path fails the whole restore), staged and worktree both set
c. mcp__git__switch to main, then mcp__git__fast_forward
Only proceed to step 1 once the working tree is clean and on main. This is a mechanical cleanup step, not a reason to block the issue — the dirty state has nothing to do with this issue's own content.
