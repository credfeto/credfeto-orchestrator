using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Git;

// credfeto-orchestrator git <write> ...: runs a lib/git write itself, with the same git commands, git's stdout and
// stderr passed straight through, and exits with the status the shell function returns; with --dry-run it only logs
// the git commands it would run, on stderr, and changes nothing
public sealed class GitWriteCommandRunner
{
    public const int Usage = 2;

    // The write cannot be done exactly as bash would do it; nothing has been changed. lib/git still has a bash version
    // of push-with-lease, clean-ignored and restore-checkout and runs that; for the other writes the refusal is final
    // (since slice 90 of ~109): lib/git warns and the write is not done
    public const int Refused = 3;

    // git could not be run
    public const int Failed = 125;

    public const int Cancelled = 130;

    private const string PROGRAM = "credfeto-orchestrator";

    private const string USAGE = """
        Usage: credfeto-orchestrator git reset-origin-remote --repo <dir> --url <url> [--dry-run]
               credfeto-orchestrator git fetch-prune --repo <dir> [--hide-errors] [--dry-run]
               credfeto-orchestrator git checkout-branch --repo <dir> --branch <branch> [--force] [--hide-errors]
                   [--dry-run]
               credfeto-orchestrator git rebase-onto --repo <dir> --upstream <ref> [--abort-on-failure] [--dry-run]
               credfeto-orchestrator git checkout-tracking-branch --repo <dir> --branch <branch> --fallback <branch>
                   [--dry-run]
               credfeto-orchestrator git push-with-lease --repo <dir> [--dry-run]
               credfeto-orchestrator git stash-push --repo <dir> --message <text> [--dry-run]
               credfeto-orchestrator git stash-drop --repo <dir> --ref <stash> [--dry-run]
               credfeto-orchestrator git clone --repo <dir> --url <url> [--dry-run]
               credfeto-orchestrator git pull-ff-only --repo <dir> [--dry-run]
               credfeto-orchestrator git clean-ignored --repo <dir> [--dry-run]
               credfeto-orchestrator git checkout-detached --repo <dir> --commit <commit> [--dry-run]
               credfeto-orchestrator git restore-checkout --repo <dir> --ref <ref> [--dry-run]

        Each write runs the git commands its lib/git function runs (git -C <dir>), in the same order, with git's
        stdout and stderr passed through (--hide-errors throws git's stderr away, as 2> /dev/null does), and exits
        with the status the function returns: reset-origin-remote reset_origin_remote, fetch-prune
        fetch_origin_prune, checkout-branch checkout_branch (force_checkout_branch with --force), rebase-onto
        rebase_onto_origin_main (aborting a failed rebase with --abort-on-failure), checkout-tracking-branch
        checkout_tracking_branch, push-with-lease push_with_lease (push --force-with-lease), stash-push
        stash_push_checkout (stash push --include-untracked, stdout hidden, with an identity when user.email is not
        set), stash-drop drop_stash (stash drop -q, stdout and stderr hidden), clone clone_repository (mkdir -p of
        the parent of --repo, then git clone <url> <dir>, run in no repository), pull-ff-only pull_fast_forward
        (pull --ff-only), clean-ignored clean_ignored_files (clean -fdX), checkout-detached checkout_detached
        (checkout -q --detach, stderr hidden) and restore-checkout restore_checkout (reset -q --hard and clean -q
        -fdX, their status ignored, then checkout -q <ref>, stderr hidden throughout). With --dry-run it changes
        nothing (a push sends nothing, a clone makes nothing, a clean removes nothing): it logs on stderr each
        command it would run, quoted as a shell needs it, with the redirections that hide its output, the ones that
        only run after a failure marked "if that fails:".

        Exit codes: git's own status (0, 1, 128 or 129 as lib/git takes them; 0 for every dry run that logged); 2 a
        usage error; 3 the write cannot be done exactly as bash would (an empty --repo, an argument that is not UTF-8,
        a local config name that is not plain printable ASCII, a clone's parent directory it cannot make as mkdir -p
        would), and nothing has been changed: lib/git runs push-with-lease, clean-ignored and restore-checkout in
        bash then, and for every other write the refusal is final (the write is not done); 125 git could not be
        run.
        """;

    private readonly GitWrites _writes;

    public GitWriteCommandRunner(IGitWriteRunner git)
    {
        this._writes = new(git);
    }

    public static GitWriteCommandRunner CreateDefault()
    {
        return new(new GitProcessRunner());
    }

    public async ValueTask<int> RunAsync(
        IReadOnlyList<string> args,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        GitWriteCommand? command = GitWriteCommandParser.Parse(args: args, error: out string problem);

        if (command is null)
        {
            await error.WriteLineAsync($"{PROGRAM}: {problem}".AsMemory(), cancellationToken);
            await error.WriteLineAsync(USAGE.AsMemory(), cancellationToken);

            return Usage;
        }

        try
        {
            Check(args: args, command: command);

            return await this.WriteAsync(
                command: command,
                dryRun: command.Flags.DryRun ? error : null,
                cancellationToken: cancellationToken
            );
        }
        catch (GitRefusedException exception)
        {
            return await FailAsync(
                error: error,
                message: exception.Message,
                status: Refused,
                cancellationToken: cancellationToken
            );
        }
        catch (GitException exception)
        {
            return await FailAsync(
                error: error,
                message: exception.Message,
                status: Failed,
                cancellationToken: cancellationToken
            );
        }
        catch (IOException exception)
        {
            return await FailAsync(
                error: error,
                message: exception.Message,
                status: Failed,
                cancellationToken: cancellationToken
            );
        }
        catch (OperationCanceledException)
        {
            return Cancelled;
        }
    }

