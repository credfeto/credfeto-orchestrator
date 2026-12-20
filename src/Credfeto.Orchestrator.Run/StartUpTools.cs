using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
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

    private const string GIT = "git";

    private const int READ_LIMIT = 4096;

    // 128 + SIGABRT: how a process the runtime ends for an unhandled exception exits
    private const int ABORTED = 134;

    // S_IFMT and S_IFSOCK
    private const uint FILE_TYPE = 0xF000;

    private const uint SOCKET = 0xC000;

    private readonly Dictionary<string, ReadOnlyMemory<byte>> _assigned = [with(StringComparer.Ordinal)];
    private readonly Func<IReadOnlyList<ReadOnlyMemory<byte>>> _environment;
    private readonly TextWriter _error;
    private readonly Func<string, string?> _getVariable;
    private readonly TimeProvider _time;

    // getVariable reads this process's environment, which is the one bash gave the tool, and environment gives its
    // entries' bytes; error takes what a command prints on stderr
    public StartUpTools(
        Func<string, string?> getVariable,
        Func<IReadOnlyList<ReadOnlyMemory<byte>>> environment,
        TextWriter error
    )
        : this(getVariable: getVariable, environment: environment, error: error, time: TimeProvider.System) { }

    public StartUpTools(
        Func<string, string?> getVariable,
        Func<IReadOnlyList<ReadOnlyMemory<byte>>> environment,
        TextWriter error,
        TimeProvider time
    )
    {
        this._getVariable = getVariable;
        this._environment = environment;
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
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        if (!OperatingSystem.IsLinux())
        {
            return new(Status: NOT_FOUND, Output: ReadOnlyMemory<byte>.Empty);
        }

        byte[]? git = Find(values: values, name: GIT);

        try
        {
            GitResult result = await new SpawnGitRunner(
                path: git,
                environment: ChildEnvironment.For(
                    inherited: this.Inherited(),
                    settings: settings,
                    commandPath: git ?? []
                ),
                blockedSignals: values.BlockedSignals
            ).RunAsync(repository: repository, arguments: arguments, cancellationToken: cancellationToken);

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

    // As the tool bash ran answered: its git ran with the environment bash gave the tool, "_" naming the tool
    public async ValueTask<ToolAnswer> CommitsBehindAsync(
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        if (!OperatingSystem.IsLinux())
        {
            return new(Status: NOT_FOUND, Output: ReadOnlyMemory<byte>.Empty);
        }

        await using MemoryStream output = new();
        GitCommandRunner runner = new(
            new GitQueries(
                new SpawnGitRunner(
                    path: Find(values: values, name: GIT),
                    environment: ChildEnvironment.For(
                        inherited: this.Inherited(),
                        settings: settings,
                        commandPath: values.Command
                    ),
                    blockedSignals: values.BlockedSignals
                )
            )
        );
        int status = await runner.RunAsync(
            args:
            [
                GitCommandParser.Verb,
                "commits-behind",
                "--repo",
                values.CheckoutDirectory,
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

    public ValueTask<int> CommandAsync(ChildCommand command, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsLinux())
        {
            return ValueTask.FromResult(NOT_FOUND);
        }

        byte[]? found = Find(values: command.Values, name: command.Name);

        if (found is null)
        {
            return ValueTask.FromResult(NOT_FOUND);
        }

        IReadOnlyList<ReadOnlyMemory<byte>> environment = ChildEnvironment.For(
            inherited: this.Inherited(),
            settings: command.Settings,
            commandPath: found
        );

        return ValueTask.FromResult(
            ChildProcess.Run(
                path: found,
                arguments: [Encoding.ASCII.GetBytes(command.Name), .. command.Arguments],
                environment: environment,
                discardOutput: command.DiscardOutput,
                blockedSignals: command.Values.BlockedSignals
            )
        );
    }

    // The path bash runs for a command name, from PATH as it was when main ran it; null when nothing there is runnable
    [SupportedOSPlatform("linux")]
    private static byte[]? Find(StartUpValues values, string name)
    {
        IReadOnlyList<string>? directories = RequiredTools.Directories(
            path: values.Path,
            home: values.Home,
            refusal: out _
        );

        return directories is null ? null : RequiredTools.Find(directories: directories, name: name);
    }

    // In this process, as AgentCommandRunner answers when run: an exception it does not handle ends the process as
    // the runtime ends it (SIGABRT, 134)
    public async ValueTask<int> SshKeyStateAsync(ReadOnlyMemory<byte> socket, CancellationToken cancellationToken)
    {
        try
        {
            return await AgentCommandRunner
                .CreateDefault(rawArguments: () => [socket])
                .RunAsync(
                    args: [AgentCommandParser.Verb, "ssh-key-state", "--socket", Encoding.UTF8.GetString(socket.Span)],
                    error: TextWriter.Null,
                    cancellationToken: cancellationToken
                );
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return ABORTED;
        }
    }

    public bool IsSocket(ReadOnlyMemory<byte> path)
    {
        return OperatingSystem.IsLinux()
            && UnixFiles.StatusAt(directory: UnixFiles.WorkingDirectory, path: path.Span, follow: true, error: out _)
                is { } status
            && (status.Mode & FILE_TYPE) == SOCKET;
    }

    public uint EffectiveUserId()
    {
        return OperatingSystem.IsLinux() ? UnixFiles.EffectiveUser() : 0;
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

    public byte[]? ReadFile(ReadOnlySpan<byte> path)
    {
        try
        {
            return File.ReadAllBytes(Encoding.UTF8.GetString(path));
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public string? MakeDirectoryParents(ReadOnlySpan<byte> directory)
    {
        return OperatingSystem.IsLinux() ? ShellSteps.MakeDirectoryParents(directory) : "not Linux";
    }

    // A FIFO with no reader, which bash's > would wait on for ever, is a failure here (never so in a cgroup file system)
    public string? Redirect(ReadOnlySpan<byte> path, ReadOnlySpan<byte> content)
    {
        if (!OperatingSystem.IsLinux())
        {
            return "not Linux";
        }

        try
        {
            return ShellSteps.Redirect(path: path, content: content);
        }
        catch (StateRefusedException exception)
        {
            return exception.Message;
        }
    }

    public void Assign(string name, ReadOnlyMemory<byte> value)
    {
        this._assigned[name] = value;
    }

    // The environment bash gave the tool, with the exported variables main has assigned since holding their values
    private IReadOnlyList<ReadOnlyMemory<byte>> Inherited()
    {
        return ChildEnvironment.Assigned(inherited: this._environment(), assigned: this._assigned);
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
}
