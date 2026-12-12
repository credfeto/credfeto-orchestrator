using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Podman;

// The reads of a Claude JSON result: each result is what the shell function's jq -r program prints over the file,
// byte for byte, with status 0 where jq exits 0 and 1 where it does not (ClaudeResultQueries)
public interface IClaudeResultQueries
{
    // claude_result_permission_denials_summary
    ValueTask<PodmanResult> DenialsSummaryAsync(string resultFile, CancellationToken cancellationToken);

    // claude_result_denied_command_names
    ValueTask<PodmanResult> DeniedCommandNamesAsync(string resultFile, CancellationToken cancellationToken);

    // The session result reads of run_claude_fresh, handle_claude_is_error and invoke_claude (ClaudeResultReads)
    ValueTask<PodmanResult> SessionReadAsync(PodmanQuery query, string resultFile, CancellationToken cancellationToken);
}
