using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// The rest of the path by PullRequestRest (slice 127 of 128 of #252), its request from oneshot's and the board caches
// held for the pull request
public sealed partial class PullRequestPathSteps
{
    public async ValueTask<PullRequestPathRest> RestAsync(
        PullRequestPathRequest request,
        PullRequestOpenRead read,
        ReadOnlyMemory<byte> login,
        ReadOnlyMemory<byte> trustedLogins,
        Func<bool>? issueChanged,
        CancellationToken cancellationToken
    )
    {
        byte[] answer = await this._rest.TakeAsync(
            request: this.RestRequest(request: request, login: login),
            read: read,
            trustedLogins: trustedLogins,
            child: Child,
            issueChanged: issueChanged,
            cancellationToken: cancellationToken
        );
        IReadOnlyList<byte[]> fields = PullRequestRead.Records(answer);

        return new(
            Verdict: Field(answer: fields, index: 1),
            Detail: Field(answer: fields, index: 2),
            Records: this._rest.LastRecords is { } records
                ? new ReadOnlyMemory<byte>(records)
                : (ReadOnlyMemory<byte>?)null
        );
    }

    private PullRequestRestRequest RestRequest(PullRequestPathRequest request, ReadOnlyMemory<byte> login)
    {
        byte[] key = Key(request);

        return new(
            CachedOptionId: PullRequestPathRequest.Cached(map: request.CachedOptionIds.Span, key: key),
            CachedPresence: PullRequestPathRequest.Cached(map: request.CachedPresences.Span, key: key),
            Index: 0,
            Number: request.Number,
            Repository: request.Repository,
            RepositoryFull: request.RepositoryFull,
            SessionDirectory: request.SessionDirectory,
            StateDirectory: request.StateDirectory,
            Command: request.Command,
            McpUrl: request.McpUrl,
            Login: login,
            Priority: request.Priority,
            Attempts: request.FetchAttempts,
            Delay: request.FetchDelay,
            SchemaVersion: request.SchemaVersion,
            CiTimeoutMinutes: request.CiTimeoutMinutes,
            UnknownMergeStateMinutes: request.UnknownMergeStateMinutes,
            MaxIdle: request.MaxPullRequestIdle,
            WorkItemWebhooks: request.WorkItemWebhooks,
            BlockedWebhooks: request.BlockedWebhooks,
            ApprovalWebhooks: request.ApprovalWebhooks,
            CharacterType: request.CharacterType,
            Collation: request.Collation,
            OptionCount: request.OptionCount,
            Options: request.Options,
            ProjectId: request.ProjectId,
            Fetched: request.Fetched,
            AutoMergeAllowed: request.AutoMergeAllowed,
            MaxTotalInvocations: request.MaxPullRequestTotal,
            SimplifyCap: request.SimplifyCap,
            ReviewCap: request.ReviewCap,
            SecurityCap: request.SecurityCap,
            CoverageCap: request.CoverageCap,
            WorkDirectory: request.WorkDirectory,
            Path: this.Variable("PATH"),
            Home: this.Variable("HOME"),
            Environment: this._environment
        );
    }

    private static string Text(ReadOnlyMemory<byte> value)
    {
        return Encoding.UTF8.GetString(value.Span);
    }
}
