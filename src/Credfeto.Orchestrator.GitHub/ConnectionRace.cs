using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.GitHub;

// The connection attempts of one AddressByAddressConnector.ConnectAsync: the targets in order, the attempts still
// running and why each finished one failed. Disposing it cancels the attempts still running and closes any of them
// that connected anyway
internal sealed class ConnectionRace : IAsyncDisposable
{
    private readonly CancellationTokenSource _cancel;
    private readonly CancellationToken _caller;
    private readonly Func<IPEndPoint, CancellationToken, Task<Stream>> _connect;
    private readonly Exception?[] _failures;
    private readonly Dictionary<Task<Stream>, int> _running = [];
    private readonly IPEndPoint[] _targets;
    private int _next;

    public ConnectionRace(
        IPEndPoint[] targets,
        Func<IPEndPoint, CancellationToken, Task<Stream>> connect,
        CancellationToken cancellationToken
    )
    {
        this._targets = targets;
        this._connect = connect;
        this._caller = cancellationToken;
        this._failures = new Exception?[targets.Length];
        this._cancel = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    }

    public bool IsRunning => this._running.Count > 0;

    public async ValueTask DisposeAsync()
    {
        await this._cancel.CancelAsync();

        foreach (Task<Stream> loser in this._running.Keys)
        {
            await CloseAsync(loser);
        }

        this._running.Clear();
        this._cancel.Dispose();
    }

    public void StartNext()
    {
        if (this._next < this._targets.Length)
        {
            this._running.Add(
                key: this._connect(arg1: this._targets[this._next], arg2: this._cancel.Token),
                value: this._next
            );
            ++this._next;
        }
    }

    // Waits until an attempt finishes or the stagger delay passes. Returns the stream of an attempt that connected;
    // otherwise starts the next address (a failed attempt hands over at once) and returns null
    public async ValueTask<Stream?> NextAsync(TimeSpan stagger)
    {
        TimeSpan wait = this._next < this._targets.Length ? stagger : Timeout.InfiniteTimeSpan;

        // The stagger delay is a plain Task, so anything else that finished first is an attempt
        if (
            await Task.WhenAny([.. this._running.Keys, Task.Delay(delay: wait, cancellationToken: this._cancel.Token)])
            is not Task<Stream> attempt
        )
        {
            this._caller.ThrowIfCancellationRequested();
            this.StartNext();

            return null;
        }

        this._caller.ThrowIfCancellationRequested();
        int index = this._running[attempt];
        this._running.Remove(attempt);

        if (attempt.IsCompletedSuccessfully)
        {
            return await attempt;
        }

        this._failures[index] = attempt.Exception?.InnerException;
        this.StartNext();

        return null;
    }

    // Each target's failure, in order: a timed-out attempt as "no answer within" the attempt timeout
    public string Failures(TimeSpan attemptTimeout)
    {
        return string.Join(
            separator: "; ",
            values: this._targets.Select(
                (target, index) =>
                    this._failures[index] is { } failure and not OperationCanceledException
                        ? $"{target}: {failure.Message}"
                        : $"{target}: no answer within {attemptTimeout.TotalSeconds:0.###} s"
            )
        );
    }

    [SuppressMessage(
        category: "Microsoft.VisualStudio.Threading.Analyzers",
        checkId: "VSTHRD003: Avoid awaiting foreign Tasks",
        Justification = "The attempt was started by this race, which is waiting for it to finish once cancelled"
    )]
    private static async ValueTask CloseAsync(Task<Stream> loser)
    {
        try
        {
            Stream stream = await loser;
            await stream.DisposeAsync();
        }
        catch (OperationCanceledException)
        {
            // Cancelled, as asked
        }
        catch (SocketException)
        {
            // Failed on its own: nothing to close
        }
        catch (IOException)
        {
            // Failed on its own: nothing to close
        }
    }
}
