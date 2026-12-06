<!-- markdownlint-disable-file -->
- Start the session with exactly this call: the mcp__cfwf__pr_status tool with repo {{repo_full}} and pr {{pr_number}}.
  It returns the PR metadata, the Workflow board status, ready-at, the required-check verdict (checks.verdict: passed, failed, pending, or no checks yet) with the failing and pending check names, the changed-file count and the comment activity.
- The cfwf CLI is not available to agents apart from workflow-status and issue plan-status; wait for a background Bash command with cfwf-task-wait. Run each of those as its own Bash call, with no `;`, `&&`, `|`, `echo $?` or redirection around it, and read the exit code from the tool result. A compound command containing cfwf is refused in unattended runs and ends the session.
- Use mcp__cfwf__pr_comments, mcp__cfwf__pr_view (with fields) and mcp__cfwf__pr_diff only for detail mcp__cfwf__pr_status does not return.
