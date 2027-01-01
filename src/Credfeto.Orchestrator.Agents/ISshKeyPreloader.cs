using System;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Agents;

public interface ISshKeyPreloader
{
    // ssh-add -q with no files: the exit status it gives. The socket is the path's bytes as SSH_AUTH_SOCK holds them;
    // the provider is the security key provider a security key is added with (SSH_SK_PROVIDER, else "internal").
    ValueTask<int> PreloadAsync(
        ReadOnlyMemory<byte> socket,
        ReadOnlyMemory<byte> provider,
        CancellationToken cancellationToken
    );
}
