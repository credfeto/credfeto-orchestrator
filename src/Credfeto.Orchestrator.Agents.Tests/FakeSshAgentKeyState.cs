using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Agents.Tests;

// Answers every query with State, or throws Failure, and records the sockets asked about
internal sealed class FakeSshAgentKeyState : ISshAgentKeyState
{
    public SshKeyState State { get; init; }

    public Exception? Failure { get; init; }

    // Each socket path asked about, decoded as UTF-8, and its bytes as hex
    public List<string> Asked { get; } = [];

    public List<string> AskedBytes { get; } = [];

    public ValueTask<SshKeyState> KeyStateAsync(ReadOnlyMemory<byte> socket, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        this.Asked.Add(Encoding.UTF8.GetString(socket.Span));
        this.AskedBytes.Add(Convert.ToHexStringLower(socket.Span));

        return this.Failure is null
            ? ValueTask.FromResult(this.State)
            : ValueTask.FromException<SshKeyState>(this.Failure);
    }
}
