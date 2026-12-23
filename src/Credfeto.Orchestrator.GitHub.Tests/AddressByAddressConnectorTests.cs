using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.GitHub.Tests;

// One of the server's addresses not answering (an ingress that is down) must cost a stagger delay, not the read
public sealed class AddressByAddressConnectorTests : TestBase
{
    private static readonly TimeSpan ShortStagger = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan LongWait = TimeSpan.FromMinutes(5);

    private static readonly IPAddress Dead = IPAddress.Parse("2001:db8::251");
    private static readonly IPAddress Dead2 = IPAddress.Parse("192.0.2.251");
    private static readonly IPAddress Refusing = IPAddress.Parse("192.0.2.7");
    private static readonly IPAddress Live = IPAddress.Parse("192.0.2.250");
    private static readonly IPAddress Live2 = IPAddress.Parse("2001:db8::250");

    [Fact]
    public async Task AnAddressThatNeverAnswersIsOvertakenByTheNextAsync()
    {
        FakeNetwork network = new();
        AddressByAddressConnector connector = network.Connector(
            addresses: [Dead, Live],
            stagger: ShortStagger,
            attemptTimeout: LongWait
        );
        Stopwatch elapsed = Stopwatch.StartNew();

        await using Stream stream = await connector.ConnectAsync(
            endPoint: new(host: "mcp.example.test", port: 443),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: Live.ToString(), actual: await ReadNameAsync(stream));
        Assert.Equal(expected: [new(Dead, 443), new IPEndPoint(Live, 443)], actual: network.Tried);
        Assert.True(
            condition: elapsed.Elapsed < TimeSpan.FromSeconds(30),
            userMessage: "the dead address held the connect"
        );
        Assert.True(
            condition: network.DeadAttemptCancelled,
            userMessage: "the dead address's attempt was left running"
        );
    }

    [Fact]
    public async Task AnAddressThatRefusesHandsOverAtOnceAsync()
    {
        FakeNetwork network = new();
        AddressByAddressConnector connector = network.Connector(
            addresses: [Refusing, Live],
            stagger: LongWait,
            attemptTimeout: LongWait
        );

        await using Stream stream = await connector.ConnectAsync(
            endPoint: new(host: "mcp.example.test", port: 443),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: Live.ToString(), actual: await ReadNameAsync(stream));
        Assert.Equal(expected: 2, actual: network.Tried.Count);
    }

    [Fact]
    public async Task TheFirstAddressThatAnswersAtOnceIsTheOnlyOneTriedAsync()
    {
        FakeNetwork network = new();
        AddressByAddressConnector connector = network.Connector(
            addresses: [Live, Dead],
            stagger: LongWait,
            attemptTimeout: LongWait
        );

        await using Stream stream = await connector.ConnectAsync(
            endPoint: new(host: "mcp.example.test", port: 443),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: [new IPEndPoint(Live, 443)], actual: network.Tried);
    }

    [Fact]
    public async Task ASlowAddressThatStillAnswersIsNotCutOffAsync()
    {
        FakeNetwork network = new() { LiveDelay = TimeSpan.FromMilliseconds(300) };
        AddressByAddressConnector connector = network.Connector(
            addresses: [Live, Dead],
            stagger: ShortStagger,
            attemptTimeout: LongWait
        );

        await using Stream stream = await connector.ConnectAsync(
            endPoint: new(host: "mcp.example.test", port: 443),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: Live.ToString(), actual: await ReadNameAsync(stream));
        Assert.Equal(expected: 2, actual: network.Tried.Count);
    }

    [Fact]
    public async Task AConnectionThatLosesTheRaceIsClosedAsync()
    {
        FakeNetwork network = new() { LiveDelay = TimeSpan.FromMilliseconds(200), IgnoreCancellation = true };
        AddressByAddressConnector connector = network.Connector(
            addresses: [Live, Live2],
            stagger: ShortStagger,
            attemptTimeout: LongWait
        );

        await using Stream stream = await connector.ConnectAsync(
            endPoint: new(host: "mcp.example.test", port: 443),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: Live.ToString(), actual: await ReadNameAsync(stream));
        TrackedStream loser = Assert.Single(network.Opened, opened => opened != stream);
        Assert.True(condition: loser.Disposed, userMessage: "the losing connection was left open");
    }

    [Fact]
    public async Task AConnectionThatAnswersAfterTheCallerCancelsIsClosedAsync()
    {
        using CancellationTokenSource cancelled = new();
        FakeNetwork network = new() { LiveDelay = TimeSpan.FromMilliseconds(200), IgnoreCancellation = true };
        AddressByAddressConnector connector = network.Connector(
            addresses: [Live],
            stagger: ShortStagger,
            attemptTimeout: LongWait
        );
        cancelled.CancelAfter(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            connector
                .ConnectAsync(endPoint: new(host: "mcp.example.test", port: 443), cancellationToken: cancelled.Token)
                .AsTask()
        );

        TrackedStream opened = Assert.Single(network.Opened);
        Assert.True(condition: opened.Disposed, userMessage: "the connection made after cancelling was left open");
    }

