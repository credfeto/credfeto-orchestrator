using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The webhook post in this process (slice 132 of 141) against the curl it replaces: a local fake webhook server
// captures the raw request each sends and answers each the same way, so the request bytes (all but the User-Agent
// value) and the exit status can be compared
[SupportedOSPlatform("linux")]
public sealed class WebhookSenderTests : TestBase
{
    private const string CURL = "/usr/bin/curl";

    private const string PAYLOAD =
        "{\"embeds\":[{\"title\":\"Blocked: A title \\\"q\\\" \u00e9\",\"description\":\"a\\nb\",\"x\":\"@-%20+\"}]}";

    private const string NO_CONTENT = "HTTP/1.1 204 No Content\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";

    private static readonly TimeSpan ShortTime = TimeSpan.FromSeconds(1);

    [Fact]
    public async Task TheRequestIsTheOneCurlSentAsync()
    {
        const string path = "/api/webhooks/1/t?wait=true";
        string curl = await this.CaptureAsync(post: url => CurlAsync(url: url, maxTime: "5"), path: path);
        string sender = await this.CaptureAsync(post: SyncAsync, path: path);
        string asynchronous = await this.CaptureAsync(post: AsyncAsync, path: path);

        Assert.StartsWith(
            expectedStartString: "POST " + path + " HTTP/1.1\r\nHost: 127.0.0.1:",
            actualString: curl,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Contains(
            expectedSubstring: "\r\nUser-Agent: " + WebhookSender.USER_AGENT + "\r\n",
            actualString: sender,
            comparisonType: StringComparison.Ordinal
        );
        Assert.Equal(expected: Anonymous(curl), actual: Anonymous(sender));
        Assert.Equal(expected: Anonymous(curl), actual: Anonymous(asynchronous));
        Assert.EndsWith(
            expectedEndString: "\r\n\r\n" + PAYLOAD,
            actualString: sender,
            comparisonType: StringComparison.Ordinal
        );
    }

    // Each answer gets curl's exit status from both: below 400 (a redirect not followed) 0, from 400 22
    [Theory]
    [InlineData("HTTP/1.1 204 No Content\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", 0)]
    [InlineData("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok", 0)]
    [InlineData("HTTP/1.1 302 Found\r\nLocation: /elsewhere\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", 0)]
    [InlineData("HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", 22)]
    [InlineData("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", 22)]
    [InlineData(
        "HTTP/1.1 429 Too Many Requests\r\nRetry-After: 1\r\nContent-Length: 0\r\nConnection: close\r\n\r\n",
        22
    )]
    [InlineData("HTTP/1.1 500 Internal Server Error\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", 22)]
    public async Task AnAnswerGetsCurlsStatusAsync(string answer, int status)
    {
        Assert.Equal(
            expected: status,
            actual: await this.StatusAsync(answer: answer, post: url => CurlAsync(url: url, maxTime: "5"))
        );
        Assert.Equal(expected: status, actual: await this.StatusAsync(answer: answer, post: SyncAsync));
        Assert.Equal(expected: status, actual: await this.StatusAsync(answer: answer, post: AsyncAsync));
    }

    // A server that never answers: the time limit ends it with curl's 28
    [Fact]
    public async Task AServerThatNeverAnswersTimesOutAsCurlDoesAsync()
    {
        Assert.Equal(
            expected: WebhookSender.TIMED_OUT,
            actual: await this.StatusAsync(answer: null, post: url => CurlAsync(url: url, maxTime: "1"))
        );
        Assert.Equal(
            expected: WebhookSender.TIMED_OUT,
            actual: await this.StatusAsync(answer: null, post: static url =>
                Task.FromResult(WebhookSender.Post(payload: Bytes(PAYLOAD), url: Bytes(url), maxTime: ShortTime))
            )
        );
        Assert.Equal(
            expected: WebhookSender.TIMED_OUT,
            actual: await this.StatusAsync(answer: null, post: static async url =>
                await WebhookSender.PostAsync(
                    payload: Bytes(PAYLOAD),
                    url: Bytes(url),
                    maxTime: ShortTime,
                    cancellationToken: TestContext.Current.CancellationToken
                )
            )
        );
    }

    // Nothing listening on the port: curl's 7
    [Fact]
    public async Task ARefusedConnectionFailsAsCurlDoesAsync()
    {
        string url = "http://127.0.0.1:" + ClosedPort().ToString(CultureInfo.InvariantCulture) + "/hook";

        Assert.Equal(expected: WebhookSender.NOT_CONNECTED, actual: await CurlAsync(url: url, maxTime: "5"));
        Assert.Equal(expected: WebhookSender.NOT_CONNECTED, actual: await SyncAsync(url));
        Assert.Equal(expected: WebhookSender.NOT_CONNECTED, actual: await AsyncAsync(url));
    }

    // URLs curl refuses before it connects, with its status for each
    [Theory]
    [InlineData("foo://127.0.0.1/hook", WebhookSender.UNSUPPORTED_PROTOCOL)]
    [InlineData("nope://127.0.0.1:1/hook", WebhookSender.UNSUPPORTED_PROTOCOL)]
    [InlineData("http://", WebhookSender.MALFORMED_URL)]
    [InlineData("http://[::1/hook", WebhookSender.MALFORMED_URL)]
    public static async Task AUrlCurlRefusesIsRefusedWithItsStatusAsync(string url, int status)
    {
        Assert.Equal(expected: status, actual: await CurlAsync(url: url, maxTime: "5"));
        Assert.Equal(expected: status, actual: await SyncAsync(url));
        Assert.Equal(expected: status, actual: await AsyncAsync(url));
    }

    [Fact]
    public void AUrlThatIsNotUtf8IsMalformed()
    {
        Assert.Equal(
            expected: WebhookSender.MALFORMED_URL,
            actual: WebhookSender.Post(payload: Bytes(PAYLOAD), url: [0x68, 0x74, 0x74, 0x70, 0x3a, 0x2f, 0x2f, 0xff])
        );
    }

    // A URL with no scheme is taken as http://, as curl guesses it
    [Fact]
    public async Task AUrlWithNoSchemeIsPostedOverHttpAsync()
    {
        string curl = await this.CaptureAsync(
            post: static url => CurlAsync(url: url["http://".Length..], maxTime: "5"),
            path: "/hook"
        );
        string sender = await this.CaptureAsync(post: static url => SyncAsync(url["http://".Length..]), path: "/hook");

        Assert.Equal(expected: Anonymous(curl), actual: Anonymous(sender));
    }

    // The caller's cancellation is not a time-out: it cancels the post
    [Fact]
    public async Task CancellingThePostCancelsItAsync()
    {
        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();
        string url = "http://127.0.0.1:" + ClosedPort().ToString(CultureInfo.InvariantCulture) + "/hook";

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await WebhookSender.PostAsync(payload: Bytes(PAYLOAD), url: Bytes(url), cancellationToken: cancelled.Token)
        );
    }

