using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// Where run's --start-up values are on the command line (each the index of the value): the tool command as bash names
// it (ORCHESTRATOR_CMD) and the .env path, for messages; the oneshot directory (ONESHOT_DIR) and the checkout the unit
// updates (ORCHESTRATOR_CHECKOUT_DIR), for the version line; the user (id -un) for stopping the ssh-agent; the state
// directory (ORCHESTRATOR_STATE_DIR) and the owner (main's --owner, given only when there is one) for the
// stale-checkout check's Discord notice; PATH, HOME and SSH_AUTH_SOCK, each given only when bash had it set (the
// socket only when not empty); and (slice 112 of ~120) the config directory validate_config checks
// (${XDG_CONFIG_HOME:-${HOME}/.config}); and (slice 113 of ~120) WORK, for the disk-space guard; and (slice 114 of
// ~122) SESSION_DENIALS_RETENTION_DAYS, for the daily digest; and (slice 115 of ~122) GITHUB_STATUS_URL and the three
// lists for the GitHub health gate, ORCHESTRATOR_CFWF_MCP_URL for the GitHub reads, and GH_USER_RETRY_ATTEMPTS and
// GH_USER_RETRY_DELAY_SECS for the login lookup (the lists' values in order, none when not given); and (slice 116 of
// ~122) PRIORITIES_URL, PRIORITIES_FETCH_RETRY_ATTEMPTS and PRIORITIES_FETCH_RETRY_DELAY_SECS for the work queue
[DebuggerDisplay("Command={Command}, EnvFile={EnvFile}")]
public sealed record StartUpOptions(
    int Command,
    int EnvFile,
    int OneshotDirectory,
    int CheckoutDirectory,
    int User,
    int StateDirectory,
    int? Owner,
    int? Path,
    int? Home,
    int? SshAuthSock,
    int ConfigDirectory,
    int Work,
    int RetentionDays
)
{
    public int StatusUrl { get; init; }

    public int McpUrl { get; init; }

    public int LoginAttempts { get; init; }

    public int LoginDelay { get; init; }

    public int PrioritiesUrl { get; init; }

    public int PrioritiesAttempts { get; init; }

    public int PrioritiesDelay { get; init; }

    public IReadOnlyList<int> Components { get; init; } = [];

    public IReadOnlyList<int> SeriousImpacts { get; init; } = [];

    public IReadOnlyList<int> OutageStatuses { get; init; } = [];
}
