using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What load_env_config would have set from the .env answer that the later start-up checks use: DISCORD_WEBHOOK_URL
// (empty unless a set line gave it; the last one wins) and the GH_HOST, GH_ENTERPRISE_TOKEN and GH_TOKEN exports, in
// the order the export lines came, which a command bash ran after them had in its environment
[DebuggerDisplay("Exports={Exports.Count}")]
public sealed record EnvSettings(ReadOnlyMemory<byte> WebhookUrl, IReadOnlyList<EnvExport> Exports)
{
    public static EnvSettings None { get; } = new(WebhookUrl: ReadOnlyMemory<byte>.Empty, Exports: []);
}
