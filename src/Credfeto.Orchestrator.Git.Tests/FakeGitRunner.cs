using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Git.Tests;

// Answers each git command line (its arguments joined by spaces) from a script, and records the command lines it ran.
// A command given input on stdin is recorded and looked up as "<command> < <input as Latin-1 text>"
internal sealed class FakeGitRunner : IGitRunner
{
    private readonly Dictionary<string, GitResult> _results = [with(StringComparer.Ordinal)];
    private readonly List<string> _ran = [];

    public IReadOnlyList<string> Ran => this._ran;

    // The text a command with input is recorded as: each input byte as the character with its value
    public static string WithInput(string command, ReadOnlySpan<byte> input)
    {
        return command + " < " + Encoding.Latin1.GetString(input);
    }

    public string Repository { get; private set; } = string.Empty;

    public ValueTask<GitResult> RunAsync(
        string repository,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        string command = string.Join(separator: ' ', values: arguments);
        this.Repository = repository;
        this._ran.Add(command);

        return this._results.TryGetValue(key: command, value: out GitResult? result)
            ? ValueTask.FromResult(result)
            : ValueTask.FromResult(new GitResult(ExitCode: 128, Output: ReadOnlyMemory<byte>.Empty));
    }

    public ValueTask<GitResult> RunWithInputAsync(
        string repository,
        IReadOnlyList<string> arguments,
        ReadOnlyMemory<byte> input,
        CancellationToken cancellationToken
    )
    {
        return this.RunAsync(
            repository: repository,
            arguments: [WithInput(command: string.Join(separator: ' ', values: arguments), input: input.Span)],
            cancellationToken: cancellationToken
        );
    }

    public FakeGitRunner Returns(string command, int exitCode, string output)
    {
        return this.Returns(command: command, exitCode: exitCode, output: Encoding.UTF8.GetBytes(output));
    }

    public FakeGitRunner Returns(string command, int exitCode, byte[] output)
    {
        this._results[command] = new(ExitCode: exitCode, Output: output);

        return this;
    }
}
