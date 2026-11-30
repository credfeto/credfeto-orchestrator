using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

// The fixture's podman stand-in, written once next to the tests (a temporary directory may not let a script run),
// with a fresh directory for each case's scripted responses
[SupportedOSPlatform("linux")]
public sealed class PodmanParityStub : IAsyncLifetime
{
    private readonly string _root = Path.Combine(
        path1: AppContext.BaseDirectory,
        path2: "podman-parity-" + Guid.NewGuid().ToString("N")
    );

    public string Executable => Path.Combine(path1: this._root, path2: "podman");

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(this._root);
        string stub = await PodmanParityFixture.StubAsync(CancellationToken.None);
        await File.WriteAllTextAsync(path: this.Executable, contents: stub, cancellationToken: CancellationToken.None);
        File.SetUnixFileMode(
            path: this.Executable,
            mode: UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        );
    }

    public ValueTask DisposeAsync()
    {
        Directory.Delete(path: this._root, recursive: true);

        return ValueTask.CompletedTask;
    }

    // The files the stub answers from, written as test/oneshot-podman-parity.bats writes them
    public static async Task ScriptResponsesAsync(
        string directory,
        IReadOnlyList<PodmanParityResponse> responses,
        CancellationToken cancellationToken
    )
    {
        for (int index = 0; index < responses.Count; index++)
        {
            PodmanParityResponse response = responses[index];
            string prefix = Path.Combine(
                path1: directory,
                path2: "response-" + index.ToString(CultureInfo.InvariantCulture)
            );
            byte[] arguments =
            [
                .. response.Arguments.SelectMany(argument => PrintfEscapes.Decode(argument).Append((byte)0)),
            ];
            await File.WriteAllBytesAsync(
                path: prefix + ".args",
                bytes: arguments,
                cancellationToken: cancellationToken
            );
            await File.WriteAllTextAsync(path: prefix + ".stdout", contents: response.Stdout, cancellationToken);
            await File.WriteAllTextAsync(path: prefix + ".stderr", contents: response.Stderr, cancellationToken);
            await File.WriteAllTextAsync(
                path: prefix + ".status",
                contents: response.Status.ToString(CultureInfo.InvariantCulture),
                cancellationToken: cancellationToken
            );
        }
    }

    // The podman calls the stub logged in directory, each one's arguments joined and ended by \x1f
    public static async Task<IReadOnlyList<string>> CallsAsync(string directory, CancellationToken cancellationToken)
    {
        string calls = Path.Combine(path1: directory, path2: "calls");

        if (!File.Exists(calls))
        {
            return [];
        }

        string text = await File.ReadAllTextAsync(path: calls, encoding: Encoding.UTF8, cancellationToken);

        return [.. text.Split('\n').SkipLast(1)];
    }

    public string NewCaseDirectory()
    {
        return Directory.CreateDirectory(Path.Combine(path1: this._root, path2: Guid.NewGuid().ToString("N"))).FullName;
    }
}
