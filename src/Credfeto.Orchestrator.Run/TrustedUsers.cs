using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Credfeto.Orchestrator.Run;

// lib/github's trusted_users_from for an Issue's entry (slice 127 of 128 of #252): the trusted logins less the trusted
// Apps (get_trusted_apps), compared without regard to case, as compact JSON. Only strings are compared, so anything
// else in the list stays; JSON that is not an array is given back unchanged. Logins or Apps that are not JSON give
// nothing (empty), as jq printed nothing for them
public static class TrustedUsers
{
    public static string From(string trustedLogins, string trustedAppsJson)
    {
        if (trustedLogins.Length == 0)
        {
            return string.Empty;
        }

        try
        {
            using JsonDocument apps = JsonDocument.Parse(trustedAppsJson);
            using JsonDocument logins = JsonDocument.Parse(trustedLogins);
            HashSet<string> excluded = Lowered(apps.RootElement);

            return Filtered(logins: logins.RootElement, excluded: excluded);
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }

    private static HashSet<string> Lowered(JsonElement apps)
    {
        HashSet<string> lowered = [with(StringComparer.Ordinal)];

        if (apps.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("the trusted Apps are not an array");
        }

        foreach (JsonElement app in apps.EnumerateArray())
        {
            if (app.ValueKind == JsonValueKind.String)
            {
                _ = lowered.Add(app.GetString()!.ToLowerInvariant());
            }
        }

        return lowered;
    }

    // The kept logins as their JSON text, joined as one array; not an array, its own text
    private static string Filtered(JsonElement logins, HashSet<string> excluded)
    {
        if (logins.ValueKind != JsonValueKind.Array)
        {
            return logins.GetRawText();
        }

        List<string> kept = [];

        foreach (JsonElement login in logins.EnumerateArray())
        {
            if (login.ValueKind != JsonValueKind.String || !excluded.Contains(login.GetString()!.ToLowerInvariant()))
            {
                kept.Add(login.GetRawText());
            }
        }

        return "[" + string.Join(separator: ',', values: kept) + "]";
    }
}
