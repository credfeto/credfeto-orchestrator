using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What load_env_config would have set from the .env answer that the later start-up checks use: DISCORD_WEBHOOK_URL
// (empty unless a set line gave it; the last one wins), the GH_HOST, GH_ENTERPRISE_TOKEN and GH_TOKEN exports, in
// the order the export lines came, which a command bash ran after them had in its environment, and (slice 112 of ~120)
// every set line, in order, the value after the first "=" (GIT_USER_NAME, GIT_USER_EMAIL and GIT_SIGNING_KEY for
// validate_config and the signing key check, and each one a variable bash had exported keeps in the environment of
// what it ran)
[DebuggerDisplay("Exports={Exports.Count}, Sets={Sets.Count}")]
public sealed record EnvSettings(
    ReadOnlyMemory<byte> WebhookUrl,
    IReadOnlyList<EnvExport> Exports,
    IReadOnlyList<EnvExport> Sets
)
{
    public static EnvSettings None { get; } = new(WebhookUrl: ReadOnlyMemory<byte>.Empty, Exports: [], Sets: []);

    // The value the last set line gave the setting, or null when none did (a setting load_env_config does not empty
    // first keeps the value it had then)
    public ReadOnlyMemory<byte>? SetValue(string name)
    {
        for (int i = this.Sets.Count - 1; i >= 0; --i)
        {
            if (StringComparer.Ordinal.Equals(x: this.Sets[i].Name, y: name))
            {
                return this.Sets[i].Value;
            }
        }

        return null;
    }

    // The value the last set line gave the setting, empty when none did (load_env_config empties them first)
    public ReadOnlyMemory<byte> Setting(string name)
    {
        for (int i = this.Sets.Count - 1; i >= 0; --i)
        {
            if (StringComparer.Ordinal.Equals(x: this.Sets[i].Name, y: name))
            {
                return this.Sets[i].Value;
            }
        }

        return ReadOnlyMemory<byte>.Empty;
    }
}
