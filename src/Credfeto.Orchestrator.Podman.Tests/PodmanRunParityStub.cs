using System;
using System.IO;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

// The run fixture's podman stand-in, written once next to the tests as "podman" in a directory of its own (a temporary
// directory may not let a script run), which goes first on timeout's PATH; each case gets a fresh directory for what
// the stand-in prints, does and records
[SupportedOSPlatform("linux")]
public sealed class PodmanRunParityStub : IAsyncLifetime
{
    private readonly string _root = Path.Combine(
        path1: AppContext.BaseDirectory,
        path2: "podman-run-parity-" + Guid.NewGuid().ToString("N")
    );

    public string BinDirectory => Path.Combine(path1: this._root, path2: "bin");

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(this.BinDirectory);
        string executable = Path.Combine(path1: this.BinDirectory, path2: "podman");
        string stub = await PodmanRunParityFixture.StubAsync(CancellationToken.None);
        await File.WriteAllTextAsync(path: executable, contents: stub, cancellationToken: CancellationToken.None);
        File.SetUnixFileMode(
            path: executable,
            mode: UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        );
    }

    public ValueTask DisposeAsync()
    {
        Directory.Delete(path: this._root, recursive: true);

        return ValueTask.CompletedTask;
    }

    public string NewCaseDirectory()
    {
        return Directory.CreateDirectory(Path.Combine(path1: this._root, path2: Guid.NewGuid().ToString("N"))).FullName;
    }
}