    // An argument that was not UTF-8 reaches .NET with U+FFFD in it, and could not be handed on to git as it came;
    // --repo is never empty in lib/git, and git -C "" would run in the current directory
    private static void Check(IReadOnlyList<string> args, GitWriteCommand command)
    {
        if (args.Any(argument => argument.Contains(value: '�', comparisonType: StringComparison.Ordinal)))
        {
            throw new GitRefusedException("an argument is not UTF-8");
        }

        if (command.Repository.Length == 0)
        {
            throw new GitRefusedException("--repo is empty");
        }
    }

    private ValueTask<int> WriteAsync(GitWriteCommand command, TextWriter? dryRun, CancellationToken cancellationToken)
    {
        return command.Write switch
        {
            GitWrite.RESET_ORIGIN_REMOTE => this._writes.ResetOriginRemoteAsync(
                repository: command.Repository,
                url: command.Value,
                dryRun: dryRun,
                cancellationToken: cancellationToken
            ),
            GitWrite.FETCH_PRUNE => this._writes.FetchPruneAsync(
                repository: command.Repository,
                hideErrors: command.Flags.HideErrors,
                dryRun: dryRun,
                cancellationToken: cancellationToken
            ),
            GitWrite.CHECKOUT_BRANCH => this._writes.CheckoutBranchAsync(
                repository: command.Repository,
                branch: command.Name,
                flags: command.Flags,
                dryRun: dryRun,
                cancellationToken: cancellationToken
            ),
            GitWrite.REBASE_ONTO => this._writes.RebaseOntoAsync(
                repository: command.Repository,
                upstream: command.Value,
                abortOnFailure: command.Flags.AbortOnFailure,
                dryRun: dryRun,
                cancellationToken: cancellationToken
            ),
            GitWrite.PUSH_WITH_LEASE or GitWrite.STASH_PUSH or GitWrite.STASH_DROP => this.PushOrStashAsync(
                command: command,
                dryRun: dryRun,
                cancellationToken: cancellationToken
            ),
            GitWrite.CLONE or GitWrite.PULL_FAST_FORWARD => this.CloneOrPullAsync(
                command: command,
                dryRun: dryRun,
                cancellationToken: cancellationToken
            ),
            GitWrite.CLEAN_IGNORED or GitWrite.CHECKOUT_DETACHED or GitWrite.RESTORE_CHECKOUT =>
                this.CleanOrPrecheckAsync(command: command, dryRun: dryRun, cancellationToken: cancellationToken),
            _ => this._writes.CheckoutTrackingBranchAsync(
                repository: command.Repository,
                branch: command.Name,
                fallback: command.Value,
                dryRun: dryRun,
                cancellationToken: cancellationToken
            ),
        };
    }

    private ValueTask<int> PushOrStashAsync(
        GitWriteCommand command,
        TextWriter? dryRun,
        CancellationToken cancellationToken
    )
    {
        return command.Write switch
        {
            GitWrite.PUSH_WITH_LEASE => this._writes.PushWithLeaseAsync(
                repository: command.Repository,
                dryRun: dryRun,
                cancellationToken: cancellationToken
            ),
            GitWrite.STASH_PUSH => this._writes.StashPushAsync(
                repository: command.Repository,
                message: command.Value,
                dryRun: dryRun,
                cancellationToken: cancellationToken
            ),
            _ => this._writes.StashDropAsync(
                repository: command.Repository,
                stash: command.Value,
                dryRun: dryRun,
                cancellationToken: cancellationToken
            ),
        };
    }

    private ValueTask<int> CloneOrPullAsync(
        GitWriteCommand command,
        TextWriter? dryRun,
        CancellationToken cancellationToken
    )
    {
        if (command.Write == GitWrite.CLONE)
        {
            return this._writes.CloneAsync(
                url: command.Value,
                directory: command.Repository,
                dryRun: dryRun,
                cancellationToken: cancellationToken
            );
        }

        return this._writes.PullFastForwardAsync(
            repository: command.Repository,
            dryRun: dryRun,
            cancellationToken: cancellationToken
        );
    }

    private ValueTask<int> CleanOrPrecheckAsync(
        GitWriteCommand command,
        TextWriter? dryRun,
        CancellationToken cancellationToken
    )
    {
        return command.Write switch
        {
            GitWrite.CLEAN_IGNORED => this._writes.CleanIgnoredAsync(
                repository: command.Repository,
                dryRun: dryRun,
                cancellationToken: cancellationToken
            ),
            GitWrite.CHECKOUT_DETACHED => this._writes.CheckoutDetachedAsync(
                repository: command.Repository,
                commit: command.Value,
                dryRun: dryRun,
                cancellationToken: cancellationToken
            ),
            _ => this._writes.RestoreCheckoutAsync(
                repository: command.Repository,
                reference: command.Value,
                dryRun: dryRun,
                cancellationToken: cancellationToken
            ),
        };
    }

    private static async ValueTask<int> FailAsync(
        TextWriter error,
        string message,
        int status,
        CancellationToken cancellationToken
    )
    {
        await error.WriteLineAsync($"{PROGRAM}: git: {message}".AsMemory(), cancellationToken);

        return status;
    }
}
