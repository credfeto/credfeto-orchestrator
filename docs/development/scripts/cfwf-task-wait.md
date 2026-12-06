# cfwf-task-wait

Waits, in one blocking call, for a background Bash command to finish.

Back to the [development guide](../README.md).

## Purpose

An agent starts long commands (git commit, pre-commit, npm test) with `run_in_background: true`, and must wait for them before it ends its turn: a headless session ends when the agent ends its turn, and its background commands end with it. The hooks deny every shell wait (`sleep`, loops, `timeout`, `pgrep`), and polling the output file costs a model turn per look, so this script is the one sanctioned wait. It replaced the cfwf command line's `task wait` when that command line was retired (#2176), with the same options, behaviour and exit codes.

It is for background Bash commands only. A background sub-agent (an `Agent` call with `run_in_background`) needs no wait: its result arrives on its own when it finishes. Its output file is a symlink into the session's transcript directory, and this script refuses it (#1873).

## Running it

```bash
cfwf-task-wait --output <file> [--timeout <seconds>]
cfwf-task-wait --help
```

- `--output` is required: the output file named in the Bash command's `run_in_background` result.
- `--timeout` is 1 to 570 seconds (default 100). The default fits under the Bash tool's default 2-minute limit; 570 fits under its 10-minute ceiling, so the call always returns before the tool gives up. The agent prompts use `--timeout 570` with the Bash tool's timeout set to 600000.
- Each option may be given once; anything else is a usage error (exit 2) that names the option but never echoes its value.

Exit status:

- 0: the command has finished; `finished` and the last 40 lines of its output are printed.
- 2: a usage error.
- 4: still running at the timeout; `still running after <n> seconds; run cfwf-task-wait again to keep waiting` and the last 40 lines so far are printed.
- 8: the output file is a background sub-agent's (it resolves to `*/subagents/agent-*.jsonl`); refused before anything is read, whether or not the transcript exists yet.
- 9: the output file does not exist.

## How it works

1. The options are parsed and checked.
2. The path is resolved with `readlink -m`. One that leads to a sub-agent transcript is refused (exit 8) with a message that the sub-agent's result arrives on its own.
3. The path is resolved with `readlink -e`; a missing file is exit 9.
4. `task_output_held` walks `/proc/[0-9]*/fd/*` and succeeds while any link points at the resolved path. The background command's shell and the command itself hold the file while they run, and nothing does after they exit. Claude Code itself does not keep the file open.
5. While the file is held, it sleeps 1 second and looks again, up to the timeout, then prints the verdict and the tail of the file.

It only reads: it never signals, ends or waits on a process by pid, and it calls no `gh`. A daemon that inherited the output file's descriptor would keep it "held"; the timeout bounds that case.

Shipping: the Dockerfile copies it to `/usr/local/bin/cfwf-task-wait` (root:root, 0755) and checks presence and the executable bit. `claude-managed-settings.json` allows `Bash(cfwf-task-wait *)`, and `command-allowlist` lists it as `read-only`, so `enforce-allowed-dirs` does not treat `--output` as a write target and a sub-agent's output reaches the script's own refusal. It is a command name of its own, so the hook's `cfwf` refusals never match it, and `cfwf task wait` is refused with a message naming this script.

## Tests

`test/cfwf-task-wait.bats` covers each exit code, the sub-agent refusal, the usage errors and the help. `test/command-allowlist-parity.bats` checks both permission layers allow it and that no deny rule matches it, and `test/enforce-allowed-dirs.bats` that the hook lets it through, a sub-agent's output path included.

```bash
bats test/cfwf-task-wait.bats
```
