# create-project

Idempotently provisions the "Workflow" GitHub Project (v2) board for one repository so the orchestrator can drive it.

Back to the [development guide](../README.md).

## Purpose

`create-project` makes sure a repository has a project titled "Workflow", linked to the repository, whose built-in "Status" field carries the orchestrator's ten workflow states (a board still using the old "Workflow Status" field is converted, see `lib/project-status`), and with the orchestrator bot (`BOT_LOGIN`, `dnyw4l3n13`) granted WRITER access. It is run by hand, once per repository, by the human repository owner: the script's header explains that only the owner can create a project under a personal account, so it must not be run as the bot. `docs/deployment-and-setup.md` lists it as step 3 of onboarding an owner, and `docs/workflow-board.md` explains why `oneshot` needs the board.

## Running it

```bash
create-project --repo <owner>/<repo> [--force-bootstrap]
```

- `--repo` (required) must match `^[A-Za-z0-9._-]+/[A-Za-z0-9._-]+$`.
- `--force-bootstrap` re-runs board seeding on an already-provisioned project. Without it, seeding only happens when this run created the project.
- Anything else dies with `Unknown argument`; a missing or empty `--repo` value dies with `--repo requires a value`.

Environment variables: `ORCHESTRATOR_CMD`, the .NET tool that reads the board for `lib/project-status` (#252). When it is unset the script uses the binary `oneshot`'s self-install keeps, `${XDG_STATE_HOME:-~/.local/state}/orchestrator/bin/current/Credfeto.Orchestrator.Cmd`, when that is an executable file, else `credfeto-orchestrator` on the `PATH`, as `lib/globals` resolves it. The script reads no other variable of its own. The bot login and project title are hard-coded assignments (`BOT_LOGIN`, `PROJECT_TITLE`), and the workflow states and field names come from `lib/project-status`; none is overridable. `gh` itself uses whatever authentication and host settings (for example `GH_HOST`) are in the caller's environment; which token scopes are needed is not checked by the script.

Inputs and outputs: it reads and writes only through `gh` (GraphQL, `gh repo view`, `gh repo edit`, `gh issue list`, `gh pr list`); it touches no local files apart from a temporary stderr capture file inside `gh_graphql`. Progress goes to stdout through `info` and `success`, warnings to stderr through `warn`.

Exit codes: 0 on success, including when granting the bot access fails (that only warns). Any `die` exits 1, including a Status conversion step that fails (the message names the step) and a run that ends with no Status field id. There is no other non-zero code.

## How it works

The script sources `lib/core` (`die`, `success`, `info`, `warn`) and `lib/project-status` (`project_status_convert`), each with a `BASH_SOURCE`-based path and a fatal fallback. It resolves `ORCHESTRATOR_CMD` (see above), then defines its own `check_required_tools`, which replaces the one in `lib/core`. It requires `gh` and `jq` (the script still runs jq itself for the Status field's ids and the collaborator grant), and a tool whose `--capabilities` succeeds and lists both `discovery project-status-field` and `discovery project-status-conversion` as whole lines; otherwise it dies, before any GitHub call, naming what to set or install (`ORCHESTRATOR_CMD`, or the `credfeto-orchestrator` dotnet tool). The main flow is `main` then `provision_project`:

1. `main` parses arguments, validates `--repo`, calls `check_required_tools`.
2. `resolve_repo_node_id` looks up the repository's GraphQL node ID.
3. `ensure_projects_enabled` reads `hasProjectsEnabled` and runs `gh repo edit --enable-projects` when it is not `true`.
4. `discover_linked_project` queries `repository.projectsV2` and picks the project titled "Workflow". If found, create and link are skipped.
5. Otherwise `resolve_owner_node_id` (organisation query, then user query) and `create_project` (`createProjectV2` with `repositoryId`, which also links the project) run, and the run is marked as created.
6. `ensure_status_field` calls `project_status_convert` (lib/project-status) directly, not in `$(...)`, so the failed step it records survives for the message. The conversion renames the built-in Status options Todo, In Progress and Done to Not Started, Development and Complete by option id, adds the other seven states, copies every open item's value off a "Workflow Status" field and sets every closed or merged item to Complete, reads every item back and only then deletes that field, and deletes the "Pull request linked to issue" Default Workflow. Each step is skipped when already done, so a converted board costs one read. It sets the globals `WF_FIELD_ID` and `WF_NOT_STARTED_OPT`, and dies if it has no field id at the end.
7. `ensure_project_description` sets the short description to `Workflow for <owner>/<repo>` unless already correct.
8. `ensure_bot_collaborator` resolves the bot's node ID and calls `updateProjectV2Collaborators` with role WRITER; both failure paths only warn.
9. If the project was just created or `--force-bootstrap` was given, `bootstrap_board_items` adds every open issue and PR and sets each to "Not Started".

External tools: `gh`, `jq`, the .NET tool (`ORCHESTRATOR_CMD`; `lib/project-status` has no jq and asks it for every board read and request body, and a read it cannot answer stops the conversion), plus `head`, `tr`, `sed`, `awk`, `wc`, `mktemp`, `rm`, `dirname` and `basename` (not checked). The header comment lists four steps and omits the description and Projects-enabled steps that the code also performs.

## Tests

`test/create-project.bats` loads `test_helper`, calls `setup_isolated_env` and `source_create_project` in `setup()`, then installs the tool stub (`setup_tool_stub`, `test/tool_stub.bash`) as `ORCHESTRATOR_CMD` with an answer to `--capabilities` that lists both reads, and calls `cleanup_stubs` in `teardown()`. Because the script has a source guard, sourcing it defines the functions without running `main`, and tests call `main`, `provision_project` and the helpers directly.

`gh` is faked by `install_gh_stub`, which uses `make_stub` to write a PATH stub. The stub is one `case` on the joined argument string. It returns an already `--jq`-filtered value, so the jq filters passed to `gh` are not exercised by the suite. It appends each mutation name to `CREATE_PROJECT_GH_LOG` and each `--input` body to `CREATE_PROJECT_GH_INPUT_LOG`, and tests grep those logs. `install_gh_stub` also replaces `project_status_convert` with a shell function that logs its call and sets `PROJECT_STATUS_FIELD` to `CONVERT_RESULT`, or fails with `PROJECT_STATUS_FAILED_STEP` set to `CONVERT_FAIL_STEP`; the conversion itself is tested against its own `gh` stub in `test/project-status.bats`. Knobs are `DISCOVERY_RESULT`, `PROJECT_SHORT_DESC`, `PROJECTS_ENABLED`, `BOOT_ISSUE_IDS`, `BOOT_PR_IDS`, `CONVERT_RESULT` and `CONVERT_FAIL_STEP`. Smaller tests such as "bootstrap_board_items dies when gh issue list fails" define a one-off stub with `make_stub gh`. "check_required_tools dies when gh is missing" overrides the `command` builtin with a shell function.

Unusual points: the stub's `case` patterns are order-sensitive (for example `*updateProjectV2ItemFieldValue*` must precede `*updateProjectV2*`); the stub answers `*user*` with `U_NODE`, which also serves the bot lookup; `jq` is the real binary.

Run just this file with `bats test/create-project.bats`, or one test with `bats -f "seeds open issues" test/create-project.bats`.

## Changing it safely

- Run `shellcheck create-project` and keep it clean.
- Run `bats test/create-project.bats`.
- Mutation-check each new test: break the code it covers and confirm the test fails, then restore it. The stub returns canned answers, so a test can pass without proving anything.
- Update `docs/deployment-and-setup.md`, `docs/workflow-board.md`, `ai/local/github-projects.instructions.md` and `README.md` if behaviour they describe changes.
- Add a changelog entry with `dotnet changelog -f CHANGELOG.md -a <Type> -m "<message>"`. Never edit `CHANGELOG.md` by hand.
- The pre-commit hooks run the whole bats suite, so commits and pushes take minutes; run them in the background.

## Gotchas

- There is no `set -e`, `set -u` or `pipefail`. Functions that call `die` inside `$(...)` lose the exit; callers write `|| exit 1` (see `provision_project` and `ai/local/github-projects.instructions.md`). `ensure_projects_enabled` is called without a substitution so its `die` works. `ensure_status_field` is also called directly (it communicates through the globals `WF_FIELD_ID` and `WF_NOT_STARTED_OPT`); `project_status_convert` never exits, it returns 1 with `PROJECT_STATUS_FAILED_STEP` set, and `ensure_status_field` dies with that step (tests "provision_project exits non-zero naming the failed step ...").
- `resolve_owner_node_id` guards against `gh api graphql --jq` printing a raw JSON error body (`[[ "${id}" == \{* ]]`).
- Discovery is scoped to the repository, so a "Workflow" project that exists but is not linked to it is not found and a second one is created.
- `discover_linked_project` asks for `projectsV2(first:20)` and `fields(first:30)` with no pagination. A repository with more than 20 linked projects could hide the Workflow project. This is read from the query, not tested.
- The Workflow Status field is deleted only after every item's value reads back from Status unchanged. An item whose value is not one of the ten states, or a read-back that differs, stops the conversion with the old field kept, so no value is lost. A Status option that is not a workflow state (added by hand) is kept after the ten, with a warning.
- `ensure_projects_enabled` treats a failed read as "not enabled" (`|| true`) and then tries to enable Projects.
- GitHub API lag: a listing can trail a write by seconds to minutes. The script never reads back after a write: it takes IDs from mutation responses, and the conversion uses the field JSON its option update returns; the one deliberate read-back is the item check before the old field is deleted, which reads the items up to `PROJECT_STATUS_READBACK_ATTEMPTS` times (default 20), waiting `PROJECT_STATUS_READBACK_DELAY_SECS` (default 15) between reads and saying so, because a read straight after the copy can still show the old values (seen on the credfeto/scratch canary); a board that never converges therefore holds discovery up for (`PROJECT_STATUS_READBACK_ATTEMPTS` - 1) x `PROJECT_STATUS_READBACK_DELAY_SECS` of waits (about five minutes by default) before it fails, and the failure is remembered for `PROJECT_CACHE_TTL`. Apart from that it has no wait or retry, so a re-run straight after a create could fail to discover the new project through `projectsV2` and create another. That risk is inferred from the code, not observed.
- `gh project` and its lack of a single-item read do not apply: the script uses `gh api graphql` and never reads one item.
- Seeding uses `gh issue list` and `gh pr list` with `--limit 1001`. `gh` pages 100 items per request and stops at the limit, so the extra item lets the script detect more than 1000 and warn, then trim to 1000. These list results can lag, so an item created moments before the run may be missed and is not retried.
- `--force-bootstrap` sets every open item to "Not Started" through `updateProjectV2ItemFieldValue` without checking its current status, despite the header's remark about human-curated items. Whether `addProjectV2ItemById` returns the existing item for content already on the board is GitHub behaviour this repository does not test.
