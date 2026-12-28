#!/usr/bin/env bash
# shellcheck shell=bash
#
# A stand-in for the .NET tool, ORCHESTRATOR_CMD (#252). Once an area's bash fallback is gone, the
# logic it held is tested only by the tool's own C# tests (src/); bats tests only the bash around
# the call: that the right command is asked with the right arguments and input, and that its output
# and exit status are handled. source_oneshot (test_helper.bash) installs the stub for every test that
# sources oneshot, after lib/globals has worked out the switch defaults with no tool on the PATH, so
# areas that still have a switch keep running in bash.
#
# Every call is logged: one line of space-joined arguments per call in calls (tool_stub_calls), its
# stdin in stdin.<n> (tool_stub_stdin n, 1-based), and the content of each file an option named --*-file
# points at in file.<n>.<option> (tool_stub_file n option), since the callers delete those files.
#
# A call is answered by the oldest unused one-call answer (tool_stub_answer_once), else the newest standing answer
# (tool_stub_answer, tool_stub_answer_run), whose words are the call's first arguments. With none, the stub
# answers as a tool that knows nothing:
#   config disk-space --work <w> --home <h>
#                                          reads df -k's Available column for WORK, or HOME when WORK is empty or not a
#                                          directory, as disk_space_available_kb did before the tool did (slice 99), and
#                                          prints it when it is a number, exit 0. The read itself is tested in C#
#   config env                             reads orchestrator/.env with the parse lib/core's load_env_config ran
#                                          before the tool did (slice 97) and prints the set, warn and export lines
#                                          the tool prints, exit 0 (nothing for a missing file). The read itself is
#                                          tested in C# (Credfeto.Orchestrator.Config.Tests)
#   config required-tools [--path <p>] [--home <h>]
#                                          looks for the tools with command -v, as check_required_tools did before the
#                                          tool did (slice 98), under the PATH and HOME given (PATH unset without
#                                          --path), and prints "missing <name>" for the first it does not find, exit 0
#   config validate --config-dir <d> --uid <u> [--owner <o>] [--missing <name>]... [--gh-proxy]
#                                          checks the files as validate_config did before the tool did (slice 98) and
#                                          prints its error and hint lines, exit 0. The checks themselves are tested in
#                                          C# (Credfeto.Orchestrator.Config.Tests)
#   predicate pr-annotate-required-checks  prints its stdin unchanged, exit 0
#   predicate pr-latest-trusted-comment-timestamp, predicate pr-unaddressed-trusted-comments
#                                          print nothing (no trusted comment), exit 0
#   predicate issue-has-plan-comment       answers with the jq program lib/github-status ran before the tool always
#                                          did (slice 96): exit 0 for true, 3 for false, 1 where jq fails on the input.
#                                          The predicates themselves are tested in C# (test/fixtures/predicates-parity.json)
#   predicate <any other>                  prints nothing, exit 3 (false)
#   fingerprint <kind> ...                 prints 2:stub-<sha256 of its arguments, stdin and files>, exit 0,
#                                          so a fingerprint changes exactly when what it was given changes
#   run issue-path --answer <f>            a minimal Issue path: fetches the Issue with gh issue view (a failure skips it),
#                                          or reads it from TOOL_STUB_ISSUE_JSON_FILE when set (a missing file is a
#                                          failed fetch), skips one not OPEN, one with a label named blocked in any case
#                                          or TOOL_STUB_ISSUE_BLOCKED=true (with the blocked notice) and one assigned
#                                          to anyone but the login sent; then takes the
#                                          trusted logins sent, else asks the stub's discovery trusted-logins, and
#                                          compares the stand-in fingerprint of the Issue (plan not approved: the board
#                                          is never read) with the saved one: unchanged answers skip (with the unchanged
#                                          line), else work, exit 0, answering plan approved or later as
#                                          TOOL_STUB_ISSUE_OR_LATER (default false). The path is tested in C#
#                                          (IssueEntry*Tests, IssuePath*Tests)
#   run pr-path --answer <f>               answers no-pr for the pivot (work for the pull request tool_stub_pivot_pr
#                                          gave), and work for a pull request from the work queue, with the pull request
#                                          tool_stub_pr_json gave (an open one by default), exit 0. The path is tested in
#                                          C# (PullRequestPathTests)
#   run work-prepare|work-ready|work-start|work-prompts --answer <f>
#                                          a minimal Work block (slice 127): prepare finds a clean checkout already on
#                                          the item's branch (main, or a PR's own head branch) and answers its head, a
#                                          BEHIND or DIRTY PR's rebase logged to rebase-attempts and conflicting unless
#                                          rebase-ok is there (then its idle budget is reset and it is skipped); ready
#                                          finds the checkout's or the rules clone's .ai-instructions (else answers
#                                          no-instructions); start asks the stub's own state invocations,
#                                          runaway-backstop and marker; prompts asks the stub's own prompt <kind>-launch
#                                          and <kind>-claude-md with the records it was given. Each prints the lines the
#                                          step prints on its usual path, exit 0. After setup_main_mocks
#                                          (test/oneshot_helper.bash) the checkout has no head, the .ai-instructions are
#                                          /mock/.ai-instructions and the texts mock-<kind>-prompt and -claude-md. The
#                                          steps are tested in C# (Work*Tests)
#   run session --answer <f>               answers a completed session (slice 127), after appending to the file
#                                          tool_stub_session_log named what it asked of the request, exit 0. The
#                                          session and the steps after it are tested in C# (SessionTests)
#   discord payload <kind> --<o> <v> ...   prints {"stub": "discord payload <kind>", "<o>": "<v>", ...} as jq
#                                          prints it, exit 0: a stand-in payload holding exactly the values given
#   discord truncate|slice                 prints its stdin unchanged (nothing to cut), exit 0
#   discord item-field --field <f>         prints field f of the JSON on stdin, read with jq as the tool reads
#                                          a well-formed item, exit 0
#   discord item-status --type ... --reason ...  prints the compact {type,id,repo,reason} object, exit 0
#   discord item-status-log                prints the JSON entries on stdin as one compact array, exit 0
#   discord no-work-breakdown              prints nothing (no item lines), exit 0
#   discord no-work-title --owner <o> --blocked <n> ... --human-driven <n>
#                                          prints "[o] " when o is not empty, "No actionable work items found.", then
#                                          in brackets each count of plain digits above zero, exit 0 (the tool reads a
#                                          count as bash's test does: tested in C#, test/fixtures/discord-no-work-title-*)
#   checks has-blocked-label               exit 0 when a label on the JSON on stdin is named blocked in any case,
#                                          else 1
#   checks priority-for-labels             prints the highest of Security, Urgent, High, Medium and Low that a label
#                                          name on stdin matches in any case, else Undefined, exit 0
#   checks merge-state-allows-settled      exit 1 for DIRTY, for BEHIND unless the PR's reviewDecision is
#                                          REVIEW_REQUIRED, else 0
#   checks session-progress-reason         prints which of the board, the comment time (later) and the head moved,
#                                          first that did, exit 0; exit 1 when none did
#   checks clean-review-comment            prints the status comment for AI Security Review or AI Coverage, exit 0;
#                                          exit 1 for any other status
#   checks next-phase                      prints the phase the board status names (CHANGES_REQUESTED first; Human
#                                          Review by autoMergeRequest), exit 0; exit 1 for no phase. It never looks
#                                          at failed checks: a test about them gives its own answer
#   checks required-check-names            prints [] (no required check), exit 0
#   checks has-running-check-runs          exit 1 (no check run still running)
#   discovery board-approved-items, board-item-statuses, board-item-card, board-response-field, board-setup-issue,
#   issue-number-by-title, board-collaborator-lookup, board-collaborator-invite, github-response-field and
#   github-response-names                  read the response on stdin with the jq programs lib/workflow-board,
#                                          lib/github-status, lib/state and lib/github ran before the tool did (gh's
#                                          --jq filter for the gh reads), as a minimal tool would, exit 0; exit 3 when
#                                          jq cannot read it. The reads themselves are tested in C#
#                                          (test/fixtures/board-*-parity.json, github-responses-parity.json)
#   discovery work-list, work-items, item-gates, work-queue, queued-items, priorities,
#   trusted-logins and github-incident     answer with the jq programs and checks lib/github and lib/github-health ran
#                                          before the tool did (priorities and github-incident read their URL with
#                                          curl, trusted-logins asks gh for the collaborators), exit 3 where jq fails
#                                          on the input (1 for an unreachable feed or collaborators read, 4 for no
#                                          incident). The reads themselves are tested in C# (test/fixtures/discovery-parity.json)
#   discovery github-gate                  judges the status as github-incident does and prints the decision oneshot's main
#                                          made from github_incident_open's answer before the tool did (slice 100): skip
#                                          or warn and main's message, or nothing for no incident, exit 0
#   discovery pr-fields, pr-fields-for --me <login> and issue-fields [--me <login>]
#                                          print read_pr_fields' 20 (21 with --me) and read_issue_fields' 4 fields,
#                                          each ended by a NUL, worked out with jq stand-ins of the jq calls the shell
#                                          ran before the tool did (Blocked: a label named blocked in any case), exit 0;
#                                          exit 3 when jq fails on the input. The reads themselves are tested in C#
#                                          (test/fixtures/discovery-parity.json)
#   discovery pr-standoff --me <login> [--email <e>] [--creator <login>] [--trusted-users <json>]
#                                          prints human-driven, assigned, none or authorship-unknown and a newline,
#                                          worked out with the jq programs and checks main's PR stand-off ran before
#                                          the tool did (pr_is_human_driven, the commits-have-author-identity predicate,
#                                          pr_json_assigned_to_another), exit 0; exit 3 when the input is not one JSON
#                                          object or null. The decision itself is tested in C#
#                                          (test/fixtures/discovery-parity.json, prStandOff)
#   discovery pr-ci-gate --state-file <f> [--head-sha <oid>] --now <s> --timeout-minutes <m>
#                                          asks the stub itself `predicate pr-has-pending-ci-checks` with its stdin (so a
#                                          test's answer for that predicate decides pending) and prints clear when it
#                                          answers no; else the clock ci_checks_timed_out kept before the tool did
#                                          (slice 103 of ~110): pending, pending-restart or timed-out, exit 0. The
#                                          decision itself is tested in C# (test/fixtures/pr-ci-gate-parity.json)
#   discovery feed-response-field --field <f>
#                                          reads the feed response on stdin with the self-install's bootstrap jq
#                                          filters (lib/self-install), exit 0; exit 3 when jq fails on it
#   discovery project-status-field --field <f>, discovery project-status-conversion --field <f>
#                                          read the board JSON on stdin, or build a request from the values on stdin
#                                          (split on U+001F, trailing empties kept), with the jq programs
#                                          lib/project-status ran before the tool did, exit 0; exit 3 when jq fails
#                                          on the input. The reads themselves are tested in C#
#                                          (test/fixtures/feed-responses-parity.json, project-status-parity.json,
#                                          project-status-conversion-parity.json)
#   prompt check-length --max <n>          prints the length of its stdin as ${#} counts it in the stub's locale,
#                                          exit 3 when that is over n, else 0
#   prompt <kind>                          prints "tool stub: prompt <kind>", then each name=value record on stdin
#                                          on a line of its own, exit 0: a stand-in prompt holding exactly the
#                                          values given (the text itself is tested in C#, test/fixtures/prompts-*)
#   agent stop-ssh-agent                   prints nothing, exit 0 (stopped whatever matched; which processes those
#                                          are is tested in C#, test/fixtures/agents-stop-parity.json)
#   agent ssh-key-state                    prints nothing, exit 0 (the agent holds a key, so preload_ssh_keys loads
#                                          nothing; how a reply is judged is tested in C#, test/fixtures/agents-*.json)
#   git head-sha, current-branch, uncommitted-changes, origin-branch-exists, porcelain-status, changed-file-count,
#   stash-head, commits-behind, stale-issue-branch and autostashes-beyond-keep
#                                          run the git commands lib/git ran before the tool did, in the directory
#                                          --repo names, and print and exit as the tool does: git's own stdout and
#                                          status for the plain reads (git's stderr passed through), 0 for changes and
#                                          1 for none, the count and a newline (exit 0) for changed-file-count, the
#                                          count or the branch with no newline (exit 0, else 1) for commits-behind and
#                                          stale-issue-branch (3 for an issue that is not a number), and the
#                                          "<ref><tab><subject>" lines beyond --keep, highest index first (exit 0), for
#                                          autostashes-beyond-keep. --ctype and --collate are ignored (the stub
#                                          matches in its own locale). The reads themselves are tested in C#
#                                          (test/fixtures/git-parity.json)
#   git reset-origin-remote, fetch-prune, checkout-branch, rebase-onto, checkout-tracking-branch, stash-push,
#   stash-drop, clone, pull-ff-only, checkout-detached, push-with-lease, clean-ignored and restore-checkout
#                                          run the git commands lib/git ran in bash before the tool always did them
#                                          (slice 90; the last three since slice 94), with git -C <--repo> (clone:
#                                          mkdir -p of --repo's parent, exit 3 when that fails, then git clone <--url>
#                                          <--repo>), git's stdout and stderr passed through as the bash showed them
#                                          (--hide-errors throws git's stderr away), and exit with the status the bash
#                                          function returned: git's own; reset-origin-remote first unsets the --local
#                                          url.*.insteadOf and url.*.pushInsteadOf rules as clean_local_git_url_rewrites
#                                          did and exits 0; rebase-onto --abort-on-failure and checkout-tracking-branch
#                                          abort or fall back to --fallback after a failure and exit 1; restore-checkout
#                                          resets and cleans, ignoring their status, before its checkout. Each exits 3
#                                          for an empty --repo and 2 (a usage error) for any other arguments, --dry-run
#                                          among them, which the shell no longer passes. The writes themselves are
#                                          tested in C# (test/fixtures/git-writes-parity.json)
#   podman background-stall, diagnostic-refusal, tool-denied-quit, review-result-marker and clean-review
#                                          judge the message on stdin (less the one newline the here-string adds)
#                                          with the patterns and markers given, as bash regexes matched in any case,
#                                          the way lib/podman matched them before the tool did, exit 0 or 1
#                                          (review-result-marker prints CLEAN, FINDINGS or nothing, exit 0). --ctype
#                                          and --collate are ignored (the stub matches in its own locale). The
#                                          heuristics themselves are tested in C# (test/fixtures/podman-text-parity.json)
#   podman rate-limit-resume --ctype <l> --collate <l> --now <epoch> --buffer <s>
#                                          reads the Claude 429 message on stdin (less the here-string's newline) as
#                                          handle_claude_is_error did before the tool did (parse_reset_time's regex,
#                                          zone filter and 12-hour clock, the stub's own date -d, tomorrow when a time
#                                          with no date is not after --now) and prints the reset time plus --buffer and a
#                                          newline, exit 0, or nothing, exit 1. --ctype and --collate are ignored. The
#                                          reading itself is tested in C# (test/fixtures/podman-rate-limit-parity.json)
#   podman container-exists, has-container, container-running, image-exists and image-sha
#                                          run the podman commands lib/podman ran before the tool did (podman inspect,
#                                          podman container exists, the .State.Running inspect, podman image exists
#                                          with its output and stderr passed through, and the IMAGE_SHA_DEVELOPMENT_AGENT
#                                          line of the image's environment, printed with no newline), so a test's podman
#                                          stub answers them, exit 0 or 1. The queries themselves are tested in C#
#                                          (test/fixtures/podman-parity.json)
#   podman pull-image --image <i>         runs podman pull "<i>" as lib/podman ran it in bash before the tool always
#                                          did (slice 89), podman's stdout and stderr passed through, exit 0 when
#                                          podman exits 0, else 1
#   podman create-secret --name <n>        runs podman secret create "<n>" - with the stub's stdin (the secret, also
#                                          logged in stdin.<n>) and its stdout and stderr passed through, as lib/podman
#                                          ran it in bash before the tool always did (slice 89), exit 0 when podman
#                                          exits 0, else 1. Both exit 2 (a usage error) for any other arguments,
#                                          --dry-run among them, which the shell no longer passes. The writes
#                                          themselves are tested in C# (test/fixtures/podman-writes-parity.json)
#   podman remove-container --name <n> [--hide-output], prune-images and remove-secrets --name <n>...
#                                          run podman rm -f "<n>" (its stdout and stderr passed through, both hidden
#                                          with --hide-output), podman image prune --force and podman secret rm of every
#                                          name (both hidden) as lib/podman ran them in bash before the tool always did
#                                          (slice 95); remove-container exits 0 when podman exits 0, else 1, the other
#                                          two always 0. Each exits 2 (a usage error) for any other arguments, --dry-run
#                                          among them. The writes themselves are tested in C#
#                                          (test/fixtures/podman-writes-parity.json)
#   podman run-container --timeout <d> --kill-after <k> --logged-arguments <n> --status-file <f>
#                                          reads the NUL-ended podman arguments on stdin, writes "started" to <f>, runs
#                                          timeout --kill-after=<k> <d> podman <arguments> with /dev/null as stdin and
#                                          its own stdout and stderr, as lib/podman ran it in bash before the tool always
#                                          did (slice 95), appends timeout's status to <f> and exits with it. It exits 2
#                                          (a usage error, <f> untouched) for any other arguments, --dry-run among them.
#                                          The run itself is tested in C# (test/fixtures/podman-run-parity.json)
#   podman result-text, result-error-text, result-terminal-reason, result-api-error-status, result-is-error,
#   result-type-check, result-object-check, denials-summary and denied-command-names
#                                          run the jq -r program lib/podman ran over the --result file before the tool
#                                          did (/usr/bin/jq, so a test's jq stub is not asked), printing its stdout, exit
#                                          0 where jq exits 0 and 1 where it fails, as the tool answers. The reads
#                                          themselves are tested in C# (test/fixtures/podman-result-parity.json)
#   state infra-failures, env-unblock-attempts, invocations and marker
#                                          read the item's file under --session-dir as lib/state read it in bash before
#                                          the tool did (ASCII only): the count, or 0 when the file is missing or holds
#                                          anything but digits, printed with no newline; for invocations the
#                                          "<total> <idle>" pair, else for an Issue a leading number as "<total> 0", else
#                                          "0 0"; exit 0. marker exits 0 when <type>_<id>.<kind> is a file, else 1.
#                                          --ctype and --collate are ignored. The reads themselves are tested in C#
#                                          (test/fixtures/state-parity.json)
#   state runaway-backstop                 oneshot main's runaway backstop as it ran in bash before the tool decided it
#                                          (slice 106): runaway when [ --total -ge --max ], else first-touch for a
#                                          PullRequest whose <type>_<id>.invocations and .infra-failures under
#                                          --session-dir are both missing, else worked; a word and a newline, exit 0
#                                          (exit 2 for another --type, as the tool's usage error). The decision itself
#                                          is tested in C# (test/fixtures/state-backstop-parity.json)
#   state session-outcome                  record_session_outcome's stalled policy as it ran in bash before the tool
#                                          decided it (slice 108): stalled when --quit is 1, or when --no-progress is 1
#                                          and --denials passes [[ =~ ^[0-9]+$ ]] and [ -gt 0 ], else ok; a word and a
#                                          newline, exit 0. The decision itself is tested in C#
#                                          (test/fixtures/state-session-outcome-parity.json)
#   state rate-limit, pull-duration-baseline, last-diagnostic and precheck-result
#                                          read the owner's file under --state-dir or the item's under --session-dir as
#                                          lib/state read them in bash before the tool did: rate-limit exits 1 with no
#                                          file, 4 when it holds anything but digits or its time has come (date +%s), else
#                                          0, removing nothing; pull-duration-baseline prints the median of the file's
#                                          all-digit lines and a newline, exit 0, or exits 1 with fewer than
#                                          --min-samples of them; last-diagnostic prints <type>_<id>.last-diagnostic as it
#                                          is (nothing when it is not a file), exit 0; precheck-result prints the status
#                                          line of <key>.precheck (pass, fail or timeout) when its first line is --sha,
#                                          exit 0, else exits 1. --ctype and --collate are ignored. The reads themselves
#                                          are tested in C# (test/fixtures/state-parity.json, state-reads-parity.json)
#   state session-denials-summary and digest-due
#                                          answer as lib/state's bash did before the tool did (slice 84): the summary
#                                          prints null when --file is not a regular file, else the jq -R -s -c summary
#                                          of it (/usr/bin/jq, so a test's jq stub is not asked), exit 0, or 1 where jq
#                                          fails; digest-due reads the first line of --owner's last-digest-sent under
#                                          --state-dir with read -r and prints nothing when that date is not before
#                                          --today, else the first day due (the marker's date, or the day before --today
#                                          when it holds no date) and, when that is before the day --retention-days
#                                          before --today, that day and a "catch-up <marker date>" line instead, exit 0,
#                                          or 1 when date -d cannot work out the day before --today. It compares in its
#                                          own locale and works in the TZ it was given; --ctype and --collate are
#                                          ignored. The reads themselves are tested in C# (test/fixtures/state-parity.json,
#                                          state-writes-parity.json, state-digest-parity.json, state-summary-parity.json)
#   state project-cache                    reads project-cache.json under --session-dir as lib/workflow-board read it in
#                                          bash before the tool did (slice 85; /usr/bin/jq, so a test's jq stub is not
#                                          asked): exit 1 when it is not a regular file, is empty, is not --repo's or
#                                          --cache-version's, was cached more than --ttl seconds before --now or lacks
#                                          an id; else exit 0 with the tool's hit: an empty line, the project and Status
#                                          field ids (each \ doubled and each newline written \n), then each option's
#                                          name and id on lines of their own. The read itself is tested in C#
#                                          (test/fixtures/project-cache-parity.json)
#   state save-infra-failures, save-invocations, save-env-unblock-attempts, save-rate-limit, clear-rate-limit, mark,
#   clear, save-digest-marker, prune-session-denials and save-project-cache
#                                          make the change under --session-dir or --state-dir as lib/state and
#                                          lib/workflow-board made it in bash before the tool did (slice 86): mkdir -p
#                                          then printf > for the counters and the rate limit, mkdir -p (its failure
#                                          ignored) then touch for mark, rm -f for clear and clear-rate-limit, mkdir -p
#                                          then printf > <marker>.tmp and mv for the digest marker, date -d's cutoff
#                                          then rm -f of each older session-denials.<day> regular file for the prune,
#                                          and mkdir -p then jq -n's object for the project cache (the options on stdin
#                                          in either format, decoded with printf %b when marked; /usr/bin/jq, so a
#                                          test's jq stub is not asked); exit 0, or 1 where the bash step failed (bash's
#                                          stderr passed through for the counters, the rate limit and the prune, as bash
#                                          showed it). The writes themselves are tested in C#
#                                          (test/fixtures/state-writes-parity.json, project-cache-parity.json and their
#                                          slice 86 companions)
#   state save-precheck-result, save-last-diagnostic, record-pull-duration, record-preflight-failure and
#   append-session-denials
#                                          make the record as lib/state made it in bash before the tool did (slice
#                                          87): mkdir -p (its failure ignored) then printf > <record>.tmp and mv -f,
#                                          with rm -f of <record>.tmp when either fails, for the pre-check record;
#                                          mkdir -p (ignored) then printf %s of stdin less the here-string's newline >
#                                          the marker for the last diagnostic (exit 3 when stdin does not end in a
#                                          newline); mkdir -p, then grep -E '^[0-9]+$' of the history and the new
#                                          duration, tail -n --history-size > <history>.tmp and mv for the pull
#                                          durations (grep's stderr passed through, as bash showed it); read -r of the
#                                          record, $(( )) of its count for the same image and head, mkdir -p, printf >
#                                          the record, then "<image> <failures>" printed for the pre-flight failure (an
#                                          arithmetic error records nothing, exit 1); and mkdir -p (ignored) then the
#                                          tab-separated line appended with >> for the session denials; exit 0, or 1
#                                          where the bash step failed. The records themselves are tested in C#
#                                          (test/fixtures/state-writes-parity.json and its companions)
#   state ensure-item-dir --dir <d>        takes the steps lib/state took in bash before the tool did (slice 88): mkdir -p
#                                          of d, then (only when that worked) chmod 0700 of its parent and of d, both
#                                          tried; exit 0 when every step worked, else 1 with each failed step's
#                                          message on stderr after "credfeto-orchestrator: state: ", stdout empty
#   state link-pivot-dir --issue-dir <i> --pr-dir <p> --activity <a>
#                                          takes the pivot's steps as lib/state took them in bash before the tool did
#                                          (slice 88): mkdir -p and chmod 0700 of i as above (stopping on a failure),
#                                          touch a, stop at a link or a non-directory at p, keep a non-empty or
#                                          unreadable directory at p (find -mindepth 1 -print -quit), rmdir an empty
#                                          one, then ln -s of i's last name at p; every step's stderr hidden; exit 0,
#                                          printing a word a line for each line bash showed, in order:
#                                          issue-dir-failed, activity-failed, kept, remove-failed, link-failed. Both
#                                          are tested in C# (test/fixtures/state-dirs-parity.json and
#                                          state-dirs-steps-parity.json)
#   anything else                          prints "tool stub: no answer for <args>" on stderr, exit 125
#
# Before any answer, every state call is checked against the oldest published tool this checkout must still work with
# (test/fixtures/published-tool-state-options.txt, #252): an option that tool does not accept fails the call (exit 2,
# with a message on stderr) unless src/Credfeto.Orchestrator.Install/capabilities.txt lists it as a
# "state <query> --<option>" line, which oneshot leaves out of its calls to a binary that does not list it. So a call
# that passes an existing read a new option without such a line fails every test that makes it. tool_stub_as_published
# makes the stub that published tool: --capabilities prints this checkout's list less its option lines, and an option
# it does not accept fails the call with a usage error (exit 2), as that tool fails it.

