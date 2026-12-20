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

    // text written to stderr as it is, as a printf >&2 wrote it (validate_config's error and hint lines)
    ValueTask ErrorTextAsync(ReadOnlyMemory<byte> text, CancellationToken cancellationToken);

    // text written to stdout as it is, as a command bash ran printed it (a state write's output)
    ValueTask OutputTextAsync(ReadOnlyMemory<byte> text, CancellationToken cancellationToken);

    // die's line, on stderr; the caller stops the run
    ValueTask DieAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken);
}