    [Fact]
    public async Task NoAddressAnsweringFailsNamingEachInOrderAsync()
    {
        FakeNetwork network = new();
        AddressByAddressConnector connector = network.Connector(
            addresses: [Dead, Refusing],
            stagger: ShortStagger,
            attemptTimeout: TimeSpan.FromMilliseconds(200)
        );

        IOException exception = await Assert.ThrowsAsync<IOException>(() =>
            connector
                .ConnectAsync(
                    endPoint: new(host: "mcp.example.test", port: 443),
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(
            expected: "could not connect to mcp.example.test:443 at any of its addresses ([2001:db8::251]:443: no answer "
                + "within 0.2 s; 192.0.2.7:443: Connection refused)",
            actual: exception.Message
        );
    }

    [Fact]
    public async Task EveryAddressNeverAnsweringFailsWithinTheAttemptTimeoutAsync()
    {
        FakeNetwork network = new();
        AddressByAddressConnector connector = network.Connector(
            addresses: [Dead, Dead2],
            stagger: ShortStagger,
            attemptTimeout: TimeSpan.FromMilliseconds(300)
        );

        IOException exception = await Assert.ThrowsAsync<IOException>(() =>
            connector
                .ConnectAsync(
                    endPoint: new(host: "mcp.example.test", port: 443),
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(
            expected: "could not connect to mcp.example.test:443 at any of its addresses ([2001:db8::251]:443: no answer "
                + "within 0.3 s; 192.0.2.251:443: no answer within 0.3 s)",
            actual: exception.Message
        );
    }

    [Fact]
    public async Task AHostWithNoAddressesFailsAsync()
    {
        FakeNetwork network = new();
        AddressByAddressConnector connector = network.Connector(
            addresses: [],
            stagger: ShortStagger,
            attemptTimeout: LongWait
        );

        IOException exception = await Assert.ThrowsAsync<IOException>(() =>
            connector
                .ConnectAsync(
                    endPoint: new(host: "mcp.example.test", port: 443),
                    cancellationToken: this.CancellationToken()
                )
                .AsTask()
        );

        Assert.Equal(expected: "the host mcp.example.test has no addresses", actual: exception.Message);
        Assert.Empty(network.Tried);
    }

    [Fact]
    public async Task AnAddressLiteralIsNotResolvedAsync()
    {
        FakeNetwork network = new();
        AddressByAddressConnector connector = new(
            resolve: static (_, _) => throw new InvalidOperationException("no lookup expected"),
            connect: network.ConnectAsync,
            stagger: ShortStagger,
            attemptTimeout: LongWait
        );

        await using Stream stream = await connector.ConnectAsync(
            endPoint: new(host: Live.ToString(), port: 8443),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: [new IPEndPoint(Live, 8443)], actual: network.Tried);
    }

    [Fact]
    public async Task ACancelledRunIsPassedOnAsync()
    {
        using CancellationTokenSource cancelled = new();
        FakeNetwork network = new() { OnDead = cancelled.Cancel };
        AddressByAddressConnector connector = network.Connector(
            addresses: [Dead, Dead2],
            stagger: LongWait,
            attemptTimeout: LongWait
        );

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            connector
                .ConnectAsync(endPoint: new(host: "mcp.example.test", port: 443), cancellationToken: cancelled.Token)
                .AsTask()
        );

        Assert.Single(network.Tried);
    }

    [Fact]
    public async Task TheDefaultConnectOpensARealSocketAsync()
    {
        using TcpListener listener = new(localaddr: IPAddress.Loopback, port: 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        AddressByAddressConnector connector = new();

        Task<TcpClient> accepted = listener.AcceptTcpClientAsync(this.CancellationToken()).AsTask();
        await using Stream stream = await connector.ConnectAsync(
            endPoint: new(host: "127.0.0.1", port: port),
            cancellationToken: this.CancellationToken()
        );
        using TcpClient server = await accepted;

        Assert.True(condition: server.Connected, userMessage: "the listener should have accepted the connection");
    }

    [Fact]
    [SuppressMessage(
        category: "Microsoft.Reliability",
        checkId: "CA2025: Ensure tasks using IDisposable instances complete before the instances are disposed",
        Justification = "The listener's task is awaited before the listener is disposed"
    )]
    public async Task TheHttpClientAsksThroughTheAddressThatAnswersAsync()
    {
        using TcpListener listener = new(localaddr: IPAddress.Loopback, port: 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        Task serving = RespondAsync(listener: listener, cancellationToken: this.CancellationToken());
        AddressByAddressConnector connector = new(
            resolve: static (_, _) => Task.FromResult<IPAddress[]>([Dead, IPAddress.Loopback]),
            connect: static (endPoint, cancellationToken) =>
                endPoint.Address.Equals(Dead)
                    ? HangAsync(cancellationToken)
                    : AddressByAddressConnector.ConnectSocketAsync(
                        endPoint: endPoint,
                        cancellationToken: cancellationToken
                    ),
            stagger: ShortStagger,
            attemptTimeout: LongWait
        );
        using HttpClient httpClient = CfwfMcpHttpClient.Create(connector);

        string text = await httpClient.GetStringAsync(
            requestUri: new Uri($"http://mcp.example.test:{port}/mcp"),
            cancellationToken: this.CancellationToken()
        );
        await serving;

        Assert.Equal(expected: "ok", actual: text);
    }

    [Fact]
    public void TheDefaultsGiveADeadAddressAQuarterSecond()
    {
        Assert.Equal(expected: TimeSpan.FromMilliseconds(250), actual: AddressByAddressConnector.DefaultStagger);
        Assert.Equal(expected: TimeSpan.FromSeconds(10), actual: AddressByAddressConnector.DefaultAttemptTimeout);
    }

    private static async ValueTask<Stream> HangAsync(CancellationToken cancellationToken)
    {
        await Task.Delay(delay: Timeout.InfiniteTimeSpan, cancellationToken: cancellationToken);

        throw new InvalidOperationException("unreachable");
    }

    private static async Task<string> ReadNameAsync(Stream stream)
    {
        using StreamReader reader = new(stream: stream, encoding: Encoding.ASCII, leaveOpen: true);

        return await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
    }

    // Accepts one connection and answers its request with "ok"; the caller awaits it before the listener is disposed
    private static async Task RespondAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        using TcpClient client = await listener.AcceptTcpClientAsync(cancellationToken);
        await using NetworkStream stream = client.GetStream();
        byte[] buffer = new byte[4096];
        string request = string.Empty;

        while (!request.Contains(value: "\r\n\r\n", comparisonType: StringComparison.Ordinal))
        {
            int read = await stream.ReadAsync(buffer: buffer.AsMemory(), cancellationToken: cancellationToken);

            if (read == 0)
            {
                return;
            }

            request += Encoding.ASCII.GetString(bytes: buffer, index: 0, count: read);
        }

        byte[] response = Encoding.ASCII.GetBytes(
            "HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok"
        );
        await stream.WriteAsync(buffer: response.AsMemory(), cancellationToken: cancellationToken);
    }

    // Dead and Dead2 never answer, Refusing refuses at once, Live and Live2 answer (after LiveDelay) with a stream
    // holding their own address
    private sealed class FakeNetwork
    {
        private readonly ConcurrentQueue<TrackedStream> _opened = new();
        private readonly ConcurrentQueue<IPEndPoint> _tried = new();

        public TimeSpan LiveDelay { get; init; } = TimeSpan.Zero;

        public bool IgnoreCancellation { get; init; }

        public Action? OnDead { get; init; }

        public bool DeadAttemptCancelled { get; private set; }

        public IReadOnlyList<IPEndPoint> Tried => [.. this._tried];

        public IReadOnlyList<TrackedStream> Opened => [.. this._opened];

        public AddressByAddressConnector Connector(IPAddress[] addresses, TimeSpan stagger, TimeSpan attemptTimeout)
        {
            return new(
                resolve: (_, _) => Task.FromResult(addresses),
                connect: this.ConnectAsync,
                stagger: stagger,
                attemptTimeout: attemptTimeout
            );
        }

        public async ValueTask<Stream> ConnectAsync(IPEndPoint endPoint, CancellationToken cancellationToken)
        {
            this._tried.Enqueue(endPoint);

            if (endPoint.Address.Equals(Dead) || endPoint.Address.Equals(Dead2))
            {
                this.OnDead?.Invoke();

                try
                {
                    return await HangAsync(cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    this.DeadAttemptCancelled = true;

                    throw;
                }
            }

            if (endPoint.Address.Equals(Refusing))
            {
                throw new SocketException((int)SocketError.ConnectionRefused);
            }

            if (endPoint.Address.Equals(Live2) || this.LiveDelay > TimeSpan.Zero)
            {
                TimeSpan delay = endPoint.Address.Equals(Live2) ? this.LiveDelay * 2 : this.LiveDelay;
                await Task.Delay(
                    delay: delay,
                    cancellationToken: this.IgnoreCancellation
                        ? System.Threading.CancellationToken.None
                        : cancellationToken
                );
            }

            TrackedStream stream = new(Encoding.ASCII.GetBytes(endPoint.Address.ToString()));
            this._opened.Enqueue(stream);

            return stream;
        }
    }

    private sealed class TrackedStream : MemoryStream
    {
        public TrackedStream(byte[] buffer)
            : base(buffer) { }

        public bool Disposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            this.Disposed = true;
            base.Dispose(disposing);
        }
    }
}
