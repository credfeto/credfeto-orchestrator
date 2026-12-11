# Oneshot Prompt Instructions

[Back to Local Instructions Index](index.md)

> Load when: working on the `oneshot` script, or when considering whether to add new guidance for the orchestrator agent.

## Prompt Size Limits and Context Overflow

Claude Code enforces a hard context limit (`terminal_reason=blocking_limit`, surfaced as
"Prompt is too long"). This is NOT about the launch prompt - that is tiny - it is the whole
conversation (system prompt + generated CLAUDE.md + every tool result over many turns)
exceeding the model context window. The `oneshot` script is structured to prevent it:

1. **One phase per invocation (the real fix)** - every run is a FRESH session (there is no
   `--resume`). The generated CLAUDE.md instructs the agent to do exactly ONE workflow phase
   (setup / fix / a single `/code-review` round / a single `/security-review` round / finalize)
   and then STOP. Because a fresh session only ever holds one phase's worth of tool output, it
   cannot accumulate the 100+ turns that used to overflow the window. The orchestrator re-invokes
   the item on later ticks to advance through the remaining phases; all state that carries
   between phases lives in GitHub (branch, commits, PR comments, labels, Workflow board).

2. **`MAX_PROMPT_CHARS=100000`** - a pre-send sanity guard in `invoke_claude` that rejects the
   launch prompt if it somehow exceeds 100 000 characters. Generated prompts are well under 2 KB;
   this catches pathological cases only and is not the overflow defence.

3. **Runaway/idle guards** - a per-PR `<total> <idle>` invocation-guard file bounds re-invocation:
   `MAX_PR_TOTAL_INVOCATIONS` (computed in lib/globals from the four per-phase round budgets plus a
   flat headroom - see lib/globals for the current value) marks a non-converging PR Blocked; `MAX_PR_IDLE_INVOCATIONS`
   (default 5) parks a PR whose fingerprint stops changing. See `debugging.instructions.md` §5.

If a fresh single-phase session still hits `blocking_limit`, one phase is genuinely too large to
fit - a human must split the work (the `CLAUDE_CODE_BLOCKING_LIMIT_OVERRIDE` environment variable
can raise the limit at runtime as a stopgap).

## Where New Agent Rules Belong

**Do not extend `build_issue_prompt` or `build_pr_prompt` to add new guidance.**

Those functions produce a short, fixed bootstrap message (< 2 KB). They intentionally contain only the minimum needed to orient the agent to the specific work item - the issue/PR number, repo path, and a handful of GitHub CLI reminders. Adding rules here:

- inflates the prompt on every invocation, consuming context that the agent needs for actual work
- scatters governance rules across a shell script rather than a version-controlled instruction file
- makes the prompt harder to audit and maintain

**The correct place for new orchestrator rules is `cs-template`'s `ai/global/` or `ai/local/` instruction files**, specifically:

| What you want to add | File in cs-template |
| --- | --- |
| Agent role behaviour (what the Orchestrator/Code Writer/etc. does) | `ai/global/agent-roles.instructions.md` |
| Git workflow, branching, commit format | `ai/global/git.instructions.md` or `ai/global/git-commits.instructions.md` |
| Code quality, test, async, immutability | `ai/global/code-quality.instructions.md` |
| Error handling | `ai/global/error-handling.instructions.md` |
| Anything specific to this orchestrator repo | `ai/local/<category>.instructions.md` |

The agent reads `.ai-instructions` (which indexes those files) at the start of every session, so rules placed there are always loaded without consuming any of the bootstrap prompt budget.

Exception: the "don't ask mode" permission-denial rule (in the prompt templates in `src/Credfeto.Orchestrator.Prompts/Templates/`) is deliberately duplicated in the generated CLAUDE.md as well as in cs-template, because every container session reads that file directly and a session that misreads a denial as Bash being disabled stops before it acts on the instruction files.

## Prompt Content Guidelines

If something genuinely must be in the bootstrap prompt (e.g. a GitHub CLI quirk that must be stated before any tool call fires), keep it:

- **Specific** - one concrete instruction, not a policy essay
- **Actionable** - phrased as a command the agent can follow immediately
- **Non-duplicative** - if `agent-roles.instructions.md` already covers it, remove it from the prompt

