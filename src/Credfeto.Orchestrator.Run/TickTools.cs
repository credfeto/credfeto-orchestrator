using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// ITickTools for the run (slice 128 of 128 of #252): the tool (in this process when it is this process's own
// executable, slice 133 of 142), gh and git run as children, webhooks posted in this process (WebhookSender) with this
// process's environment (ChildProcess), the log lines through IBashLog, the files through System.IO. The container
// run's output (stdout and stderr together, as bash's 2>&1 into the log) is collected and appended to the log once it
// ends
[SupportedOSPlatform("linux")]
public sealed class TickTools : ITickTools
{
    private const int NOT_FOUND = 127;

    // st_mode's file type bits, and a socket's
    private const uint FILE_TYPE = 0xF000;

    private const uint SOCKET = 0xC000;

    private const string MCP_URL_VARIABLE = "ORCHESTRATOR_CFWF_MCP_URL";

    private readonly IBashLog _log;
    private readonly ISelfTool? _self;
    private readonly TickSettings _settings;
    private readonly TimeProvider _time;

    public TickTools(TickSettings settings, IBashLog log, TimeProvider time)
        : this(settings: settings, log: log, time: time, self: null) { }

    // self runs the tool's own commands in this process when the tool is this process's executable (slice 133 of 142)
    public TickTools(TickSettings settings, IBashLog log, TimeProvider time, ISelfTool? self)
    {
        this._settings = settings;
        this._log = log;
        this._time = time;
        this._self = self;
    }

    public long Now()
    {
        return this._time.GetUtcNow().ToUnixTimeSeconds();
    }

    public string? Variable(string name)
    {
        return Environment.GetEnvironmentVariable(name);
    }

    public ValueTask InfoAsync(string message, CancellationToken cancellationToken)
    {
        return this._log.InfoAsync(message: Encoding.UTF8.GetBytes(message), cancellationToken: cancellationToken);
    }

    public ValueTask WarnAsync(string message, CancellationToken cancellationToken)
    {
        return this._log.WarnAsync(message: Encoding.UTF8.GetBytes(message), cancellationToken: cancellationToken);
    }

    public ValueTask DieTextAsync(string message, CancellationToken cancellationToken)
    {
        return this._log.DieAsync(message: Encoding.UTF8.GetBytes(message), cancellationToken: cancellationToken);
    }

    public async ValueTask PauseAsync(int seconds, CancellationToken cancellationToken)
    {
        await Task.Delay(
            delay: TimeSpan.FromSeconds(seconds),
            timeProvider: this._time,
            cancellationToken: cancellationToken
        );
    }

    public async ValueTask<TickToolOutput> ToolAsync(TickToolCall call, CancellationToken cancellationToken)
    {
        string? tool = this.Tool();

        if (tool is null)
        {
            return new(Status: NOT_FOUND, Output: string.Empty);
        }

        IReadOnlyList<ReadOnlyMemory<byte>> arguments = Words([tool, .. call.Arguments]);
        IReadOnlyList<ReadOnlyMemory<byte>> environment = call.WithMcp
            ? ChildEnvironment.WithTemporaryAssignment(
                environment: ProcessEnvironment.ReadOwn(),
                name: MCP_URL_VARIABLE,
                value: Encoding.UTF8.GetBytes(this._settings.OrchestratorCfwfMcpEndpoint)
            )
            : ProcessEnvironment.ReadOwn();

        if (this.InProcess(tool: tool, arguments: call.Arguments) is { } self)
        {
            ChildOutput own = await OwnAsync(self: self, call: call, environment: environment, cancellationToken);

            return Answer(own);
        }

        byte[] path = Encoding.UTF8.GetBytes(tool);
        ChildOutput output = (call.Input, call.Quiet) switch
        {
            (null, true) => ChildProcess.ReadQuietly(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: 0
            ),
            (null, false) => ChildProcess.Read(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: 0
            ),
            (_, true) => ChildProcess.ReadFromInputQuietly(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: 0,
                input: Encoding.UTF8.GetBytes(call.Input)
            ),
            _ => ChildProcess.ReadFromInput(
                path: path,
                arguments: arguments,
                environment: environment,
                blockedSignals: 0,
                input: Encoding.UTF8.GetBytes(call.Input)
            ),
        };

        return Answer(output);
    }

