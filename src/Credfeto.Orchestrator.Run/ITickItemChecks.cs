using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

public interface ITickItemChecks
{
    // preflight_failure_still_applies <type> <id> <head sha> (lib/state)
    ValueTask<bool> PreflightFailureStillAppliesAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        string headSha,
        CancellationToken cancellationToken
    );

    // get_trusted_logins for the repository (lib/github): the JSON, or null when it could not be read (the caller warns
    // "Failed to fetch trusted collaborators for <repo> - skipping this item for now" and counts an error, as
    // require_trusted_logins did)
    ValueTask<string?> TrustedLoginsAsync(TickRepository repository, CancellationToken cancellationToken);

    // pr_should_use_dependency_prompt (lib/github) on the PR path's answers: the dependency-branch field, the routing
    // answers the PR path read, the PR JSON and whether a trusted comment is unaddressed
    bool ShouldUseDependencyPrompt(
        string dependencyBranch,
        IReadOnlyList<string> routing,
        string pullRequestJson,
        bool unaddressedComment
    );

    // prepare_precheck_section <kind pr|main> <key> <sha> <type> <id> (lib/podman), with the image pulled once a run
    ValueTask<TickPrecheck> PrecheckAsync(
        TickRepository repository,
        string kind,
        string key,
        string sha,
        string itemType,
        string itemId,
        CancellationToken cancellationToken
    );
}
