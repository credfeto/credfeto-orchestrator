# cfwf

What is left of the Credfeto WorkFlow command line: two commands the cfwf MCP server has no tool for yet.

Back to the [development guide](../README.md).

## Purpose

Agents do every GitHub operation through the cfwf MCP server's `mcp__cfwf__*` tools. The command line that came before them is gone, apart from two commands the unattended flows cannot run without until the MCP server has a tool for each:

- `workflow-status`, which moves an issue or pull request on its Workflow board and reads its status back. The MCP setter is denied to agents because it can move an item past the human gate (credfeto/credfeto-workflow-mcp#210).
- `issue plan-status`, which reads an issue's plan and the comments after it and, with `--approval`, whether a human has signed the plan off (credfeto/credfeto-workflow-mcp#211).

Once those two tools ship, a follow-up removes this script. Waiting for a background Bash command is [cfwf-task-wait](cfwf-task-wait.md), a script of its own.

The board, the field that carries its workflow (the project's built-in `Status` field) and the option ids are all looked up from `--repo` and `--status`, so callers never handle project, field or option ids. The board itself is described in `docs/workflow-board.md`.

## Running it

```bash
cfwf workflow-status --set   --repo <owner/repo> (--pr <n> | --issue <n>) --status <name>
cfwf workflow-status --check --repo <owner/repo> (--pr <n> | --issue <n>)
cfwf issue plan-status       --repo <owner/repo> --issue <n> [--approval]
cfwf help [command]
```

Every other command is unknown (exit 2), and `cfwf help <anything else>` prints the general usage.

Options, all validated before `gh` is called:

- `--repo` must match `owner/repo` (`A-Za-z0-9_.-` on each side), and neither side may be `.` or `..`.
- `--pr` and `--issue` are digits only and mutually exclusive; one is required for both `--set` and `--check`, and `issue plan-status` takes `--issue` only. A number is kept without its leading zeros (`without_leading_zeros`), because `gh` reads `0123` as `123`.
- `--status` is any text without control characters, and must be one of the ten workflow states (`WORKFLOW_STATES`): Not Started, Planning, Approved, Development, AI Simplify, AI Review, AI Security Review, AI Coverage, Human Review or Complete. It is matched without regard to case and never put into a filter. Any other name, including one the board has as an option (such as Todo), is `unknown --status` before the fields are read, so nothing is written (tests "--set refuses an option the board has that is not a workflow state, and writes nothing (#1519)" and "--set refuses a built-in option that is not a workflow state, such as Todo, before calling gh (#1519)"). `--set` needs it; `--check` rejects it (`--status is only valid with --set`).
- `--set` and `--check` are mutually exclusive. `-h`/`--help` prints the usage of the current command and exits 0 without calling `gh`.
- The old id options (`--owner`, `--project-number`, `--project-id`, `--field-id`, `--option-id`, `--url`) no longer exist and are rejected as unknown (test "the board ids and the URL are not options any more").
- `issue plan-status` takes `--repo` and `--issue`, both required and each once (`assign_once`), the `--approval` switch with no value, and `-h`/`--help`.
- An argument cfwf does not know, whether a command, a subcommand or an option, is refused by `unknown_argument` (exit 2) as `unknown command`, `unknown <command> subcommand` or `unknown option`, followed by `(argument <n>; its value is not shown)`. The argument itself is never printed: a stray value can hold a token.

Output:

- `issue plan-status` prints `plan<TAB><yes|no>`, then `blocked<TAB><yes|no>`, and, only when there is a plan, `plan-at<TAB><createdAt>` (the ISO 8601 time GitHub gives the latest plan comment), `plan-by<TAB><author login><TAB><authorAssociation><TAB><url>` (who wrote that comment, and where it is) and one line for each comment after that plan, oldest first: `comment<TAB><createdAt><TAB><author login><TAB><authorAssociation><TAB><yes|no><TAB><url>`. The login is empty for a comment, or a plan, whose account was deleted. The `yes` or `no` says whether the comment's body holds a plan sign-off keyword outside a Markdown quote (see [How it works](#how-it-works)). A comment body is never printed (test "issue plan-status never prints a comment body, and keeps every line in its fields whatever a comment holds"). A `yes` is not an approval: who may sign a plan off is decided by login against a list the caller holds, which `cfwf` does not have, so it reports the login and the association and leaves that decision to the caller. The same goes for the plan: any comment with the heading line is one, whoever wrote it, so `plan-by` is there for the caller to check that the latest plan is from an author it trusts before reading a sign-off as being for it (test "issue plan-status reports who wrote the latest plan, so a caller can tell a plan from an author it does not trust").
- `issue plan-status --approval` is the single plan-approval check for a repository with no Workflow board (#1772). The tool's prompts ask the agent to run it, and the tool applies the same rule host-side (`PlanApprovalRule`, `Credfeto.Orchestrator.Predicates`), so the two cannot disagree. Its four patterns (`LOOSE_PLAN_HEADING_PATTERN`, `APPROVAL_LINE_KEYWORD_PATTERN`, `APPROVAL_NEGATION_PATTERN` and `APPROVER_ASSOCIATIONS`) have identical copies in `PlanApprovalRule`, recorded in `test/fixtures/predicates-parity.json`: `test/status-mapping-parity.bats` checks cfwf's against the fixture and `PredicateParityTests` the tool's. The rule is the stricter of the two it replaced on every dimension, so it can only refuse what either of them accepted:
  - the approving comment must come after the latest comment holding the heading in any case and anywhere in its body, so a revised plan needs approving again;
  - one of its lines must be outside a Markdown quote, hold a sign-off keyword as a whole word with no underscore beside it, and hold no negation or condition word, `n't` contraction or question mark;
  - its author association must be OWNER, MEMBER or COLLABORATOR, and its author must be the repository owner or a collaborator;
  - its author must not be a bot, the plan's author, the authenticated login or the PR creator.

  After the usual lines it prints `approved<TAB><yes|no>`, plus `approved-by<TAB><login><TAB><association><TAB><url>` and `approved-at<TAB><createdAt>` when yes. The authenticated login (`read_agent_login`) and the collaborators (`read_collaborator_rows`) are read only when some comment already passes the other conditions (`PLAN_APPROVAL_CANDIDATES_PROGRAM`, then `plan_approval_verdict`), so an issue with no candidate still takes one read. No keyword, login or author list can be given on the command line.
- Exit 0 is success and help; 1 is a runtime failure (prefixed `cfwf:`); 2 a usage error, printed with the usage; 9 an item that is not found (for `issue plan-status`, also a pull request's number); 10 `workflow-status --set --status Approved` in an agent session.

## How it works

`workflow-status --set` (`workflow_status_set`):

1. `require` and `require_target` check the options (`--pr` becomes type `PullRequest`, URL kind `pull`; `--issue` becomes `Issue`, `issues`). In an AI agent session (`CLAUDECODE=1`, `is_agent_session`), a `--status` that `canonical_workflow_state` reads as `Approved` is then refused with `cfwf: workflow-status refused: only a human can move an item to Approved` and exit 10 (`NOT_ALLOWED_FOR_AGENTS_EXIT`), before any `gh` call (#1608). Then `require_gh` checks `gh` is installed.
2. `resolve_project` runs `gh repo view <repo> --json projectsV2` and keeps the one open project titled `Workflow` (a closed one is ignored; none or two is a `die`). The owner is taken from the project's own `resourcePath` (`/users/...` or `/orgs/...`), not assumed to be the repository owner.
3. `resolve_status` first checks `--status` with `canonical_workflow_state` and rewrites `STATUS` to its canonical spelling; an unknown name dies listing the ten states. It then runs `gh project field-list <n> --owner <owner> -L 100` and looks for an option with that name on the `Status` field and on a `Workflow Status` field. It uses the `Workflow Status` field whenever the board still has one, whatever `Status` holds, so `--set`, `--check` and the conversion agree on which value is the real one even on a board whose conversion stopped part way; on a converted board it uses `Status`. It dies naming the field it chose when that field has no such option. A field named `Status` that has no options is ignored. It sets `FIELD_ID`, `FIELD_NAME` and `OPTION_ID`.
4. `gh project item-add ... --format json --jq .id` adds the item (the help text says adding is idempotent), and the id is checked against `^[A-Za-z0-9_=-]+$` before use.
5. One `gh project item-edit` sets the chosen field; a failure dies naming that field (`could not set the <field> of <url>`). There is no read-back and no other `gh` call after that: the script prints `Set <url> to <status>`.

`workflow-status --check` (`workflow_status_check`) calls `resolve_project` and then `read_target_status`:

1. `gh_capture api graphql` runs a read-only query for the one issue (`issue(number:)`) or pull request (`pullRequest(number:)`), asking for `projectItems(first:100)` with `legacy:fieldValueByName(name:"Workflow Status")` and `status:fieldValueByName(name:"Status")` in the one query. The `--jq` filter keeps only the item whose `project.id` is the Workflow project's, then picks the value: the Workflow Status value when the board still has that field, otherwise the Status value when it is one of the ten states, otherwise `(unset)`. So on a board not yet converted a built-in Todo, In Progress or Done reads as `(unset)`. `gh_capture` is the wrapper the board read, the visibility lookup, the issue read of `issue view` and `issue plan-status`, the `repo view` read, the `repo collaborators` read, the reads of `auth status`, every `pr checks` read, the `pr view` read, the `pr list` read, the `issue list` and `issue search` reads, the reads and the create of `pr create`, the `pr diff` reads, the `pr comments` read, the read and the post of `pr reply`, the `release view` read, the `release list` read, the `tag view` reads, the two reads of `issue label-history` and of `pr ready-at` and the reads and the rerun of `run rerun` go through (`resolve_project`, the field list, the board listing and the closing-issue labels still call `gh` directly): it gives `gh` no stdin, puts stdout in `GH_OUTPUT` and stderr (through `GH_ERR_FILE`) in `GH_ERROR`, and returns `gh`'s exit status, so gh's stderr chatter can never end up in a value.
2. If GitHub answers `Could not resolve to an Issue with the number` (or `... a PullRequest ...`) that means not found, not failure.
3. Any other failure calls `fall_back_to_listing`: a warning on stderr (`gh_failure_text` quotes only the first line of `GH_ERROR`, or of `GH_OUTPUT` when stderr is empty, printable characters only, at most 200 characters) and then `gh project item-list <n> --owner <owner> --format json -L 10000` (`ITEM_LIMIT`), filtered by repository (case-insensitive), number and type, with the same choice between the two values.
4. If both fail, `cfwf` dies with `both the direct query and the listing of project <n> failed`.

`issue plan-status` (`issue_plan_status`) only reads, with a single `gh` call:

1. `parse_command_options` with `assign_plan_status_option` checks the options (exit 2), then `require_gh`.
2. `read_issue <fields> <filter>` runs `gh issue view <n> --repo <repo> --json url,<fields> --jq <program>` through `gh_capture`: `url,labels,comments`. The field list and the jq program are fixed in the script, and each caller's filter starts with the jq definitions it uses (`PRINTABLE_DEF`, and `SIGNS_OFF_DEF` for `issue plan-status`), so `read_issue` itself knows nothing of what a filter prints; `gh` fetches every comment for `--json comments`, so no second call is made. If `gh` fails with `Could not resolve to an issue or pull request with the number` (`ISSUE_NOT_FOUND_TEXT`, how GitHub answers a number that is neither), `issue_not_found` prints `cfwf: <repo>#<n> was not found` and exits 9; any other failure, a repository that was not found included, dies with `cfwf: could not read <repo>#<n>: <gh's first error line>` (`gh_failure_text`), so a proxy 502 is never read as a missing issue (test "issue view and issue plan-status report a failing gh as a runtime failure (exit 1), never as a missing issue").
3. `gh issue view` answers a pull request's number with the pull request, so `read_issue` always reads `url` and puts a first line in front of the filter's output, `pull` when the URL ends in `/pull/<n>` and `issue` otherwise. `pull` exits 9 with `is a pull request, not an issue`; anything but `issue` followed by more output dies with `gh returned an unexpected result`. The rest is left in `GH_OUTPUT`.
4. `issue plan-status`'s filter finds the plan: the last comment, in thread order, with a line that is exactly `## Implementation Plan` (the body split into lines, a trailing carriage return dropped from each, and each compared whole and case-sensitively). This is the definition the plan-approval rules give (`ai/global/agent-roles.instructions.md`), so the command and the rules agree on which comment is the plan: a plan with a preamble before its heading counts, while a heading in another case, with anything else on its line (`## Implementation Plan (revised)`), or in the issue's description does not (tests "issue plan-status takes a comment as a plan wherever its heading line is, with LF or CRLF line endings" and "issue plan-status reports no plan, and no comment lines, for an issue with no plan comment, in one gh call"). `blocked` is `is_blocked` from `HOLD_LABELS_DEF`, the one jq definition of which labels make an issue Blocked or On Hold, which `issue list` uses too: it compares each label name, lower-cased, with `blocked`, so `Blocked-by-upstream` is not it (test "issue list and issue plan-status agree on which labels make an issue Blocked, from the one definition both use"). The comment lines are the comments after the plan by position in the thread, not by comparing times, since two comments can share a second. Every field of the `plan-by` line and of a comment line goes through `printable`.
5. The sign-off answer is the jq definition `signs_off` (`SIGNS_OFF_DEF`): the body is split into lines, each line that is a Markdown quote (`^ {0,3}>`: a `>` after at most three spaces, because Markdown reads four spaces or a tab as code) is dropped, and the answer is `yes` when any one line left matches `APPROVAL_KEYWORD_PATTERN`, without regard to case. The pattern takes a line that is either of the two keywords the plan-approval rules name (`ai/global/agent-roles.instructions.md`) with nothing else on it but whitespace, a trailing carriage return included: punctuation, Markdown emphasis, other words or an invisible character such as U+200B inside or around the keyword make the line no sign-off (tests "issue plan-status says yes for a line that is only a sign-off keyword, in any case, with whitespace around it", "issue plan-status says no for a sign-off keyword with anything else on its line, and for a comment with none" and "issue plan-status ignores a sign-off keyword on a Markdown quote line"). The body is split into lines before either pattern is applied because `^` and `$` match at every line in `jq` but only at the ends of the text in `gh`'s `gojq`; on a single line both read them alike. No non-ASCII character folds, ignoring case, to a letter of either keyword, so `comment add`, which matches bytes in the C locale, and `jq` and `gojq`, which match characters, agree on every line `gh` reads (test "comment add refuses exactly the lines issue plan-status reads as a sign-off, and posts a sentence that only mentions a keyword").

External tools: `bash` 4+, `gh` (authenticated), `jq`, `mktemp` and `grep`. The script runs `main` only when executed (`BASH_SOURCE[0] = $0`), so `test/status-mapping-parity.bats` can `source` it to reach `WORKFLOW_STATES`.

Shipping: the Dockerfile copies it to `/usr/local/bin/cfwf` (root:root, 0755) and checks presence and the executable bit. `claude-managed-settings.json` allows `Bash(cfwf workflow-status *)` and `Bash(cfwf issue plan-status *)` and never `Bash(cfwf *)`, and `enforce-allowed-dirs` refuses every other subcommand, naming the MCP tool to use (see [claude-hooks](../claude-hooks.md#enforce-allowed-dirs)). `test/command-allowlist-parity.bats` keeps the two layers in step. The orchestrator host never runs it.

## Tests

| File | Covers |
| --- | --- |
| `test/cfwf-help.bats` | the general usage, `help <command>`, and every removed command being unknown |
| `test/cfwf-workflow-status.bats` | `workflow-status --set` and `--check` |
| `test/cfwf-plan-status.bats` | `issue plan-status` and `--approval` |

Each loads `test/test_helper.bash`, then `test/cfwf_helper.bash`: the shared `setup()` with its `gh` stand-in, `teardown()`, and the fixture helpers and constants more than one of them uses. `test/status-mapping-parity.bats` checks that the plan-approval patterns and the workflow states are the same as the orchestrator's.

```bash
bats test/cfwf-help.bats test/cfwf-workflow-status.bats test/cfwf-plan-status.bats
```

## Gotchas

- `--issue` with a pull request number (or the reverse) is "not on project", not an error, because `issue(number:)` resolves only issues and `pullRequest(number:)` only PRs.
- While a board still has a Workflow Status field (not converted yet, or a conversion that stopped part way), `--set` writes only that field and `--check` reads it, whatever `Status` holds. The two fields can therefore disagree until the board is converted; the Workflow Status value is the one that counts.
- `--status` is matched only against the ten workflow states, so `--status Todo` is `unknown --status` even on a board whose `Status` field still has a Todo option.
- Two open projects titled `Workflow` linked to a repository make `cfwf` refuse to guess. Close the old one.
- The item-listing JSON key used by the fallback for a Workflow Status field is `"workflow Status"` (with a lower-case `w`) as `gh` emits it, and `status` for the built-in field. If `gh` changes the first key, the fallback on a board not yet converted will read the built-in value, and so report `(unset)` for a Todo, In Progress or Done.
- Unknown options exit 2 before any `gh` call, so a typo never reaches `gh`; options after `--help` are never looked at.
- `issue plan-status` takes an issue number only. `gh issue view` itself answers a pull request's number with the pull request, which is why it reads the URL and exits 9 for one.
- `issue plan-status` reports, it does not decide. A `yes` on a comment line is a keyword in a comment, from whoever wrote it; the caller must still check the login against its trusted list, and that `Blocked` is off, before treating a plan as signed off. It counts every comment, including one that is minimised or was edited after it was posted, and takes any comment with the heading line as a plan, whoever wrote it: a comment from anyone that holds the heading becomes the latest plan, and every sign-off after it then reads as being for it, so check `plan-by` too. `gh issue view --json comments` does not say when a comment was last edited, so a sign-off cannot be told apart from one given before the plan comment was edited; a caller that needs that must read the comment at the `plan-by` URL.
- `issue plan-status` is stricter about what a plan is than the tool's own plan-comment check (`issue_json_has_plan_comment` in `test/fixtures/predicates-parity.json`), which takes the first comment with the heading anywhere in it, in any case and with other text on its line, and accepts more keywords. The two answer different callers (the tool's is not changed here), so do not expect them to agree on an unusual thread.
- The comments come from the one `gh issue view --json comments` call, which pages through the thread itself; a thread too long for `gh` to return whole would make `plan-status` miss comments, and it cannot tell.
