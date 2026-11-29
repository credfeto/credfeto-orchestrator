using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Git.Tests;

// Builds a fixture's scenarios, each in a directory of its name under a throwaway root, by running the scenario scripts
// with bash in the fixture's environment, as the fixture's bats file does
internal sealed class ParityScenarios
{
    private readonly string _resource;

    public ParityScenarios(string resource)
    {
        this._resource = resource;
    }

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "git-parity-" + Guid.NewGuid().ToString("N"));

    public IReadOnlyDictionary<string, string?> Environment { get; private set; } =
        new Dictionary<string, string?>(StringComparer.Ordinal);

    public async ValueTask BuildAsync()
    {
        this.Environment = await GitParityFixture.EnvironmentAsync(
            resource: this._resource,
            cancellationToken: CancellationToken.None
        );

        foreach (
            KeyValuePair<string, string> scenario in await GitParityFixture.ScenarioScriptsAsync(
                resource: this._resource,
                cancellationToken: CancellationToken.None
            )
        )
        {
            string directory = Path.Combine(path1: this.Root, path2: scenario.Key);
            Directory.CreateDirectory(directory);
            BashResult result = await BashScript.RunAsync(
                directory: directory,
                script: "set -e\n" + scenario.Value,
                environment: this.Environment,
                arguments: []
            );

            if (result.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"The scenario in {directory} failed ({result.ExitCode}): {result.Error}"
                );
            }
        }
    }

    public void Delete()
    {
        if (Directory.Exists(this.Root))
        {
            Directory.Delete(path: this.Root, recursive: true);
        }
    }
}
