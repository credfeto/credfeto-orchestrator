using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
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
// use, git and gpg as processes, the ssh-add preload in this process (SshKeyPreloader), webhooks posted in this process
// (WebhookSender), so each answers exactly as the tool or the command run from bash answered
public sealed class StartUpTools : IStartUpTools
{
    // bash's status for a command it could not find
    private const int NOT_FOUND = 127;

    private const string GIT = "git";

    private const string MCP_URL_VARIABLE = "ORCHESTRATOR_CFWF_MCP_URL";

    private const int READ_LIMIT = 4096;

    // O_RDONLY | O_CLOEXEC
    private const int READ_CLOSE_ON_EXEC = 0x80000;

    // EINTR
    private const int INTERRUPTED = 4;

    // bash's status for a command whose redirection failed
    private const int REDIRECTION_FAILED = 1;

    // 128 + SIGABRT: how a process the runtime ends for an unhandled exception exits
    private const int ABORTED = 134;

    // S_IFMT and S_IFSOCK
    private const uint FILE_TYPE = 0xF000;

    private const uint SOCKET = 0xC000;

    // ENOTSUP, for a platform the calls are not made on
    private const int NOT_SUPPORTED = 95;

    // fcntl's F_DUPFD, F_DUPFD_CLOEXEC and F_GETFD, and FD_CLOEXEC
    private const int DUPLICATE_FROM = 0;

    private const int DUPLICATE_FROM_CLOSE_ON_EXEC = 1030;

    private const int GET_DESCRIPTOR_FLAGS = 1;

    private const int SET_DESCRIPTOR_FLAGS = 2;

    private const int CLOSE_ON_EXEC_FLAG = 1;

    // O_WRONLY | O_CREAT | O_TRUNC, and O_CLOEXEC until the descriptor is placed (dup2 and F_DUPFD clear it)
    private const int WRITE_TRUNCATE = 0x1 | 0x40 | 0x200 | 0x80000;

    private const int NEW_FILE_MODE = 0x1B6;

    // LOCK_EX | LOCK_NB
    private const int LOCK_EXCLUSIVE_NOW = 2 | 4;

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

    // How many bytes a new here-string pipe holds, given its write end: null for the kernel's F_GETPIPE_SZ
    // (HereString); a test sets it to decide pipe or file whatever the host's pipe limits
    public Func<int, int>? PipeCapacity { get; init; }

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

    public ValueTask<int> PostWebhookAsync(
        ReadOnlyMemory<byte> payload,
        ReadOnlyMemory<byte> url,
        CancellationToken cancellationToken
    )
    {
        return WebhookSender.PostAsync(payload: payload, url: url, cancellationToken: cancellationToken);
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

        ReadOnlyMemory<byte>[] arguments = [Encoding.ASCII.GetBytes(command.Name), .. command.Arguments];

        return ValueTask.FromResult(
            command.AsIs
                ? ChildProcess.RunAsIs(
                    path: found,
                    arguments: arguments,
                    environment: environment,
                    blockedSignals: command.Values.BlockedSignals
                )
                : ChildProcess.Run(
                    path: found,
                    arguments: arguments,
                    environment: environment,
                    discardOutput: command.DiscardOutput,
                    blockedSignals: command.Values.BlockedSignals,
                    input: command.Input
                )
        );
    }

    public async ValueTask<ToolAnswer> ToolReadAsync(
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        StartUpValues values,
        EnvSettings settings,
        CancellationToken cancellationToken
    )
    {
        if (!OperatingSystem.IsLinux())
        {
            return new(Status: NOT_FOUND, Output: ReadOnlyMemory<byte>.Empty);
        }

        // bash runs a command name holding a "/" as it is, else the first it finds in PATH
        byte[]? found = values.Command.Span.Contains((byte)'/')
            ? values.Command.ToArray()
            : Find(values: values, name: Encoding.UTF8.GetString(values.Command.Span));

        if (found is null)
        {
            return new(Status: NOT_FOUND, Output: ReadOnlyMemory<byte>.Empty);
        }

        IReadOnlyList<ReadOnlyMemory<byte>> environment = ChildEnvironment.WithTemporaryAssignment(
            environment: ChildEnvironment.For(inherited: this.Inherited(), settings: settings, commandPath: found),
            name: MCP_URL_VARIABLE,
            value: values.McpUrl.Span
        );

        // What this process printed goes out before what the command prints
        await this._error.FlushAsync(cancellationToken);
        ChildOutput output = ChildProcess.Read(
            path: found,
            arguments: [values.Command, .. arguments],
            environment: environment,
            blockedSignals: values.BlockedSignals
        );

        return new(Status: output.Status, Output: output.Output);
    }

