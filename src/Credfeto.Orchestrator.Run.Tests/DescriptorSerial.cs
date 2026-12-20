using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

// The tests that open descriptors where they choose: run alone, so no other test's open takes the descriptor between
// a test finding it free and opening it
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class DescriptorSerial
{
    public const string Name = "descriptors";
}
