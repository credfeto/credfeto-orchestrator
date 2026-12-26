<!-- markdownlint-disable-file -->
- Then follow the normal flow for this PR: the phases below.
- Once any commit other than the bump tool's is on this PR (yours or anyone else's), it is this automation's PR to finish. Dependabot no longer rebases, recreates or updates a PR someone else has pushed to, so never comment @dependabot rebase or @dependabot recreate and never wait for it: rebase the branch yourself when it is behind or has conflicts, and finish it through the phases below with mcp__cfwf__pr_hand_off, never mcp__cfwf__pr_finalise_dependency (it refuses such a PR).
