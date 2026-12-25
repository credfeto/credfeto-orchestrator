using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The notice end to end with real processes (slice 122 of ~128): stand-ins for gh and the tool, the real curl and mkdir,
// and a local fake webhook server for both targets of the list, which gets the payload the tool printed, as
// _discord_post's curl sends it
[SupportedOSPlatform("linux")]
public sealed class PullRequestBlockedNoticePostTests : TestBase
{
    private const string PAYLOAD =
        "{\"embeds\":[{\"title\":\"Blocked: A title \\\"q\\\" \u00e9\",\"description\":\"a\\nb\"}]}";

    private const string TOOL = """
        #!/bin/sh
        case "$1 $2" in
            "discord item-field") case "$4" in title) printf 'A title\n' ;; labels) printf '[]\n' ;; *) printf 'why\n' ;; esac ;;
            "discord slice") cat ;;
            "checks priority-for-labels") printf 'High\n' ;;
            "discord payload") cat "${0%/*}/payload"; printf '\n' ;;
            *) exit 9 ;;
        esac

        """;

    private const string GH = """
        #!/bin/sh
        printf '{"title":"t"}\n'

        """;

    [Fact]
    public async Task TheNoticeIsPostedToEachWebhookAsBashsCurlPostsItAsync()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "s122-post-" + Guid.NewGuid().ToString("N"));
        string sessions = Path.Combine(directory, "sessions");
        Directory.CreateDirectory(sessions);

        try
        {
            string tool = await ScriptAsync(
                directory: directory,
                name: "tool",
                text: TOOL,
                cancellationToken: this.CancellationToken()
            );
            _ = await ScriptAsync(
                directory: directory,
                name: "gh",
                text: GH,
                cancellationToken: this.CancellationToken()
            );
            await File.WriteAllTextAsync(
                path: Path.Combine(directory, "payload"),
                contents: PAYLOAD,
                cancellationToken: this.CancellationToken()
            );
            Task<List<string>> served = StartServingAsync(
                count: 2,
                port: out int port,
                cancellationToken: this.CancellationToken()
            );

            byte[] answer = new PullRequestBlockedNotice(new PullRequestBlockedNoticeTools(0)).Take(
                request: Request(
                    directory: directory,
                    sessions: sessions,
                    tool: tool,
                    webhooks: $"http://127.0.0.1:{port}/hook/1 http://127.0.0.1:{port}/hook/2"
                ),
                child: Environment.ProcessId
            );
            List<string> requests = await served;

            Assert.Equal(expected: "blocked-notice\0posted\0", actual: Encoding.UTF8.GetString(answer));
            AssertPosted(requests);
            Assert.Equal(
                expected: "blocked\n",
                actual: await File.ReadAllTextAsync(
                    path: Path.Combine(sessions, "PullRequest_5.blocked"),
                    cancellationToken: this.CancellationToken()
                )
            );
        }
        finally
        {
            Directory.Delete(path: directory, recursive: true);
        }
    }

    // Each target got a POST of the payload, its newline dropped as $(...) drops it, as JSON
    private static void AssertPosted(List<string> requests)
    {
        Assert.Equal(expected: 2, actual: requests.Count);

        for (int target = 0; target < 2; target++)
        {
            string request = requests[target];
            string number = (target + 1).ToString(CultureInfo.InvariantCulture);
            Assert.StartsWith(
                expectedStartString: "POST /hook/" + number + " HTTP/1.1\r\n",
                actualString: request,
                comparisonType: StringComparison.Ordinal
            );
            Assert.Contains(
                expectedSubstring: "\r\nContent-Type: application/json\r\n",
                actualString: request,
                comparisonType: StringComparison.Ordinal
            );
            Assert.EndsWith(
                expectedEndString: "\r\n\r\n" + PAYLOAD,
                actualString: request,
                comparisonType: StringComparison.Ordinal
            );
        }
    }

    // Each connection's request, headers and the body its Content-Length gives, answered 204
    // Listens on a port the system picks before it is read, so no other process can take it in between
    private static Task<List<string>> StartServingAsync(int count, out int port, CancellationToken cancellationToken)
    {
        TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        port = ((IPEndPoint)listener.LocalEndpoint).Port;

        return ServeAsync(listener: listener, count: count, cancellationToken: cancellationToken);
    }

    private static async Task<List<string>> ServeAsync(
        TcpListener listener,
        int count,
        CancellationToken cancellationToken
    )
    {
        using TcpListener owned = listener;
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        bounded.CancelAfter(TimeSpan.FromMinutes(1));
        List<string> requests = [];

        for (int n = 0; n < count; n++)
        {
            using TcpClient client = await listener.AcceptTcpClientAsync(bounded.Token);
            await using NetworkStream stream = client.GetStream();
            requests.Add(await ReadRequestAsync(stream: stream, cancellationToken: bounded.Token));
            await stream.WriteAsync(
                "HTTP/1.1 204 No Content\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(),
                bounded.Token
            );
        }

        return requests;
    }

    private static async Task<string> ReadRequestAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        List<byte> received = [];
        byte[] buffer = new byte[4096];

        while (true)
        {
            int read = await stream.ReadAsync(buffer, cancellationToken);

            if (read == 0)
            {
                return Encoding.UTF8.GetString([.. received]);
            }

            received.AddRange(buffer.AsSpan(0, read));
            string text = Encoding.UTF8.GetString([.. received]);
            int end = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);

            if (end >= 0 && received.Count - Encoding.UTF8.GetByteCount(text[..(end + 4)]) >= Length(text[..end]))
            {
                return text;
            }
        }
    }

    private static int Length(string headers)
    {
        foreach (string line in headers.Split("\r\n"))
        {
            if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
            {
                return int.Parse(line["Content-Length:".Length..].Trim(), CultureInfo.InvariantCulture);
            }
        }

        return 0;
    }

    private static async Task<string> ScriptAsync(
        string directory,
        string name,
        string text,
        CancellationToken cancellationToken
    )
    {
        string path = Path.Combine(directory, name);
        await File.WriteAllTextAsync(path: path, contents: text, cancellationToken: cancellationToken);
        File.SetUnixFileMode(
            path: path,
            mode: UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        );

        return path;
    }

    private static PullRequestBlockedNoticeRequest Request(
        string directory,
        string sessions,
        string tool,
        string webhooks
    )
    {
        string path = directory + ":/usr/bin:/bin";

        return new(
            Index: 0,
            Number: "5"u8.ToArray(),
            Repository: "acme/r1"u8.ToArray(),
            RepositoryFull: "acme/r1"u8.ToArray(),
            SessionDirectory: Encoding.UTF8.GetBytes(sessions),
            Command: Encoding.UTF8.GetBytes(tool),
            Webhooks: Encoding.UTF8.GetBytes(webhooks),
            ProjectId: ReadOnlyMemory<byte>.Empty,
            Fetched: ReadOnlyMemory<byte>.Empty,
            CachedOption: ReadOnlyMemory<byte>.Empty,
            CachedPresence: ReadOnlyMemory<byte>.Empty,
            OptionCount: "0"u8.ToArray(),
            Options: ReadOnlyMemory<byte>.Empty,
            Path: Encoding.UTF8.GetBytes(path),
            Home: Encoding.UTF8.GetBytes(directory),
            Environment: [Encoding.UTF8.GetBytes("PATH=" + path), "_=/usr/bin/cat"u8.ToArray()]
        );
    }
}
