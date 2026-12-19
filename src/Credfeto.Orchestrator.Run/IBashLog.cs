using System;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// oneshot's info, warn and die lines (lib/core), the message bytes as given
public interface IBashLog
{
    // info: stdout
    ValueTask InfoAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken);

    // warn: stderr
    ValueTask WarnAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken);

    // die's line, on stderr; the caller stops the run
    ValueTask DieAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken);
}
