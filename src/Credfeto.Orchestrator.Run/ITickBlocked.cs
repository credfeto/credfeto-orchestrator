using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

public interface ITickBlocked
{
    ValueTask<bool> ApplyWithReasonAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        string itemRepo,
        string reason,
        CancellationToken cancellationToken
    );
}
