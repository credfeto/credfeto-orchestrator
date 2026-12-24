<!-- markdownlint-disable-file -->
1. The PR is {{merge_state}} - check out the branch and rebase immediately before any other work:
   mcp__git__switch to {{branch_name}}
   mcp__git__fast_forward, then mcp__git__rebase_on_main
   {{rebase_conflict_rule}} {{rebase_continue_rule}}
   mcp__git__push with force_with_lease set
