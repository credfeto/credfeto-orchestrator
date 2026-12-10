using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.GitHub;

// Opens the connection to the cfwf MCP server the way RFC 8305 ("Happy Eyeballs") suggests: the host's addresses in
// the resolver's order, each started when the one before has failed or has not connected within the stagger delay,
// the first to connect used and the rest cancelled, every attempt bounded by its own timeout. The default connect
// tries one address at a time with no timeout of its own, so an address that silently drops packets (an ingress
// that is down) held a read until the MCP client gave up, while the next address would have answered at once
public sealed class AddressByAddressConnector
{
    public static readonly TimeSpan DefaultStagger = TimeSpan.FromMilliseconds(250);

    public static readonly TimeSpan DefaultAttemptTimeout = TimeSpan.FromSeconds(10);

    private readonly TimeSpan _attemptTimeout;
    private readonly Func<IPEndPoint, CancellationToken, ValueTask<Stream>> _connect;
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _resolve;
    private readonly TimeSpan _stagger;

    public AddressByAddressConnector()
        : this(
            resolve: Dns.GetHostAddressesAsync,
            connect: ConnectSocketAsync,
            stagger: DefaultStagger,
            attemptTimeout: DefaultAttemptTimeout
        ) { }

    public AddressByAddressConnector(
        Func<string, CancellationToken, Task<IPAddress[]>> resolve,
        Func<IPEndPoint, CancellationToken, ValueTask<Stream>> connect,
        TimeSpan stagger,
        TimeSpan attemptTimeout
    )
    {
        this._resolve = resolve;
        this._connect = connect;
        this._stagger = stagger;
        this._attemptTimeout = attemptTimeout;
    }

    // Returns the stream of the first address to connect; throws IOException naming each address's failure, in the
    // resolver's order, when none does. Cancellation by the caller is passed on
    public async ValueTask<Stream> ConnectAsync(DnsEndPoint endPoint, CancellationToken cancellationToken)
    {
        IReadOnlyList<IPAddress> addresses = await this.AddressesAsync(
            host: endPoint.Host,
            cancellationToken: cancellationToken
        );

        await using ConnectionRace race = new(
            targets: [.. addresses.Select(address => new IPEndPoint(address: address, port: endPoint.Port))],
            connect: this.AttemptAsync,
            cancellationToken: cancellationToken
        );

        race.StartNext();

        while (race.IsRunning)
        {
            Stream? won = await race.NextAsync(this._stagger);

            if (won is not null)
            {
                return won;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        throw new IOException(
            $"could not connect to {endPoint.Host}:{endPoint.Port} at any of its addresses ({race.Failures(this._attemptTimeout)})"
        );
    }

    // Opens a TCP connection to endPoint, the default connect
    public static async ValueTask<Stream> ConnectSocketAsync(IPEndPoint endPoint, CancellationToken cancellationToken)
    {
        Socket? socket = new(
            addressFamily: endPoint.AddressFamily,
            socketType: SocketType.Stream,
            protocolType: ProtocolType.Tcp
        )
        {
            NoDelay = true,
        };

        try
        {
            await socket.ConnectAsync(remoteEP: endPoint, cancellationToken: cancellationToken);
            NetworkStream stream = new(socket: socket, ownsSocket: true);
            socket = null;

            return stream;
        }
        finally
        {
            socket?.Dispose();
        }
    }

    private async Task<Stream> AttemptAsync(IPEndPoint target, CancellationToken cancellationToken)
    {
        using CancellationTokenSource attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        attempt.CancelAfter(this._attemptTimeout);

        return await this._connect(arg1: target, arg2: attempt.Token);
    }

    private async ValueTask<IReadOnlyList<IPAddress>> AddressesAsync(string host, CancellationToken cancellationToken)
    {
        if (IPAddress.TryParse(ipString: host, address: out IPAddress? literal))
        {
            return [literal];
        }

        IPAddress[] addresses = await this._resolve(arg1: host, arg2: cancellationToken);

        return addresses.Length == 0 ? throw new IOException($"the host {host} has no addresses") : addresses;
    }
}
