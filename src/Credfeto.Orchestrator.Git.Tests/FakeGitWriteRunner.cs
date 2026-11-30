using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Git.Tests;

// Answers each git command line (its arguments joined by spaces) from a script, 0 when it has none (128 for a read),
// and records every command line it ran: a write as "write <args>" ("write-quiet <args>" when its stderr is hidden,
// "write-no-output <args>" when its stdout is, "write-silent <args>" when both are), a read as "read <args>"
internal sealed class FakeGitWriteRunner : IGitWriteRunner
{
    private readonly Dictionary<string, GitResult> _results = [with(StringComparer.Ordinal)];
    private readonly List<string> _ran = [];

    public IReadOnlyList<string> Ran => this._ran;

    // The repository the last command ran in: null for one run in no repository (git without -C)
    public string? Repository { get; private set; } = string.Empty;

    public ValueTask<int> WriteAsync(
        string? repository,
        IReadOnlyList<string> arguments,
        bool hideOutput,
        bool hideErrors,
        CancellationToken cancellationToken
    )
    {
        string command = string.Join(separator: ' ', values: arguments);
        this.Repository = repository;
        this._ran.Add(Kind(hideOutput: hideOutput, hideErrors: hideErrors) + command);

        return ValueTask.FromResult(
            this._results.TryGetValue(key: command, value: out GitResult? result) ? result.ExitCode : 0
        );
    }

    public ValueTask<GitResult> ReadAsync(
        string? repository,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        string command = string.Join(separator: ' ', values: arguments);
        this.Repository = repository;
        this._ran.Add("read " + command);

        return ValueTask.FromResult(
            this._results.TryGetValue(key: command, value: out GitResult? result)
                ? result
                : new GitResult(ExitCode: 128, Output: ReadOnlyMemory<byte>.Empty)
        );
    }

    private static string Kind(bool hideOutput, bool hideErrors)
    {
        if (hideOutput)
        {
            return hideErrors ? "write-silent " : "write-no-output ";
        }

        return hideErrors ? "write-quiet " : "write ";
    }

    public FakeGitWriteRunner Returns(string command, int exitCode, string output = "")
    {
        this._results[command] = new(ExitCode: exitCode, Output: Encoding.UTF8.GetBytes(output));

        return this;
    }

    public FakeGitWriteRunner Returns(string command, int exitCode, byte[] output)
    {
        this._results[command] = new(ExitCode: exitCode, Output: output);

        return this;
    }
}
