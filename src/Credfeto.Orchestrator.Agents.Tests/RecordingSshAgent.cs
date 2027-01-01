using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Agents.Tests;

// An ssh-agent stand-in on a Unix socket that takes any number of requests on each connection: it reads each request
// (its length, then its body), records the body as hex and answers with the reply given (its length put in front), as
// the recorder of test/fixtures/agents-preload-parity.json did, while a client runs. close makes it close every
// connection it accepts without reading, and Closed is set once it has closed one.
internal sealed class RecordingSshAgent : IDisposable
{
    private readonly bool _close;
    private readonly Socket _listener;
    private readonly byte[] _reply;

    public RecordingSshAgent(string path, byte[] reply, bool close = false)
    {
        this.Path = path;
        this._reply = reply;
        this._close = close;
        this._listener = new(
            addressFamily: AddressFamily.Unix,
            socketType: SocketType.Stream,
            protocolType: ProtocolType.Unspecified
        );
        this._listener.Bind(new UnixDomainSocketEndPoint(path));
        this._listener.Listen(4);
    }

    public string Path { get; }

    public ConcurrentQueue<string> Requests { get; } = new();

    public ManualResetEventSlim Closed { get; } = new();

    public void Dispose()
    {
        this._listener.Dispose();
        this.Closed.Dispose();
    }

    // Serves connections while the client runs, then stops
    public async Task<T> WhileServingAsync<T>(Func<Task<T>> client)
    {
        using CancellationTokenSource stop = new();
        Task serving = this.ServeAsync(stop.Token);

        try
        {
            return await client();
        }
        finally
        {
            await stop.CancelAsync();
            await serving;
        }
    }

    private async Task ServeAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                using Socket connection = await this._listener.AcceptAsync(cancellationToken);

                if (this._close)
                {
                    connection.Close();
                    this.Closed.Set();

                    continue;
                }

                await this.AnswerAsync(connection: connection, cancellationToken: cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            // The client is done
        }
    }

    private async Task AnswerAsync(Socket connection, CancellationToken cancellationToken)
    {
        byte[] answer = new byte[sizeof(uint) + this._reply.Length];
        BinaryPrimitives.WriteUInt32BigEndian(destination: answer, value: (uint)this._reply.Length);
        this._reply.CopyTo(answer.AsMemory(sizeof(uint)));

        try
        {
            while (true)
            {
                byte[] header = new byte[sizeof(uint)];

                if (!await FillAsync(connection: connection, buffer: header, cancellationToken: cancellationToken))
                {
                    return;
                }

                byte[] body = new byte[BinaryPrimitives.ReadUInt32BigEndian(header)];

                if (!await FillAsync(connection: connection, buffer: body, cancellationToken: cancellationToken))
                {
                    return;
                }

                this.Requests.Enqueue(Convert.ToHexStringLower(body));
                await connection.SendAsync(
                    buffer: answer,
                    socketFlags: SocketFlags.None,
                    cancellationToken: cancellationToken
                );
            }
        }
        catch (SocketException)
        {
            // the client went away
        }
    }

    private static async Task<bool> FillAsync(Socket connection, byte[] buffer, CancellationToken cancellationToken)
    {
        int received = 0;

        while (received < buffer.Length)
        {
            int read = await connection.ReceiveAsync(
                buffer: buffer.AsMemory(received),
                socketFlags: SocketFlags.None,
                cancellationToken: cancellationToken
            );

            if (read == 0)
            {
                return false;
            }

            received += read;
        }

        return true;
    }
}
