using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// lib/discord's _discord_post, run by the tool (slice 111 of ~119 of #252): the payload goes to every webhook in the
// list, a whitespace-separated list of URLs (read -r -d '' -a on a here-string, so split at spaces, tabs and newlines),
// each with its own curl --silent --fail --max-time 5, the arguments bash gave it. A failed target is warned about by
// its position when there is more than one, never by its URL, which carries its own token. True when at least one
// target accepted the payload; false when none did or the list is empty.
public sealed class WebhookPoster
{
    private readonly IBashLog _log;
    private readonly IStartUpTools _tools;

    public WebhookPoster(IStartUpTools tools, IBashLog log)
    {
        this._tools = tools;
        this._log = log;
    }

    public async ValueTask<bool> PostAsync(
        ReadOnlyMemory<byte> payload,
        ReadOnlyMemory<byte> urlList,
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<ReadOnlyMemory<byte>> urls = Split(urlList);
        int delivered = 0;

        for (int position = 1; position <= urls.Count; ++position)
        {
            int status = await this._tools.CommandAsync(
                command: new(
                    Name: "curl",
                    Arguments:
                    [
                        "--silent"u8.ToArray(),
                        "--fail"u8.ToArray(),
                        "--max-time"u8.ToArray(),
                        "5"u8.ToArray(),
                        "-H"u8.ToArray(),
                        "Content-Type: application/json"u8.ToArray(),
                        "-d"u8.ToArray(),
                        payload,
                        urls[position - 1],
                    ],
                    DiscardOutput: true,
                    Values: values,
                    Settings: settings
                ),
                cancellationToken: cancellationToken
            );

            if (status == 0)
            {
                ++delivered;
            }
            else
            {
                await this._log.WarnAsync(message: Failed(position: position, total: urls.Count), cancellationToken);
            }
        }

        return delivered > 0;
    }

    private static byte[] Failed(int position, int total)
    {
        return total > 1
            ? Encoding.ASCII.GetBytes(
                "Discord webhook notification failed (target "
                    + position.ToString(CultureInfo.InvariantCulture)
                    + " of "
                    + total.ToString(CultureInfo.InvariantCulture)
                    + ")"
            )
            : "Discord webhook notification failed"u8.ToArray();
    }

    // The words of the list, split at IFS white space
    public static IReadOnlyList<ReadOnlyMemory<byte>> Split(ReadOnlyMemory<byte> list)
    {
        List<ReadOnlyMemory<byte>> words = [];
        ReadOnlySpan<byte> span = list.Span;
        int start = -1;

        for (int i = 0; i <= span.Length; ++i)
        {
            bool space = i == span.Length || span[i] is (byte)' ' or (byte)'\t' or (byte)'\n';

            if (space && start >= 0)
            {
                words.Add(list[start..i]);
                start = -1;
            }
            else if (!space && start < 0)
            {
                start = i;
            }
        }

        return words;
    }
}
