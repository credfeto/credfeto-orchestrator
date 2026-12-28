using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// validate_bind_mounts (lib/podman), shared by the agent session (Session) and the tick's pre-check container run
// (TickItemChecks): every --volume source must exist, and be a socket where its name says it is one, since podman makes
// a missing source as a directory, which would later stop ssh-agent binding a socket there. The die message for the
// first source that fails, or null when they all pass
public static class BindMounts
{
    private const string VOLUME = "--volume";

    public static string? Problem(
        IReadOnlyList<string> arguments,
        Func<string, bool> isSocket,
        Func<string, bool> exists
    )
    {
        int index = 0;

        while (index + 1 < arguments.Count)
        {
            if (!StringComparer.Ordinal.Equals(x: arguments[index], y: VOLUME))
            {
                ++index;

                continue;
            }

            if (SourceProblem(volume: arguments[index + 1], isSocket: isSocket, exists: exists) is { } problem)
            {
                return problem;
            }

            // The value after --volume is a source, never another option
            index += 2;
        }

        return null;
    }

    private static string? SourceProblem(string volume, Func<string, bool> isSocket, Func<string, bool> exists)
    {
        int colon = volume.IndexOf(':', StringComparison.Ordinal);
        string source = colon >= 0 ? volume[..colon] : volume;

        if (IsSocketPath(source))
        {
            return isSocket(source)
                ? null
                : "Bind-mount source must be a socket but is missing or wrong type: " + source;
        }

        return exists(source) ? null : "Bind-mount source does not exist: " + source;
    }

    private static bool IsSocketPath(string source)
    {
        return source.EndsWith(value: ".sock", comparisonType: StringComparison.Ordinal)
            || source.EndsWith(value: "/S.gpg-agent", comparisonType: StringComparison.Ordinal)
            || source.EndsWith(value: "/S.gpg-agent.extra", comparisonType: StringComparison.Ordinal);
    }
}
