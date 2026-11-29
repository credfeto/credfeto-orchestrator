using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Git;

// Each write runs the git commands its lib/git function runs, in the same order, with git's stderr shown or hidden as
// the function's is, and returns the status the function returns. With a dry-run log the commands are only written
// there (GitWriteSteps) and nothing changes. Every check that can refuse a write is made before its first change.
public sealed class GitWrites
{
    private const string CONFIG = "config";
    private const string UNSET_ALL = "--unset-all";

    private readonly IGitWriteRunner _git;

    public GitWrites(IGitWriteRunner git)
    {
        this._git = git;
    }

    // reset_origin_remote: clean_local_git_url_rewrites (when <repository>/.git is a directory), then
    // config --unset-all remote.origin.url 2> /dev/null, config remote.origin.url <url>, and
    // config --unset-all remote.origin.pushurl 2> /dev/null, every status ignored
    public async ValueTask<int> ResetOriginRemoteAsync(
        string repository,
        string url,
        TextWriter? dryRun,
        CancellationToken cancellationToken
    )
    {
        GitWriteSteps steps = new(git: this._git, repository: repository, dryRun: dryRun);
        IReadOnlyList<string> rewrites = Directory.Exists(repository + "/.git")
            ? GitUrlRewrites.Names(
                await steps.ReadAsync(
                    arguments: [CONFIG, "--local", "--name-only", "--list"],
                    cancellationToken: cancellationToken
                )
            )
            : [];

        foreach (string name in rewrites)
        {
            await steps.RunAsync(
                arguments: [CONFIG, "--local", UNSET_ALL, name],
                hideErrors: true,
                cancellationToken: cancellationToken
            );
        }

        await steps.RunAsync(
            arguments: [CONFIG, UNSET_ALL, "remote.origin.url"],
            hideErrors: true,
            cancellationToken: cancellationToken
        );
        await steps.RunAsync(
            arguments: [CONFIG, "remote.origin.url", url],
            hideErrors: false,
            cancellationToken: cancellationToken
        );
        await steps.RunAsync(
            arguments: [CONFIG, UNSET_ALL, "remote.origin.pushurl"],
            hideErrors: true,
            cancellationToken: cancellationToken
        );

        return 0;
    }

    // fetch_origin_prune: fetch --prune origin
    public ValueTask<int> FetchPruneAsync(
        string repository,
        bool hideErrors,
        TextWriter? dryRun,
        CancellationToken cancellationToken
    )
    {
        return new GitWriteSteps(git: this._git, repository: repository, dryRun: dryRun).RunAsync(
            arguments: ["fetch", "--prune", "origin"],
            hideErrors: hideErrors,
            cancellationToken: cancellationToken
        );
    }

    // checkout_branch / force_checkout_branch: checkout [-f] <branch>
    public ValueTask<int> CheckoutBranchAsync(
        string repository,
        string branch,
        GitWriteFlags flags,
        TextWriter? dryRun,
        CancellationToken cancellationToken
    )
    {
        return new GitWriteSteps(git: this._git, repository: repository, dryRun: dryRun).RunAsync(
            arguments: flags.Force ? ["checkout", "-f", branch] : ["checkout", branch],
            hideErrors: flags.HideErrors,
            cancellationToken: cancellationToken
        );
    }

    // rebase_onto_origin_main: rebase <upstream>, returning its status; with abortOnFailure, a failed rebase is
    // followed by rebase --abort 2> /dev/null (its status ignored) and the write returns 1
    public async ValueTask<int> RebaseOntoAsync(
        string repository,
        string upstream,
        bool abortOnFailure,
        TextWriter? dryRun,
        CancellationToken cancellationToken
    )
    {
        GitWriteSteps steps = new(git: this._git, repository: repository, dryRun: dryRun);
        int status = await steps.RunAsync(
            arguments: ["rebase", upstream],
            hideErrors: false,
            cancellationToken: cancellationToken
        );

        if (!abortOnFailure)
        {
            return status;
        }

        await steps.RunIfFailedAsync(
            status: status,
            arguments: ["rebase", "--abort"],
            hideErrors: true,
            cancellationToken: cancellationToken
        );

        return status == 0 ? 0 : 1;
    }

    // checkout_tracking_branch: checkout -B <branch> --track origin/<branch>; when that fails,
    // checkout -f <fallback> 2> /dev/null (its status ignored) and the write returns 1
    public async ValueTask<int> CheckoutTrackingBranchAsync(
        string repository,
        string branch,
        string fallback,
        TextWriter? dryRun,
        CancellationToken cancellationToken
    )
    {
        GitWriteSteps steps = new(git: this._git, repository: repository, dryRun: dryRun);
        int status = await steps.RunAsync(
            arguments: ["checkout", "-B", branch, "--track", "origin/" + branch],
            hideErrors: false,
            cancellationToken: cancellationToken
        );
        await steps.RunIfFailedAsync(
            status: status,
            arguments: ["checkout", "-f", fallback],
            hideErrors: true,
            cancellationToken: cancellationToken
        );

        return status == 0 ? 0 : 1;
    }
}
