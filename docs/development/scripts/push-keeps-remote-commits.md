# push-keeps-remote-commits

Refuses a `git push` that would throw away commits someone else pushed to the branch.

Back to the [development guide](../README.md).

## Purpose

An agent working from a stale local copy of a pull request's branch (a checkout left dirty, so it was never updated) could stash, rebase that copy onto `origin/main` and force-push it, deleting the commits others had pushed to the PR in the meantime (#2142). `--force-with-lease` does not stop this: the `git fetch` before the rebase has already moved `origin/<branch>` to the new head, so the lease holds. This script is the image's guard against it, for every push in the agent container.

## How it runs

The image's global pre-push hook, `containers/base/development-full/git-hooks/pre-push` (installed as `/opt/git-global-hooks/pre-push`, which `core.hooksPath` in `/etc/gitconfig` points at), reads the ref lines git hands it, passes them to `/usr/local/bin/push-keeps-remote-commits`, and only then runs the global pre-commit repository's own pre-push hook. The git MCP's push tool pushes with the git command line and its hooks, so it is covered as well as a raw `git push`.

```bash
push-keeps-remote-commits <remote name> <remote url> < <ref lines>
```

Each stdin line is git's pre-push line, `<local ref> <local sha> <remote ref> <remote sha>`, where `<remote sha>` is the remote's actual head, read during the push. The arguments are not used.

## The rule

A ref is let through when:

- it creates a remote branch (the remote sha is all zeros) or deletes one (the local sha is all zeros), or
- the remote head is part of the commit being pushed, or
- the remote head is part of a commit the local ref has pointed at before (its reflog). A rebase of the branch's own commits replaces its earlier tip, which the reflog still holds, so it pushes.

Anything else is refused, including a remote head this clone does not have at all: the local branch has never held it, so someone pushed it since this copy was last updated. This is git's own `--force-if-includes` rule, checked against the remote's real head instead of the remote-tracking ref.

## Output and exit status

Exits 0 when every ref is let through and 1 when any is refused; git then aborts the whole push. Each refused ref prints one line on stderr naming the branch and the remote head, and tells the agent how to recover: stash, `git fetch origin`, `git rebase origin/<branch>`, check the result, push again, and not to block the item.

The orchestrator's own push after a non-agentic rebase applies the same rule on the host; since slice 127 of 128 of #252 that rebase and its check are the .NET tool's (`run work-prepare`), no longer bash.

## Tests

`test/push-keeps-remote-commits.bats` pushes with real git through a hooks directory running the script: a force-push from a stale branch (with and without a fetch first) is refused and the remote keeps the other commit; a push after rebasing onto the remote branch, or onto a moved `main` with nothing new on the branch, goes through; new branches and deletions pass; an unknown remote head is refused.
