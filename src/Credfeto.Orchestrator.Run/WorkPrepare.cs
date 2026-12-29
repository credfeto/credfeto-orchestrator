using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Fingerprints;

namespace Credfeto.Orchestrator.Run;

// run work-prepare (slice 127 of 128 of #252): the start of oneshot's Work block for an item, as main took it: the
// GitHub Packages registry gate, the pull request's merge state, branch, pending-CI record and label sync, the checkout
// brought up to date (a dirty checkout handed to its item, stashed when no queued item owns it, or the item skipped),
// a BEHIND or DIRTY pull request rebased without the agent (its fingerprint saved and idle budget reset), and the
// item's branch checked out. Values: the merge state, the branch, the dirty branch, the item's branch, the checkout's
// head, the incident state and name, whether the repository is a container repository, and the trusted logins read
public sealed partial class WorkPrepare
{
    public const string Step = "work-prepare";

    public const int ValueCount = 9;

    private const string MAIN = "main";

    private const string SKIPPING = " - skipping this item for now";

    private readonly IFingerprintCalculator _fingerprints;
    private readonly IWorkTools _tools;

    public WorkPrepare(IWorkTools tools, IFingerprintCalculator fingerprints)
    {
        this._tools = tools;
        this._fingerprints = fingerprints;
    }

    public async ValueTask<WorkAnswer> DecideAsync(WorkPrepareRequest request, CancellationToken cancellationToken)
    {
        WorkTally tally = new(Step);
        WorkPrepareState state = new(request);

        try
        {
            return await this.PrepareAsync(
                request: request,
                state: state,
                tally: tally,
                cancellationToken: cancellationToken
            );
        }
        catch (WorkDiedException exception)
        {
            return tally.Death(message: exception.Message, valueCount: ValueCount);
        }
    }

    private async ValueTask<WorkAnswer> PrepareAsync(
        WorkPrepareRequest request,
        WorkPrepareState state,
        WorkTally tally,
        CancellationToken cancellationToken
    )
    {
        WorkContext context = request.Context;

        if (context.IsPullRequest && this.WaitsForRegistry(request: request, state: state))
        {
            return this.SkippedForRegistry(context: context, state: state, tally: tally);
        }

        this._tools.Info(
            "Found actionable "
                + context.ItemType
                + " #"
                + context.Number
                + " in "
                + context.Repository
                + " - preparing..."
        );

        if (context.IsPullRequest)
        {
            state.MergeState = request.MergeState.Length == 0 ? "UNKNOWN" : request.MergeState;
            state.Branch = request.HeadBranch;
            this._tools.RemoveFile(context.SessionFile("pending_ci"));
            this.SyncLabels(request);
        }

        int current = await this.CurrentAsync(
            request: request,
            state: state,
            tally: tally,
            cancellationToken: cancellationToken
        );

        if (current < 0)
        {
            return Skipped(state: state, tally: tally);
        }

        string itemBranch = ItemBranch(request: request, state: state);

        if (current == 0 && !this.CheckoutItemBranch(context: context, branch: itemBranch))
        {
            return this.SkippedForCheckout(context: context, state: state, itemBranch: itemBranch, tally: tally);
        }

        string head = this.HeadSha(context);

        return tally.Answer(
            verdict: WorkTally.CONTINUE,
            values: Values(state: state, itemBranch: itemBranch, head: head)
        );
    }

    // A container repository's pull request waits while GitHub Packages has an incident open: warned, recorded, skipped
    private WorkAnswer SkippedForRegistry(WorkContext context, WorkPrepareState state, WorkTally tally)
    {
        this._tools.Warn(
            "GitHub Packages incident open ("
                + state.IncidentName
                + ") - skipping PR #"
                + context.Number
                + " in "
                + context.Repository
                + " (container repository)"
        );
        tally.Record("GitHub Packages incident - container repository PR skipped");

        return Skipped(state: state, tally: tally);
    }

