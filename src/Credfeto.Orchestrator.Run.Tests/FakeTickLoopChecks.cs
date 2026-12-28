using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// No pre-flight failure applies, the trusted logins read as an empty list (null when told they cannot be read), no
// dependency prompt and an empty pre-check
internal sealed class FakeTickLoopChecks : ITickItemChecks
{
    public bool LoginsUnreadable { get; set; }

    public ValueTask<bool> PreflightFailureStillAppliesAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        string headSha,
        CancellationToken cancellationToken
    )
    {
        return ValueTask.FromResult(false);
    }

    public ValueTask<string?> TrustedLoginsAsync(TickRepository repository, CancellationToken cancellationToken)
    {
        return ValueTask.FromResult(this.LoginsUnreadable ? null : "[]");
    }

    public bool ShouldUseDependencyPrompt(
        string dependencyBranch,
        IReadOnlyList<string> routing,
        string pullRequestJson,
        bool unaddressedComment
    )
    {
        return false;
    }

    public ValueTask<TickPrecheck> PrecheckAsync(
        TickRepository repository,
        string kind,
        string key,
        string sha,
        string itemType,
        string itemId,
        CancellationToken cancellationToken
    )
    {
        return ValueTask.FromResult(new TickPrecheck(Section: "", SessionLog: "", RestoreFailed: false));
    }
}
