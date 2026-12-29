using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Fingerprints;

namespace Credfeto.Orchestrator.Run;

// The non-agentic rebase of a BEHIND or DIRTY pull request (slice 127 of 128 of #252), as main and lib/git's
// try_nonagentic_rebase and force_push_keeps_remote_commits took it. A trusted comment no agent has read holds it back,
// so a mechanical push never folds the comment into the post-rebase fingerprint (#1307); the agent rebases instead.
// A rebase that worked is pushed with a lease, its fingerprint saved and the PR's idle budget reset (#1664), and the
// repository unmarked, so the free rebase does not hold back its other items this tick (#1114)
public sealed partial class WorkPrepare
{
    private const string BEHIND = "BEHIND";

    private const string DIRTY = "DIRTY";

    // Whether the pull request was rebased without the agent (the item is then done for this tick)
    private async ValueTask<bool> RebasedAsync(
        WorkPrepareRequest request,
        WorkPrepareState state,
        WorkTally tally,
        CancellationToken cancellationToken
    )
    {
        WorkContext context = request.Context;
        bool behind =
            StringComparer.Ordinal.Equals(x: state.MergeState, y: BEHIND)
            || StringComparer.Ordinal.Equals(x: state.MergeState, y: DIRTY);

        if (!behind || request.Unaddressed)
        {
            return false;
        }

        string prefix = "PR #" + context.Number + " in " + context.Repository;

        if (!this.TryRebase(context: context, branch: state.Branch))
        {
            this._tools.Info("Non-agentic rebase of " + prefix + " had conflicts - handing off to agent");

            return false;
        }

        this._tools.Info(prefix + " rebased non-agentically - updating fingerprint");
        await this.SaveFingerprintAsync(
            request: request,
            state: state,
            tally: tally,
            cancellationToken: cancellationToken
        );
        this.ResetIdleBudget(context: context, tally: tally);
        tally.Unmark = WorkTally.UNMARK_ALWAYS;

        return true;
    }

    // The rebase is durable in GitHub whatever happens next, so a fingerprint that cannot be worked out is only a
    // redundant re-evaluation next tick (#1090); one that cannot be written dies
    private async ValueTask SaveFingerprintAsync(
        WorkPrepareRequest request,
        WorkPrepareState state,
        WorkTally tally,
        CancellationToken cancellationToken
    )
    {
        WorkContext context = request.Context;
        string? fingerprint = await this.PullRequestFingerprintAsync(
            request: request,
            state: state,
            cancellationToken: cancellationToken
        );

        if (fingerprint is null)
        {
            this._tools.Warn(
                "Failed to compute post-rebase fingerprint for PR #"
                    + context.Number
                    + " in "
                    + context.Repository
                    + " - will re-evaluate next tick"
            );
            tally.Error(
                "rebased non-agentically but failed to compute post-rebase fingerprint - will re-evaluate next tick"
            );

            return;
        }

        string? died = this._tools.WriteFile(
            directory: context.SessionDirectory,
            path: context.SessionFile("fingerprint"),
            content: fingerprint + "\n"
        );

        if (died is not null)
        {
            throw new WorkDiedException(died);
        }
    }

    // Counters that cannot be read are left as they are: saving zeros would also reset the lifetime total the runaway
    // backstop counts
    private void ResetIdleBudget(WorkContext context, WorkTally tally)
    {
        string prefix = "PR #" + context.Number + " in " + context.Repository;
        (int Total, int Idle)? counts = WorkCounters.Read(tools: this._tools, context: context);

        if (counts is null)
        {
            this._tools.Warn(
                "Could not read the invocation counters of " + prefix + " - its idle budget is not reset this time"
            );
            tally.Error("rebased non-agentically but could not read the invocation counters - idle budget not reset");

            return;
        }

        string total = counts.Value.Total.ToString(CultureInfo.InvariantCulture);
        bool saved = this._tools.StateWrite(
            context: context,
            command: "save-invocations",
            arguments:
            [
                "--session-dir",
                context.SessionDirectory,
                "--type",
                context.ItemType,
                "--id",
                context.Number,
                "--total",
                total,
                "--idle",
                "0",
            ]
        );

        if (!saved)
        {
            throw new WorkDiedException("Failed to write invocation guard file: " + context.SessionFile("invocations"));
        }

        this._tools.Info(prefix + " rebased non-agentically - idle budget reset");
    }

