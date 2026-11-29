using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Git;

// The git commands one write runs in one repository. Each runs with its output passed through, or, in a dry run (a
// log to write to), is only logged there, one line each, as a shell would need it typed, and reported as succeeding;
// a command that only runs when the one before failed is logged with "if that fails:" in front. Reads run in both.
internal sealed class GitWriteSteps
{
    public const string DryRunPrefix = "credfeto-orchestrator: git: dry run: ";

    private const string IF_THAT_FAILS = "if that fails: ";
    private const string HIDDEN_ERRORS = " 2> /dev/null";

    private readonly TextWriter? _dryRun;
    private readonly IGitWriteRunner _git;
    private readonly string _repository;

    public GitWriteSteps(IGitWriteRunner git, string repository, TextWriter? dryRun)
    {
        this._git = git;
        this._repository = repository;
        this._dryRun = dryRun;
    }

    public async ValueTask<int> RunAsync(
        IReadOnlyList<string> arguments,
        bool hideErrors,
        CancellationToken cancellationToken
    )
    {
        if (this._dryRun is not null)
        {
            await this.LogAsync(
                condition: string.Empty,
                arguments: arguments,
                hideErrors: hideErrors,
                cancellationToken: cancellationToken
            );

            return 0;
        }

        return await this._git.WriteAsync(
            repository: this._repository,
            arguments: arguments,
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
                hideErrors: hideErrors,
                cancellationToken: cancellationToken
            );

            return;
        }

        if (status != 0)
        {
            await this._git.WriteAsync(
                repository: this._repository,
                arguments: arguments,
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

    private async ValueTask LogAsync(
        string condition,
        IReadOnlyList<string> arguments,
        bool hideErrors,
        CancellationToken cancellationToken
    )
    {
        if (this._dryRun is null)
        {
            return;
        }

        string command = ShellQuoting.Join(["git", "-C", this._repository, .. arguments]);
        string line = DryRunPrefix + condition + command + (hideErrors ? HIDDEN_ERRORS : string.Empty);
        await this._dryRun.WriteLineAsync(line.AsMemory(), cancellationToken);
        await this._dryRun.FlushAsync(cancellationToken);
    }
}
