using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// lib/core's info, warn, success and die lines for the tick (slice 128 of 128 of #252), the texts as main printed them
public interface ITickLog
{
    ValueTask InfoAsync(string message, CancellationToken cancellationToken);

    ValueTask WarnAsync(string message, CancellationToken cancellationToken);

    ValueTask SuccessAsync(string message, CancellationToken cancellationToken);

    ValueTask DieAsync(string message, CancellationToken cancellationToken);
}
