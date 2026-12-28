using System;
using System.Globalization;

namespace Credfeto.Orchestrator.Run;

// The autostash of a dirty checkout no queued item owns (slice 127 of 128 of #252), as lib/git's
// autostash_dirty_checkout and prune_autostashes took it: the stash head before the push is what tells a stash that
// saved something from one that did not, so with it unread nothing is stashed
public sealed partial class WorkPrepare
{
    private bool Autostash(WorkPrepareRequest request, string dirty)
    {
        WorkContext context = request.Context;
        string label = dirty.Length == 0 ? "detached" : dirty;
        string shown = dirty.Length == 0 ? "a detached HEAD" : dirty;
        string count = this.Read(context: context, arguments: ["changed-file-count"], quiet: true) is (0, { } files)
            ? files
            : "an unknown number of";
        string stamp = this
            ._tools.Now()
            .UtcDateTime.ToString(format: "yyyy-MM-dd'T'HH:mm:ss'Z'", provider: CultureInfo.InvariantCulture);
        string message = request.AutostashPrefix + " " + label + " " + stamp + ": dirty tree on unowned branch";
        WorkGitAnswer? before = this.Read(context: context, arguments: ["stash-head"], quiet: true);

        if (before is not { Status: 0 or 1 })
        {
            this._tools.Warn(
                "Could not read the stash of the checkout for "
                    + context.Repository
                    + ", so the uncommitted changes on '"
                    + shown
                    + "' are not stashed"
            );

            return false;
        }

        if (!this._tools.StashPush(context: context, message: message))
        {
            this._tools.Warn("Failed to stash the uncommitted changes on '" + shown + "' for " + context.Repository);

            return false;
        }

        string after = this.Read(context: context, arguments: ["stash-head"], quiet: true)?.Output ?? string.Empty;

        if (after.Length == 0 || StringComparer.Ordinal.Equals(x: after, y: before.Value.Output))
        {
            this._tools.Warn(
                "Stashing the uncommitted changes on '" + shown + "' for " + context.Repository + " saved nothing"
            );

            return false;
        }

        this._tools.Warn(
            "Stashed "
                + count
                + " uncommitted file(s) on '"
                + shown
                + "', which no queued item owns, for "
                + context.Repository
                + " as stash@{0} ("
                + after
                + "): "
                + message
        );
        this.PruneAutostashes(request);

        return true;
    }

    // The autostashes beyond the newest AUTOSTASH_KEEP are dropped, each said
    private void PruneAutostashes(WorkPrepareRequest request)
    {
        WorkContext context = request.Context;
        string[] arguments =
        [
            "autostashes-beyond-keep",
            "--prefix",
            request.AutostashPrefix,
            "--keep",
            request.AutostashKeep,
            "--ctype",
            context.CharacterType,
            "--collate",
            context.Collation,
        ];
        string excess = this.Read(context: context, arguments: arguments, quiet: true) is (0, { } lines)
            ? lines
            : string.Empty;

        foreach (string entry in excess.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            int tab = entry.IndexOf('\t', StringComparison.Ordinal);
            string reference = tab < 0 ? entry : entry[..tab];
            string subject = StashSubject(tab < 0 ? entry : entry[(tab + 1)..]);

            if (this._tools.DropStash(context: context, reference: reference))
            {
                this._tools.Warn(
                    "Dropped old autostash "
                        + reference
                        + " for "
                        + context.Repository
                        + " (keeping the newest "
                        + request.AutostashKeep
                        + "): "
                        + subject
                );
            }
            else
            {
                this._tools.Warn(
                    "Failed to drop old autostash " + reference + " for " + context.Repository + ": " + subject
                );
            }
        }
    }

    // ${subject#On *: }: the stash's subject less git's "On <branch>: "
    private static string StashSubject(string subject)
    {
        if (!subject.StartsWith("On ", StringComparison.Ordinal))
        {
            return subject;
        }

        int colon = subject.IndexOf(": ", startIndex: 3, comparisonType: StringComparison.Ordinal);

        return colon < 0 ? subject : subject[(colon + 2)..];
    }
}