    public async ValueTask<int> ToolToFileAsync(
        IReadOnlyList<ReadOnlyMemory<byte>> arguments,
        StartUpValues values,
        EnvSettings settings,
        ReadOnlyMemory<byte> path,
        CancellationToken cancellationToken
    )
    {
        if (!OperatingSystem.IsLinux())
        {
            return NOT_FOUND;
        }

        // bash opens the redirection's file before it looks for the command; a file it cannot open runs nothing
        int output = UnixFiles.OpenAt(
            directory: UnixFiles.WorkingDirectory,
            path: path.Span,
            flags: WRITE_TRUNCATE,
            mode: NEW_FILE_MODE,
            error: out _
        );

        if (output < 0)
        {
            return REDIRECTION_FAILED;
        }

        try
        {
            byte[]? found = values.Command.Span.Contains((byte)'/')
                ? values.Command.ToArray()
                : Find(values: values, name: Encoding.UTF8.GetString(values.Command.Span));

            if (found is null)
            {
                return NOT_FOUND;
            }

            IReadOnlyList<ReadOnlyMemory<byte>> environment = ChildEnvironment.WithTemporaryAssignment(
                environment: ChildEnvironment.For(inherited: this.Inherited(), settings: settings, commandPath: found),
                name: MCP_URL_VARIABLE,
                value: values.McpUrl.Span
            );

            await this._error.FlushAsync(cancellationToken);

            return ChildProcess.RunToOutput(
                path: found,
                arguments: [values.Command, .. arguments],
                environment: environment,
                blockedSignals: values.BlockedSignals,
                output: output
            );
        }
        finally
        {
            _ = NativeMethods.Close(output);
        }
    }

    public byte[]? ReadAll(ReadOnlySpan<byte> path)
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        int input = UnixFiles.OpenAt(
            directory: UnixFiles.WorkingDirectory,
            path: path,
            flags: READ_CLOSE_ON_EXEC,
            mode: 0,
            error: out _
        );

        if (input < 0)
        {
            return null;
        }

