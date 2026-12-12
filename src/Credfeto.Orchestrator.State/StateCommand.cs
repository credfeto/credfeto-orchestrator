using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.State;

// Options holds every option given, by name without its leading dashes (every one the query needs, and any of its
// optional ones); a value may be empty
[DebuggerDisplay("Query={Query}")]
public sealed record StateCommand(StateQuery Query, IReadOnlyDictionary<string, string> Options)
{
    public string Option(string name)
    {
        return this.Options[name];
    }

    // An optional option's value, null when it was not given
    public string? OptionalOption(string name)
    {
        return this.Options.TryGetValue(key: name, value: out string? value) ? value : null;
    }
}