    public async ValueTask<int> ToolToFileAsync(
        IReadOnlyList<string> arguments,
        ReadOnlyMemory<byte> input,
        string outputPath,
        CancellationToken cancellationToken
    )
    {
        string? tool = this.Tool();

        if (tool is null)
        {
            return NOT_FOUND;
        }

        ChildOutput output = await this.ToFileOutputAsync(
            tool: tool,
            arguments: arguments,
            input: input,
            cancellationToken: cancellationToken
        );

        try
        {
            await using FileStream log = new(path: outputPath, mode: FileMode.Append, access: FileAccess.Write);
            await log.WriteAsync(buffer: output.Output, cancellationToken: cancellationToken);
        }
        catch (IOException)
        {
            // The log is only read for its start marker and summary: a log that could not be written reads as a
            // pre-check that did not start
        }
        catch (UnauthorizedAccessException)
        {
            // As above
        }

        return output.Status;
    }

    public ValueTask<TickToolOutput> CommandAsync(
        string program,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        string? path = Find(program);

        if (path is null)
        {
            return ValueTask.FromResult(new TickToolOutput(Status: NOT_FOUND, Output: string.Empty));
        }

        ChildOutput output = ChildProcess.ReadQuietly(
            path: Encoding.UTF8.GetBytes(path),
            arguments: Words([program, .. arguments]),
            environment: ProcessEnvironment.ReadOwn(),
            blockedSignals: 0
        );

        return ValueTask.FromResult(Answer(output));
    }

    public async ValueTask<bool> PostAsync(string payload, string url, CancellationToken cancellationToken)
    {
        int status = await WebhookSender.PostAsync(
            payload: Encoding.UTF8.GetBytes(payload),
            url: Encoding.UTF8.GetBytes(url),
            cancellationToken: cancellationToken
        );

        return status == WebhookSender.POSTED;
    }

    public bool IsFile(string path)
    {
        return File.Exists(path);
    }

    public bool IsDirectory(string path)
    {
        return Directory.Exists(path);
    }

    public bool IsSocket(string path)
    {
        return OperatingSystem.IsLinux()
            && UnixFiles.StatusAt(
                directory: UnixFiles.WorkingDirectory,
                path: Encoding.UTF8.GetBytes(path),
                follow: true,
                error: out _
            )
                is { } status
            && (status.Mode & FILE_TYPE) == SOCKET;
    }

    public bool Exists(string path)
    {
        return OperatingSystem.IsLinux()
            && UnixFiles.StatusAt(
                directory: UnixFiles.WorkingDirectory,
                path: Encoding.UTF8.GetBytes(path),
                follow: true,
                error: out _
            )
                is not null;
    }