Review `build_issue_prompt` and `build_pr_prompt` whenever adding a new rule. If an existing line is now covered by an instruction file, remove it from the prompt rather than leaving both.

## Dynamic Data in build_issue_claude_md and build_pr_claude_md

`build_issue_claude_md` and `build_pr_claude_md` embed **runtime data** that cannot live in instruction files because it is specific to the individual repo being processed:

| Data block | Source | Purpose |
| --- | --- | --- |
| Workflow board section (the status names in order and the `cfwf workflow-status --set`/`--check` commands for this item; never raw project, field or option IDs) | `_build_wf_section()` and `_board_set_clause()` - board presence from `discover_or_create_workflow_project` | Agent uses these to move the issue/PR through the Workflow board mid-session; every step that moves the board names its exact cfwf command |
| FIRST COMMAND rule of both PR flows (the `mcp__cfwf__pr_status` tool with this PR's real repository and number, and the rule that the `cfwf` CLI is limited to `workflow-status` and `issue plan-status`, with `cfwf-task-wait` to wait for a background Bash command, each as its own Bash call): the FIRST COMMAND section of the full flow, and step 1 of the dependency-PR variant, whose step 4 decides from that call's checks verdict instead of a separate `mcp__cfwf__pr_checks` | `_build_pr_first_command_rule()`, the one text both use - `REPO_FULL` and the item id | The agent's first move: one call gives it the PR's whole state, instead of a chain of reads |
| PRE-COMMIT RESULTS section of the full PR flow, after FIRST COMMAND (the head SHA; passed, or the failing hooks with up to `PRECHECK_SUMMARY_LINES` error lines each, or timed out / could not run; the log path `/workspace/tmp/pre-commit-check.log`; "re-run only the checks that cover your change") | `build_precheck_section` (kind `pr`), given to `build_pr_claude_md` as its 12th argument by `prepare_precheck_section` (lib/podman), from the non-agentic `pre-commit-check` run on the PR's head and its per-SHA cache | The agent starts knowing whether the head is clean and what is broken, instead of spending its own budget on a full check run |
| PRE-COMMIT BASELINE section of an approved-plan Issue session, before PHASE DISCIPLINE (main's SHA; "`pre-commit-check` passed on `main` at `<sha>` before this session. The baseline is clean, so don't run a baseline check; any failure after your change comes from your change.", or the hooks already failing on main listed as pre-existing failures) | `build_precheck_section` (kind `main`), given to `build_issue_claude_md` as its 9th argument, from the run on `origin/main`'s tip that every Issue in the repository shares | Replaces the agent-run pre-work baseline check, and stops the agent from mistaking main's failures for its own |

This is not policy - it is per-repo instance data that changes between runs. Do not move it to instruction files.

When `_WF_PROJECT_ID` is empty (project discovery failed or not configured), the templates' board section and board commands are left out and the agent skips all board updates silently.

## The .NET Port of the Builders

The prompt texts live in `src/Credfeto.Orchestrator.Prompts/Templates/*.md`, and the `lib/prompts` builders only hand their arguments to `credfeto-orchestrator prompt <kind>` (the bash heredocs and the `ORCHESTRATOR_DOTNET_PROMPTS` fallback were deleted in slice 71 of ~95 of #252). A wording change is made in the template, then `scripts/prompts/regenerate` rewrites the expected texts in `test/fixtures/prompts-parity.json`, `test/fixtures/prompts-pr-parity.json` and `test/fixtures/prompts-recorded-parity.json` with the tool built from the checkout; review the diff, since every changed fixture is a changed prompt. The .NET parity tests fail until the templates and the fixtures agree, and `scripts/prompts/regenerate --check` lists the fixtures that are out of date. A template keeps its first line, the markdownlint opt-out, and each value is a lower-case `{{placeholder}}`. `_build_plan_approval_instruction` stays in bash with the plan-approval gate, and a bats test fails if it differs from `PlanApprovalInstructionBoard.md` or `PlanApprovalInstructionComment.md`.

When no pre-check applies (it is off with `PRECHECK_TIMEOUT_MINUTES=0`, the clone is dirty, the PR is a dependency PR or BEHIND/DIRTY, or the Issue's plan is not approved), the pre-commit section is left out entirely and the CLAUDE.md is byte-for-byte what it was without the feature.