    // compute_pr_fingerprint: the pull request, the trusted logins and its review comments read again
    private async ValueTask<string?> PullRequestFingerprintAsync(
        WorkPrepareRequest request,
        WorkPrepareState state,
        CancellationToken cancellationToken
    )
    {
        WorkContext context = request.Context;
        string? json = await this._tools.PullRequestJsonAsync(
            context: context,
            retry: request.Fetch,
            cancellationToken: cancellationToken
        );
        string? trusted = json is null ? null : this.Trusted(request: request, state: state);
        string? comments = trusted is null
            ? null
            : await this._tools.ReviewCommentsAsync(
                context: context,
                retry: request.Fetch,
                cancellationToken: cancellationToken
            );

        if (comments is null)
        {
            return null;
        }

        try
        {
            string fingerprint = this._fingerprints.PullRequest(
                pullRequestJson: json!,
                trustedLoginsJson: trusted,
                reviewCommentsJson: comments.Length == 0 ? "[]" : comments,
                schemaVersion: request.SchemaVersion
            );

            return fingerprint.Length == 0 ? null : fingerprint;
        }
        catch (FingerprintException)
        {
            return null;
        }
    }

    // get_trusted_logins: what this run read already, else read now (and handed back, so the run keeps it)
    private string? Trusted(WorkPrepareRequest request, WorkPrepareState state)
    {
        if (request.TrustedLogins.Length > 0)
        {
            return request.TrustedLogins;
        }

        string? read = this._tools.TrustedLogins(context: request.Context, query: request.Trusted);

        if (string.IsNullOrEmpty(read))
        {
            return null;
        }

        state.FetchedTrustedLogins = read;

        return read;
    }

    // try_nonagentic_rebase: the branch checked out, rebased onto origin/main and pushed with a lease, the checkout
    // put back on main whatever happened
    private bool TryRebase(WorkContext context, string branch)
    {
        if (branch.Length == 0 || !this._tools.ResetOriginRemote(context))
        {
            return false;
        }

        bool rebased =
            this._tools.CheckoutBranch(
                context: context,
                directory: context.CheckoutDirectory,
                branch: branch,
                quiet: false
            )
            && this._tools.RebaseOntoOriginMain(context)
            && this.ForcePushKeepsRemoteCommits(context: context, branch: branch)
            && this._tools.PushWithLease(context);
        _ = this._tools.CheckoutBranch(
            context: context,
            directory: context.CheckoutDirectory,
            branch: MAIN,
            quiet: true
        );

        return rebased;
    }

    // The local branch can be older than origin's: a rebase of that copy, force-pushed, would throw away whatever was
    // pushed to the pull request since (#2142). Origin's head must be one the local branch has held
    private bool ForcePushKeepsRemoteCommits(WorkContext context, string branch)
    {
        string repository = context.Repository;
        string? heads = this._tools.RemoteHeads(context: context, branch: branch);

        if (heads is null)
        {
            this._tools.Warn("Could not read '" + branch + "' on origin for " + repository + " - not force-pushing it");

            return false;
        }

        string remoteHead = RemoteHead(heads: heads, branch: branch);

        if (remoteHead.Length == 0)
        {
            return true;
        }

        if (!this._tools.FetchBranch(context: context, branch: branch))
        {
            this._tools.Warn(
                "Could not fetch '" + branch + "' from origin for " + repository + " - not force-pushing it"
            );

            return false;
        }

        bool held = this
            ._tools.HeldCommits(context: context, branch: branch)
            .Any(commit => this._tools.IsAncestor(context: context, ancestor: remoteHead, commit: commit));

        if (held)
        {
            return true;
        }

        string shortHead = remoteHead.Length > 12 ? remoteHead[..12] : remoteHead;
        this._tools.Warn(
            "Not force-pushing '"
                + branch
                + "' for "
                + repository
                + ": origin has commits on it ("
                + shortHead
                + ") that the local branch has never held, so the push would throw them away"
        );

        return false;
    }

    // ls-remote matches the pattern against the end of each ref name, so take the exact ref only (the last line naming
    // it, as awk printed every one)
    private static string RemoteHead(string heads, string branch)
    {
        string wanted = "refs/heads/" + branch;
        string head = string.Empty;

        foreach (string line in heads.Split('\n'))
        {
            string[] fields = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);

            if (fields.Length >= 2 && StringComparer.Ordinal.Equals(x: fields[1], y: wanted))
            {
                head = head.Length == 0 ? fields[0] : head + "\n" + fields[0];
            }
        }

        return head;
    }
}
