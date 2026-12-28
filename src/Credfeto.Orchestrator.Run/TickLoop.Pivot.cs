using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// lib/github's _pr_path_link and lib/state's link_pivot_pr_transcripts, link_pivot_pr_codegraph_index and
// link_pivot_pr_item_dir (slice 128 of 128 of #252): the pivot's pull request linked to the transcripts and CodeGraph
// index of the Issue it closes, each step taken by the tool's state link-pivot-dir, its words shown as bash showed them
public sealed partial class TickLoop
{
    private async ValueTask LinkPivotAsync(
        string pullRequest,
        TickRepository repository,
        string pullRequestJson,
        CancellationToken cancellationToken
    )
    {
        string? closing = this._parts.Steps.LowestClosingIssue(
            command: this.Settings.OrchestratorCmd,
            pullRequestJson: pullRequestJson,
            repository: repository.RepoFull
        );

        if (closing is null)
        {
            await this.Log.InfoAsync(
                message: "PR #"
                    + pullRequest
                    + " in "
                    + repository.RepoFull
                    + " does not close any Issue in the repository, so its transcripts and CodeGraph index are not"
                    + " linked to an Issue's",
                cancellationToken: cancellationToken
            );

            return;
        }

        string transcripts = repository.SessionBaseDir + "/transcripts";
        string issueTranscripts = transcripts + "/Issue_" + closing;
        await this.LinkPivotDirectoryAsync(
            link: new(
                IssueDirectory: issueTranscripts,
                PullRequestPath: transcripts + "/PullRequest_" + pullRequest,
                IssueId: closing,
                PullRequest: pullRequest,
                Noun: "transcripts",
                Adjective: "transcript",
                Activity: issueTranscripts + "/" + this.Settings.TranscriptPivotActivityFileName
            ),
            cancellationToken: cancellationToken
        );

        string indexes = repository.SessionBaseDir + "/codegraph";
        string issueIndex = indexes + "/Issue_" + closing;
        await this.LinkPivotDirectoryAsync(
            link: new(
                IssueDirectory: issueIndex,
                PullRequestPath: indexes + "/PullRequest_" + pullRequest,
                IssueId: closing,
                PullRequest: pullRequest,
                Noun: "CodeGraph index files",
                Adjective: "CodeGraph index",
                Activity: issueIndex
            ),
            cancellationToken: cancellationToken
        );
    }

    private async ValueTask LinkPivotDirectoryAsync(TickPivotLink link, CancellationToken cancellationToken)
    {
        TickLinkOutcome outcome = this._parts.Steps.LinkPivotDirectory(
            command: this.Settings.OrchestratorCmd,
            issueDirectory: link.IssueDirectory,
            pullRequestDirectory: link.PullRequestPath,
            activity: link.Activity
        );

        if (outcome.Status != 0)
        {
            await this.Log.WarnAsync(
                message: this.Settings.OrchestratorCmd
                    + " state link-pivot-dir failed (exit "
                    + outcome.Status.ToString(CultureInfo.InvariantCulture)
                    + "), so PR #"
                    + link.PullRequest
                    + " "
                    + link.Noun
                    + " may not be linked to Issue #"
                    + link.IssueId
                    + " and may be kept in a directory of their own",
                cancellationToken: cancellationToken
            );

            return;
        }

        foreach (string word in outcome.Words)
        {
            await this.LinkWordAsync(link: link, word: word, cancellationToken: cancellationToken);
        }
    }

    private ValueTask LinkWordAsync(TickPivotLink link, string word, CancellationToken cancellationToken)
    {
        string pr = "PR #" + link.PullRequest + " " + link.Noun;
        string issue = "Issue #" + link.IssueId;

        return word switch
        {
            "issue-dir-failed" => this.Log.WarnAsync(
                message: $"Failed to create {link.Adjective} directory "
                    + $"{link.IssueDirectory}, so {pr} will not be linked to {issue}",
                cancellationToken: cancellationToken
            ),
            "activity-failed" => this.Log.WarnAsync(
                message: $"Failed to record pivot activity in {link.IssueDirectory}, "
                    + $"so {issue} {link.Noun} may be purged as idle",
                cancellationToken: cancellationToken
            ),
            "kept" => this.Log.InfoAsync(
                message: $"PR #{link.PullRequest} already has {link.Noun} of its own at "
                    + $"{link.PullRequestPath}, so they are kept and not linked to {issue}",
                cancellationToken: cancellationToken
            ),
            "remove-failed" => this.Log.WarnAsync(
                message: $"Failed to remove empty {link.Adjective} directory "
                    + $"{link.PullRequestPath}, so {pr} will not be linked to {issue}",
                cancellationToken: cancellationToken
            ),
            "link-failed" => this.Log.WarnAsync(
                message: "Failed to link " + pr + " to " + issue + ", so they will be kept in a directory of their own",
                cancellationToken: cancellationToken
            ),
            _ => this.Log.WarnAsync(
                message: $"{this.Settings.OrchestratorCmd} state link-pivot-dir printed "
                    + $"{Quoted(word)}, which this checkout does not know, linking {pr} to {issue}",
                cancellationToken: cancellationToken
            ),
        };
    }

    // Bash's quoted form of a word without control characters: single-quoted, each quote closed, escaped and reopened
    private static string Quoted(string word)
    {
        return "'" + word.Replace(oldValue: "'", newValue: "'\\''", comparisonType: StringComparison.Ordinal) + "'";
    }
}
