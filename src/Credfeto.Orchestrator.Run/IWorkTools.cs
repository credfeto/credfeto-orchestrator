using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// What the steps of oneshot's Work block read and write (slice 127 of 128 of #252), each as lib/git, lib/state,
// lib/github, lib/github-health and lib/prompts ran it: the tool's own git, state, github, discovery, predicate and
// prompt commands, gh and git, with the warnings those functions gave
public interface IWorkTools
{
    // lib/core's info and warn lines
    void Info(string message);

    void Warn(string message);

    DateTimeOffset Now();

    // [ -d path ], [ -f path ] and [ -e path ]
    bool IsDirectory(string path);

    bool IsFile(string path);

    bool Exists(string path);

    // The file's content, or null when it is not a file or cannot be read
    string? ReadFile(string path);

    // rm -f of the file, its failure ignored
    void RemoveFile(string path);

    // mkdir -p of the directory then the content written to the file: null when done, else what bash's die said
    string? WriteFile(string directory, string path, string content);

    // Whether the clone tracks a Dockerfile or Containerfile anywhere (git ls-files), false when it cannot tell
    bool TracksContainerFiles(WorkContext context);

    // The open serious incident on the components githubstatus.com lists (its name, a tab, then more), or null for none
    // or when it cannot tell
    string? OpenIncident(WorkContext context, WorkIncidentQuery query);

    // The labels of the Issues the pull request closes, one a line, or null when they could not be read
    string? ClosingIssueLabels(WorkContext context);

    // The label names in the pull request JSON, one a line each ended by a newline, or null (with the tool's warning)
    string? LabelNames(WorkContext context, string pullRequestJson);

    // gh pr edit --add-label, its errors thrown away
    void AddLabel(WorkContext context, string label);

    // The tool's git writes on the checkout (or the directory given): whether git succeeded, a warning when the tool
    // gave no answer
    bool ResetOriginRemote(WorkContext context);

    bool FetchPrune(WorkContext context);

    bool CheckoutBranch(WorkContext context, string directory, string branch, bool quiet);

    bool RebaseOntoOriginMain(WorkContext context);

    bool Clone(WorkContext context, string url, string directory);

    bool CheckoutTrackingBranch(WorkContext context, string branch);

    bool PullFastForward(WorkContext context, string directory);

    bool StashPush(WorkContext context, string message);

    bool DropStash(WorkContext context, string reference);

    bool PushWithLease(WorkContext context);

    // The tool's git reads on the checkout: git's status (0, 1, 128 or 129) and what it printed, or null when the tool
    // gave no answer (with its warning, unless quiet)
    WorkGitAnswer? GitRead(WorkContext context, IReadOnlyList<string> arguments, bool quiet);

    // git ls-remote --heads origin refs/heads/<branch>, or null when it failed
    string? RemoteHeads(WorkContext context, string branch);

    // git fetch of origin's branch into its remote-tracking ref: whether it worked
    bool FetchBranch(WorkContext context, string branch);

    // The commits the local branch is at and has been at (rev-parse and its reflog), one a line
    IReadOnlyList<string> HeldCommits(WorkContext context, string branch);

    // git merge-base --is-ancestor
    bool IsAncestor(WorkContext context, string ancestor, string commit);

    // The queue's items in the repository, "<type><tab><number><tab><on hold>" a line, or null (with a warning)
    string? QueuedItems(WorkContext context, string itemsJson);

    // The numbers of the open pull requests whose head is branch, one a line, or null when they could not be read
    string? OpenPullRequestsOnHead(WorkContext context, string branch);

    // How many open pull requests have branch as their head, as the tool printed it, or null when the read failed
    string? OpenPullRequestCount(WorkContext context, string branch);

    // Whether the pull request is labelled Blocked, or null when its labels could not be read (after the retries)
    ValueTask<bool?> PullRequestBlockedAsync(
        WorkContext context,
        string number,
        WorkRetry retry,
        CancellationToken cancellationToken
    );

    // The pull request's JSON, as fetch_pr_json read it, or null when it could not be read (after the retries)
    ValueTask<string?> PullRequestJsonAsync(WorkContext context, WorkRetry retry, CancellationToken cancellationToken);

    // The pull request's review comments, or null when they could not be read (after the retries)
    ValueTask<string?> ReviewCommentsAsync(WorkContext context, WorkRetry retry, CancellationToken cancellationToken);

    // The trusted logins the tool reads, or null when it could not (or answered nothing)
    string? TrustedLogins(WorkContext context, WorkTrustedQuery query);

    // The tool's state reads: its status (0 or 1, 4 for a rate limit whose time has come) and what it printed, or null
    // (with its warning) for any other
    WorkStateAnswer? StateRead(WorkContext context, string query, IReadOnlyList<string> arguments);

    // The tool's state writes: whether it made the change, a warning when not
    bool StateWrite(WorkContext context, string command, IReadOnlyList<string> arguments);

    // The text cut for display as Discord's truncate cuts it, or null when the tool failed
    string? Truncate(WorkContext context, string text);

    // The tool's predicate pr-unaddressed-trusted-comments, or null when it failed
    string? UnaddressedComments(WorkContext context, WorkUnaddressedQuery query);

    // The text the tool's prompt command built from the records, or null (with a warning) when it could not
    string? Prompt(WorkContext context, string kind, IReadOnlyList<string> records);
}
