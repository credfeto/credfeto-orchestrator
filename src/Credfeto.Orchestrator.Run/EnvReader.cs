using System;
using System.Collections.Generic;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// What _apply_env_config_line did with the set and export lines it applied that the later start-up checks use: the
// last DISCORD_WEBHOOK_URL set, every set line and every export, the value after the first "=" (${line#*=})
internal sealed class EnvReader
{
    private static readonly byte[] WebhookName = Encoding.ASCII.GetBytes("DISCORD_WEBHOOK_URL");

    private readonly List<EnvExport> _exports = [];
    private readonly List<EnvExport> _sets = [];
    private ReadOnlyMemory<byte> _webhookUrl = ReadOnlyMemory<byte>.Empty;

    // rest is "NAME=value" of a set line oneshot applies; true
    public bool Set(ReadOnlyMemory<byte> rest)
    {
        int equals = rest.Span.IndexOf((byte)'=');

        if (rest.Span[..equals].SequenceEqual(WebhookName))
        {
            this._webhookUrl = rest[(equals + 1)..];
        }

        this._sets.Add(new(Name: Encoding.ASCII.GetString(rest.Span[..equals]), Value: rest[(equals + 1)..]));

        return true;
    }

    // rest is "NAME=value" of an export line oneshot applies; true
    public bool Export(ReadOnlyMemory<byte> rest)
    {
        int equals = rest.Span.IndexOf((byte)'=');
        this._exports.Add(new(Name: Encoding.ASCII.GetString(rest.Span[..equals]), Value: rest[(equals + 1)..]));

        return true;
    }

    public EnvSettings Settings()
    {
        return new(WebhookUrl: this._webhookUrl, Exports: [.. this._exports], Sets: [.. this._sets]);
    }
}
