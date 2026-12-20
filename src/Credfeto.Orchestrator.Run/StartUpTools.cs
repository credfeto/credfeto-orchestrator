using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Unicode;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Agents;
using Credfeto.Orchestrator.Commands;
using Credfeto.Orchestrator.Config;
using Credfeto.Orchestrator.Discord;
using Credfeto.Orchestrator.Git;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// The start-up checks' commands, run in this process by the runners the tool's config, git, discord and agent verbs
// use, and git and curl as processes, so each answers exactly as the tool or the command run from bash answered
public sealed class StartUpTools : IStartUpTools
{
    // bash's status for a command it could not find
    private const int NOT_FOUND = 127;

    // bash's status for a command it found but could not run
    private const int CANNOT_RUN = 126;

    private const int READ_LIMIT = 4096;

    // What load_env_config unset before setting from .env: a value the shell had exported never reached curl
    private static readonly string[] Unexported =
    [
        "DISCORD_WEBHOOK_URL",
        "DISCORD_WEBHOOK_URL_BLOCKED",
        "DISCORD_WEBHOOK_URL_BLOCKED_ISSUE",
        "DISCORD_WEBHOOK_URL_BLOCKED_PR",
        "DISCORD_WEBHOOK_URL_AWAITING_APPROVAL",
        "DISCORD_WEBHOOK_URL_PERMISSIONS",
        "DISCORD_WEBHOOK_URL_SLOW_PULL",
        "KB_MCP_TOKEN",
        // the tool's run's mark, which oneshot removes before running anything
        "ORCHESTRATOR_RUN_EXEC",
    ];

    private readonly TextWriter _error;
    private readonly Func<string, string?> _getVariable;
    private readonly TimeProvider _time;

    // getVariable reads this process's environment, which is the one bash gave the tool; error takes what a command
    // prints on stderr
    public StartUpTools(Func<string, string?> getVariable, TextWriter error)
        : this(getVariable: getVariable, error: error, time: TimeProvider.System) { }

    public StartUpTools(Func<string, string?> getVariable, TextWriter error, TimeProvider time)
    {
        this._getVariable = getVariable;
        this._error = error;
        this._time = time;
    }

    public async ValueTask<ToolAnswer> ConfigAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        await using MemoryStream output = new();
        int status = await new ConfigCommandRunner(this._getVariable).RunAsync(
            args: arguments,
            output: output,
            error: this._error,
            cancellationToken: cancellationToken
        );