        try
        {
            using MemoryStream content = new();
            byte[] buffer = new byte[READ_LIMIT];

            while (true)
            {
                nint read = NativeMethods.Read(descriptor: input, buffer: buffer, count: buffer.Length);

                if (read > 0)
                {
                    content.Write(buffer: buffer, offset: 0, count: (int)read);

                    continue;
                }

                if (read < 0 && Marshal.GetLastPInvokeError() == INTERRUPTED)
                {
                    continue;
                }

                return read == 0 ? content.ToArray() : null;
            }
        }
        finally
        {
            _ = NativeMethods.Close(input);
        }
    }

    public int OpenForHandBack(ReadOnlySpan<byte> path)
    {
        if (!OperatingSystem.IsLinux())
        {
            return -1;
        }

        int opened = UnixFiles.OpenAt(
            directory: UnixFiles.WorkingDirectory,
            path: path,
            flags: READ_CLOSE_ON_EXEC,
            mode: 0,
            error: out _
        );

        if (opened < 0)
        {
            return -1;
        }

        // close-on-exec until KeepAcrossExec: the commands the tool runs before it hands the tick back never get it
        int placed = NativeMethods.Control(
            descriptor: opened,
            command: DUPLICATE_FROM_CLOSE_ON_EXEC,
            argument: RunLock.FirstVariableDescriptor
        );
        _ = NativeMethods.Close(opened);

        return placed;
    }

    public bool KeepAcrossExec(int descriptor)
    {
        return OperatingSystem.IsLinux()
            && NativeMethods.Control(descriptor: descriptor, command: SET_DESCRIPTOR_FLAGS, argument: 0) == 0;
    }

    public int OpenHereString(ReadOnlySpan<byte> content, EnvSettings settings)
    {
        if (!OperatingSystem.IsLinux())
        {
            return -1;
        }

        IReadOnlyList<ReadOnlyMemory<byte>> environment = ChildEnvironment.For(
            inherited: this.Inherited(),
            settings: settings,
            commandPath: Array.Empty<byte>()
        );

        return HereString.Open(
            content: content,
            temporaryDirectory: HereString.TemporaryDirectory(environment),
            pipeCapacity: this.PipeCapacity ?? HereString.PipeCapacity
        );
    }

    public byte[]? ReadHereStringLine(int descriptor)
    {
        return OperatingSystem.IsLinux() ? HereString.ReadLine(descriptor) : null;
    }

    public void CloseHereString(int descriptor)
    {
        if (OperatingSystem.IsLinux())
        {
            _ = NativeMethods.Close(descriptor);
        }
    }

    public ReadOnlyMemory<byte>? VariableBytes(string name)
    {
        byte[] prefix = Encoding.ASCII.GetBytes(name + "=");
        // bash keeps the last of a name given twice
        ReadOnlyMemory<byte>? value = null;

        foreach (ReadOnlyMemory<byte> entry in this.Inherited())
        {
            if (entry.Span.StartsWith(prefix))
            {
                value = entry[prefix.Length..];
            }
        }

        return value;
    }

    public bool Matches(ReadOnlySpan<byte> pattern, ReadOnlySpan<byte> text)
    {
        return OperatingSystem.IsLinux() && ShellRegex.Matches(pattern: pattern, text: text);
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

    // In this process, as ssh-add -q preloaded the default keys: an exception the preload does not handle is the
    // status an aborted process gives
    public async ValueTask<int> PreloadSshKeysAsync(EnvSettings settings, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsLinux())
        {
            return NOT_FOUND;
        }

        IReadOnlyList<ReadOnlyMemory<byte>> environment = ChildEnvironment.For(
            inherited: this.Inherited(),
            settings: settings,
            commandPath: ReadOnlyMemory<byte>.Empty
        );

        ReadOnlyMemory<byte> socket = Variable(environment: environment, name: "SSH_AUTH_SOCK"u8)
            ?? ReadOnlyMemory<byte>.Empty;
        ReadOnlyMemory<byte> provider = Variable(environment: environment, name: "SSH_SK_PROVIDER"u8)
            ?? "internal"u8.ToArray();

        try
        {
            SshKeyPreloader preloader = new(new UnixSshKeyFiles(this._time));

            return await preloader.PreloadAsync(
                socket: socket,
                provider: provider,
                cancellationToken: cancellationToken
            );
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return ABORTED;
        }
    }

    // getenv: the value of the first entry with the name
    private static ReadOnlyMemory<byte>? Variable(
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ReadOnlySpan<byte> name
    )
    {
        foreach (ReadOnlyMemory<byte> entry in environment)
        {
            ReadOnlySpan<byte> span = entry.Span;

            if (span.Length > name.Length && span[name.Length] == (byte)'=' && span.StartsWith(name))
            {
                return entry[(name.Length + 1)..];
            }
        }

        return null;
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

    public ValueTask PauseAsync(int seconds, CancellationToken cancellationToken)
    {
        return OperatingSystem.IsLinux()
            ? LocalSteps.PauseAsync(seconds: seconds, timeProvider: this._time, cancellationToken: cancellationToken)
            : ValueTask.CompletedTask;
    }

    public string? Touch(ReadOnlySpan<byte> path)
    {
        return OperatingSystem.IsLinux() ? ShellSteps.Touch(path) : "not Linux";
    }

    public byte[]? MakeTemporaryFile()
    {
        return OperatingSystem.IsLinux()
            ? LocalSteps.MakeTemporaryFile(environment: ProcessEnvironment.ReadOwn(), suffix: string.Empty)
            : null;
    }

    public void Remove(ReadOnlySpan<byte> path)
    {
        if (OperatingSystem.IsLinux())
        {
            _ = LocalSteps.Remove(path);
        }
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

    public async ValueTask<ToolAnswer> StateAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        await using MemoryStream output = new();
        int status = await new StateCommandRunner(
            queries: new StateQueries(this._time),
            input: static () => Stream.Null,
            environment: this._getVariable
        ).RunAsync(args: arguments, output: output, error: this._error, cancellationToken: cancellationToken);

        return new(Status: status, Output: output.ToArray());
    }

    public MakeDirectoryFailure? MakeDirectoryParentsFailure(ReadOnlySpan<byte> directory)
    {
        return OperatingSystem.IsLinux()
            ? ShellSteps.MakeDirectoryParentsFailure(directory)
            : new(Path: directory.ToArray(), Shown: directory.ToArray(), Error: NOT_SUPPORTED, Stat: false);
    }

    public DescriptorUse Descriptor(int descriptor)
    {
        if (!OperatingSystem.IsLinux())
        {
            return DescriptorUse.CLOSED;
        }

        int flags = NativeMethods.Control(descriptor: descriptor, command: GET_DESCRIPTOR_FLAGS, argument: 0);

        if (flags < 0)
        {
            return DescriptorUse.CLOSED;
        }

        return (flags & CLOSE_ON_EXEC_FLAG) == 0 ? DescriptorUse.INHERITED : DescriptorUse.RUNTIME;
    }

    public int OpenForWriting(ReadOnlySpan<byte> path, int? at, out int error)
    {
        if (!OperatingSystem.IsLinux())
        {
            error = NOT_SUPPORTED;

            return -1;
        }

        int opened = UnixFiles.OpenAt(
            directory: UnixFiles.WorkingDirectory,
            path: path,
            flags: WRITE_TRUNCATE,
            mode: NEW_FILE_MODE,
            error: out error
        );

        if (opened < 0)
        {
            return -1;
        }

        if (at == opened)
        {
            // Opened where it goes: dup2 would leave close-on-exec set
            return NativeMethods.Control(descriptor: opened, command: SET_DESCRIPTOR_FLAGS, argument: 0) == 0
                ? opened
                : Failed(descriptor: opened, error: out error);
        }

        int placed = at is { } target
            ? NativeMethods.Duplicate(descriptor: opened, target: target)
            : NativeMethods.Control(
                descriptor: opened,
                command: DUPLICATE_FROM,
                argument: RunLock.FirstVariableDescriptor
            );
        error = placed < 0 ? Marshal.GetLastPInvokeError() : 0;

        if (placed != opened)
        {
            _ = NativeMethods.Close(opened);
        }

        return placed;
    }

    // Closes a descriptor that could not be placed: -1, with the errno
    [SupportedOSPlatform("linux")]
    private static int Failed(int descriptor, out int error)
    {
        error = Marshal.GetLastPInvokeError();
        _ = NativeMethods.Close(descriptor);

        return -1;
    }

    public int LockExclusive(int descriptor)
    {
        if (!OperatingSystem.IsLinux())
        {
            return NOT_SUPPORTED;
        }

        return NativeMethods.Lock(descriptor: descriptor, operation: LOCK_EXCLUSIVE_NOW) == 0
            ? 0
            : Marshal.GetLastPInvokeError();
    }

    public void CloseDescriptor(int descriptor)
    {
        if (OperatingSystem.IsLinux())
        {
            _ = NativeMethods.Close(descriptor);
        }
    }

    public IReadOnlyList<string>? Entries(string directory)
    {
        try
        {
            return [.. new DirectoryInfo(directory).EnumerateFileSystemInfos().Select(static entry => entry.Name)];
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

    public bool IsDirectory(string path)
    {
        return OperatingSystem.IsLinux()
            && UnixFiles.StatusAt(
                directory: UnixFiles.WorkingDirectory,
                path: Encoding.UTF8.GetBytes(path),
                follow: true,
                error: out _
            )
                is { IsDirectory: true };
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
