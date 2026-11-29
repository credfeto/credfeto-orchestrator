using System.Collections.Generic;
using System.Threading.Tasks;
using Xunit;

namespace Credfeto.Orchestrator.Git.Tests;

// test/fixtures/git-writes-parity.json's scenarios, built once as the templates each write parity case copies
public sealed class GitWritesParityRepositories : IAsyncLifetime
{
    private readonly ParityScenarios _scenarios = new(GitParityFixture.WRITES);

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
