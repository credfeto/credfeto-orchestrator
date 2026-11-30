using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Git;

// The git commands one write runs in one repository (or, for a clone, in none: git without -C). Each runs with its
// output passed through, or, in a dry run (a log to write to), is only logged there, one line each, as a shell would
// need it typed (with the redirections that hide its output), and reported as succeeding; a command that only runs
// when the one before failed is logged with "if that fails:" in front. Reads run in both.
internal sealed class GitWriteSteps
{
    public const string DryRunPrefix = "credfeto-orchestrator: git: dry run: ";

    private const string IF_THAT_FAILS = "if that fails: ";
    private const string HIDDEN_ERRORS = " 2> /dev/null";
    private const string HIDDEN_OUTPUT = " > /dev/null";
    private const string HIDDEN_OUTPUT_AND_ERRORS = " > /dev/null 2>&1";

    private readonly TextWriter? _dryRun;
    private readonly IGitWriteRunner _git;
    private readonly string? _repository;

    public GitWriteSteps(IGitWriteRunner git, string? repository, TextWriter? dryRun)
    {
        this._git = git;
        this._repository = repository;
        this._dryRun = dryRun;
    }

    public ValueTask<int> RunAsync(
        IReadOnlyList<string> arguments,
        bool hideErrors,
        CancellationToken cancellationToken
    )
    {
        return this.RunAsync(
            arguments: arguments,
            hideOutput: false,
            hideErrors: hideErrors,
            cancellationToken: cancellationToken
        );
    }

    public async ValueTask<int> RunAsync(
        IReadOnlyList<string> arguments,
        bool hideOutput,
        bool hideErrors,
        CancellationToken cancellationToken
    )
    {
        if (this._dryRun is not null)
        {
            await this.LogAsync(
                condition: string.Empty,
                arguments: arguments,
                redirections: Redirections(hideOutput: hideOutput, hideErrors: hideErrors),
                cancellationToken: cancellationToken
            );

            return 0;
        }

        return await this._git.WriteAsync(
            repository: this._repository,
            arguments: arguments,
            hideOutput: hideOutput,
            hideErrors: hideErrors,
            cancellationToken: cancellationToken
        );
    }

    // Runs the command only when the one before returned a failure (status), as bash's "if ! a; then b; fi" does
    public async ValueTask RunIfFailedAsync(
        int status,
        IReadOnlyList<string> arguments,
        bool hideErrors,
        CancellationToken cancellationToken
    )
    {
        if (this._dryRun is not null)
        {
            await this.LogAsync(
                condition: IF_THAT_FAILS,
                arguments: arguments,
                redirections: Redirections(hideOutput: false, hideErrors: hideErrors),
                cancellationToken: cancellationToken
            );

            return;
        }

        if (status != 0)
        {
            await this._git.WriteAsync(
                repository: this._repository,
                arguments: arguments,
                hideOutput: false,
                hideErrors: hideErrors,
                cancellationToken: cancellationToken
            );
        }
    }

    public ValueTask<GitResult> ReadAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        return this._git.ReadAsync(
            repository: this._repository,
            arguments: arguments,
            cancellationToken: cancellationToken
        );
    }

    // mkdir -p <directory>: in a dry run only logged; otherwise the directory and any missing parents are made, as
    // mkdir -p makes them (CloneParent), when missing says it is not there
    public async ValueTask MakeDirectoryAsync(string directory, bool missing, CancellationToken cancellationToken)
    {
        if (this._dryRun is not null)
        {
            await this.LogLineAsync(
                line: ShellQuoting.Join(["mkdir", "-p", directory]),
                cancellationToken: cancellationToken
            );

            return;
        }

        if (missing)
        {
            CloneParent.Create(directory);
        }
    }

    // How bash hides the command's output: > /dev/null for stdout, 2> /dev/null for stderr, > /dev/null 2>&1 for both
    private static string Redirections(bool hideOutput, bool hideErrors)
    {
        if (hideOutput)
        {
            return hideErrors ? HIDDEN_OUTPUT_AND_ERRORS : HIDDEN_OUTPUT;
        }

        return hideErrors ? HIDDEN_ERRORS : string.Empty;
    }

    private ValueTask LogAsync(
        string condition,
        IReadOnlyList<string> arguments,
        string redirections,
        CancellationToken cancellationToken
    )
    {
        string command = ShellQuoting.Join(
            this._repository is null ? ["git", .. arguments] : ["git", "-C", this._repository, .. arguments]
        );

        return this.LogLineAsync(line: condition + command + redirections, cancellationToken: cancellationToken);
    }

    private async ValueTask LogLineAsync(string line, CancellationToken cancellationToken)
    {
        if (this._dryRun is null)
        {
            return;
        }

        await this._dryRun.WriteLineAsync((DryRunPrefix + line).AsMemory(), cancellationToken);
        await this._dryRun.FlushAsync(cancellationToken);
    }
}