    public IReadOnlyList<string>? Files(string root)
    {
        try
        {
            List<string> files = [];
            Collect(root: root, directory: root, files: files);

            return files;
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

    public bool DeleteTree(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path: path, recursive: true);
            }

            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public string? ReadText(string path)
    {
        try
        {
            return File.ReadAllText(path);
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

    public bool WriteText(string path, string content)
    {
        try
        {
            string? directory = Path.GetDirectoryName(path);

            if (!string.IsNullOrEmpty(directory))
            {
                _ = Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path: path, contents: content);

            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public bool Delete(string path)
    {
        try
        {
            File.Delete(path);

            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public bool Move(string source, string destination)
    {
        try
        {
            File.Move(sourceFileName: source, destFileName: destination, overwrite: true);

            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    // A tool call to a log: in this process, or as a child, its stderr with its stdout (2>&1) either way
    private ValueTask<ChildOutput> ToFileOutputAsync(
        string tool,
        IReadOnlyList<string> arguments,
        ReadOnlyMemory<byte> input,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<ReadOnlyMemory<byte>> environment = ProcessEnvironment.ReadOwn();

        if (this.InProcess(tool: tool, arguments: arguments) is { } self)
        {
            return SelfToolRun.RunAsync(
                self: self,
                arguments: arguments,
                environment: environment,
                input: input,
                errors: SelfToolErrors.Output,
                ownError: Console.Error,
                cancellationToken: cancellationToken
            );
        }

        byte[] path = Encoding.UTF8.GetBytes(tool);
        IReadOnlyList<ReadOnlyMemory<byte>> words = Words([tool, .. arguments]);
        ShellIo io = ShellIo.Piped(bytes: input, output: ShellOutput.Capture, errors: ShellErrors.Output);

        ChildOutput output = ChildProcess.Shell(
            path: path,
            arguments: words,
            environment: environment,
            blockedSignals: 0,
            io: io
        );

        return ValueTask.FromResult(output);
    }

    // A tool call run in this process: stdin the call's input (else empty, as /dev/null), stderr discarded when quiet
    private static ValueTask<ChildOutput> OwnAsync(
        ISelfTool self,
        TickToolCall call,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        CancellationToken cancellationToken
    )
    {
        string text = call.Input ?? string.Empty;
        byte[] input = Encoding.UTF8.GetBytes(text);
        SelfToolErrors errors = call.Quiet ? SelfToolErrors.Discarded : SelfToolErrors.Own;

        return SelfToolRun.RunAsync(
            self: self,
            arguments: call.Arguments,
            environment: environment,
            input: input,
            errors: errors,
            ownError: Console.Error,
            cancellationToken: cancellationToken
        );
    }

    // The tool's own commands for a command run in this process: only when the tool is this process's executable and
    // the command starts no process of its own
    private ISelfTool? InProcess(string tool, IReadOnlyList<string> arguments)
    {
        return this._self is { } self && self.Runs(arguments) && SelfToolRun.IsOwnExecutable(tool) ? self : null;
    }

    // ORCHESTRATOR_CMD as bash found it: a path when it holds a "/", else the first match in PATH; this process when
    // it is not set
    private string? Tool()
    {
        string command = this._settings.OrchestratorCmd;

        return command.Length == 0 ? Environment.ProcessPath : Find(command);
    }

    private static string? Find(string program)
    {
        if (program.Contains('/', StringComparison.Ordinal))
        {
            return File.Exists(program) ? program : null;
        }

        string[] directories = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(':');

        return directories
            .Select(directory => Path.Combine(path1: directory.Length == 0 ? "." : directory, path2: program))
            .FirstOrDefault(File.Exists);
    }

    private static void Collect(string root, string directory, List<string> files)
    {
        foreach (string file in Directory.EnumerateFiles(directory))
        {
            files.Add(Path.GetRelativePath(relativeTo: root, path: file));
        }

        IEnumerable<string> children = Directory
            .EnumerateDirectories(directory)
            .Where(static child =>
                !StringComparer.Ordinal.Equals(x: Path.GetFileName(child), y: ".git")
                && new DirectoryInfo(child).LinkTarget is null
            );

        foreach (string child in children)
        {
            Collect(root: root, directory: child, files: files);
        }
    }

    private static TickToolOutput Answer(ChildOutput output)
    {
        return new(Status: output.Status, Output: Encoding.UTF8.GetString(output.Output.Span));
    }

    private static IReadOnlyList<ReadOnlyMemory<byte>> Words(IEnumerable<string> words)
    {
        return [.. words.Select(static word => (ReadOnlyMemory<byte>)Encoding.UTF8.GetBytes(word))];
    }
}
