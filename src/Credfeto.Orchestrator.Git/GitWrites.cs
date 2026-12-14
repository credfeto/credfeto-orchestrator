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
    private readonly Func<CancellationToken, ValueTask<int?>> _umask;

    public GitWrites(IGitWriteRunner git)
        : this(git: git, umask: ProcessUmask.ReadAsync) { }

    // The tests' constructor: umask answers what the process's umask is (null when it cannot be read)
    public GitWrites(IGitWriteRunner git, Func<CancellationToken, ValueTask<int?>> umask)
    {
        this._git = git;
        this._umask = umask;
    }

    // reset_origin_remote: the url.*.insteadOf / pushInsteadOf cleanup clean_local_git_url_rewrites did before slice 90
    // of ~109 (when <repository>/.git is a directory), then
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

    // push_with_lease: push --force-with-lease, to the branch's upstream; a dry run sends nothing
    public ValueTask<int> PushWithLeaseAsync(string repository, TextWriter? dryRun, CancellationToken cancellationToken)
    {
        return new GitWriteSteps(git: this._git, repository: repository, dryRun: dryRun).RunAsync(
            arguments: ["push", "--force-with-lease"],
            hideErrors: false,
            cancellationToken: cancellationToken
        );
    }

    // stash_push_checkout: config user.email > /dev/null 2>&1, and when that fails the stash is given an identity
    // (-c user.name=orchestrator -c user.email=orchestrator@localhost before the command), then
    // stash push --include-untracked -m <message> > /dev/null
    public async ValueTask<int> StashPushAsync(
        string repository,
        string message,
        TextWriter? dryRun,
        CancellationToken cancellationToken
    )
    {
        GitWriteSteps steps = new(git: this._git, repository: repository, dryRun: dryRun);
        GitResult identity = await steps.ReadAsync(
            arguments: [CONFIG, "user.email"],
            cancellationToken: cancellationToken
        );
        IReadOnlyList<string> ident =
            identity.ExitCode == 0 ? [] : ["-c", "user.name=orchestrator", "-c", "user.email=orchestrator@localhost"];

        return await steps.RunAsync(
            arguments: [.. ident, "stash", "push", "--include-untracked", "-m", message],
            hideOutput: true,
            hideErrors: false,
            cancellationToken: cancellationToken
        );
    }

    // clone_repository: mkdir -p "$(dirname <directory>)", then clone <url> <directory>, run in no repository (no -C),
    // returning git's status. A parent the tool cannot make as mkdir -p would is refused before anything changes, or
    // when making it fails (CloneParent), so bash's mkdir runs and says why
    public async ValueTask<int> CloneAsync(
        string url,
        string directory,
        TextWriter? dryRun,
        CancellationToken cancellationToken
    )
    {
        string parent = CloneParent.Of(directory);
        bool missing = !Directory.Exists(parent);
        CloneParent.Check(
            parent: parent,
            missing: missing,
            umask: missing ? await this._umask(cancellationToken) : null
        );

        GitWriteSteps steps = new(git: this._git, repository: null, dryRun: dryRun);
        await steps.MakeDirectoryAsync(directory: parent, missing: missing, cancellationToken: cancellationToken);

        return await steps.RunAsync(
            arguments: ["clone", url, directory],
            hideErrors: false,
            cancellationToken: cancellationToken
        );
    }

    // pull_fast_forward: pull --ff-only
    public ValueTask<int> PullFastForwardAsync(
        string repository,
        TextWriter? dryRun,
        CancellationToken cancellationToken
    )
    {
        return new GitWriteSteps(git: this._git, repository: repository, dryRun: dryRun).RunAsync(
            arguments: ["pull", "--ff-only"],
            hideErrors: false,
            cancellationToken: cancellationToken
        );
    }

    // clean_ignored_files: clean -fdX, the files and directories git ignores removed, its output shown
    public ValueTask<int> CleanIgnoredAsync(string repository, TextWriter? dryRun, CancellationToken cancellationToken)
    {
        return new GitWriteSteps(git: this._git, repository: repository, dryRun: dryRun).RunAsync(
            arguments: ["clean", "-fdX"],
            hideErrors: false,
            cancellationToken: cancellationToken
        );
    }

    // checkout_detached: checkout -q --detach <commit> 2> /dev/null
    public ValueTask<int> CheckoutDetachedAsync(
        string repository,
        string commit,
        TextWriter? dryRun,
        CancellationToken cancellationToken
    )
    {
        return new GitWriteSteps(git: this._git, repository: repository, dryRun: dryRun).RunAsync(
            arguments: ["checkout", "-q", "--detach", commit],
            hideErrors: true,
            cancellationToken: cancellationToken
        );
    }

    // restore_checkout: reset -q --hard 2> /dev/null and clean -q -fdX 2> /dev/null, their status ignored, then
    // checkout -q <ref> 2> /dev/null, whose status the write returns
    public async ValueTask<int> RestoreCheckoutAsync(
        string repository,
        string reference,
        TextWriter? dryRun,
        CancellationToken cancellationToken
    )
    {
        GitWriteSteps steps = new(git: this._git, repository: repository, dryRun: dryRun);
        await steps.RunAsync(
            arguments: ["reset", "-q", "--hard"],
            hideErrors: true,
            cancellationToken: cancellationToken
        );
        await steps.RunAsync(
            arguments: ["clean", "-q", "-fdX"],
            hideErrors: true,
            cancellationToken: cancellationToken
        );

        return await steps.RunAsync(
            arguments: ["checkout", "-q", reference],
            hideErrors: true,
            cancellationToken: cancellationToken
        );
    }

    // drop_stash: stash drop -q <stash> > /dev/null 2>&1
    public ValueTask<int> StashDropAsync(
        string repository,
        string stash,
        TextWriter? dryRun,
        CancellationToken cancellationToken
    )
    {
        return new GitWriteSteps(git: this._git, repository: repository, dryRun: dryRun).RunAsync(
            arguments: ["stash", "drop", "-q", stash],
            hideOutput: true,
            hideErrors: true,
            cancellationToken: cancellationToken
        );
    }
}
