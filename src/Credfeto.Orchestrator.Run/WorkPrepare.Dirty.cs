using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// A dirty checkout that is not the item's (slice 127 of 128 of #252), as lib/git's dirty_branch_belongs_to_item and
// autostash_dirty_checkout and lib/github's dirty_branch_owned_by_queued_item took it: when another queued item owns
// its branch, that item recovers it and this one is skipped; when none does (or HEAD is detached), nothing ever would,
// so the work is stashed (kept in the clone, never dropped) and the checkout brought up to date again
public sealed partial class WorkPrepare
{
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

    // The checkout's status after the dirty checkout of another item was dealt with, and why it was not stashed
    private async ValueTask<(int Status, string Reason)> DirtyOfAnotherAsync(
        WorkPrepareRequest request,
        WorkPrepareState state,
        CancellationToken cancellationToken
    )
    {
        (int owned, string owner) = await this.OwnedByQueuedItemAsync(
            request: request,
            dirty: state.Dirty,
            cancellationToken: cancellationToken
        );

        switch (owned)
        {
            case 0:
                return (1, owner + " in the queue owns it");
            case 1:
                break;
            default:
                return (1, "it could not be told whether a queued item owns it");
        }

        if (!this.Autostash(request: request, dirty: state.Dirty))
        {
            return (1, "no queued item owns it, but stashing it failed");
        }

        state.Dirty = string.Empty;

        return (this.EnsureRepoCurrent(context: request.Context, state: state), string.Empty);
    }

    // Whether the dirty branch is the item's own: a pull request's head branch; for an Issue main or a branch of the
    // Issue (<kind>/<number> then anything but a digit)
    public static bool BelongsToItem(WorkContext context, string dirty, string headBranch)
    {
        if (dirty.Length == 0)
        {
            return false;
        }

        if (context.IsPullRequest)
        {
            return headBranch.Length > 0 && StringComparer.Ordinal.Equals(x: dirty, y: headBranch);
        }

        return StringComparer.Ordinal.Equals(x: dirty, y: MAIN) || IssueBranch(number: context.Number, branch: dirty);
    }

    private static bool IssueBranch(string number, string branch)
    {
        string pattern = "^[A-Za-z]+/" + Regex.Escape(number) + "([^0-9]|$)";

        return Regex.IsMatch(
            input: branch,
            pattern: pattern,
            options: RegexOptions.CultureInvariant,
            matchTimeout: MatchTimeout
        );
    }

    // 0 with the owner ("Issue #n" or "PullRequest #n") when another queued item owns the dirty branch, 1 when none
    // does, 2 when it could not be told (with a warning)
    private async ValueTask<(int Status, string Owner)> OwnedByQueuedItemAsync(
        WorkPrepareRequest request,
        string dirty,
        CancellationToken cancellationToken
    )
    {
        WorkContext context = request.Context;

        if (dirty.Length == 0)
        {
            return (1, string.Empty);
        }

        string? queued = this._tools.QueuedItems(context: context, itemsJson: request.ItemsJson);

        if (queued is null)
        {
            this._tools.Warn(
                "Could not read the queue for "
                    + context.Repository
                    + " to tell whether a queued item owns '"
                    + dirty
                    + "'"
            );

            return (2, string.Empty);
        }

        (List<string> issues, List<string> pullRequests) = Owners(context: context, queued: queued, dirty: dirty);

        if (issues.Count == 0 && pullRequests.Count == 0)
        {
            return (1, string.Empty);
        }

        string? onHead = this._tools.OpenPullRequestsOnHead(context: context, branch: dirty);

        if (onHead is null)
        {
            this._tools.Warn(
                "Could not list the open PRs on '"
                    + dirty
                    + "' in "
                    + context.Repository
                    + " to tell whether a queued item owns it"
            );

            return (2, string.Empty);
        }

        string[] heads = onHead.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        return await this.OwnerAsync(
            request: request,
            dirty: dirty,
            issues: issues,
            pullRequests: pullRequests,
            heads: heads,
            cancellationToken: cancellationToken
        );
    }

    // A queued Issue owns the branch unless an open pull request on it is Blocked; else a queued pull request on it
    private async ValueTask<(int Status, string Owner)> OwnerAsync(
        WorkPrepareRequest request,
        string dirty,
        List<string> issues,
        List<string> pullRequests,
        string[] heads,
        CancellationToken cancellationToken
    )
    {
        if (issues.Count > 0)
        {
            bool blocked = false;

            foreach (string head in heads)
            {
                bool? labelled = await this._tools.PullRequestBlockedAsync(
                    context: request.Context,
                    number: head,
                    retry: request.Fetch,
                    cancellationToken: cancellationToken
                );

                if (labelled is null)
                {
                    this._tools.Warn(
                        "Could not read the labels of PR #"
                            + head
                            + " in "
                            + request.Context.Repository
                            + " to tell whether a queued item owns '"
                            + dirty
                            + "'"
                    );

                    return (2, string.Empty);
                }

                if (labelled.Value)
                {
                    blocked = true;

                    break;
                }
            }

            if (!blocked)
            {
                return (0, "Issue #" + issues[0]);
            }
        }

        string? owner = Array.Find(array: heads, match: pullRequests.Contains);

        return owner is null ? (1, string.Empty) : (0, "PullRequest #" + owner);
    }

    // The queued Issues whose branch the dirty one is, and the queued pull requests not on hold, this item left out
    private static (List<string> Issues, List<string> PullRequests) Owners(
        WorkContext context,
        string queued,
        string dirty
    )
    {
        List<string> issues = [];
        List<string> pullRequests = [];

        foreach (string line in queued.Split('\n'))
        {
            // read with IFS set to a tab: runs of tabs are one separator, and the last field takes the rest
            string[] fields = line.Split('\t', count: 3, options: StringSplitOptions.RemoveEmptyEntries);
            string type = fields.Length > 0 ? fields[0] : string.Empty;
            string number = fields.Length > 1 ? fields[1] : string.Empty;
            string onHold = fields.Length > 2 ? fields[2].Trim('\t') : string.Empty;
            bool self =
                StringComparer.Ordinal.Equals(x: type, y: context.ItemType)
                && StringComparer.Ordinal.Equals(x: number, y: context.Number);

            if (number.Length == 0 || self)
            {
                continue;
            }

            if (StringComparer.Ordinal.Equals(x: type, y: WorkContext.ISSUE) && IssueOwns(number: number, dirty: dirty))
            {
                issues.Add(number);
            }
            else if (
                StringComparer.Ordinal.Equals(x: type, y: WorkContext.PULL_REQUEST)
                && !StringComparer.Ordinal.Equals(x: onHold, y: "true")
            )
            {
                pullRequests.Add(number);
            }
        }

        return (issues, pullRequests);
    }

    private static bool IssueOwns(string number, string dirty)
    {
        return StringComparer.Ordinal.Equals(x: dirty, y: MAIN) || IssueBranch(number: number, branch: dirty);
    }
}
