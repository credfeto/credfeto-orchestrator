using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.GitHub;

namespace Credfeto.Orchestrator.Discovery.Tests;

// Fails the first failures collaborator reads, then answers with collaborators; the other reads are not used
internal sealed class FakeGitHubReader : IGitHubReader
{
    private readonly IReadOnlyList<string> _collaborators;
    private readonly int _failures;

    public FakeGitHubReader(int failures, params IReadOnlyList<string> collaborators)
    {
        this._failures = failures;
        this._collaborators = collaborators;
    }

    public int Reads { get; private set; }

    public string? Repository { get; private set; }

    public ValueTask<IReadOnlyList<string>> RepositoryCollaboratorsAsync(
        string repository,
        CancellationToken cancellationToken
    )
    {
        this.Reads++;
        this.Repository = repository;

        return this.Reads > this._failures
            ? ValueTask.FromResult(this._collaborators)
            : ValueTask.FromException<IReadOnlyList<string>>(new GitHubReadException("the server is down"));
    }

    public ValueTask<IReadOnlyList<int>> OpenPullRequestsOnHeadAsync(
        string repository,
        string head,
        CancellationToken cancellationToken
    )
    {
        throw new NotSupportedException();
    }

    public ValueTask<bool> BranchRequiresStatusChecksAsync(
        string repository,
        string branch,
        CancellationToken cancellationToken
    )
    {
        throw new NotSupportedException();
    }

    public ValueTask<int?> OwnOpenPullRequestAsync(
        string repository,
        string me,
        string creator,
        bool includeBlocked,
        CancellationToken cancellationToken
    )
    {
        throw new NotSupportedException();
    }

    public ValueTask<string> CurrentLoginAsync(CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }

    public ValueTask<IReadOnlyList<OpenPullRequestReferences>> OpenPullRequestsWithClosingIssuesAsync(
        string repository,
        CancellationToken cancellationToken
    )
    {
        throw new NotSupportedException();
    }

    public ValueTask<bool> BotOwnsPullRequestAsync(
        string repository,
        int pullRequest,
        string me,
        string creator,
        CancellationToken cancellationToken
    )
    {
        throw new NotSupportedException();
    }

    public ValueTask<int> BranchBehindByAsync(
        string repository,
        string baseBranch,
        string headBranch,
        CancellationToken cancellationToken
    )
    {
        throw new NotSupportedException();
    }

    public ValueTask<PullRequestComments> PullRequestCommentsAsync(
        string repository,
        int pullRequest,
        CancellationToken cancellationToken
    )
    {
        throw new NotSupportedException();
    }

    public ValueTask<IReadOnlyList<int>> PullRequestClosingIssuesAsync(
        string repository,
        int pullRequest,
        CancellationToken cancellationToken
    )
    {
        throw new NotSupportedException();
    }

    public ValueTask<IReadOnlyList<string>> ClosingIssueLabelsAsync(
        string repository,
        int pullRequest,
        CancellationToken cancellationToken
    )
    {
        throw new NotSupportedException();
    }

    public ValueTask<IReadOnlyList<RepositoryInvitation>> RepositoryInvitationsAsync(
        string owner,
        CancellationToken cancellationToken
    )
    {
        throw new NotSupportedException();
    }

    public ValueTask<IReadOnlyList<PullRequestCheck>> PullRequestChecksAsync(
        string repository,
        int pullRequest,
        CancellationToken cancellationToken
    )
    {
        throw new NotSupportedException();
    }

    public ValueTask<int> CommitRunningCheckRunsAsync(
        string repository,
        string sha,
        CancellationToken cancellationToken
    )
    {
        throw new NotSupportedException();
    }

    public ValueTask<IReadOnlyList<BoardItem>> BoardItemsAsync(string repository, CancellationToken cancellationToken)
    {
        throw new NotSupportedException();
    }

    public ValueTask<BoardItemStatus> BoardItemStatusAsync(
        string repository,
        bool pullRequest,
        int number,
        CancellationToken cancellationToken
    )
    {
        throw new NotSupportedException();
    }
}