# Installs the stub as ORCHESTRATOR_CMD (not exported: a oneshot started as a subprocess still finds no tool).
setup_tool_stub() {
    TOOL_STUB_DIR="${TEST_TMP}/tool-stub"
    mkdir -p "${TOOL_STUB_DIR}/answers"
    : > "${TOOL_STUB_DIR}/calls"
    printf '0\n' > "${TOOL_STUB_DIR}/count"
    local tmp="${STUB_BIN}/.orchestrator-tool-stub.$$_${RANDOM}${RANDOM}"
    {
        printf '#!/usr/bin/env bash\n'
        printf 'TOOL_STUB_DIR=%q\n' "${TOOL_STUB_DIR}"
        printf 'TOOL_STUB_PUBLISHED_OPTIONS=%q\n' "${REPO_ROOT}/test/fixtures/published-tool-state-options.txt"
        printf 'TOOL_STUB_CAPABILITIES=%q\n' "${REPO_ROOT}/src/Credfeto.Orchestrator.Install/capabilities.txt"
        cat << 'STUB'
n=$(($(cat "${TOOL_STUB_DIR}/count") + 1))
printf '%s\n' "${n}" > "${TOOL_STUB_DIR}/count"
line="$*"
printf '%s\n' "${line//$'\n'/\\n}" >> "${TOOL_STUB_DIR}/calls"
stdin_file="${TOOL_STUB_DIR}/stdin.${n}"
if [ -t 0 ]; then
    : > "${stdin_file}"
else
    cat > "${stdin_file}"
fi
args=("$@")
for ((i = 0; i + 1 < ${#args[@]}; i++)); do
    case "${args[i]}" in
        --*-file) cat -- "${args[i + 1]}" > "${TOOL_STUB_DIR}/file.${n}.${args[i]#--}" 2> /dev/null ;;
    esac
done
# The jq definitions the discovery fields stand-ins share
# shellcheck disable=SC2016
stub_jq_common='def s: if type == "string" then . else tojson end;
    def e: if . == null or . == false then "" else s end;
    def b: if . then "true" else "false" end;
    def blocked: [(.labels // [])[] | .name | strings | ascii_downcase] | any(. == "blocked");'
# discovery pr-fields' answer (read_pr_fields' 20 fields, 21 with $2 1 and the login $1) for the pull request JSON in
# file $3; returns 1 when jq cannot read it
stub_pr_fields() {
    local me="$1" hasme="$2"
    # shellcheck disable=SC2016
    jq -j --arg me "${me}" --arg hasme "${hasme}" "${stub_jq_common}"'
        [(.state | s), ((.isDraft // false) | s), ((.mergeStateStatus // "UNKNOWN") | s), (.headRefName | e),
            (.title | e), (.headRefOid | e), ((.isCrossRepository == true) | b), ((.comments // []) | tojson),
            (try (((.headRefName // "") | test("^(depends|dependabot)/")) and ((.isCrossRepository // false) | not))
                catch false | b),
            (try ([(.labels // [])[] | .name | ascii_downcase] | any(contains("dependencies"))) catch false | b),
            (try blocked catch false | b),
            ((.autoMergeRequest == null) | b),
            ((.reviewDecision == "REVIEW_REQUIRED" or .reviewDecision == "APPROVED") | b),
            (.baseRefName | e),
            ((.reviewDecision == "CHANGES_REQUESTED") | b), ((.reviewDecision == "REVIEW_REQUIRED") | b),
            ((.mergeStateStatus == "DIRTY" or .mergeStateStatus == "BEHIND") | b),
            (try ((.files // []) | any(.[]; .path == ".deleteme.now")) catch false | b),
            "true", (try ([(.labels // [])[] | .name] | join("\n")) catch "")]
        + (if $hasme == "1" then [try ([(.assignees // [])[] | .login // "" | ascii_downcase] as $l
            | ($l | length > 0) and ($l | index($me | ascii_downcase) == null)) catch false | b] else [] end)
            | .[] | . + "\u0000"' "$3" 2> /dev/null
}
# discovery item-gates' answer for the list in file $1 (the skip-repos option and the fields program are the caller's),
# which discovery work-queue's answer holds too; returns 1 when jq cannot read the list
stub_item_gates() {
    jq -j "${fields}" "$1" > /dev/null 2>&1 || return 1
    mapfile -d '' -t f < <(jq -j "${fields}" "$1" 2> /dev/null)
    declare -a ignored=() skipped=() raw=()
    IFS=$' \t\n,' read -r -d '' -a raw <<< "${opt[skip-repos]:-}" || true
    repo_pattern='^[a-zA-Z0-9][a-zA-Z0-9._-]*/[a-zA-Z0-9_][a-zA-Z0-9._-]*$'
    for entry in "${raw[@]+"${raw[@]}"}"; do
        if [[ "${entry}" =~ ${repo_pattern} ]]; then
            skipped+=("${entry,,}")
        else
            ignored+=("${entry}")
        fi
    done
    printf '%s\0' "${#ignored[@]}"
    [ "${#ignored[@]}" -eq 0 ] || printf '%s\0' "${ignored[@]}"
    for ((k = 0; k + 3 < ${#f[@]}; k += 4)); do
        gate=ok
        if [[ ! "${f[k]}" =~ ^[0-9]+$ ]]; then
            gate=bad-id
        elif [ "${f[k + 1]}" != Issue ] && [ "${f[k + 1]}" != PullRequest ]; then
            gate=bad-type
        elif [[ ! "${f[k + 2]}" =~ ${repo_pattern} ]]; then
            gate=bad-repo
        else
            for entry in "${skipped[@]+"${skipped[@]}"}"; do
                [ "${entry}" = "${f[k + 2],,}" ] && gate=skip-setting
            done
        fi
        printf '%s\0' "${gate}"
    done
}
# The published tool's state options (see the header)
if [ "$1" = --capabilities ] && [ -f "${TOOL_STUB_DIR}/published" ]; then
    grep -v -e ' --' "${TOOL_STUB_CAPABILITIES}"
    exit 0
fi
if [ "$1" = state ] && [ "$(($# % 2))" = 0 ]; then
    accepted=$(awk -v q="${2:-}" '$1 == "state" && $2 == q' "${TOOL_STUB_PUBLISHED_OPTIONS}")
    for ((i = 2; i < ${#args[@]}; i += 2)); do
        if [ -z "${accepted}" ] || [[ "${accepted} " == *" ${args[i]} "* ]]; then
            continue
        fi
        if [ -f "${TOOL_STUB_DIR}/published" ]; then
            printf 'credfeto-orchestrator: state %s needs%s, each once, and nothing else\nUsage: credfeto-orchestrator state ...\n' \
                "$2" "${accepted#"state $2"}" >&2
            exit 2
        fi
        if ! grep -qxF -- "state $2 ${args[i]}" "${TOOL_STUB_CAPABILITIES}"; then
            printf 'tool stub: the published tool refuses state %s %s, and capabilities.txt has no "state %s %s" line\n' \
                "$2" "${args[i]}" "$2" "${args[i]}" >&2
            exit 2
        fi
    done
fi
# Answers given once come first, oldest first, each used by one call; then the newest standing answer
_answer() {
    local answer="$1"
    if [ -f "${answer}/run" ]; then
        set -- "${args[@]}"
        # shellcheck source=/dev/null
        source "${answer}/run" < "${stdin_file}"
        exit $?
    fi
    cat "${answer}/stdout"
    exit "$(cat "${answer}/status")"
}
_matches() {
    local words
    words=$(cat "$1/words")
    [ "${line}" = "${words}" ] || [[ "${line}" == "${words} "* ]]
}
for answer in $(ls -1 "${TOOL_STUB_DIR}/answers" | sort -n); do
    answer="${TOOL_STUB_DIR}/answers/${answer}"
    if [ -f "${answer}/once" ] && [ ! -f "${answer}/used" ] && _matches "${answer}"; then
        : > "${answer}/used"
        _answer "${answer}"
    fi
done
for answer in $(ls -1 "${TOOL_STUB_DIR}/answers" | sort -rn); do
    answer="${TOOL_STUB_DIR}/answers/${answer}"
    if [ ! -f "${answer}/once" ] && _matches "${answer}"; then
        _answer "${answer}"
    fi
done
case "$1 ${2:-}" in
    "config disk-space")
        # disk_space_available_kb as lib/core ran it before the tool did (slice 99), printing only a number, as the tool does
        work=""
        home=""
        for ((i = 2; i + 1 < ${#args[@]}; i += 2)); do
            case "${args[i]}" in
                --work) work="${args[i + 1]}" ;;
                --home) home="${args[i + 1]}" ;;
            esac
        done
        check_path="${work:-${home}}"
        [ -d "${check_path}" ] || check_path="${home}"
        available=$(df -k "${check_path}" 2> /dev/null | awk 'NR==2{print $4}')
        [[ ! "${available}" =~ ^[0-9]+$ ]] || printf '%s\n' "${available}"
        exit 0
        ;;
    "config env")
        # load_env_config's parse as lib/core ran it before the tool did (slice 97), printing the lines the tool
        # prints; the read itself is tested in C# (Credfeto.Orchestrator.Config.Tests)
        env_file="${XDG_CONFIG_HOME:-${HOME}/.config}/orchestrator/.env"
        [ -f "${env_file}" ] || exit 0
        gh_token=""
        gh_host=""
        while IFS= read -r env_line || [ -n "${env_line}" ]; do
            case "${env_line}" in
                DISCORD_WEBHOOK=* | DISCORD_WEBHOOK_BLOCKED=* | DISCORD_WEBHOOK_BLOCKED_ISSUE=* | DISCORD_WEBHOOK_BLOCKED_PR=* \
                    | DISCORD_WEBHOOK_AWAITING_APPROVAL=* | DISCORD_WEBHOOK_PERMISSIONS=* | DISCORD_WEBHOOK_SLOW_PULL=* \
                    | GH_TOKEN=* | GH_HOST=* | GIT_USER_NAME=* | GIT_USER_EMAIL=* | GIT_SIGNING_KEY=* | WHITELISTED_USERS=* \
                    | TRUSTED_APPS=* | CI_CHECK_TIMEOUT_MINUTES=* | KB_MCP_TOKEN=* | ORCHESTRATOR_CONTAINER_MEMORY=* \
                    | ORCHESTRATOR_CONTAINER_MEMORY_RESERVE_MB=* | ORCHESTRATOR_SKIP_REPOS=*)
                    env_name="${env_line%%=*}"
                    val="${env_line#*=}"
                    val="${val%$'\r'}"
                    case "${val}" in
                        '"'*'"') val="${val#?}"; val="${val%?}" ;;
                        "'"*"'") val="${val#?}"; val="${val%?}" ;;
                    esac
                    case "${env_name}" in
                        DISCORD_WEBHOOK*) printf 'set DISCORD_WEBHOOK_URL%s=%s\n' "${env_name#DISCORD_WEBHOOK}" "${val}" ;;
                        GH_TOKEN) gh_token="${val}" ;;
                        GH_HOST) gh_host="${val}" ;;
                        CI_CHECK_TIMEOUT_MINUTES)
                            if [[ "${val}" =~ ^[1-9][0-9]*$ ]]; then
                                printf 'set %s=%s\n' "${env_name}" "${val}"
                            else
                                printf "warn CI_CHECK_TIMEOUT_MINUTES must be a positive integer; ignoring '%s'\n" "${val}"
                            fi
                            ;;
                        KB_MCP_TOKEN)
                            case "${val}" in
                                *[!A-Za-z0-9._~+/=-]*)
                                    printf 'warn KB_MCP_TOKEN in .env holds characters a bearer token cannot contain; ignoring it\n'
                                    printf 'set KB_MCP_TOKEN=\n'
                                    ;;
                                *) printf 'set KB_MCP_TOKEN=%s\n' "${val}" ;;
                            esac
                            ;;
                        *) printf 'set %s=%s\n' "${env_name}" "${val}" ;;
                    esac
                    ;;
            esac
        done < "${env_file}"
        if [ -n "${gh_host}" ] && [ -n "${gh_token}" ]; then
            gh_host="${gh_host,,}"
            [ "${gh_host}" != api.github.com ] || gh_host=github.com
            printf 'export GH_HOST=%s\nexport GH_ENTERPRISE_TOKEN=%s\n' "${gh_host}" "${gh_token}"
            [ "${gh_host}" != github.com ] || printf 'export GH_TOKEN=%s\n' "${gh_token}"
        fi
        exit 0
        ;;
    "config required-tools")
        # check_required_tools as lib/core ran it before the tool did (slice 98)
        (
            unset PATH HOME
            for ((i = 2; i + 1 < ${#args[@]}; i += 2)); do
                case "${args[i]}" in
                    --path) PATH="${args[i + 1]}" ;;
                    --home) HOME="${args[i + 1]}" ;;
                esac
            done
            for tool in curl jq podman gh git awk grep flock timeout; do
                if ! command -v "${tool}" > /dev/null 2>&1; then
                    printf 'missing %s\n' "${tool}"
                    exit 0
                fi
            done
            if ! command -v sha256sum > /dev/null 2>&1 && ! command -v shasum > /dev/null 2>&1; then
                printf 'missing sha256sum or shasum\n'
            fi
            exit 0
        )
        exit $?
        ;;
    "config validate")
        # validate_config's checks as lib/core ran them before the tool did (slice 98), printing the lines the tool prints
        config_dir=""
        uid=""
        owner=""
        missing=" "
        gh_proxy=""
        for ((i = 2; i < ${#args[@]}; i++)); do
            case "${args[i]}" in
                --config-dir) config_dir="${args[++i]}" ;;
                --uid) uid="${args[++i]}" ;;
                --owner) owner="${args[++i]}" ;;
                --missing) missing+="${args[++i]} " ;;
                --gh-proxy) gh_proxy=1 ;;
            esac
        done
        if [ ! -f "${config_dir}/orchestrator/.env" ]; then
            printf 'error %s/orchestrator/.env is missing\n' "${config_dir}"
            printf 'hint Create it with: GIT_USER_NAME, GIT_USER_EMAIL, GIT_SIGNING_KEY, DISCORD_WEBHOOK\n'
        else
            for setting in GIT_USER_NAME GIT_USER_EMAIL GIT_SIGNING_KEY; do
                [[ "${missing}" != *" ${setting} "* ]] \
                    || printf 'error %s is not set in %s/orchestrator/.env\n' "${setting}" "${config_dir}"
            done
        fi
        if [ -z "${gh_proxy}" ] && [ ! -f "${config_dir}/gh/hosts.yml" ]; then
            printf "error %s/gh/hosts.yml is missing - run 'gh auth login' first\n" "${config_dir}"
        fi
        if [ -n "${owner}" ]; then
            token_file="${config_dir}/orchestrator/tokens/${owner}"
            if [ ! -f "${token_file}" ]; then
                printf 'error %s is missing - create it with the Claude OAuth token (chmod 600)\n' "${token_file}"
            else
                problem=""
                if [ -L "${token_file}" ]; then
                    problem=symlink
                elif [ "$(stat -c '%u' "${token_file}")" != "${uid}" ]; then
                    problem="wrong owner: uid $(stat -c '%u' "${token_file}"), expected uid ${uid}"
                else
                    case "$(stat -c '%a' "${token_file}")" in
                        600 | 400) ;;
                        *) problem="wrong mode: permissions $(stat -c '%a' "${token_file}")" ;;
                    esac
                fi
                [ -z "${problem}" ] || printf 'error %s is unsafe (%s) - must be a regular file you own with permissions 600 (run: chmod 600 %s)\n' \
                    "${token_file}" "${problem}" "${token_file}"
            fi
        fi
        exit 0
        ;;
    "predicate pr-annotate-required-checks")
        cat "${stdin_file}"
        exit 0
        ;;
    "predicate pr-latest-trusted-comment-timestamp" | "predicate pr-unaddressed-trusted-comments") exit 0 ;;
    "predicate issue-has-plan-comment")
        status=0
        jq -e '[.comments[]?.body // ""] | any(test("##\\s*Implementation Plan";"i"))' < "${stdin_file}" > /dev/null 2>&1 \
            || status=$?
        case "${status}" in
            0) exit 0 ;;
            1) exit 3 ;;
        esac
        exit 1
        ;;
    predicate\ *) exit 3 ;;
    "run issue-path")
        # A minimal Issue path (slices 126 and 127): the Issue read with gh, a closed, Blocked or assigned one skipped, then
        # the stand-in fingerprint below of what fingerprint_issue_json gave it against the saved one: unchanged is
        # skipped, anything else worked. The path itself is tested in C#
        mapfile -d '' -t fields < "${stdin_file}"
        _issue_answer() {
            printf '%s\0' issue "$1" "$2" 0 "$3" "$4" "" "" "${state:-}" "${title:-}" "${trusted:-}" "${fetched:-}" \
                "$5" 0 "$6" "$7" > "${args[3]}"
            exit 0
        }
        if [ -n "${TOOL_STUB_ISSUE_JSON_FILE:-}" ]; then
            json=$(cat "${TOOL_STUB_ISSUE_JSON_FILE}" 2> /dev/null) || json=""
            [ -f "${TOOL_STUB_ISSUE_JSON_FILE}" ] || json=""
        else
            json=$(gh issue view "${fields[0]}" --repo "${fields[1]}" \
                --json title,body,state,labels,comments,assignees,milestone 2> /dev/null) || json=""
        fi
        if [ -z "${json}" ]; then
            printf '\n! Failed to fetch state for Issue #%s in %s - skipping this item for now\n' "${fields[0]}" "${fields[1]}" >&2
            _issue_answer skip "" error "failed to fetch issue state - skipping this item for now" "" 0 0
        fi
        state=$(jq -r '.state // empty' <<< "${json}" 2> /dev/null)
        title=$(jq -r '.title // empty' <<< "${json}" 2> /dev/null)
        if [ "${state}" != OPEN ]; then
            printf '\n\342\206\222 Issue #%s in %s is no longer open - skipping\n' "${fields[0]}" "${fields[1]}"
            _issue_answer skip "" not-open "no longer open - skipping" "" 0 0
        fi
        blocked="${TOOL_STUB_ISSUE_BLOCKED:-}"
        if [ -z "${blocked}" ]; then
            blocked=false
            ! jq -e '[.labels[]?.name | ascii_downcase] | index("blocked")' <<< "${json}" > /dev/null 2>&1 || blocked=true
        fi
        if [ "${blocked}" = true ]; then
            printf '\n\342\206\222 Issue #%s in %s is blocked - skipping\n' "${fields[0]}" "${fields[1]}"
            _issue_answer skip "" blocked "blocked - skipping" "" 1 0
        fi
        if jq -e --arg me "${fields[10]}" '(.assignees // []) | length > 0 and (map(.login) | index($me) | not)' \
            <<< "${json}" > /dev/null 2>&1; then
            printf '\n\342\206\222 Issue #%s in %s is assigned to another user - standing off\n' "${fields[0]}" "${fields[1]}"
            _issue_answer skip "" human-driven "assigned to another user - standing off" "" 0 0
        fi
        trusted="${fields[21]}"
        if [ -z "${trusted}" ]; then
            trusted=$(ORCHESTRATOR_CFWF_MCP_URL="${fields[11]}" "$0" discovery trusted-logins --repo "${fields[1]}" \
                --owner "${fields[16]}" --whitelist "${fields[17]}" --creator "${fields[12]}" \
                --attempts "${fields[19]}" --delay-secs "${fields[20]}" < /dev/null) || trusted=""
            fetched="${trusted}"
        fi
        if [ -z "${trusted}" ]; then
            printf '\n! Failed to fetch trusted collaborators for %s - skipping this item for now\n' "${fields[1]}" >&2
            _issue_answer skip "" error "" "" 0 0
        fi
        hash=$({
            printf '%s\0' fingerprint issue --schema-version "${fields[7]}" --trusted-file "" --plan-approved false
            printf '%s%s' "${json}" "${trusted}"
        } | sha256sum)
        if [ "$(cat "${fields[4]}/Issue_${fields[0]}.fingerprint" 2> /dev/null)" = "2:stub-${hash%% *}" ]; then
            printf '\n\342\206\222 Issue #%s in %s unchanged - skipping\n' "${fields[0]}" "${fields[1]}"
            _issue_answer skip "" unchanged "unchanged - skipping" "${TOOL_STUB_ISSUE_OR_LATER:-false}" 0 1
        fi
        _issue_answer work "2:stub-${hash%% *}" "" "" "${TOOL_STUB_ISSUE_OR_LATER:-false}" 0 1
        ;;
    "run session")
        # A completed session (slice 127), its request's values logged as tool_stub_session_log asked. The session
        # itself is tested in C#
        declare -A request=()
        while IFS= read -r -d '' field; do
            request["${field%%=*}"]="${field#*=}"
        done < "${stdin_file}"
        if [ -f "${TOOL_STUB_DIR}/session.log" ]; then
            values=()
            while IFS= read -r name; do
                values+=("${request[${name}]:-}")
            done < "${TOOL_STUB_DIR}/session.names"
            # shellcheck disable=SC2059  # the format is the test's
            printf "$(cat "${TOOL_STUB_DIR}/session.format")" "${values[@]+"${values[@]}"}" \
                >> "$(cat "${TOOL_STUB_DIR}/session.log")"
        fi
        printf '%s\0' session completed 0 "" "" "" "" 0 "" "" "" "" 0 "" "" "" "" 0 "" "" "" > "$4"
        exit 0
        ;;
    "run work-prepare" | "run work-ready" | "run work-start" | "run work-prompts")
        # A minimal Work block (slice 127): a clean checkout already on the item's branch, the item's files found, its
        # counters, backstop and prompts asked of the stub itself (so those calls are logged and answered as before),
        # every step's lines printed. The steps themselves are tested in C# (Work*Tests)
        declare -A rec=()
        declare -a extra=()
        while IFS= read -r -d '' record; do
            case "${record%%=*}" in
                board-record | review-record) extra+=("${record#*=}") ;;
                *) rec["${record%%=*}"]="${record#*=}" ;;
            esac
        done < "${stdin_file}"
        named="${rec[type]} #${rec[id]} in ${rec[repo]}"
        values=()
        verdict=continue status_line=() head=() message="" unmark=""
        case "$2" in
            work-prepare)
                printf '\n\342\206\222 Found actionable %s - preparing...\n' "${named}"
                merge="" branch="" item_branch=main
                if [ "${rec[type]}" = PullRequest ]; then
                    merge="${rec[merge-state]:-UNKNOWN}" branch="${rec[head-branch]:-}"
                    [ -z "${branch}" ] || [ "${rec[cross-repository]:-}" = true ] || item_branch="${branch}"
                fi
                head_sha=""
                [ -f "${TOOL_STUB_DIR}/main-mocks" ] || head_sha=$(git -C "${rec[checkout]}" rev-parse HEAD 2> /dev/null)
                values=("${merge}" "${branch}" "" "${item_branch}" "${head_sha}" "${rec[incident-state]}"
                    "${rec[incident-name]}" "${rec[container]}" "")
                # The non-agentic rebase of a BEHIND or DIRTY pull request with no unaddressed trusted comment: each
                # attempt's branch logged to rebase-attempts; it has conflicts (handed to the agent) unless a test made
                # rebase-ok, when the idle budget is reset through the stub's own state and the item is skipped
                if [ -n "${branch}" ] && { [ "${merge}" = BEHIND ] || [ "${merge}" = DIRTY ]; } \
                    && [ "${rec[unaddressed]:-}" != true ]; then
                    printf '%s\n' "${branch}" >> "${TOOL_STUB_DIR}/rebase-attempts"
                    pr="PR #${rec[id]} in ${rec[repo]}"
                    if [ -f "${TOOL_STUB_DIR}/rebase-ok" ]; then
                        printf '\n\342\206\222 %s rebased non-agentically - updating fingerprint\n' "${pr}"
                        read -r total _ < <("$0" state invocations --session-dir "${rec[sessions]}" --type PullRequest \
                            --id "${rec[id]}"; printf '\n')
                        "$0" state save-invocations --session-dir "${rec[sessions]}" --type PullRequest --id "${rec[id]}" \
                            --total "${total}" --idle 0
                        printf '\n\342\206\222 %s rebased non-agentically - idle budget reset\n' "${pr}"
                        verdict=skip unmark=always
                    else
                        printf '\n\342\206\222 Non-agentic rebase of %s had conflicts - handing off to agent\n' "${pr}"
                    fi
                fi
                ;;
            work-ready)
                if [ -f "${TOOL_STUB_DIR}/main-mocks" ]; then
                    values=(/mock/.ai-instructions)
                elif [ -f "${rec[checkout]}/.ai-instructions" ]; then
                    values=("${rec[checkout]}/.ai-instructions")
                elif [ -f "${rec[rules]}/.ai-instructions" ]; then
                    values=("${rec[rules]}/.ai-instructions")
                else
                    printf '\n! Skipping %s: no .ai-instructions found - marking as blocked\n' "${named}" >&2
                    verdict=no-instructions values=("No .ai-instructions file was found for this repository (checked both the repo checkout and the rules clone), so the automation cannot determine what rules to follow. Blocking until this is resolved.")
                fi
                ;;
            work-start)
                read -r total idle < <("$0" state invocations --session-dir "${rec[sessions]}" --type "${rec[type]}" \
                    --id "${rec[id]}"; printf '\n')
                max="${rec[max-issue-total]}"
                [ "${rec[type]}" != PullRequest ] || max="${rec[max-pr-total]}"
                backstop=$("$0" state runaway-backstop --session-dir "${rec[sessions]}" --type "${rec[type]}" \
                    --id "${rec[id]}" --total "${total}" --max "${max}")
                printf '\n\342\206\222 Starting fresh single-phase session for %s\n' "${named}"
                container="${rec[ai-instructions]}"
                case "${container}" in
                    "${rec[checkout]}"/*) container="${rec[container-repo]}/${container#"${rec[checkout]}"/}" ;;
                    "${rec[rules]}"/*) container="${rec[container-rules]}/${container#"${rec[rules]}"/}" ;;
                esac
                stall=false
                ! "$0" state marker --session-dir "${rec[sessions]}" --type "${rec[type]}" --id "${rec[id]}" \
                    --kind background-stall || stall=true
                first=false
                [ "${rec[type]}:${backstop}" != PullRequest:first-touch ] || first=true
                values=("${total}" "${idle}" "${total} / ${max}" "${container}" "${stall}" "${first}" "")
                if [ "${backstop}" = runaway ]; then
                    verdict=runaway head=(0 0 1) status_line=("used ${total} agent invocations without converging - marking Blocked")
                    message="${named%% in *} in ${rec[repo]} used ${total} agent invocations without converging - marking Blocked"
                    [ "${rec[type]}" != PullRequest ] || message="PR #${message#*#}"
                    values[6]="runaway reason"
                fi
                ;;
            work-prompts)
                kind=issue
                [ "${rec[type]}" != PullRequest ] || kind=pr
                prompt=$(printf '%s\0' "repo-full=${rec[repo]}" "item=${rec[id]}" "repo-path=${rec[container-repo]}" \
                    | "$0" prompt "${kind}-launch")
                claude=$(printf '%s\0' "${extra[@]}" "item=${rec[id]}" "ai-instructions=${rec[container-ai-instructions]}" \
                    "repo-path=${rec[container-repo]}" "dirty-branch=${rec[dirty-branch]}" \
                    "background-stall=${rec[background-stall]}" "precheck-section=${rec[precheck-section]}" \
                    "trusted-logins=${rec[trusted]}" | "$0" prompt "${kind}-claude-md")
                if [ -f "${TOOL_STUB_DIR}/main-mocks" ]; then
                    prompt="mock-${kind}-prompt" claude="mock-${kind}-claude-md"
                fi
                first=0
                if [ -z "$(cat "${rec[sessions]}/Issue_${rec[id]}.fingerprint" 2> /dev/null)" ] \
                    && [ ! -f "${rec[sessions]}/Issue_${rec[id]}.infra-failures" ]; then
                    first=1
                fi
                values=("${prompt}" "${claude}" "" "${first}")
                ;;
        esac
        [ "${#head[@]}" -eq 3 ] || head=(0 0 0)
        printf '%s\0' "$2" "${verdict}" "${head[@]}" "${unmark}" "${message}" "${values[@]}" \
            "${status_line[@]+"${status_line[@]}"}" > "$4"
        exit 0
        ;;
    "run pr-path")
        # A minimal pull-request path (slice 127): the pivot finds no pull request the bot is driving (or the one
        # tool_stub_pivot_pr gave), and a pull request from the work queue, or the pivot's, goes on to the Work block
        # as the pull request tool_stub_pr_json gave (an open one with nothing pending by default), its fields the
        # discovery pr-fields stand-in's. The path itself is tested in C# (PullRequestPathTests)
        mapfile -d '' -t fields < "${stdin_file}"
        number="${fields[1]}" pivot="" issue=""
        if [ "${fields[0]}" = pivot ]; then
            if [ ! -f "${TOOL_STUB_DIR}/pivot-pr" ]; then
                printf '%s\0' pr-path no-pr "" Issue "${number}" "" 0 "" "" "" "" "" "" "" 0 > "$4"
                exit 0
            fi
            number=$(cat "${TOOL_STUB_DIR}/pivot-pr")
            pivot="${number}"
            issue='{"title":"T","body":"","state":"OPEN","labels":[],"comments":[],"assignees":[],"milestone":null}'
        fi
        json="${TOOL_STUB_DIR}/pr-json.${number}"
        [ -f "${json}" ] || json="${TOOL_STUB_DIR}/pr-json"
        [ -f "${json}" ] || printf '%s' '{"state":"OPEN","title":"T","body":"","isDraft":false,"labels":[],"headRefOid":"abc","comments":[],"reviews":[],"statusCheckRollup":[]}' > "${json}"
        mapfile -d '' -t read < <(stub_pr_fields "" 0 "${json}")
        {
            printf '%s\0' pr-path work "" PullRequest "${number}" "" 1 "" "" "" "" "${pivot}" "${issue}" "$(cat "${json}")" \
                "${#read[@]}" "${read[@]}"
            # The rest's records: pr_json, the comments, the required checks, the fingerprints, draft and merge state,
            # no unaddressed comment, no idle advance or next phase, no counters, caches or listing
            rest=("$(cat "${json}")" "[]" "[]" "" "" false "stub-pr-fp" "" "${read[1]}" "${read[2]}" false "" 0 \
                "" "" "" "" "" "")
            # A record tool_stub_pr_rest gave replaces the default
            for at in "${!rest[@]}"; do
                [ ! -f "${TOOL_STUB_DIR}/pr-rest.${at}" ] || rest[at]=$(cat "${TOOL_STUB_DIR}/pr-rest.${at}")
            done
            printf '%s\0' "${rest[@]}"
        } > "$4"
        exit 0
        ;;
    fingerprint\ *)
        hash=$({
            printf '%s\0' "$@" | sed -z 's#^/.*##'
            cat "${stdin_file}"
            cat "${TOOL_STUB_DIR}/file.${n}."* 2> /dev/null
        } | sha256sum)
        printf '2:stub-%s' "${hash%% *}"
        exit 0
        ;;
    "discord payload")
        # The option words go in on stdin, each ended by NUL, since jq would read --title and the like as its own
        { [ "$#" -lt 4 ] || printf '%s\0' "${@:4}"; } \
            | jq -R -s --arg kind "${3:-}" '(split("\u0000") | .[:-1]) as $a
                | {stub: ("discord payload " + $kind)}
                    + ([range(0; $a | length; 2) | {($a[.] | ltrimstr("--")): $a[. + 1]}] | add // {})'
        exit 0
        ;;
    "discord truncate" | "discord slice")
        cat "${stdin_file}"
        exit 0
        ;;
    "discord item-field")
        case "${4:-}" in
            title) jq -r '.title // empty' "${stdin_file}" ;;
            labels) jq -c '.labels // []' "${stdin_file}" ;;
            comments) jq -c '.comments // []' "${stdin_file}" ;;
            last-comment-body) jq -r '(.comments // []) | last | .body // empty' "${stdin_file}" ;;
            waiting-fields) jq -r '[.title // "", .headRefName // ""] | @tsv' "${stdin_file}" ;;
            *) exit 2 ;;
        esac
        exit $?
        ;;
    "discord item-status")
        jq -cn --arg type "${4:-}" --arg id "${6:-}" --arg repo "${8:-}" --arg reason "${10:-}" \
            '{type: $type, id: $id, repo: $repo, reason: $reason}'
        exit 0
        ;;
    "discord item-status-log")
        jq -s -c . "${stdin_file}"
        exit $?
        ;;
    "discord no-work-breakdown") exit 0 ;;
    "discord no-work-title")
        declare -A opt=()
        for ((i = 2; i + 1 < ${#args[@]}; i += 2)); do
            opt["${args[i]#--}"]="${args[i + 1]}"
        done
        detail=""
        for pair in blocked:blocked unchanged:unchanged active-repo:repo-active not-open:not-open errors:errors \
            human-driven:human-driven; do
            value="${opt[${pair%%:*}]:-}"
            if [[ "${value}" =~ ^[0-9]+$ ]] && [ "$((10#${value}))" -gt 0 ]; then
                detail="${detail:+${detail}, }${pair#*:}: ${value}"
            fi
        done
        printf '%sNo actionable work items found.%s\n' "${opt[owner]:+[${opt[owner]}] }" "${detail:+ (${detail})}"
        exit 0
        ;;
    checks\ *)
        # These stand-ins answer the way a minimal tool would, so the main loop's tests can run; the logic itself
        # is tested in C# (Credfeto.Orchestrator.Predicates.Tests, test/fixtures/checks-parity.json)
        declare -A opt=()
        for ((i = 2; i + 1 < ${#args[@]}; i += 2)); do
            opt["${args[i]#--}"]="${args[i + 1]}"
        done
        case "${2:-}" in
            has-blocked-label)
                jq -r '(.labels // [])[] | .name' "${stdin_file}" 2> /dev/null | grep -qi '^blocked$' && exit 0
                exit 1
                ;;
            priority-for-labels)
                jq -r '([.[]?.name // empty | ascii_downcase]) as $n
                    | first((["security", "Security"], ["urgent", "Urgent"], ["high", "High"], ["medium", "Medium"],
                        ["low", "Low"]) | select(.[0] as $p | $n | index($p)) | .[1]) // "Undefined"' \
                    "${stdin_file}" 2> /dev/null || printf 'Undefined'
                exit 0
                ;;
            merge-state-allows-settled)
                case "${opt[merge-state]:-}" in
                    DIRTY) exit 1 ;;
                    BEHIND) jq -e '.reviewDecision == "REVIEW_REQUIRED"' "${stdin_file}" > /dev/null 2>&1 || exit 1 ;;
                esac
                exit 0
                ;;
            session-progress-reason)
                pre="${opt[pre-board]:-}" post="${opt[post-board]:-}"
                if [ -n "${pre}" ] && [ -n "${post}" ] && [ "${pre}" != Unknown ] && [ "${post}" != Unknown ] \
                    && [ "${pre}" != "${post}" ]; then
                    printf 'board moved from %s to %s' "${pre}" "${post}"
                elif [ -n "${opt[post-comment-ts]:-}" ] && [[ "${opt[post-comment-ts]}" > "${opt[pre-comment-ts]:-}" ]]; then
                    printf 'a trusted comment arrived during the session and is left unaddressed for the next run'
                elif [ -n "${opt[pre-head]:-}" ] && [ -n "${opt[post-head]:-}" ] \
                    && [ "${opt[pre-head]}" != "${opt[post-head]}" ]; then
                    printf 'a commit was pushed'
                else
                    exit 1
                fi
                exit 0
                ;;
            clean-review-comment)
                case "${opt[status]:-}" in
                    "AI Security Review") printf 'Code review clean - advancing to security review (board moved by the orchestrator: the session reported no findings but did not move it)' ;;
                    "AI Coverage") printf 'Security review clean, advancing to coverage check (board moved by the orchestrator: the session reported no findings but did not move it)' ;;
                    *) exit 1 ;;
                esac
                exit 0
                ;;
            next-phase)
                if jq -e '.reviewDecision == "CHANGES_REQUESTED"' "${stdin_file}" > /dev/null 2>&1; then
                    printf 'PHASE C (address the requested changes)'
                    exit 0
                fi
                case "${opt[board-status]:-}" in
                    "Not Started" | Planning | Approved | Development)
                        printf 'PHASE C (finish any outstanding linked-issue work), otherwise PHASE D (simplify)' ;;
                    "AI Simplify") printf 'PHASE D (simplify)' ;;
                    "AI Review") printf 'PHASE E (code review)' ;;
                    "AI Security Review") printf 'PHASE F (security review)' ;;
                    "AI Coverage") printf 'PHASE G (coverage)' ;;
                    "Human Review")
                        if jq -e '.autoMergeRequest == null' "${stdin_file}" > /dev/null 2>&1; then
                            printf 'PHASE H (finalize)'
                        else
                            printf 'PHASE C (auto-merge is armed but the PR cannot merge: find and fix what is stopping it)'
                        fi
                        ;;
                    *) exit 1 ;;
                esac
                exit 0
                ;;
            required-check-names)
                printf '[]\n'
                exit 0
                ;;
            has-running-check-runs) exit 1 ;;
        esac
        ;;
    discovery\ board-* | discovery\ github-response-* | "discovery issue-number-by-title")
        # These stand-ins read the response as a minimal tool would, so the board and label tests can run; the reads
        # themselves are tested in C# (Credfeto.Orchestrator.Commands.Tests DiscoveryParityTests)
        declare -A opt=()
        for ((i = 2; i + 1 < ${#args[@]}; i += 2)); do
            opt["${args[i]#--}"]="${args[i + 1]}"
        done
        pagination='(.data.node.items.pageInfo.hasNextPage // false | tostring), (.data.node.items.pageInfo.endCursor // "")'
        case "${2} ${opt[field]:-}" in
            "board-approved-items "*)
                jq -r --arg opt "${opt[option-id]:-}" "${pagination}"', (.data.node.items.nodes[]
                    | select((.content | type) == "object") | select(.content.number? != null)
                    | select(.fieldValues.nodes | map(.optionId? // "") | any(. == $opt))
                    | "\(.content.repository.nameWithOwner)/\(.content.number)")' "${stdin_file}" 2> /dev/null ;;
            "board-item-statuses "*)
                jq -r "${pagination}"', (if (.data.node.items.nodes | length) == 0 then "empty" else "listed" end),
                    (.data.node.items.nodes[] | select((.content | type) == "object") | select(.content.number? != null)
                    | . as $item | ($item.fieldValues.nodes[] | select(.field.name? == "Status") | .optionId) as $o
                    | "\($item.content.repository.nameWithOwner)/\($item.content.number)\t\($o)")' \
                    "${stdin_file}" 2> /dev/null ;;
            "board-item-card "*)
                jq -r --arg p "${opt[project-id]:-}" '(.data.repository.issueOrPullRequest.projectItems.nodes? // null)
                    as $nodes | if $nodes == null then "unknown", ""
                    elif any($nodes[]; .project.id? == $p) then "present",
                        ([$nodes[] | select(.project.id? == $p) | .fieldValueByName.optionId? // empty][0] // "")
                    else "absent", "" end' "${stdin_file}" 2> /dev/null ;;
            "board-response-field node-id") jq -r '.node_id // ""' "${stdin_file}" 2> /dev/null ;;
            "board-response-field added-item-id")
                jq -r '.data.addProjectV2ItemById.item.id // ""' "${stdin_file}" 2> /dev/null ;;
            "board-response-field status-option-id")
                jq -r '.data.node.fieldValueByName.optionId // empty' "${stdin_file}" 2> /dev/null ;;
            "board-setup-issue "* | "issue-number-by-title "*)
                jq -r --arg t "${opt[title]:-}" 'map(select(.title == $t)) | .[0].number // empty' "${stdin_file}" \
                    2> /dev/null ;;
            "board-collaborator-lookup "*)
                jq -r '[.[] | select(. != "" and . != "copilot-pull-request-reviewer")] as $l | ($l | length),
                    (if ($l | length) > 0 then "query{" + ([range($l | length) | "u\(.):user(login:\"\($l[.])\"){id}"]
                    | join("")) + "}" else empty end)' "${stdin_file}" 2> /dev/null ;;
            "board-collaborator-invite "*)
                # shellcheck disable=SC2016
                jq -c --arg p "${opt[project-id]:-}" --argjson n "${opt[count]:-0}" \
                    --arg q 'mutation($p:ID!,$c:[ProjectV2Collaborator!]!){updateProjectV2Collaborators(input:{projectId:$p,collaborators:$c}){collaborators(first:5){nodes{...on User{login}}}}}' \
                    '[range($n) as $i | .data["u\($i)"].id? // empty
                        | select(type == "string" and . != "" and . != "null" and (startswith("{") | not))]
                    | if length == 0 then empty else {query: $q, variables: {p: $p, c: map({userId: ., role: "WRITER"})}} end' \
                    "${stdin_file}" 2> /dev/null ;;
            "github-response-field allow-auto-merge") jq -r '.allow_auto_merge // false' "${stdin_file}" 2> /dev/null ;;
            "github-response-field auto-merge-armed") jq -r '.autoMergeRequest != null' "${stdin_file}" 2> /dev/null ;;
            "github-response-field issue-texts") jq -r '.body, .comments[].body' "${stdin_file}" 2> /dev/null ;;
            "github-response-names label-names") jq -r '(.labels // [])[] | .name' "${stdin_file}" 2> /dev/null ;;
            *) false ;;
        esac || exit 3
        exit 0
        ;;
    "discovery pr-fields" | "discovery pr-fields-for" | "discovery issue-fields")
        # Stand-ins of the jq calls read_pr_fields' and read_issue_fields' callers ran before the tool did, so the main
        # loop's tests can run; the reads themselves are tested in C# (DiscoveryParityTests)
        me=""
        hasme=0
        if [ "${3:-}" = --me ]; then
            me="${4:-}"
            hasme=1
        fi
        common="${stub_jq_common}"
        if [ "$2" = issue-fields ]; then
            # shellcheck disable=SC2016
            jq -j --arg me "${me}" --arg hasme "${hasme}" "${common}"'
                [(.state | s), (.title | e),
                    (if $hasme == "1" then (try (((.assignees // []) | length > 0)
                        and ([(.assignees // [])[].login] | index($me) == null)) catch false) | b else "" end),
                    (try blocked catch false | b)]
                | .[] | . + "\u0000"' "${stdin_file}" 2> /dev/null || exit 3
            exit 0
        fi
        stub_pr_fields "${me}" "${hasme}" "${stdin_file}" || exit 3
        exit 0
        ;;
    "discovery pr-standoff")
        # A stand-in of the checks main's PR stand-off ran before the tool did (slice 102 of ~110), so the main loop's
        # tests can run; the decision itself is tested in C# (DiscoveryParityTests, test/fixtures/discovery-parity.json)
        declare -A opt=()
        hastrusted=0
        for ((i = 2; i + 1 < ${#args[@]}; i += 2)); do
            opt["${args[i]#--}"]="${args[i + 1]}"
            [ "${args[i]}" != --trusted-users ] || hastrusted=1
        done
        jq -s -e 'length == 1 and (.[0] | type == "object" or type == "null")' "${stdin_file}" > /dev/null 2>&1 || exit 3
        pr_jq() {
            jq -e --arg me "${opt[me]:-}" --arg email "${opt[email]:-}" --arg creator "${opt[creator]:-}" "$@" \
                "${stdin_file}" > /dev/null 2>&1
        }
        # shellcheck disable=SC2016
        identity='[(.commits // [])[] | ((.authors // []) | map(.login // "") | map(select(. != ""))) as $r
            | ($r | index($me) != null) or (($email != "") and ($r | length == 0)
                and ((.authors // []) | any((.email // "" | ascii_downcase) == ($email | ascii_downcase))))] | any'
        dependency_branch='((.headRefName // "") | test("^(depends|dependabot)/")) and ((.isCrossRepository // false) | not)'
        verdict=""
        if ! pr_jq "${identity}" && ! pr_jq "${dependency_branch}"; then
            rc=0
            # shellcheck disable=SC2016
            pr_jq '((.author.login // "") | ascii_downcase) as $l | ($l == ($me | ascii_downcase) or $l == ($creator | ascii_downcase))' \
                || rc=$?
            case "${rc}" in
                0) verdict=human-driven ;;
                1)
                    if [ "${hastrusted}" = 1 ] \
                        && ! pr_jq '[(.labels // [])[] | .name | ascii_downcase] | any(contains("dependencies"))'; then
                        rc=0
                        # shellcheck disable=SC2016
                        pr_jq --argjson trusted "${opt[trusted-users]}" '[(.commits // [])[] | (.authors // [])[] | .login // empty]
                            | any(. as $l | $l != $me and (($trusted | index($l)) != null))' || rc=$?
                        case "${rc}" in
                            0) verdict=human-driven ;;
                            1) ;;
                            *) verdict=authorship-unknown ;;
                        esac
                    fi
                    ;;
                *) verdict=authorship-unknown ;;
            esac
        fi
        if [ -z "${verdict}" ]; then
            verdict=none
            # shellcheck disable=SC2016
            if ! { [ "${hastrusted}" = 1 ] && pr_jq "${dependency_branch}" \
                && pr_jq --argjson trusted "${opt[trusted-users]}" '([$trusted[] | strings | ascii_downcase
                    | select(endswith("[bot]") | not)] - [($me | ascii_downcase), ($creator | ascii_downcase),
                    "copilot-pull-request-reviewer", ""]) as $adopters
                    | ([(.assignees // [])[] | .login // "" | ascii_downcase]
                        - ([$me, $creator] | map(ascii_downcase) - [""])) as $logins
                    | ($logins | length > 0) and all($logins[]; . as $login | $adopters | index($login) != null)'; } \
                && pr_jq '[(.assignees // [])[] | .login // "" | ascii_downcase] as $l
                    | ($l | length > 0) and ($l | index($me | ascii_downcase) == null)'; then
                verdict=assigned
            fi
        fi
        printf '%s\n' "${verdict}"
        exit 0
        ;;
    "discovery pr-ci-gate")
        # A stand-in of main's CI gate before the tool decided it (slice 103 of ~110): pr_json_has_pending_ci_checks, then
        # ci_checks_timed_out's clock, so the main loop's tests can run; the decision itself is tested in C#
        # (DiscoveryPrCiGateParityTests, test/fixtures/pr-ci-gate-parity.json)
        declare -A opt=()
        for ((i = 2; i + 1 < ${#args[@]}; i += 2)); do
            opt["${args[i]#--}"]="${args[i + 1]}"
        done
        if ! "$0" predicate pr-has-pending-ci-checks < "${stdin_file}" > /dev/null 2>&1; then
            printf 'clear\n'
            exit 0
        fi
        head="${opt[head-sha]-}"
        if [ -z "${head}" ]; then
            printf 'pending\n'
            exit 0
        fi
        saved=""
        [ ! -f "${opt[state-file]}" ] || saved=$(cat "${opt[state-file]}")
        started="${saved##* }"
        if [ -z "${saved}" ] || [ "${saved%% *}" != "${head}" ] || [[ ! "${started}" =~ ^[0-9]+$ ]] \
            || [[ "${started}" =~ ^0[0-9]*[89] ]]; then
            printf 'pending-restart\n'
            exit 0
        fi
        if [ $(((opt[now] - started) / 60)) -ge "${opt[timeout-minutes]}" ]; then
            printf 'timed-out\n'
        else
            printf 'pending\n'
        fi
        exit 0
        ;;
    "discovery feed-response-field")
        # Stand-ins of the self-install's bootstrap jq filters (lib/self-install), as a minimal tool would read the feed's
        # responses; the reads themselves are tested in C# (DiscoveryParityTests, test/fixtures/feed-responses-parity.json)
        # shellcheck disable=SC2016
        newest='[.versions[]? | strings | ascii_downcase | select(test($pattern))]
            | if length == 0 then empty else max_by(sub("-main$"; "") | split(".") | map(tonumber)) end'
        case "${4:-}" in
            newest-prerelease-version)
                jq -r --arg pattern '^[0-9]+([.][0-9]+){0,3}-main$' "${newest}" "${stdin_file}" 2> /dev/null ;;
            newest-stable-version) jq -r --arg pattern '^[0-9]+([.][0-9]+){0,3}$' "${newest}" "${stdin_file}" 2> /dev/null ;;
            catalog-entry-url)
                jq -r '.catalogEntry | if type == "object" then .["@id"] else . end | strings' "${stdin_file}" 2> /dev/null ;;
            package-sha512)
                jq -r 'select(.packageHashAlgorithm == "SHA512") | .packageHash | strings' "${stdin_file}" 2> /dev/null ;;
            *) false ;;
        esac || exit 3
        exit 0
        ;;
    "discovery project-status-field" | "discovery project-status-conversion")
        # Stand-ins of the jq programs lib/project-status ran before the tool did, as a minimal tool would read the board
        # and build the conversion's requests, whose values come on stdin joined by U+001F; the reads themselves are
        # tested in C# (DiscoveryParityTests, test/fixtures/project-status-parity.json and
        # project-status-conversion-parity.json)
        names='["Not Started","Planning","Approved","Development","AI Simplify","AI Review","AI Security Review","AI Coverage","Human Review","Complete"]'
        states='[{"name":"Not Started","color":"GRAY"},{"name":"Planning","color":"YELLOW"},{"name":"Approved","color":"BLUE"},{"name":"Development","color":"PURPLE"},{"name":"AI Simplify","color":"PURPLE"},{"name":"AI Review","color":"ORANGE"},{"name":"AI Security Review","color":"RED"},{"name":"AI Coverage","color":"RED"},{"name":"Human Review","color":"GREEN"},{"name":"Complete","color":"PINK"}]'
        renames='{"Not Started":"Todo","Development":"In Progress","Complete":"Done"}'
        legacy="Workflow Status"
        wf="Pull request linked to issue"
        # shellcheck disable=SC2016
        has_all='def has_all_states($names): ([(.options // [])[].name]) as $have | all($names[]; . as $n | $have | index($n) != null);'
        target='def target: if .closed then "Complete" else .legacy end;'
        values='split("\u001f") as $v'
        # shellcheck disable=SC2016
        case "${4:-}" in
            board-shape)
                jq -c --arg legacy "${legacy}" '{status: ([(.fields.nodes // [])[] | select(.name? == "Status")] | first),
                    legacy: ([(.fields.nodes // [])[] | select(.name? == $legacy)] | first),
                    workflows: (.workflows.nodes // [])}' "${stdin_file}" ;;
            converted)
                jq -c --argjson names "${names}" --arg wf "${wf}" "${has_all}"'(.status // {} | has_all_states($names))
                    and (.legacy == null)
                    and (([(.workflows // [])[] | select(.name == $wf and .enabled)] | length) == 0)' "${stdin_file}" ;;
            has-all-states) jq -c --argjson names "${names}" "${has_all}"' has_all_states($names)' "${stdin_file}" ;;
            status) jq -c '.status // empty' "${stdin_file}" ;;
            status-node) jq -c '.status' "${stdin_file}" ;;
            status-id) jq -r '.status // empty | .id // empty' "${stdin_file}" ;;
            legacy-id) jq -r '.legacy.id // empty' "${stdin_file}" ;;
            removed-workflow-id)
                jq -r --arg wf "${wf}" '[(.workflows // [])[] | select(.name == $wf and .enabled) | .id] | first // empty' \
                    "${stdin_file}" ;;
            id) jq -r '.id // empty' "${stdin_file}" ;;
            has-errors) jq -c '(.errors // []) | length > 0' "${stdin_file}" ;;
            error-messages) jq -r '(.errors // [])[].message' "${stdin_file}" ;;
            project-node) jq -c '.data.node' "${stdin_file}" ;;
            updated-field) jq -c '.data.updateProjectV2Field.projectV2Field // empty' "${stdin_file}" ;;
            items-page) jq -c '.data.node.items // empty' "${stdin_file}" ;;
            item-rows)
                jq -c '.nodes[] | {id, closed: ((.content.state // "") as $s | $s == "CLOSED" or $s == "MERGED"),
                    legacy: (.legacy.name // null), status: (.status.name // null)}' "${stdin_file}" ;;
            has-next-page) jq -r '.pageInfo.hasNextPage' "${stdin_file}" ;;
            end-cursor) jq -r '.pageInfo.endCursor' "${stdin_file}" ;;
            raw-id) jq -r '.id' "${stdin_file}" ;;
            extra-option-names)
                jq -r --argjson n "${names}" '[.[] | select((.name as $x | $n | index($x)) == null) | .name] | join(", ")' \
                    "${stdin_file}" ;;
            options-input)
                jq -c --argjson states "${states}" --argjson renames "${renames}" '(.options // []) as $opts
                    | [$states[] as $s
                        | ([$opts[] | select(.name == $s.name)] | first) as $same
                        | ([$opts[] | select(.name == ($renames[$s.name] // ""))] | first) as $old
                        | if $same != null then {id: $same.id, name: $s.name, color: ($same.color // $s.color),
                            description: ($same.description // "")}
                          elif $old != null then {id: $old.id, name: $s.name, color: $s.color, description: ""}
                          else {name: $s.name, color: $s.color, description: ""}
                          end] as $wanted
                    | ([$wanted[] | .id // empty]) as $used
                    | $wanted + [$opts[] | select((.id as $i | $used | index($i)) == null)
                        | {id, name, color: (.color // "GRAY"), description: (.description // "")}]' "${stdin_file}" ;;
            item-writes)
                opts=$(head -n 1 "${stdin_file}" | jq -c '.options // []') \
                    && tail -n +2 "${stdin_file}" | jq -rs --argjson opts "${opts}" "${target}"'
                        .[] | select(target != null and target != .status)
                        | target as $t | [.id, ([$opts[] | select(.name == $t) | .id] | first // ""), $t]
                        | join("\u001f")' ;;
            mismatches) jq -sc "${target}"' [.[] | select(target != null and target != .status) | .id]' "${stdin_file}" ;;
            read-project-request)
                jq -Rsc "${values}"' | {query: "query($p:ID!){node(id:$p){... on ProjectV2{fields(first:50){nodes{... on ProjectV2SingleSelectField{id name options{id name color description}}}} workflows(first:30){nodes{id name enabled}}}}}", variables: {p: $v[0]}}' \
                    "${stdin_file}" ;;
            update-field-request)
                jq -Rsc "${values}"' | {query: "mutation($f:ID!,$o:[ProjectV2SingleSelectFieldOptionInput!]!){updateProjectV2Field(input:{fieldId:$f,singleSelectOptions:$o}){projectV2Field{... on ProjectV2SingleSelectField{id name options{id name color description}}}}}", variables: {f: $v[0], o: ($v[1] | fromjson)}}' \
                    "${stdin_file}" ;;
            read-items-request)
                jq -Rsc "${values}"' | {query: "query($p:ID!,$c:String,$legacy:String!){node(id:$p){... on ProjectV2{items(first:100,after:$c){pageInfo{hasNextPage endCursor} nodes{id content{... on Issue{state} ... on PullRequest{state}} legacy:fieldValueByName(name:$legacy){... on ProjectV2ItemFieldSingleSelectValue{name}} status:fieldValueByName(name:\"Status\"){... on ProjectV2ItemFieldSingleSelectValue{name}}}}}}}", variables: ({p: $v[0], legacy: $v[2]} + (if $v[1] == "" then {} else {c: $v[1]} end))}' \
                    "${stdin_file}" ;;
            set-item-request)
                jq -Rsc "${values}"' | {query: "mutation($p:ID!,$i:ID!,$f:ID!,$o:String!){updateProjectV2ItemFieldValue(input:{projectId:$p,itemId:$i,fieldId:$f,value:{singleSelectOptionId:$o}}){projectV2Item{id}}}", variables: {p: $v[0], i: $v[1], f: $v[2], o: $v[3]}}' \
                    "${stdin_file}" ;;
            delete-field-request)
                jq -Rsc "${values}"' | {query: "mutation($f:ID!){deleteProjectV2Field(input:{fieldId:$f}){projectV2Field{... on ProjectV2SingleSelectField{id}}}}", variables: {f: $v[0]}}' \
                    "${stdin_file}" ;;
            delete-workflow-request)
                jq -Rsc "${values}"' | {query: "mutation($w:ID!){deleteProjectV2Workflow(input:{workflowId:$w}){deletedWorkflowId}}", variables: {w: $v[0]}}' \
                    "${stdin_file}" ;;
            *) false ;;
        esac 2> /dev/null || exit 3
        exit 0
        ;;
    "discovery work-list" | "discovery work-items" | "discovery item-gates" | "discovery queued-items" \
        | "discovery priorities" | "discovery trusted-logins" \
        | "discovery github-incident" | "discovery github-gate" | "discovery work-queue")
        # These stand-ins answer as a minimal tool would, with the jq programs and checks the shell ran before the tool
        # did, so the main loop's tests can run; the reads themselves are tested in C#
        # (Credfeto.Orchestrator.Commands.Tests DiscoveryParityTests, test/fixtures/discovery-parity.json)
        declare -A opt=()
        declare -a components=() impacts=() outages=()
        for ((i = 2; i + 1 < ${#args[@]}; i += 2)); do
            case "${args[i]}" in
                --component) components+=("${args[i + 1]}") ;;
                --serious-impact) impacts+=("${args[i + 1]}") ;;
                --outage-status) outages+=("${args[i + 1]}") ;;
                *) opt["${args[i]#--}"]="${args[i + 1]}" ;;
            esac
        done
        # shellcheck disable=SC2016
        fields='.[] | (.id, .itemType, .repository, .priority) | (if type == "string" then . else tostring end) + "\u0000"'
        case "$2" in
            work-list)
                list=$(cat "${stdin_file}")
                if [ -n "${opt[owner]:-}" ]; then
                    list=$(printf '%s' "${list}" | jq -c --arg owner "${opt[owner]}" \
                        '[.[] | select(.repository | startswith($owner + "/"))]' 2> /dev/null) || exit 3
                fi
                count=$(printf '%s' "${list}" | jq 'length' 2> /dev/null)
                [[ "${count}" =~ ^[0-9]+$ ]] || exit 3
                printf '%s\n' "${count}"
                [ -z "${opt[owner]:-}" ] || printf '%s\n' "${list}"
                exit 0
                ;;
            work-items)
                jq -j "${fields}" "${stdin_file}" 2> /dev/null || exit 3
                exit 0
                ;;
            item-gates)
                stub_item_gates "${stdin_file}" || exit 3
                exit 0
                ;;
            work-queue)
                # Main's tests hand the feed on stdin with TOOL_STUB_WORK_QUEUE_FEED=stdin (test/oneshot_helper.bash);
                # otherwise the feed is read with curl as the priorities stand-in reads it
                url="${opt[url]:-}"
                if [ -n "${opt[user]:-}" ]; then
                    url+="?user=$(jq -rn --arg u "${opt[user]}" '$u|@uri')"
                fi
                if [ "${TOOL_STUB_WORK_QUEUE_FEED:-}" = stdin ]; then
                    list=$(cat "${stdin_file}")
                else
                    list=""
                    fetched=0
                    for ((attempt = 1; attempt <= ${opt[attempts]:-1}; attempt++)); do
                        if body=$(curl --silent --fail --connect-timeout 10 --max-time 60 "${url}" 2> /dev/null); then
                            fetched=1
                            break
                        fi
                    done
                    if [ "${fetched}" -eq 0 ]; then
                        printf 'unreachable\0%s\0' "${url}"
                        exit 0
                    fi
                    if ! list=$(printf '%s' "${body}" | jq -c '[.priorities[]
                        | select((.status == "Open" or .status == "Draft") and .isOnHold == false)]' 2> /dev/null); then
                        printf 'unparseable\0%s\0' "${url}"
                        exit 0
                    fi
                fi
                if [ -n "${opt[owner]:-}" ]; then
                    list=$(printf '%s' "${list}" | jq -c --arg owner "${opt[owner]}" \
                        '[.[] | select(.repository | startswith($owner + "/"))]' 2> /dev/null) || exit 3
                fi
                count=$(printf '%s' "${list}" | jq 'length' 2> /dev/null)
                [[ "${count}" =~ ^[0-9]+$ ]] || exit 3
                printf 'ok\0%s\0%s\0' "${count}" "${list}"
                if [ "${count}" -eq 0 ]; then
                    printf '0\0'
                    exit 0
                fi
                list_file="${TOOL_STUB_DIR}/work-queue.${n}"
                printf '%s' "${list}" > "${list_file}"
                stub_item_gates "${list_file}" > "${list_file}.gates" || exit 3
                mapfile -d '' -t g < "${list_file}.gates"
                printf '%s\0' "${g[@]:0:$((${#g[@]} - count))}"
                jq -j "${fields}" "${list_file}" 2> /dev/null || exit 3
                printf '%s\0' "${g[@]:$((${#g[@]} - count))}"
                exit 0
                ;;
            queued-items)
                jq -r --arg repo "${opt[repo]:-}" '.[] | select(.repository == $repo)
                    | [.itemType, (.id | tostring), ((.isOnHold // false) | tostring)] | @tsv' "${stdin_file}" \
                    2> /dev/null || exit 3
                exit 0
                ;;
            priorities)
                url="${opt[url]:-}"
                if [ -n "${opt[user]:-}" ]; then
                    url+="?user=$(jq -rn --arg u "${opt[user]}" '$u|@uri')"
                fi
                for ((attempt = 1; attempt <= ${opt[attempts]:-1}; attempt++)); do
                    if body=$(curl --silent --fail --connect-timeout 10 --max-time 60 "${url}" 2> /dev/null); then
                        printf '%s' "${body}" | jq -c '[.priorities[]
                            | select((.status == "Open" or .status == "Draft") and .isOnHold == false)]' \
                            2> /dev/null || exit 3
                        exit 0
                    fi
                done
                exit 1
                ;;
            trusted-logins)
                for ((attempt = 1; attempt <= ${opt[attempts]:-1}; attempt++)); do
                    if collaborators=$(gh api "repos/${opt[repo]:-}/collaborators" --paginate --jq '.[].login' 2> /dev/null); then
                        {
                            [ -z "${opt[owner]:-}" ] || printf '%s\n' "${opt[owner]}"
                            printf '%s\n' "${collaborators}"
                            printf '%s\n' copilot-pull-request-reviewer 'github-advanced-security[bot]'
                            printf '%s' "${opt[apps]:-},${opt[whitelist]:-}" | tr ',' '\n' | sed 's/^ *//; s/ *$//'
                        } | jq -R -s -c --arg creator "${opt[creator]:-}" \
                            'split("\n") | map(select(length > 0 and . != $creator)) | unique'
                        exit 0
                    fi
                done
                exit 1
                ;;
            github-incident | github-gate)
                incident_rc=0
                result=""
                status_json=$(curl --silent --fail --location "${opt[url]:-}" 2> /dev/null) || incident_rc=1
                [ "${incident_rc}" -ne 0 ] || result=$(printf '%s' "${status_json}" | jq -er \
                    --argjson used "$(jq -cn '$ARGS.positional' --args "${components[@]+"${components[@]}"}")" \
                    --argjson impacts "$(jq -cn '$ARGS.positional' --args "${impacts[@]+"${impacts[@]}"}")" \
                    --argjson outages "$(jq -cn '$ARGS.positional' --args "${outages[@]+"${outages[@]}"}")" '
                    def flat: tostring | gsub("[\t\r\n]"; " ");
                    def member($list): . as $v | any($list[]; . == $v);
                    if (type == "object") and ((.incidents | type) == "array") then
                        ((.components // []) as $c
                            | if ($c | type) == "array"
                              then [ $c[] | select(type == "object")
                                  | {key: ((.name // "") | tostring), value: ((.status // "") | tostring)} ] | from_entries
                              else {} end) as $live
                        | [ .incidents[] | select(type == "object")
                            | [ (.components // [])[]? | (.name? // "") | select(type == "string") | select(member($used)) ]
                                as $hit
                            | select($hit | length > 0)
                            | { name: ((.name // "unnamed incident") | flat), created: ((.created_at // "unknown time") | flat),
                                serious: (((.impact // "") | tostring | member($impacts))
                                    or any($hit[]; ($live[.] // "") | member($outages))),
                                component: ($hit[0] | flat),
                                state: (($live[$hit[0]] // "unknown") | if . == "" then "unknown" else . end | flat) } ]
                        | if length == 0 then ""
                          elif any(.[]; .serious) then first(.[] | select(.serious)) | "serious\t\(.name)\t\(.created)"
                          else first | "minor\t\(.name)\t\(.created)\t\(.component): \(.state)" end
                    else error("unexpected status JSON") end' 2> /dev/null) || incident_rc=1
                if [ "${incident_rc}" -eq 0 ]; then
                    if [ -z "${result}" ]; then
                        incident_rc=4
                    elif [ "${result%%$'\t'*}" != serious ]; then
                        incident_rc=3
                    fi
                fi
                incident_line="${result#*$'\t'}"
                if [ "$2" = github-incident ]; then
                    if [ "${incident_rc}" -eq 0 ] || [ "${incident_rc}" -eq 3 ]; then
                        printf '%s\n' "${incident_line}"
                    fi
                    exit "${incident_rc}"
                fi
                # github-gate: main's decision as it made it before the tool did (slice 100)
                incident_rest="${incident_line#*$'\t'}"
                case "${incident_rc}" in
                    0) printf 'skip GitHub incident open (%s, since %s) - skipping work this tick\n' \
                        "${incident_line%%$'\t'*}" "${incident_rest}" ;;
                    3) printf 'warn GitHub incident open (%s, since %s, %s) - minor, continuing\n' \
                        "${incident_line%%$'\t'*}" "${incident_rest%%$'\t'*}" "${incident_rest#*$'\t'}" ;;
                    1) printf 'warn Could not read GitHub status from %s - carrying on as if GitHub is healthy\n' \
                        "${opt[url]:-}" ;;
                esac
                exit 0
                ;;
        esac
        ;;
    "prompt check-length")
        prompt=$(
            cat "${stdin_file}"
            printf x
        )
        prompt=${prompt%x}
        printf '%s\n' "${#prompt}"
        [ "${#prompt}" -gt "${4:-0}" ] && exit 3
        exit 0
        ;;
    prompt\ ?*)
        printf 'tool stub: prompt %s\n' "$2"
        tr '\0' '\n' < "${stdin_file}"
        exit 0
        ;;
    "agent stop-ssh-agent") exit 0 ;;
    "agent ssh-key-state") exit 0 ;;
    "podman background-stall" | "podman diagnostic-refusal" | "podman tool-denied-quit" \
        | "podman review-result-marker" | "podman clean-review")
        # The session-outcome heuristics as lib/podman matched them before the tool did, so main-loop tests keep their
        # answers; the heuristics themselves are tested in C# (SessionTextParityTests, test/fixtures/podman-text-parity.json)
        declare -A opt=()
        for ((i = 2; i + 1 < ${#args[@]}; i += 2)); do
            opt["${args[i]#--}"]="${args[i + 1]}"
        done
        text=$(
            cat "${stdin_file}"
            printf x
        )
        text=${text%x}
        text=${text%$'\n'}
        shopt -s nocasematch
        _stub_marker() {
            local line trimmed seen_clean=0
            while IFS= read -r line || [ -n "${line}" ]; do
                trimmed="${line,,}"
                trimmed="${trimmed#"${trimmed%%[![:space:]]*}"}"
                trimmed="${trimmed%"${trimmed##*[![:space:]]}"}"
                if [ "${trimmed}" = "${opt[findings-marker],,}" ]; then
                    printf 'FINDINGS'
                    return 0
                fi
                [ "${trimmed}" != "${opt[clean-marker],,}" ] || seen_clean=1
            done <<< "$1"
            [ "${seen_clean}" -eq 0 ] || printf 'CLEAN'
        }
        _stub_without_negated() {
            local rest="${1,,}"
            while [[ "${rest}" =~ ${opt[negated]} ]]; do
                rest="${rest/"${BASH_REMATCH[0]}"/ }"
            done
            printf '%s' "${rest}"
        }
        case "$2" in
            background-stall | diagnostic-refusal)
                [[ "${text}" =~ ${opt[pattern]} ]] || exit 1
                exit 0
                ;;
            tool-denied-quit)
                [[ "${text}" =~ ${opt[mention]} ]] && [[ "${text}" =~ ${opt[give-up]} ]] || exit 1
                rest=$(_stub_without_negated "${text}")
                [[ "${rest}" =~ ${opt[workaround]} ]] && exit 1
                exit 0
                ;;
            review-result-marker)
                _stub_marker "${text}"
                exit 0
                ;;
            clean-review)
                case "$(_stub_marker "${text}")" in
                    CLEAN) exit 0 ;;
                    FINDINGS) exit 1 ;;
                esac
                [[ "${text}" =~ ${opt[clean]} ]] || exit 1
                rest=$(_stub_without_negated "${text}")
                [[ "${rest}" =~ ${opt[findings]} ]] && exit 1
                exit 0
                ;;
        esac
        ;;
    "podman rate-limit-resume")
        # The resume time as handle_claude_is_error worked it out before the tool did, so the 429 tests keep their
        # answers; the reading itself is tested in C# (RateLimitResumeParityTests, podman-rate-limit-parity.json)
        declare -A opt=()
        for ((i = 2; i + 1 < ${#args[@]}; i += 2)); do
            opt["${args[i]#--}"]="${args[i + 1]}"
        done
        text=$(
            cat "${stdin_file}"
            printf x
        )
        text=${text%x}
        text=${text%$'\n'}
        regex='resets (([A-Z][a-z]{2} [0-9]+), )?([0-9]+)(:[0-9]+)?(am|pm) \(([^)]+)\)'
        [[ "${text}" =~ ${regex} ]] || exit 1
        day_month="${BASH_REMATCH[2]:-today}"
        hour="${BASH_REMATCH[3]}"
        minutes="${BASH_REMATCH[4]#:}"
        ampm="${BASH_REMATCH[5]}"
        tz="${BASH_REMATCH[6]}"
        [ -n "${minutes}" ] || minutes=00
        case "${tz}" in
            *[!a-zA-Z0-9/_+-]*) exit 1 ;;
        esac
        if [ "${ampm}" = pm ] && [ "${hour}" != 12 ]; then
            hour=$((hour + 12))
        elif [ "${ampm}" = am ] && [ "${hour}" = 12 ]; then
            hour=0
        fi
        reset=$(TZ="${tz}" date -d "${day_month} ${hour}:${minutes}" +%s 2> /dev/null) || exit 1
        if [ "${day_month}" = today ] && [ "${reset}" -le "${opt[now]}" ]; then
            reset=$(TZ="${tz}" date -d "tomorrow ${hour}:${minutes}" +%s 2> /dev/null) || exit 1
        fi
        printf '%s\n' "$((reset + opt[buffer]))"
        exit 0
        ;;
    "podman pull-image" | "podman create-secret")
        # The two writes as lib/podman ran them in bash before the tool always did (slice 89), so a test's podman stub
        # is asked as before; the writes themselves are tested in C# (test/fixtures/podman-writes-parity.json)
        if [ "$#" -ne 4 ] || { [ "$2" = pull-image ] && [ "$3" != --image ]; } \
            || { [ "$2" = create-secret ] && [ "$3" != --name ]; }; then
            printf 'credfeto-orchestrator: podman %s: unexpected arguments: %s\n' "$2" "${*:3}" >&2
            exit 2
        fi
        if [ "$2" = pull-image ]; then
            podman pull "$4" < /dev/null || exit 1
        else
            podman secret create "$4" - < "${stdin_file}" || exit 1
        fi
        exit 0
        ;;
    "podman remove-container" | "podman prune-images" | "podman remove-secrets")
        # The three writes as lib/podman ran them in bash before the tool always did (slice 95), so a test's podman stub
        # is asked as before; the writes themselves are tested in C# (test/fixtures/podman-writes-parity.json)
        names=()
        hide=0
        for ((i = 2; i < ${#args[@]}; i++)); do
            case "${args[i]}" in
                --name)
                    [ "$((i + 1))" -lt "${#args[@]}" ] || names=(--)
                    names+=("${args[i + 1]:-}")
                    i=$((i + 1))
                    ;;
                --hide-output) [ "$2" = remove-container ] && hide=$((hide + 1)) || names=(-- --) ;;
                *) names=(-- --) ;;
            esac
        done
        if { [ "$2" = prune-images ] && [ "$#" -ne 2 ]; } \
            || { [ "$2" = remove-container ] && { [ "${#names[@]}" -ne 1 ] || [ "${hide}" -gt 1 ]; }; } \
            || { [ "$2" = remove-secrets ] && [ "${#names[@]}" -eq 0 ]; } \
            || [ "${names[0]:-}" = -- ]; then
            printf 'credfeto-orchestrator: podman %s: unexpected arguments: %s\n' "$2" "${*:3}" >&2
            exit 2
        fi
        case "$2" in
            remove-container)
                if [ "${hide}" = 1 ]; then
                    podman rm -f "${names[0]}" < /dev/null > /dev/null 2>&1 || exit 1
                else
                    podman rm -f "${names[0]}" < /dev/null || exit 1
                fi
                ;;
            prune-images) podman image prune --force < /dev/null > /dev/null 2>&1 ;;
            remove-secrets) podman secret rm "${names[@]}" < /dev/null > /dev/null 2>&1 ;;
        esac
        exit 0
        ;;
    "podman run-container")
        # The container run as lib/podman ran it in bash before the tool always did (slice 95): the podman arguments
        # NUL-ended on stdin, "started" and then timeout's status in the status file; the run itself is tested in C#
        # (test/fixtures/podman-run-parity.json)
        declare -A opt=()
        bad=0
        for ((i = 2; i < ${#args[@]}; i += 2)); do
            case "${args[i]}" in
                --timeout | --kill-after | --logged-arguments | --status-file)
                    if [ "$((i + 1))" -ge "${#args[@]}" ] || [ -n "${opt[${args[i]#--}]+set}" ]; then
                        bad=1
                    else
                        opt["${args[i]#--}"]="${args[i + 1]}"
                    fi
                    ;;
                *) bad=1 ;;
            esac
        done
        if [ "${bad}" = 1 ] || [ "${#opt[@]}" -ne 4 ]; then
            printf 'credfeto-orchestrator: podman run-container: unexpected arguments: %s\n' "${*:3}" >&2
            exit 2
        fi
        run_args=()
        mapfile -d '' -t run_args < "${stdin_file}"
        printf 'started\n' > "${opt[status-file]}" || exit 125
        timeout --kill-after="${opt[kill-after]}" "${opt[timeout]}" podman "${run_args[@]}" < /dev/null
        status=$?
        printf '%s\n' "${status}" >> "${opt[status-file]}"
        exit "${status}"
        ;;
    "podman container-exists" | "podman has-container" | "podman container-running" | "podman image-exists" \
        | "podman image-sha")
        # The podman commands lib/podman ran before the tool answered its reads, so a test's podman stub answers them;
        # the queries themselves are tested in C# (PodmanParityTests, test/fixtures/podman-parity.json)
        declare -A opt=()
        for ((i = 2; i + 1 < ${#args[@]}; i += 2)); do
            opt["${args[i]#--}"]="${args[i + 1]}"
        done
        case "$2" in
            container-exists) podman inspect "${opt[name]:-}" > /dev/null 2>&1 || exit 1 ;;
            has-container) podman container exists "${opt[name]:-}" > /dev/null 2>&1 || exit 1 ;;
            container-running)
                [ "$(podman inspect --format '{{.State.Running}}' "${opt[name]:-}" 2> /dev/null)" = true ] || exit 1
                ;;
            image-exists) podman image exists "${opt[image]:-}" < /dev/null || exit 1 ;;
            image-sha)
                sha=$(podman inspect --format '{{range .Config.Env}}{{println .}}{{end}}' "${opt[image]:-}" 2> /dev/null \
                    | sed -n 's/^IMAGE_SHA_DEVELOPMENT_AGENT=//p')
                [ -n "${sha}" ] || exit 1
                printf '%s' "${sha}"
                ;;
        esac
        exit 0
        ;;
    "podman result-text" | "podman result-error-text" | "podman result-terminal-reason" \
        | "podman result-api-error-status" | "podman result-is-error" | "podman result-type-check" \
        | "podman result-object-check" | "podman denials-summary" | "podman denied-command-names")
        # The Claude result reads as lib/podman ran them with jq before the tool did, answering as the tool does: jq's
        # stdout, exit 0 where jq exits 0 and 1 where it fails, so main-loop tests that feed real result JSON keep their
        # answers; the reads themselves are tested in C# (test/fixtures/podman-result-parity.json)
        case "$2" in
            result-text) program='.result // ""' ;;
            result-error-text) program='.result // "Unknown error"' ;;
            result-terminal-reason) program='.terminal_reason // ""' ;;
            result-api-error-status) program='.api_error_status // ""' ;;
            result-is-error) program='.is_error // false' ;;
            result-type-check) program='.type == "result"' ;;
            result-object-check) program='type == "object" and (has("result") or has("is_error"))' ;;
            denials-summary)
                program='
        def to_obj: if type == "object" then . else {tool_name: "malformed-denial-entry", tool_input: {raw: .}} end;
        def trunc: if (length > 200) then .[0:200] + "...(truncated)" else . end;
        (.permission_denials // []) as $raw
        | ($raw | if type == "array" then . else [] end | map(to_obj)) as $d
        | $d[]
        | ((.tool_input // {}) as $ti |
            if ($ti | type) == "object"
            then ($ti.command // $ti.file_path // ($ti | tostring | trunc))
            else ($ti | tostring | trunc)
            end) as $detail
        | "- \(.tool_name // "unknown"): \($detail)"
        | gsub("[\r\n]+"; " ")
        '
                ;;
            denied-command-names)
                program='
        def options_with_value:
            {
                "sudo": ["-u", "-g", "-C", "-D", "-h", "-p", "-r", "-t", "-U",
                         "--user", "--group", "--close-from", "--chdir", "--host", "--prompt", "--role", "--type", "--other-user"],
                "env": ["-u", "-C", "-S", "--unset", "--chdir", "--split-string"],
                "xargs": ["-I", "-n", "-d", "-L", "-P", "-s", "-E", "-a",
                          "--max-args", "--delimiter", "--max-procs", "--max-chars", "--arg-file"],
                "time": ["-o", "-f", "--output", "--format"]
            };
        def skip_wrapper_options($wrapper):
            if length == 0 then .
            elif .[0] == "--" then .[1:]
            elif .[0] | startswith("-")
            then (if (.[0] | IN(options_with_value[$wrapper] // [] | .[])) | not then .[1:]
                  elif (.[1] // "") | test("^[\"'\''][^\"'\'']*$") then []
                  else .[2:]
                  end)
                 | skip_wrapper_options($wrapper)
            else .
            end;
        def program_word:
            if length == 0 then ""
            elif .[0] | test("^([A-Za-z_][A-Za-z0-9_]*=|[({]+$)")
            then .[1:] | program_word
            elif .[0] | IN("env", "sudo", "command", "exec", "nohup", "time", "xargs")
            then .[0] as $wrapper | .[1:] | skip_wrapper_options($wrapper) | program_word
            else .[0]
            end;
        def plain_name($re): if test($re) then . else "(other)" end;
        (.permission_denials // []) | if type == "array" then . else [] end
        | map(select(type == "object")
            | if .tool_name == "Bash"
              then ((.tool_input // {}) | if type == "object" then (.command // "") else "" end
                    | tostring | [splits("\\s+") | select(length > 0)] | program_word
                    | sub("^[({\"'\'']+"; "") | sub("[\"'\'')}]+$"; "") | split("/") | last // ""
                    | plain_name("^[A-Za-z0-9][A-Za-z0-9._+-]{0,39}$"))
              else (.tool_name // "") | tostring | plain_name("^[A-Za-z0-9][A-Za-z0-9_.+-]{0,59}$")
              end)
        | unique | join(",")
        '
                ;;
        esac
        result_file=""
        [ "${3:-}" != --result ] || result_file="${4:-}"
        /usr/bin/jq -r "${program}" "${result_file}" 2> /dev/null || exit 1
        exit 0
        ;;
    "state infra-failures" | "state env-unblock-attempts" | "state invocations" | "state marker")
        # The per-item counter and marker reads as lib/state ran them in bash before the tool did (slice 82), over the
        # file under --session-dir, so main-loop tests keep their answers; the reads themselves are tested in C#
        # (StateParityTests, test/fixtures/state-parity.json)
        declare -A opt=()
        for ((i = 2; i + 1 < ${#args[@]}; i += 2)); do
            opt["${args[i]#--}"]="${args[i + 1]}"
        done
        item_file="${opt[session-dir]:-}/${opt[type]:-PullRequest}_${opt[id]:-}"
        case "$2" in
            marker) [ -f "${item_file}.${opt[kind]:-}" ] || exit 1 ;;
            infra-failures | env-unblock-attempts)
                if [ "$2" = infra-failures ]; then
                    item_file="${item_file}.infra-failures"
                else
                    item_file="${item_file}.env-unblocks"
                fi
                value=$(cat "${item_file}" 2> /dev/null)
                [[ "${value}" =~ ^[0-9]+$ ]] || value=0
                printf '%s' "${value}"
                ;;
            invocations)
                counters=$(cat "${item_file}.invocations" 2> /dev/null)
                if [[ "${counters}" =~ ^[0-9]+\ [0-9]+$ ]]; then
                    printf '%s' "${counters}"
                elif [ "${opt[type]:-}" = Issue ] && [[ "${counters%% *}" =~ ^[0-9]+$ ]]; then
                    printf '%s 0' "${counters%% *}"
                else
                    printf '0 0'
                fi
                ;;
        esac
        exit 0
        ;;
    "state runaway-backstop")
        declare -A opt=()
        for ((i = 2; i + 1 < ${#args[@]}; i += 2)); do
            opt["${args[i]#--}"]="${args[i + 1]}"
        done
        case "${opt[type]:-}" in
            PullRequest | Issue) ;;
            *)
                printf 'credfeto-orchestrator: state runaway-backstop --type must be PullRequest or Issue\n' >&2
                exit 2
                ;;
        esac
        item_file="${opt[session-dir]:-}/${opt[type]}_${opt[id]:-}"
        if [ "${opt[total]:-}" -ge "${opt[max]:-}" ] 2> /dev/null; then
            printf 'runaway\n'
        elif [ "${opt[type]}" = PullRequest ] && [ ! -f "${item_file}.invocations" ] \
            && [ ! -f "${item_file}.infra-failures" ]; then
            printf 'first-touch\n'
        else
            printf 'worked\n'
        fi
        exit 0
        ;;
    "state session-outcome")
        declare -A opt=()
        for ((i = 2; i + 1 < ${#args[@]}; i += 2)); do
            opt["${args[i]#--}"]="${args[i + 1]}"
        done
        if [ "${opt[quit]:-}" = 1 ] || { [ "${opt[no-progress]:-}" = 1 ] && [[ "${opt[denials]:-}" =~ ^[0-9]+$ ]] \
            && [ "${opt[denials]}" -gt 0 ] 2> /dev/null; }; then
            printf 'stalled\n'
        else
            printf 'ok\n'
        fi
        exit 0
        ;;
    "state rate-limit" | "state pull-duration-baseline" | "state last-diagnostic" | "state precheck-result")
        # The rate-limit check, pull-duration baseline, last diagnostic and pre-check result as lib/state read them in
        # bash before the tool did (slice 83), over the files under --state-dir and --session-dir, so main-loop tests
        # keep their answers; the reads themselves are tested in C# (StateParityTests, test/fixtures/state-parity.json
        # and state-reads-parity.json)
        declare -A opt=()
        for ((i = 2; i + 1 < ${#args[@]}; i += 2)); do
            opt["${args[i]#--}"]="${args[i + 1]}"
        done
        case "$2" in
            rate-limit)
                state_file="${opt[state-dir]:-}/${opt[owner]:-}/rate-limit"
                [ -f "${state_file}" ] || exit 1
                reset_unix=$(cat "${state_file}" 2> /dev/null) || exit 1
                [[ "${reset_unix}" =~ ^[0-9]+$ ]] || exit 4
                [ "$(date +%s)" -lt "${reset_unix}" ] || exit 4
                ;;
            pull-duration-baseline)
                state_file="${opt[state-dir]:-}/${opt[owner]:-}/pull-durations"
                samples=""
                [ ! -f "${state_file}" ] || samples=$(grep -E '^[0-9]+$' "${state_file}")
                [ -n "${samples}" ] || exit 1
                [ "$(printf '%s\n' "${samples}" | wc -l)" -ge "${opt[min-samples]:-}" ] 2> /dev/null || exit 1
                printf '%s\n' "${samples}" | sort -n | awk '{a[NR]=$1} END{print a[int((NR+1)/2)]}'
                ;;
            last-diagnostic)
                state_file="${opt[session-dir]:-}/${opt[type]:-}_${opt[id]:-}.last-diagnostic"
                [ ! -f "${state_file}" ] || cat "${state_file}" 2> /dev/null
                ;;
            precheck-result)
                state_file="${opt[session-dir]:-}/${opt[key]:-}.precheck"
                [ -f "${state_file}" ] || exit 1
                { IFS= read -r cached_sha && IFS= read -r cached_status; } < "${state_file}" 2> /dev/null || exit 1
                [ -n "${opt[sha]:-}" ] && [ "${cached_sha}" = "${opt[sha]}" ] || exit 1
                case "${cached_status}" in
                    pass | fail | timeout) printf '%s' "${cached_status}" ;;
                    *) exit 1 ;;
                esac
                ;;
        esac
        exit 0
        ;;
    "state session-denials-summary" | "state digest-due")
        # The daily digest's reads as lib/state answered them in bash before the tool did (slice 84), over the files
        # --file and --state-dir name, so the digest tests keep their answers; the reads themselves are tested in C#
        # (StateParityTests, StateWritesParityTests and their fixtures)
        declare -A opt=()
        for ((i = 2; i + 1 < ${#args[@]}; i += 2)); do
            opt["${args[i]#--}"]="${args[i + 1]}"
        done
        if [ "$2" = session-denials-summary ]; then
            if [ ! -f "${opt[file]:-}" ]; then
                printf 'null'
                exit 0
            fi
            /usr/bin/jq -R -s -c '
                [split("\n")[] | select(length > 0) | split("\t") | select(length >= 8)
                    | {repo: .[1], denials: ((.[4] | sub("^ +"; "") | tonumber?) // 0), stalled: (.[5] == "1"),
                       quit: (.[6] == "1"), commands: (if .[7] == "-" then [] else (.[7] | split(",")) end)}] as $s
                | {sessions: ($s | length),
                   denials: ([$s[].denials] | add // 0),
                   stalled: ([$s[] | select(.stalled)] | length),
                   quits: ([$s[] | select(.quit)] | length),
                   repos: ($s | group_by(.repo)
                        | map({repo: .[0].repo, sessions: length, denials: ([.[].denials] | add),
                            stalled: ([.[] | select(.stalled)] | length)})
                        | sort_by(-.denials, -.stalled, .repo)),
                   top_commands: ([$s[].commands[]] | group_by(.) | map({name: .[0], count: length})
                        | sort_by(-.count, .name) | .[0:5])}
                ' "${opt[file]}" || exit 1
            exit 0
        fi
        today="${opt[today]:-}"
        marker="${opt[state-dir]:-}/${opt[owner]:-}/last-digest-sent"
        last_sent=""
        [ -f "${marker}" ] && read -r last_sent < "${marker}"
        if [[ "${last_sent}" =~ ^[0-9]{4}-[0-9]{2}-[0-9]{2}$ ]]; then
            [[ "${last_sent}" < "${today}" ]] || exit 0
            day="${last_sent}"
        else
            day=$(date -d "${today} -1 day" +%Y-%m-%d) || exit 1
        fi
        if earliest=$(date -d "${today} -${opt[retention-days]:-} day" +%Y-%m-%d) && [[ "${day}" < "${earliest}" ]]; then
            printf '%s\ncatch-up %s\n' "${earliest}" "${last_sent}"
            exit 0
        fi
        printf '%s\n' "${day}"
        exit 0
        ;;
    "state project-cache")
        # The Workflow project cache read as lib/workflow-board ran it in bash before the tool did (slice 85), over
        # project-cache.json under --session-dir, answered as the tool answers a hit, so the board and main-loop tests
        # keep their answers; the read itself is tested in C# (ProjectCacheParityTests,
        # test/fixtures/project-cache-parity.json)
        declare -A opt=()
        for ((i = 2; i + 1 < ${#args[@]}; i += 2)); do
            opt["${args[i]#--}"]="${args[i + 1]}"
        done
        cache_file="${opt[session-dir]:-}/project-cache.json"
        [ -f "${cache_file}" ] || exit 1
        cached_json=$(cat "${cache_file}" 2> /dev/null) || exit 1
        [ -n "${cached_json}" ] || exit 1
        _cache_field() { printf '%s' "${cached_json}" | /usr/bin/jq -r --arg k "$1" '.[$k] // empty' 2> /dev/null; }
        _escaped() {
            local value="${1//\\/\\\\}"
            printf '%s\n' "${value//$'\n'/\\n}"
        }
        cached_at=$(_cache_field cached_at)
        [[ "${cached_at}" =~ ^[0-9]+$ ]] || exit 1
        [ "$(_cache_field repo)" = "${opt[repo]:-}" ] || exit 1
        [ "$(_cache_field cache_version)" = "${opt[cache-version]:-}" ] || exit 1
        (( ${opt[now]:-0} - cached_at <= ${opt[ttl]:-0} )) || exit 1
        project_id=$(_cache_field project_id)
        [ -n "${project_id}" ] || exit 1
        status_field_id=$(_cache_field status_field_id)
        [ -n "${status_field_id}" ] || exit 1
        printf '\n'
        _escaped "${project_id}"
        _escaped "${status_field_id}"
        while IFS=$'\t' read -r name id; do
            [ -z "${name}" ] && continue
            printf '%s\n%s\n' "${name}" "${id}"
        done < <(printf '%s' "${cached_json}" \
            | /usr/bin/jq -r '.option_ids // {} | to_entries[] | "\(.key)\t\(.value)"' 2> /dev/null)
        exit 0
        ;;
    "state save-infra-failures" | "state save-invocations" | "state save-env-unblock-attempts" \
        | "state save-rate-limit" | "state clear-rate-limit" | "state mark" | "state clear" \
        | "state save-digest-marker" | "state prune-session-denials" | "state save-project-cache")
        # The writes as lib/state and lib/workflow-board made them in bash before the tool did (slice 86), so main-loop
        # tests keep their files; the writes themselves are tested in C# (StateWritesParityTests,
        # ProjectCacheParityTests and their fixtures)
        declare -A opt=()
        for ((i = 2; i + 1 < ${#args[@]}; i += 2)); do
            opt["${args[i]#--}"]="${args[i + 1]}"
        done
        session_dir="${opt[session-dir]:-}"
        owner_dir="${opt[state-dir]:-}/${opt[owner]:-}"
        # An empty --type or --id stays empty, as bash built the path; only save-env-unblock-attempts has no --type
        item_file="${session_dir}/${opt[type]-PullRequest}_${opt[id]-}"
        case "$2" in
            save-infra-failures | save-invocations | save-env-unblock-attempts)
                mkdir -p "${session_dir}" || exit 1
                case "$2" in
                    save-infra-failures) printf '%s\n' "${opt[count]:-}" > "${item_file}.infra-failures" || exit 1 ;;
                    save-invocations)
                        printf '%s %s\n' "${opt[total]:-}" "${opt[idle]:-}" > "${item_file}.invocations" || exit 1
                        ;;
                    *) printf '%s\n' "${opt[total]:-}" > "${item_file}.env-unblocks" || exit 1 ;;
                esac
                ;;
            save-rate-limit)
                mkdir -p "${owner_dir}" || exit 1
                printf '%s\n' "${opt[reset]:-}" > "${owner_dir}/rate-limit" || exit 1
                ;;
            clear-rate-limit) rm -f "${owner_dir}/rate-limit" || exit 1 ;;
            mark)
                mkdir -p "${session_dir}" 2> /dev/null
                touch "${item_file}.${opt[kind]:-}" 2> /dev/null || exit 1
                ;;
            clear) rm -f "${item_file}.${opt[kind]:-}" 2> /dev/null || exit 1 ;;
            save-digest-marker)
                mkdir -p "${owner_dir}" 2> /dev/null
                { printf '%s\n' "${opt[day]:-}" > "${owner_dir}/last-digest-sent.tmp" \
                    && mv "${owner_dir}/last-digest-sent.tmp" "${owner_dir}/last-digest-sent"; } 2> /dev/null || exit 1
                ;;
            prune-session-denials)
                cutoff=$(date -d "${opt[today]:-} -${opt[retention-days]:-} day" +%Y-%m-%d) || exit 1
                status=0
                for file in "${owner_dir}"/session-denials.*; do
                    [ -f "${file}" ] || continue
                    day="${file##*/session-denials.}"
                    [[ "${day}" =~ ^[0-9]{4}-[0-9]{2}-[0-9]{2}$ ]] || continue
                    if [[ "${day}" < "${cutoff}" ]]; then
                        rm -f "${file}" || status=1
                    fi
                done
                exit "${status}"
                ;;
            save-project-cache)
                mkdir -p "${session_dir}" 2> /dev/null || exit 1
                mapfile -t lines < "${stdin_file}"
                option_ids='{}'
                if [ "${#lines[@]}" -gt 0 ]; then
                    option_ids=$(
                        if [ -z "${lines[0]}" ]; then
                            for ((i = 1; i + 1 < ${#lines[@]}; i += 2)); do
                                printf -v name '%b' "${lines[i]}"
                                printf -v id '%b' "${lines[i + 1]}"
                                /usr/bin/jq -n --arg k "${name}" --arg v "${id}" '{($k): $v}'
                            done
                        else
                            for line in "${lines[@]}"; do
                                /usr/bin/jq -n --arg k "${line%%$'\t'*}" --arg v "${line#*$'\t'}" '{($k): $v}'
                            done
                        fi | /usr/bin/jq -s 'add // {}'
                    ) || exit 3
                fi
                /usr/bin/jq -n --arg repo "${opt[repo]:-}" --arg project_id "${opt[project-id]:-}" \
                    --arg status_field_id "${opt[status-field-id]:-}" --argjson option_ids "${option_ids}" \
                    --arg cache_version "${opt[cache-version]:-}" --argjson cached_at "${opt[cached-at]:-}" \
                    '{repo: $repo, project_id: $project_id, status_field_id: $status_field_id, option_ids: $option_ids,
                        cache_version: $cache_version, cached_at: $cached_at}' \
                    > "${session_dir}/project-cache.json" 2> /dev/null || exit 1
                ;;
        esac
        exit 0
        ;;
    "state save-precheck-result" | "state save-last-diagnostic" | "state record-pull-duration" \
        | "state record-preflight-failure" | "state append-session-denials")
        # The records as lib/state made them in bash before the tool did (slice 87), so main-loop tests keep their
        # files; the records themselves are tested in C# (StateWritesParityTests and its fixtures)
        declare -A opt=()
        for ((i = 2; i + 1 < ${#args[@]}; i += 2)); do
            opt["${args[i]#--}"]="${args[i + 1]}"
        done
        session_dir="${opt[session-dir]:-}"
        owner_dir="${opt[state-dir]:-}/${opt[owner]:-}"
        item_file="${session_dir}/${opt[type]-}_${opt[id]-}"
        case "$2" in
            save-precheck-result)
                file="${session_dir}/${opt[key]-}.precheck"
                mkdir -p "${session_dir}" 2> /dev/null
                if ! { printf '%s\n%s\n' "${opt[sha]-}" "${opt[status]-}" > "${file}.tmp" \
                    && mv -f "${file}.tmp" "${file}"; } 2> /dev/null; then
                    rm -f "${file}.tmp" 2> /dev/null
                    exit 1
                fi
                ;;
            save-last-diagnostic)
                text=$(
                    cat "${stdin_file}"
                    printf x
                )
                text="${text%x}"
                [ "${text: -1}" = $'\n' ] || exit 3
                mkdir -p "${session_dir}" 2> /dev/null
                printf '%s' "${text%$'\n'}" > "${item_file}.last-diagnostic" 2> /dev/null || exit 1
                ;;
            record-pull-duration)
                file="${owner_dir}/pull-durations"
                mkdir -p "${owner_dir}" || exit 1
                existing=""
                if [ -f "${file}" ]; then
                    existing=$(grep -E '^[0-9]+$' "${file}")
                fi
                { { printf '%s\n' "${existing}"; printf '%s\n' "${opt[duration]-}"; } \
                    | grep -E '^[0-9]+$' \
                    | tail -n "${opt[history-size]-}" > "${file}.tmp" \
                    && mv "${file}.tmp" "${file}"; } || exit 1
                ;;
            record-preflight-failure)
                file="${item_file}.preflight-failure"
                image="${opt[image]-}"
                head="${opt[head]-}"
                failures=1
                recorded_image=""
                recorded_head=""
                recorded_failures=""
                if [ -f "${file}" ]; then
                    read -r recorded_image recorded_head recorded_failures < "${file}" 2> /dev/null || true
                    if [ "${recorded_image}" = "${image}" ] && [ "${recorded_head}" = "${head}" ] \
                        && [[ "${recorded_failures}" =~ ^[0-9]+$ ]]; then
                        # In a subshell, so an arithmetic error (a count such as 08) fails the call, as it aborted
                        # bash's function
                        failures=$(printf '%s' "$((recorded_failures + 1))") || exit 1
                    fi
                fi
                mkdir -p "${session_dir}" || exit 1
                printf '%s %s %s\n' "${image}" "${head}" "${failures}" > "${file}" || exit 1
                printf '%s %s' "${image}" "${failures}"
                ;;
            append-session-denials)
                mkdir -p "${owner_dir}" 2> /dev/null
                printf '%s\t%s\t%s\t%s\t%s\t%s\t%s\t%s\n' "${opt[time]-}" "${opt[repo]-}" "${opt[type]-}" "${opt[id]-}" \
                    "${opt[denials]-}" "${opt[stalled]-}" "${opt[quit]-}" "${opt[commands]-}" \
                    >> "${owner_dir}/session-denials.${opt[day]-}" 2> /dev/null || exit 1
                ;;
        esac
        exit 0
        ;;
    "state ensure-item-dir" | "state link-pivot-dir")
        # The per-item directory steps as lib/state took them in bash before the tool did (slice 88), so main-loop tests
        # keep their directories and links; the steps themselves are tested in C# (StateWritesParityTests and the
        # state-dirs fixtures)
        declare -A opt=()
        for ((i = 2; i + 1 < ${#args[@]}; i += 2)); do
            opt["${args[i]#--}"]="${args[i + 1]}"
        done
        # Runs one step, its stderr shown after the tool's prefix; returns the step's status
        _step() {
            local err status
            err=$("$@" 2>&1 > /dev/null)
            status=$?
            [ -z "${err}" ] || printf 'credfeto-orchestrator: state: %s\n' "${err//$'\n'/ }" >&2
            return "${status}"
        }
        if [ "$2" = ensure-item-dir ]; then
            dir="${opt[dir]-}"
            _step mkdir -p "${dir}" || exit 1
            status=0
            _step chmod 0700 "${dir%/*}" || status=1
            _step chmod 0700 "${dir}" || status=1
            exit "${status}"
        fi
        issue_dir="${opt[issue-dir]-}"
        pr_path="${opt[pr-dir]-}"
        if ! { mkdir -p "${issue_dir}" && chmod 0700 "${issue_dir%/*}" "${issue_dir}"; } 2> /dev/null; then
            printf 'issue-dir-failed\n'
            exit 0
        fi
        touch "${opt[activity]-}" 2> /dev/null || printf 'activity-failed\n'
        [ -L "${pr_path}" ] && exit 0
        if [ -d "${pr_path}" ]; then
            if [ -n "$(find "${pr_path}" -mindepth 1 -print -quit 2> /dev/null || printf 'unreadable')" ]; then
                printf 'kept\n'
                exit 0
            fi
            if ! rmdir "${pr_path}" 2> /dev/null; then
                printf 'remove-failed\n'
                exit 0
            fi
        elif [ -e "${pr_path}" ]; then
            exit 0
        fi
        ln -s "${issue_dir##*/}" "${pr_path}" 2> /dev/null || printf 'link-failed\n'
        exit 0
        ;;
    "git reset-origin-remote" | "git fetch-prune" | "git checkout-branch" | "git rebase-onto" \
        | "git checkout-tracking-branch" | "git stash-push" | "git stash-drop" | "git clone" | "git pull-ff-only" \
        | "git checkout-detached" | "git push-with-lease" | "git clean-ignored" | "git restore-checkout")
        # The writes as lib/git ran them in bash before the tool always did (slice 90, the last three since slice 94),
        # so tests with a real checkout, or a git stub, see the same git commands; the writes themselves are tested in
        # C# (test/fixtures/git-writes-parity.json)
        case "$2" in
            reset-origin-remote | clone) values=" repo url " flags=" " ;;
            fetch-prune) values=" repo " flags=" hide-errors " ;;
            checkout-branch) values=" repo branch " flags=" force hide-errors " ;;
            rebase-onto) values=" repo upstream " flags=" abort-on-failure " ;;
            checkout-tracking-branch) values=" repo branch fallback " flags=" " ;;
            stash-push) values=" repo message " flags=" " ;;
            stash-drop) values=" repo ref " flags=" " ;;
            pull-ff-only) values=" repo " flags=" " ;;
            checkout-detached) values=" repo commit " flags=" " ;;
            push-with-lease | clean-ignored) values=" repo " flags=" " ;;
            restore-checkout) values=" repo ref " flags=" " ;;
        esac
        declare -A opt=()
        for ((i = 2; i < ${#args[@]}; i++)); do
            name="${args[i]#--}"
            if [ "${args[i]}" != "--${name}" ] || [ -n "${opt[${name}]+set}" ]; then
                name=""
            fi
            if [ -n "${name}" ] && [[ "${values}" == *" ${name} "* ]] && [ "$((i + 1))" -lt "${#args[@]}" ]; then
                i=$((i + 1))
                opt["${name}"]="${args[i]}"
            elif [ -n "${name}" ] && [[ "${flags}" == *" ${name} "* ]]; then
                opt["${name}"]=1
            else
                printf 'credfeto-orchestrator: git %s: unexpected arguments: %s\n' "$2" "${*:3}" >&2
                exit 2
            fi
        done
        for name in ${values}; do
            if [ -z "${opt[${name}]+set}" ]; then
                printf 'credfeto-orchestrator: git %s needs --%s\n' "$2" "${name}" >&2
                exit 2
            fi
        done
        repo="${opt[repo]}"
        [ -n "${repo}" ] || exit 3
        case "$2" in
            reset-origin-remote)
                if [ -d "${repo}/.git" ]; then
                    while IFS= read -r key; do
                        [ -z "${key}" ] && continue
                        git -C "${repo}" config --local --unset-all "${key}" 2> /dev/null || true
                    done < <(git -C "${repo}" config --local --name-only --list 2> /dev/null \
                        | grep -iE '\.(insteadof|pushinsteadof)$' || true)
                fi
                git -C "${repo}" config --unset-all remote.origin.url 2> /dev/null || true
                git -C "${repo}" config remote.origin.url "${opt[url]}"
                git -C "${repo}" config --unset-all remote.origin.pushurl 2> /dev/null || true
                exit 0
                ;;
            fetch-prune)
                [ -z "${opt[hide-errors]:-}" ] || exec git -C "${repo}" fetch --prune origin 2> /dev/null
                exec git -C "${repo}" fetch --prune origin
                ;;
            checkout-branch)
                checkout=(checkout)
                [ -z "${opt[force]:-}" ] || checkout+=(-f)
                [ -z "${opt[hide-errors]:-}" ] || exec git -C "${repo}" "${checkout[@]}" "${opt[branch]}" 2> /dev/null
                exec git -C "${repo}" "${checkout[@]}" "${opt[branch]}"
                ;;
            rebase-onto)
                [ -n "${opt[abort-on-failure]:-}" ] || exec git -C "${repo}" rebase "${opt[upstream]}"
                git -C "${repo}" rebase "${opt[upstream]}" && exit 0
                git -C "${repo}" rebase --abort 2> /dev/null || true
                exit 1
                ;;
            checkout-tracking-branch)
                git -C "${repo}" checkout -B "${opt[branch]}" --track "origin/${opt[branch]}" && exit 0
                git -C "${repo}" checkout -f "${opt[fallback]}" 2> /dev/null || true
                exit 1
                ;;
            stash-push)
                ident=()
                if ! git -C "${repo}" config user.email > /dev/null 2>&1; then
                    ident=(-c user.name=orchestrator -c user.email=orchestrator@localhost)
                fi
                exec git -C "${repo}" "${ident[@]+"${ident[@]}"}" stash push --include-untracked -m "${opt[message]}" \
                    > /dev/null
                ;;
            stash-drop) exec git -C "${repo}" stash drop -q "${opt[ref]}" > /dev/null 2>&1 ;;
            clone)
                mkdir -p "$(dirname "${repo}")" || exit 3
                exec git clone "${opt[url]}" "${repo}"
                ;;
            pull-ff-only) exec git -C "${repo}" pull --ff-only ;;
            checkout-detached) exec git -C "${repo}" checkout -q --detach "${opt[commit]}" 2> /dev/null ;;
            push-with-lease) exec git -C "${repo}" push --force-with-lease ;;
            clean-ignored) exec git -C "${repo}" clean -fdX ;;
            restore-checkout)
                git -C "${repo}" reset -q --hard 2> /dev/null || true
                git -C "${repo}" clean -q -fdX 2> /dev/null || true
                exec git -C "${repo}" checkout -q "${opt[ref]}" 2> /dev/null
                ;;
        esac
        ;;
    git\ *)
        # The git commands lib/git ran before the tool answered its reads, as a minimal tool runs them, so tests with a
        # real checkout keep working; the reads themselves are tested in C# (GitParityTests, test/fixtures/git-parity.json)
        declare -A opt=()
        for ((i = 2; i + 1 < ${#args[@]}; i += 2)); do
            opt["${args[i]#--}"]="${args[i + 1]}"
        done
        repo="${opt[repo]:-}"
        case "${2:-}" in
            head-sha) exec git -C "${repo}" rev-parse --verify -q HEAD ;;
            current-branch) exec git -C "${repo}" branch --show-current ;;
            uncommitted-changes)
                git -C "${repo}" diff --quiet || exit 0
                git -C "${repo}" diff --cached --quiet && exit 1
                exit 0
                ;;
            origin-branch-exists) exec git -C "${repo}" rev-parse --verify -q "refs/remotes/origin/${opt[branch]:-}" > /dev/null ;;
            porcelain-status) exec git -C "${repo}" status --porcelain --untracked-files=normal ;;
            changed-file-count)
                git -C "${repo}" status --porcelain --untracked-files=all | wc -l
                exit 0
                ;;
            stash-head) exec git -C "${repo}" rev-parse --verify -q refs/stash ;;
            commits-behind)
                count=$(git -C "${repo}" rev-list --count "${opt[ref]:-}..${opt[upstream]:-}") || exit 1
                [[ "${count}" =~ ^[0-9]+$ ]] || exit 1
                printf '%s' "${count}"
                exit 0
                ;;
            stale-issue-branch)
                [[ "${opt[issue]:-}" =~ ^[0-9]+$ ]] || exit 3
                regex="^[A-Za-z]+/${opt[issue]}([^0-9]|$)"
                while IFS= read -r full_branch; do
                    [ -n "${full_branch}" ] || continue
                    candidate="${full_branch#origin/}"
                    [[ "${candidate}" =~ ${regex} ]] || continue
                    ahead=$(git -C "${repo}" rev-list --count "origin/main..${full_branch}") || continue
                    [ "${ahead}" -gt 0 ] || continue
                    printf '%s' "${candidate}"
                    exit 0
                done < <(git -C "${repo}" branch -r --format='%(refname:short)')
                exit 1
                ;;
            autostashes-beyond-keep)
                pattern="^On [^:]*: ${opt[prefix]:-} "
                seen=0
                excess=()
                while IFS=$'\t' read -r ref subject; do
                    [[ "${subject}" =~ ${pattern} ]] || continue
                    seen=$((seen + 1))
                    [ "${seen}" -gt "${opt[keep]:-0}" ] && excess+=("${ref}"$'\t'"${subject}")
                done < <(git -C "${repo}" stash list --format='%gd%x09%gs')
                for ((i = ${#excess[@]} - 1; i >= 0; i--)); do
                    printf '%s\n' "${excess[i]}"
                done
                exit 0
                ;;
        esac
        ;;
esac
printf 'tool stub: no answer for %s\n' "$*" >&2
exit 125
STUB
    } > "${tmp}"
    _finalize_stub orchestrator-tool-stub "${tmp}"
    # shellcheck disable=SC2034  # read by the sourced lib/ functions
    ORCHESTRATOR_CMD="${STUB_BIN}/orchestrator-tool-stub"
}

_tool_stub_new_answer() {
    local count
    count=$(find "${TOOL_STUB_DIR}/answers" -mindepth 1 -maxdepth 1 | wc -l)
    TOOL_STUB_ANSWER="${TOOL_STUB_DIR}/answers/$((count + 1))"
    mkdir -p "${TOOL_STUB_ANSWER}"
}

# tool_stub_answer <status> <stdout> <word>...: calls whose arguments start with the words print stdout (as is,
# no newline added) and exit with status. A later answer for the same words wins.
tool_stub_answer() {
    local status="$1" stdout="$2"
    shift 2
    _tool_stub_new_answer
    printf '%s' "$*" > "${TOOL_STUB_ANSWER}/words"
    printf '%s' "${status}" > "${TOOL_STUB_ANSWER}/status"
    printf '%s' "${stdout}" > "${TOOL_STUB_ANSWER}/stdout"
}

# tool_stub_answer_once <status> <stdout> <word>...: as tool_stub_answer, for one call only. Answers given once are
# used before any standing answer, in the order they were given, so a test can script a sequence of answers.
tool_stub_answer_once() {
    tool_stub_answer "$@"
    : > "${TOOL_STUB_ANSWER}/once"
}

# tool_stub_answer_run <body> <word>...: calls whose arguments start with the words run body as bash, with the call's
# arguments as "$@", its stdin as stdin and TOOL_STUB_DIR set; the call exits with body's status. For an answer
# that depends on the input or on how many calls came before.
tool_stub_answer_run() {
    local body="$1"
    shift
    _tool_stub_new_answer
    printf '%s' "$*" > "${TOOL_STUB_ANSWER}/words"
    printf '%s\n' "${body}" > "${TOOL_STUB_ANSWER}/run"
}

# tool_stub_session_log <file> <format> [<name>...]: each run session call appends printf <format> of its request's
# values for the names (ITEM_TYPE, ITEM_ID and the like) to file, then answers a completed session as it always does.
tool_stub_session_log() {
    printf '%s' "$1" > "${TOOL_STUB_DIR}/session.log"
    printf '%s' "$2" > "${TOOL_STUB_DIR}/session.format"
    : > "${TOOL_STUB_DIR}/session.names"
    [ "$#" -lt 3 ] || printf '%s\n' "${@:3}" > "${TOOL_STUB_DIR}/session.names"
}

# tool_stub_pr_json <json> [<number>]: the pull request run pr-path's stand-in hands back for pull request #number,
# or for any other one when no number is given
tool_stub_pr_json() {
    printf '%s' "$1" > "${TOOL_STUB_DIR}/pr-json${2:+.$2}"
}

# tool_stub_pr_rest <record> <value>: run pr-path's stand-in hands back value for one of the rest's records, by name:
# pr_json, review_comments, issue_comments, required_checks, base_requires_checks, lookup_failed, fp, saved_fp,
# is_draft, merge_state, has_unaddressed_comment, review_pipeline_finished, idle_advance, next_phase, counters (set
# hands back the next two), total or idle
tool_stub_pr_rest() {
    local -a names=(pr_json review_comments issue_comments required_checks base_requires_checks lookup_failed fp
        saved_fp is_draft merge_state has_unaddressed_comment review_pipeline_finished idle_advance next_phase counters
        total idle)
    local at
    for at in "${!names[@]}"; do
        if [ "${names[at]}" = "$1" ]; then
            printf '%s' "$2" > "${TOOL_STUB_DIR}/pr-rest.${at}"
            return 0
        fi
    done
    printf 'tool_stub_pr_rest: no record %s\n' "$1" >&2
    return 1
}

# tool_stub_pivot_pr <number>: run pr-path's stand-in pivots an Issue to that pull request
tool_stub_pivot_pr() {
    printf '%s' "$1" > "${TOOL_STUB_DIR}/pivot-pr"
}

# tool_stub_pr_path_answer <field>...: run pr-path answers the fields given, each ended by a NUL, exit 0
tool_stub_pr_path_answer() {
    local body
    printf -v body '%q ' "$@"
    tool_stub_answer_run "printf '%s\\0' ${body} > \"\$4\"" run pr-path
}

# Makes the stub the oldest published tool this checkout must still work with (see the header): it lists no option
# line in --capabilities and refuses, with a usage error (exit 2), any state option that tool does not accept.
tool_stub_as_published() {
    : > "${TOOL_STUB_DIR}/published"
}

# Prints every call made so far, one line of space-joined arguments each (a newline in an argument as \n).
tool_stub_calls() {
    cat "${TOOL_STUB_DIR}/calls"
}

# tool_stub_call_count <word>...: prints how many calls started with the words.
tool_stub_call_count() {
    local line count=0
    while IFS= read -r line; do
        if [ "${line}" = "$*" ] || [[ "${line}" == "$* "* ]]; then
            count=$((count + 1))
        fi
    done < "${TOOL_STUB_DIR}/calls"
    printf '%s\n' "${count}"
}

# tool_stub_stdin <n>: prints what call n (1-based) got on stdin.
tool_stub_stdin() {
    cat "${TOOL_STUB_DIR}/stdin.$1"
}

# tool_stub_record <words> <name>: prints the value of the <name>=<value> record (NUL-ended, as the Work block's steps
# take them, slice 127) on the stdin of the last call that started with the words; returns 1 when there is none
tool_stub_record() {
    local n record
    n=$(awk -v w="$1" '$0 == w || index($0, w " ") == 1 { n = NR } END { print n }' "${TOOL_STUB_DIR}/calls")
    [ -n "${n}" ] || return 1
    while IFS= read -r -d '' record; do
        if [ "${record%%=*}" = "$2" ]; then
            printf '%s\n' "${record#*=}"
            return 0
        fi
    done < "${TOOL_STUB_DIR}/stdin.${n}"
    return 1
}

# tool_stub_file <n> <option>: prints the content of the file call n's --<option> pointed at (option without --).
tool_stub_file() {
    cat "${TOOL_STUB_DIR}/file.$1.$2"
}
