using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// A minimal HTTP/1.1 server on a loopback port the system picks, for the whole-tick test: each request is answered
// with the body registered for its path (404 otherwise) and the connection closed; every requested path is recorded,
// and every request as "<method> <path> <body>" (the body read to its Content-Length), so the tick's GitHub API calls
// (the tool's github-api, #2348) can be checked
internal sealed class LocalFeedServer : IAsyncDisposable
{
    private const int MAX_REQUEST_BYTES = 65536;

    private readonly IReadOnlyDictionary<string, string> _bodies;
    private readonly CancellationTokenSource _stop = new();
    private readonly TcpListener _listener;

    public LocalFeedServer(IReadOnlyDictionary<string, string> bodies)
    {
        this._bodies = bodies;
        this._listener = new(localaddr: IPAddress.Loopback, port: 0);
        this._listener.Start();
        int port = ((IPEndPoint)this._listener.LocalEndpoint).Port;
        this.BaseUrl = "http://127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture);
        _ = this.ServeAsync(this._stop.Token);
    }

    public string BaseUrl { get; }

    public ConcurrentQueue<string> Requested { get; } = new();

    public ConcurrentQueue<string> Requests { get; } = new();

    public async ValueTask DisposeAsync()
    {
        await this._stop.CancelAsync();
        this._listener.Stop();
        this._listener.Dispose();
        this._stop.Dispose();
    }

    // Answers one connection at a time until the server is disposed, which ends the loop by cancelling the accept or
    // stopping the listener under it
    private async Task ServeAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                using TcpClient client = await this._listener.AcceptTcpClientAsync(cancellationToken);
                await this.AnswerAsync(client: client, cancellationToken: cancellationToken);
            }
        }
        catch (Exception exception)
            when (exception is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            this.Requested.Enqueue("(stopped)");
        }
    }

    private async ValueTask AnswerAsync(TcpClient client, CancellationToken cancellationToken)
    {
        await using NetworkStream stream = client.GetStream();
        (string method, string path, string requestBody) = await ReadRequestAsync(
            stream: stream,
            cancellationToken: cancellationToken
        );
        this.Requested.Enqueue(path);
        this.Requests.Enqueue(method + " " + path + " " + requestBody);
        bool found = this._bodies.TryGetValue(key: path, value: out string? body);
        byte[] content = Encoding.UTF8.GetBytes(found ? body ?? string.Empty : "{\"message\":\"Not Found\"}");
        string head =
            (found ? "HTTP/1.1 200 OK" : "HTTP/1.1 404 Not Found")
            + "\r\nContent-Type: application/json\r\nContent-Length: "
            + content.Length.ToString(CultureInfo.InvariantCulture)
            + "\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(buffer: Encoding.ASCII.GetBytes(head), cancellationToken: cancellationToken);
        await stream.WriteAsync(buffer: content, cancellationToken: cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    // The request's method, path (without its query) and body, read once the headers and Content-Length bytes after
    // them have all arrived
    private static async ValueTask<(string Method, string Path, string Body)> ReadRequestAsync(
        NetworkStream stream,
        CancellationToken cancellationToken
    )
    {
        byte[] buffer = new byte[MAX_REQUEST_BYTES];
        int length = 0;

        while (length < buffer.Length && !IsComplete(buffer.AsSpan(start: 0, length: length)))
        {
            int read = await stream.ReadAsync(
                buffer: buffer.AsMemory(start: length),
                cancellationToken: cancellationToken
            );

            if (read == 0)
            {
                break;
            }

            length += read;
        }

        string request = Encoding.UTF8.GetString(bytes: buffer, index: 0, count: length);
        int end = request.IndexOf(value: "\r\n\r\n", comparisonType: StringComparison.Ordinal);
        string body = end < 0 ? string.Empty : request[(end + 4)..];
        string[] parts = request.Split(separator: ' ', count: 3);
        string method = parts.Length >= 1 ? parts[0] : string.Empty;
        string target = parts.Length >= 2 ? parts[1] : string.Empty;
        int query = target.IndexOf(value: '?', comparisonType: StringComparison.Ordinal);

        return (method, query < 0 ? target : target[..query], body);
    }

    // The headers have arrived, and as many bytes after them as their Content-Length (none when it is not given)
    private static bool IsComplete(ReadOnlySpan<byte> received)
    {
        int end = received.IndexOf("\r\n\r\n"u8);

        if (end < 0)
        {
            return false;
        }

        string headers = Encoding.ASCII.GetString(received[..end]);
        const string name = "\r\ncontent-length:";
        int at = headers.IndexOf(value: name, comparisonType: StringComparison.OrdinalIgnoreCase);

        if (at < 0)
        {
            return true;
        }

        int start = at + name.Length;
        int stop = headers.IndexOf(value: "\r\n", startIndex: start, comparisonType: StringComparison.Ordinal);
        string value = (stop < 0 ? headers[start..] : headers[start..stop]).Trim();

        return !int.TryParse(s: value, style: NumberStyles.None, provider: CultureInfo.InvariantCulture, out int size)
            || received.Length - end - 4 >= size;
    }
}
