using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// Records each Blocked write and confirms it
internal sealed class FakeTickLoopBlocked : ITickBlocked
{
    public List<string> Calls { get; } = [];

    public ValueTask<bool> ApplyWithReasonAsync(
        TickRepository repository,
        string itemType,
        string itemId,
        string itemRepo,
        string reason,
        CancellationToken cancellationToken
    )
    {
        this.Calls.Add(itemType + " " + itemId + " " + itemRepo + ": " + reason);

        return ValueTask.FromResult(true);
    }
}
