using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;

namespace Credfeto.Orchestrator.Git.Tests;

// test/fixtures/git-parity.json's scenarios, built once for the query parity tests
public sealed class GitParityRepositories : IAsyncLifetime
{
    private readonly ParityScenarios _scenarios = new(GitParityFixture.READS);

    public string Root => this._scenarios.Root;

    public IReadOnlyDictionary<string, string?> Environment => this._scenarios.Environment;

    public ValueTask InitializeAsync()
    {
        return this._scenarios.BuildAsync();
    }

    public ValueTask DisposeAsync()
    {
        this._scenarios.Delete();

        return ValueTask.CompletedTask;
    }
}
