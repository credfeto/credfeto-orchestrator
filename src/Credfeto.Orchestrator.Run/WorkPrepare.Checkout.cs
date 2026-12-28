using System;

namespace Credfeto.Orchestrator.Run;

// The checkout steps of run work-prepare (slice 127 of 128 of #252), as lib/git's ensure_repo_current,
// checkout_item_branch and checkout_head_sha took them
public sealed partial class WorkPrepare
{
    private const string NOT_ANSWERED = "";

    // ensure_repo_current: 0 when the checkout is on main and rebased onto origin/main (or was just cloned), 1 when it
    // has uncommitted changes (state.Dirty their branch, empty for a detached HEAD), 2 when the remote could not be
    // reset or fetched, 3 when the checkout could not be read, put back on main or rebased. A failed clone dies
    private int EnsureRepoCurrent(WorkContext context, WorkPrepareState state)
    {
        string repository = context.Repository;

        if (!this._tools.IsDirectory(context.CheckoutDirectory + "/.git"))
        {
            this._tools.Info("Cloning " + repository + " to " + context.CheckoutDirectory + "...");

            return this._tools.Clone(context: context, url: CloneUrl(context), directory: context.CheckoutDirectory)
                ? 0
                : throw new WorkDiedException("Failed to clone " + repository + " to " + context.CheckoutDirectory);
        }

        // The remote URL is reset to SSH on every iteration; never fetch through a remote that was not reset
        if (!this._tools.ResetOriginRemote(context))
        {
            this._tools.Warn("Failed to reset the origin remote for " + repository);

            return 2;
        }

        this._tools.Info("Fetching latest changes for " + repository + "...");

        if (!this._tools.FetchPrune(context))
        {
            this._tools.Warn("Failed to fetch from origin for " + repository);

            return 2;
        }

        return this.OnMain(context: context, state: state);
    }

    // The rest of ensure_repo_current once fetched: a branch that cannot be read is not a detached HEAD, and changes
    // that cannot be read are neither dirty (an autostash) nor clean (a checkout over them)
    private int OnMain(WorkContext context, WorkPrepareState state)
    {
        string repository = context.Repository;
        string? current = this.Read(context: context, arguments: ["current-branch"], quiet: false) is (0, { } branch)
            ? branch
            : null;

        if (current is null)
        {
            this._tools.Warn(
                "Could not read which branch the checkout for " + repository + " is on - skipping it this tick"
            );

            return 3;
        }

        switch (this.Read(context: context, arguments: ["uncommitted-changes"], quiet: false)?.Status)
        {
            case 0:
                state.Dirty = current;
                this._tools.Warn(
                    "Working tree has uncommitted changes on '"
                        + current
                        + "' for "
                        + repository
                        + " - handing off to agent to recover"
                );

                return 1;
            case 1:
                break;
            default:
                this._tools.Warn(
                    "Could not read whether the checkout for "
                        + repository
                        + " has uncommitted changes - skipping it this tick"
                );

                return 3;
        }

        return this.ReturnToMain(context: context, current: current) ? this.RebaseMain(context) : 3;
    }

    private bool ReturnToMain(WorkContext context, string current)
    {
        if (StringComparer.Ordinal.Equals(x: current, y: MAIN))
        {
            return true;
        }

        string repository = context.Repository;
        string leftOn = current.Length == 0 ? "a detached HEAD" : current;

        if (current.Length > 0 && this.OriginBranchExists(context: context, branch: current) == 0)
        {
            this._tools.Info(
                "Checkout for " + repository + " was left on '" + leftOn + "' by an earlier session - returning to main"
            );
        }
        else
        {
            this._tools.Warn(
                "Branch '" + leftOn + "' no longer exists on origin for " + repository + " - returning to main"
            );
        }

        if (
            this._tools.CheckoutBranch(
                context: context,
                directory: context.CheckoutDirectory,
                branch: MAIN,
                quiet: false
            )
        )
        {
            return true;
        }

        this._tools.Warn("Failed to switch to main from '" + leftOn + "' for " + repository);

        return false;
    }

    private int RebaseMain(WorkContext context)
    {
        this._tools.Info("Rebasing main with origin/main...");

        if (this._tools.RebaseOntoOriginMain(context))
        {
            return 0;
        }

        this._tools.Warn("Failed to rebase main with origin/main for " + context.Repository);

        return 3;
    }

    // checkout_item_branch: main (unless already on it), or the branch tracking origin when origin has it
    private bool CheckoutItemBranch(WorkContext context, string branch)
    {
        if (branch.Length == 0)
        {
            return false;
        }

        if (StringComparer.Ordinal.Equals(x: branch, y: MAIN))
        {
            string current = this.Read(context: context, arguments: ["current-branch"], quiet: true)?.Output
                ?? NOT_ANSWERED;

            return StringComparer.Ordinal.Equals(x: current, y: MAIN)
                || this._tools.CheckoutBranch(
                    context: context,
                    directory: context.CheckoutDirectory,
                    branch: MAIN,
                    quiet: false
                );
        }

        switch (this.OriginBranchExists(context: context, branch: branch))
        {
            case 0:
                break;
            case 1:
                this._tools.Warn("Branch '" + branch + "' does not exist on origin for " + context.Repository);

                return false;
            default:
                this._tools.Warn(
                    "Could not read whether branch '" + branch + "' exists on origin for " + context.Repository
                );

                return false;
        }

        this._tools.Info(
            "Checking out '" + branch + "' (tracking origin/" + branch + ") for " + context.Repository + "..."
        );

        return this._tools.CheckoutTrackingBranch(context: context, branch: branch);
    }

    // checkout_head_sha, empty when it could not be read
    private string HeadSha(WorkContext context)
    {
        return this.Read(context: context, arguments: ["head-sha"], quiet: true) is (0, { } head) ? head : string.Empty;
    }

    // origin_branch_exists: git's status, or 2 when the tool gave no answer
    private int OriginBranchExists(WorkContext context, string branch)
    {
        return this.Read(context: context, arguments: ["origin-branch-exists", "--branch", branch], quiet: true)?.Status
            ?? 2;
    }

    private WorkGitAnswer? Read(WorkContext context, string[] arguments, bool quiet)
    {
        return this._tools.GitRead(context: context, arguments: arguments, quiet: quiet);
    }

    private static string CloneUrl(WorkContext context)
    {
        return "git@github.com:" + context.Owner + "/" + RepositoryName(context) + ".git";
    }

    private static string RepositoryName(WorkContext context)
    {
        int slash = context.Repository.IndexOf('/', StringComparison.Ordinal);

        return slash < 0 ? context.Repository : context.Repository[(slash + 1)..];
    }
}