        return new(Status: status, Output: output.ToArray());
    }

    public async ValueTask<ToolAnswer> GitAsync(
        string repository,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        try
        {
            GitResult result = await new GitProcessRunner().ReadAsync(
                repository: repository,
                arguments: arguments,
                cancellationToken: cancellationToken
            );

            return new(Status: result.ExitCode, Output: result.Output);
        }
        catch (GitException)
        {
            return new(Status: NOT_FOUND, Output: ReadOnlyMemory<byte>.Empty);
        }
    }

    public ValueTask<int> StopSshAgentAsync(string socket, string user, CancellationToken cancellationToken)
    {
        return AgentCommandRunner
            .CreateDefault(rawArguments: static () => null)
            .RunAsync(
                args: [AgentCommandParser.Verb, "stop-ssh-agent", "--socket", socket, "--user", user],
                error: TextWriter.Null,
                cancellationToken: cancellationToken
            );
    }

    public string? Variable(string name)
    {
        return this._getVariable(name);
    }

    public async ValueTask<ToolAnswer> CommitsBehindAsync(string repository, CancellationToken cancellationToken)
    {
        await using MemoryStream output = new();
        GitCommandRunner runner = new(
            new GitQueries(
                new GitProcessRunner(
                    executable: "git",
                    workingDirectory: null,
                    environment: new Dictionary<string, string?>(StringComparer.Ordinal),
                    discardErrors: true
                )
            )
        );
        int status = await runner.RunAsync(
            args:
            [
                GitCommandParser.Verb,
                "commits-behind",
                "--repo",
                repository,
                "--ref",
                "HEAD",
                "--upstream",
                "origin/main",
            ],
            output: output,
            error: TextWriter.Null,
            cancellationToken: cancellationToken
        );

        return new(Status: status, Output: output.ToArray());
    }

    public async ValueTask<ToolAnswer> DiscordAsync(
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        CancellationToken cancellationToken
    )
    {
        string[] text = [.. arguments.Select(static argument => Encoding.UTF8.GetString(argument.Span))];
        await using StringWriter output = new();
        int status = await DiscordCommandRunner.RunAsync(
            args: text,
            input: static () => Stream.Null,
            rawArguments: () => arguments,
            output: output,
            error: this._error,
            cancellationToken: cancellationToken
        );

        return new(Status: status, Output: Encoding.UTF8.GetBytes(output.ToString()));
    }

    public async ValueTask<int> CurlAsync(
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        string? path,
        string? home,
        IReadOnlyList<EnvExport> exports,
        CancellationToken cancellationToken
    )
    {
        if (!OperatingSystem.IsLinux())
        {
            return NOT_FOUND;
        }

        IReadOnlyList<string>? directories = RequiredTools.Directories(path: path, home: home, refusal: out _);
        byte[]? curl = directories is null ? null : RequiredTools.Find(directories: directories, name: "curl");

        if (curl is null)
        {
            return NOT_FOUND;
        }

        // A process takes its arguments as text: one that is not UTF-8 (a webhook URL from .env) is not passed on
        if (arguments.Any(static argument => !Utf8.IsValid(argument.Span)))
        {
            return CANNOT_RUN;
        }

        ProcessStartInfo start = Start(curl: Encoding.UTF8.GetString(curl), arguments: arguments, exports: exports);

        try
        {
            using Process process = Process.Start(start) ?? throw new Win32Exception();
            await Task.WhenAll(
                process.StandardOutput.BaseStream.CopyToAsync(destination: Stream.Null, cancellationToken),
                process.StandardError.BaseStream.CopyToAsync(destination: Stream.Null, cancellationToken),
                process.WaitForExitAsync(cancellationToken)
            );

            return process.ExitCode;
        }
        catch (Win32Exception)
        {
            return CANNOT_RUN;
        }
    }

    public long Now()
    {
        return this._time.GetUtcNow().ToUnixTimeSeconds();
    }

    public bool IsRegularFile(string path)
    {
        return OperatingSystem.IsLinux() && UnixFiles.IsRegularFileFollowingLinks(path);
    }

    public byte[] ReadFirstLine(string path)
    {
        try
        {
            using FileStream stream = new(
                path: path,
                mode: FileMode.Open,
                access: FileAccess.Read,
                share: FileShare.ReadWrite
            );
            List<byte> line = [];
            byte[] buffer = new byte[READ_LIMIT];
            int read;

            while ((read = stream.Read(buffer)) > 0)
            {
                int end = Array.IndexOf(array: buffer, value: (byte)'\n', startIndex: 0, count: read);

                if (end >= 0)
                {
                    line.AddRange(buffer.AsSpan(start: 0, length: end));

                    return [.. line];
                }

                line.AddRange(buffer.AsSpan(start: 0, length: read));
            }

            return [.. line];
        }
        catch (IOException)
        {
            return [];
        }
        catch (UnauthorizedAccessException)
        {
            return [];
        }
    }

    public void Record(string directory, string path, ReadOnlyMemory<byte> content)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        _ = ShellSteps.MakeDirectoryParents(Encoding.UTF8.GetBytes(directory));
        _ = ShellSteps.Redirect(path: Encoding.UTF8.GetBytes(path), content: content.Span);
    }

    // curl as bash ran it: by the path it found, its stdout and stderr thrown away, stdin this process's own, and the
    // environment bash exported then, which names the command in "_"
    private static ProcessStartInfo Start(
        string curl,
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        IReadOnlyList<EnvExport> exports
    )
    {
        ProcessStartInfo start = new(curl)
        {
            UseShellExecute = false,
            RedirectStandardInput = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };

        foreach (ReadOnlyMemory<byte> argument in arguments)
        {
            start.ArgumentList.Add(Encoding.UTF8.GetString(argument.Span));
        }

        foreach (string name in Unexported)
        {
            start.Environment.Remove(name);
        }

        foreach (EnvExport export in exports)
        {
            start.Environment[export.Name] = Encoding.UTF8.GetString(export.Value.Span);
        }

        start.Environment["_"] = curl;

        return start;
    }
}
