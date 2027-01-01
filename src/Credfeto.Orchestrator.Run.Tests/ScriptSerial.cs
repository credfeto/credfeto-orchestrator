using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The tests that write a script and then run it: run alone, so no other test forks while the script is still open for
// writing, which would make running it fail with "Text file busy"
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ScriptSerial
{
    public const string Name = "scripts";
}
