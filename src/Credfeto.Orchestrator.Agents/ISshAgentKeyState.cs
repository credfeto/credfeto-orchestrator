using System;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Agents;

public interface ISshAgentKeyState
{
    // The socket path's bytes, as SSH_AUTH_SOCK holds them
    ValueTask<SshKeyState> KeyStateAsync(ReadOnlyMemory<byte> socket, CancellationToken cancellationToken);
}
