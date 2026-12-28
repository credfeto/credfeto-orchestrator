using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// What oneshot sends run work-ready (slice 127 of 128 of #252): the item's context, the state directory the owner's
// rate limit is kept in and the rules clone (cs-template)
[DebuggerDisplay("{Context.Named}")]
public sealed record WorkReadyRequest(WorkContext Context, string StateDirectory, string RulesDirectory)
{
    public static WorkReadyRequest? Read(WorkRecords records)
    {
        WorkContext? context = WorkContext.Read(records);
        string? state = records.Text("state-dir");
        string? rules = records.Text("rules");

        return context is not null && state is not null && rules is not null
            ? new(Context: context, StateDirectory: state, RulesDirectory: rules)
            : null;
    }
}
