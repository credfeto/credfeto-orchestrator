using System.Globalization;

namespace Credfeto.Orchestrator.Run;

// _podman_tool_did's warning for a podman remove-secrets the tool gave no answer to (an exit other than 0 or 1), as
// remove_podman_secrets warned and still carried on: null when the tool answered
public static class SecretsRemoval
{
    public static string? Warning(string command, int status)
    {
        return status is 0 or 1
            ? null
            : command
                + " podman remove-secrets failed (exit "
                + status.ToString(CultureInfo.InvariantCulture)
                + "); the secrets' removal not done";
    }
}