    private static Task<int> SyncAsync(string url)
    {
        return Task.Run(
            () => WebhookSender.Post(payload: Bytes(PAYLOAD), url: Bytes(url)),
            TestContext.Current.CancellationToken
        );
    }

    private static async Task<int> AsyncAsync(string url)
    {
        return await WebhookSender.PostAsync(
            payload: Bytes(PAYLOAD),
            url: Bytes(url),
            cancellationToken: TestContext.Current.CancellationToken
        );
    }

    // curl as lib/discord's _discord_post ran it, with no proxy, and its exit status
    private static async Task<int> CurlAsync(string url, string maxTime)
    {
        ProcessStartInfo info = new(CURL)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        foreach (
            string argument in (string[])
                [
                    "--silent",
                    "--fail",
                    "--max-time",
                    maxTime,
                    "-H",
                    "Content-Type: application/json",
                    "-d",
                    PAYLOAD,
                    url,
                ]
        )
        {
            info.ArgumentList.Add(argument);
        }

        foreach (string proxy in (string[])["http_proxy", "https_proxy", "all_proxy", "HTTPS_PROXY", "ALL_PROXY"])
        {
            _ = info.Environment.Remove(proxy);
        }

        using Process process = Process.Start(info) ?? throw new InvalidOperationException("curl did not start");
        Task<string> output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        Task<string> errors = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        _ = await output;
        _ = await errors;
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);

        return process.ExitCode;
    }

    // The request the post sent to a server answering it 204
    private async Task<string> CaptureAsync(Func<string, Task<int>> post, string path)
    {
        Task<string> served = StartServingAsync(
            answer: NO_CONTENT,
            port: out int port,
            cancellationToken: this.CancellationToken()
        );
        int status = await post("http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + path);

        Assert.Equal(expected: 0, actual: status);

        return await served;
    }

    // The status of a post to a server answering it with answer, or never when it is null
    private async Task<int> StatusAsync(string? answer, Func<string, Task<int>> post)
    {
        Task<string> served = StartServingAsync(
            answer: answer,
            port: out int port,
            cancellationToken: this.CancellationToken()
        );
        int status = await post("http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + "/hook");
        _ = await served;

        return status;
    }

    // Listens on a port the system picks before it is read, so no other process can take it in between
    private static Task<string> StartServingAsync(string? answer, out int port, CancellationToken cancellationToken)
    {
        TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        port = ((IPEndPoint)listener.LocalEndpoint).Port;

        return ServeAsync(listener: listener, answer: answer, cancellationToken: cancellationToken);
    }

    // The first connection's request, headers and the body its Content-Length gives, answered with answer, or with
    // nothing until the client gives up when it is null; a redirect followed would be a second connection, which is
    // never accepted
    private static async Task<string> ServeAsync(
        TcpListener listener,
        string? answer,
        CancellationToken cancellationToken
    )
    {
        using TcpListener owned = listener;
        using CancellationTokenSource bounded = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        bounded.CancelAfter(TimeSpan.FromMinutes(1));

        using TcpClient client = await owned.AcceptTcpClientAsync(bounded.Token);
        await using NetworkStream stream = client.GetStream();
        string request = await ReadRequestAsync(stream: stream, cancellationToken: bounded.Token);

        if (answer is null)
        {
            byte[] rest = new byte[1];

            while (await stream.ReadAsync(rest, bounded.Token) > 0)
            {
                // Nothing more is expected: wait for the client to close
            }
        }
        else
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes(answer), bounded.Token);
        }

        return request;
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

    // The request with the two values meant to differ taken out: the Host header's port (each server has its own)
    // and the User-Agent header's value
    private static string Anonymous(string request)
    {
        return Blank(request: Blank(request: request, header: "\r\nHost: 127.0.0.1:"), header: "\r\nUser-Agent: ");
    }

    private static string Blank(string request, string header)
    {
        int start = request.IndexOf(header, StringComparison.Ordinal);
        Assert.True(condition: start >= 0, userMessage: header.Trim() + " is sent");
        start += header.Length;
        int end = request.IndexOf("\r\n", start, StringComparison.Ordinal);

        return request[..start] + "*" + request[end..];
    }

    private static int ClosedPort()
    {
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        return port;
    }

    private static byte[] Bytes(string text)
    {
        return Encoding.UTF8.GetBytes(text);
    }
}