    // The item's branch could not be checked out: warned, counted as an error, skipped until the next tick
    private WorkAnswer SkippedForCheckout(
        WorkContext context,
        WorkPrepareState state,
        string itemBranch,
        WorkTally tally
    )
    {
        this._tools.Warn(
            "Skipping " + context.Named + ": could not check out its branch '" + itemBranch + "' - retrying next tick"
        );
        tally.Error("could not check out the item's branch" + SKIPPING);

        return Skipped(state: state, tally: tally);
    }

    // The checkout brought up to date for the item: ensure_repo_current's status (0, or 1 for a dirty checkout handed
    // to the agent), or -1 when the item is skipped (counted and recorded)
    private async ValueTask<int> CurrentAsync(
        WorkPrepareRequest request,
        WorkPrepareState state,
        WorkTally tally,
        CancellationToken cancellationToken
    )
    {
        WorkContext context = request.Context;
        int status = this.EnsureRepoCurrent(context: context, state: state);
        string skipReason = string.Empty;

        if (status == 1 && !BelongsToItem(context: context, dirty: state.Dirty, headBranch: state.Branch))
        {
            (status, skipReason) = await this.DirtyOfAnotherAsync(
                request: request,
                state: state,
                cancellationToken: cancellationToken
            );
        }

        switch (status)
        {
            case 2:
                tally.Error("failed to bring the repo up to date" + SKIPPING);

                return -1;
            case 3:
                this._tools.Warn(
                    "Skipping "
                        + context.Named
                        + ": the checkout could not be returned to main and rebased - retrying next tick"
                );
                tally.Error("checkout could not be returned to main" + SKIPPING);

                return -1;
            case 1:
                return this.Dirty(context: context, state: state, skipReason: skipReason, tally: tally);
            default:
                bool rebased =
                    context.IsPullRequest
                    && await this.RebasedAsync(
                        request: request,
                        state: state,
                        tally: tally,
                        cancellationToken: cancellationToken
                    );

                return rebased ? -1 : 0;
        }
    }

    private int Dirty(WorkContext context, WorkPrepareState state, string skipReason, WorkTally tally)
    {
        if (BelongsToItem(context: context, dirty: state.Dirty, headBranch: state.Branch))
        {
            this._tools.Info("Repo not clean for " + context.Repository + " - handing off to agent to recover");

            return 1;
        }

        string shown = state.Dirty.Length == 0 ? "a detached HEAD" : state.Dirty;
        string reason = skipReason.Length == 0 ? "it is still dirty after stashing" : skipReason;
        this._tools.Warn(
            "Skipping "
                + context.Named
                + ": the checkout has uncommitted changes on '"
                + shown
                + "', which is not this item's branch ("
                + reason
                + ") - retrying next tick"
        );
        tally.Error("checkout has uncommitted changes from another item" + SKIPPING);

        // Not worked, so not active work: the item owning the dirty branch still gets its turn this tick (#2051)
        tally.Unmark = WorkTally.UNMARK_NEW;

        return -1;
    }

    // The PR's head branch, tracking origin, or main for an Issue or a pull request from a fork
    private static string ItemBranch(WorkPrepareRequest request, WorkPrepareState state)
    {
        return request.Context.IsPullRequest && state.Branch.Length > 0 && !request.CrossRepository
            ? state.Branch
            : MAIN;
    }

    private static WorkAnswer Skipped(WorkPrepareState state, WorkTally tally)
    {
        return tally.Answer(
            verdict: WorkTally.SKIP,
            values: Values(state: state, itemBranch: string.Empty, head: string.Empty)
        );
    }

    private static string[] Values(WorkPrepareState state, string itemBranch, string head)
    {
        return
        [
            state.MergeState,
            state.Branch,
            state.Dirty,
            itemBranch,
            head,
            state.IncidentState,
            state.IncidentName,
            state.ContainerRepository,
            state.FetchedTrustedLogins,
        ];
    }
}
