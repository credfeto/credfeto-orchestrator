using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// Session's reads, writes and runs (slice 127 of 128 of #252): the tool's own commands, gh, podman's run through the
// tool, and gpg (each started directly since slice 130 of 141: no sh -c), each with the arguments and standard files
// bash gave it, in this process's environment (the one oneshot exported to it, the cfwf MCP URL assigned for the
// tool's reads). The tokens reach a child only on its stdin
[SupportedOSPlatform("linux")]
public sealed partial class SessionTools : ISessionTools
{
    private const string MCP_URL_VARIABLE = "ORCHESTRATOR_CFWF_MCP_URL";

    private readonly string _answer;
    private readonly string _command;
    private readonly string _mcpEndpoint;
    private readonly TimeProvider _time;

    public SessionTools(string answer, string command, string mcpEndpoint, TimeProvider time)
    {
        this._time = time;
        this._answer = answer;
        this._command = command;
        this._mcpEndpoint = mcpEndpoint;
    }

    public void Info(string message)
    {
        Write(
            descriptor: Terminal.OUTPUT,
            bytes: BashLog.InfoLine(message: Bytes(message), terminal: Terminal.Is(Terminal.OUTPUT))
        );
    }

    public void Warn(string message)
    {
        Write(
            descriptor: Terminal.ERROR,
            bytes: BashLog.WarnLine(message: Bytes(message), terminal: Terminal.Is(Terminal.ERROR))
        );
    }

    public void Success(string message)
    {
        string mark = Terminal.Is(Terminal.OUTPUT) ? "\n\u001b[32m\u2713\u001b[0m " : "\n\u2713 ";
        Write(descriptor: Terminal.OUTPUT, bytes: Bytes(mark + message + "\n"));
    }

    public void Note(string message)
    {
        Write(
            descriptor: Terminal.ERROR,
            bytes: BashLog.InfoLine(message: Bytes(message), terminal: Terminal.Is(Terminal.ERROR))
        );
    }

    public void Output(ReadOnlySpan<byte> text)
    {
        Write(descriptor: Terminal.OUTPUT, bytes: text.ToArray());
    }

    public void Error(ReadOnlySpan<byte> text)
    {
        Write(descriptor: Terminal.ERROR, bytes: text.ToArray());
    }

    public SessionOutput Tool(SessionRequest request, IReadOnlyList<string> arguments, string? input, bool quiet)
    {
        ShellErrors errors = quiet ? ShellErrors.Null : ShellErrors.Inherit;
        ShellIo io = input is null
            ? ShellIo.Of(input: ShellInput.Null, output: ShellOutput.Capture, errors: errors)
            : ShellIo.Piped(bytes: Bytes(input), output: ShellOutput.Capture, errors: errors);

        return Run(
            path: Bytes(request.Command),
            arguments: [request.Command, .. arguments],
            environment: WithMcp(request),
            io: io
        );
    }

    public int ToolRun(SessionRequest request, IReadOnlyList<string> arguments, bool toErrors)
    {
        ShellOutput output = toErrors ? ShellOutput.Capture : ShellOutput.Inherit;
        SessionOutput ran = Run(
            path: Bytes(request.Command),
            arguments: [request.Command, .. arguments],
            environment: WithMcp(request),
            io: ShellIo.Of(input: ShellInput.Null, output: output, errors: ShellErrors.Inherit)
        );

        if (toErrors)
        {
            this.Error(ran.Output.Span);
        }

        return ran.Status;
    }

    public int ToolRunWithInput(SessionRequest request, IReadOnlyList<string> arguments, string input)
    {
        return Run(
            path: Bytes(request.Command),
            arguments: [request.Command, .. arguments],
            environment: WithMcp(request),
            io: ShellIo.Piped(bytes: Bytes(input), output: ShellOutput.Inherit, errors: ShellErrors.Inherit)
        ).Status;
    }

    public int CreateSecret(SessionRequest request, string name, string secret)
    {
        return Run(
            path: Bytes(request.Command),
            arguments: [request.Command, "podman", "create-secret", "--name", name],
            environment: ProcessEnvironment.ReadOwn(),
            io: ShellIo.Piped(bytes: Bytes(secret), output: ShellOutput.Inherit, errors: ShellErrors.Inherit)
        ).Status;
    }

    public int RunContainer(
        SessionRequest request,
        IReadOnlyList<string> toolArguments,
        IReadOnlyList<string> podmanArguments,
        string outputFile,
        string errorFile
    )
    {
        StringBuilder arguments = new();

        foreach (string argument in podmanArguments)
        {
            _ = arguments.Append(argument).Append('\0');
        }

        // > output 2> errors, opened for the tool as the run starts it
        IReadOnlyList<ReadOnlyMemory<byte>> environment = ProcessEnvironment.ReadOwn();
        ShellIo piped = ShellIo.Piped(
            bytes: Bytes(arguments.ToString()),
            output: ShellOutput.Inherit,
            errors: ShellErrors.Inherit
        );
        ShellIo io = piped.WithFiles(output: outputFile, errors: errorFile);
        SessionOutput output = Run(
            path: Bytes(request.Command),
            arguments: [request.Command, "podman", "run-container", .. toolArguments],
            environment: environment,
            io: io
        );

        return output.Status;
    }

    public SessionOutput GitHub(IReadOnlyList<string> arguments, string? input)
    {
        string? errors = this.TemporaryFile(directory: string.Empty, suffix: ".stderr");
        ShellIo io = input is null
            ? ShellIo.Of(input: ShellInput.Null, output: ShellOutput.Capture, errors: ShellErrors.Null)
            : ShellIo.Piped(bytes: Bytes(input), output: ShellOutput.Capture, errors: ShellErrors.Null);
        IReadOnlyList<ReadOnlyMemory<byte>> environment = ChildEnvironment.WithTemporaryAssignment(
            environment: ProcessEnvironment.ReadOwn(),
            name: MCP_URL_VARIABLE,
            value: Bytes(this._mcpEndpoint)
        );
        ShellIo childIo = errors is null ? io : io.WithFiles(output: null, errors: errors);
        SessionOutput output = Run(
            path: Bytes(this._command),
            arguments: [this._command, "github-api", .. arguments],
            environment: environment,
            io: childIo
        );

        if (errors is null)
        {
            return output;
        }

        byte[] stderr = this.ReadFile(errors) ?? [];
        _ = this.Delete(errors);

        return output with
        {
            Errors = Encoding.UTF8.GetString(stderr),
        };
    }

    public SessionOutput Program(string name, IReadOnlyList<string> arguments, string? input)
    {
        byte[]? path = FindOnPath(name);

        if (path is null)
        {
            return SessionOutput.Of(status: RestRun.NotFound, output: string.Empty);
        }

        ShellIo io = input is null
            ? ShellIo.Of(input: ShellInput.Null, output: ShellOutput.Capture, errors: ShellErrors.Null)
            : ShellIo.Piped(bytes: Bytes(input), output: ShellOutput.Capture, errors: ShellErrors.Null);

        return Run(path: path, arguments: [name, .. arguments], environment: ProcessEnvironment.ReadOwn(), io: io);
    }

    // gpg --batch --no-tty --export <key> 2>/dev/null | GNUPGHOME=<home> gpg --batch --no-tty --import --quiet
    // 2>/dev/null: the export read, then given to the import; the status is the import's, as the pipeline's was
    public int CopyPublicKey(string key, string gnupgHome)
    {
        byte[]? gpg = FindOnPath("gpg");

        if (gpg is null)
        {
            return RestRun.NotFound;
        }

        IReadOnlyList<ReadOnlyMemory<byte>> ownEnvironment = ProcessEnvironment.ReadOwn();
        ShellIo exportIo = ShellIo.Of(input: ShellInput.Null, output: ShellOutput.Capture, errors: ShellErrors.Null);
        SessionOutput exported = Run(
            path: gpg,
            arguments: ["gpg", "--batch", "--no-tty", "--export", key],
            environment: ownEnvironment,
            io: exportIo
        );

        IReadOnlyList<ReadOnlyMemory<byte>> environment = ChildEnvironment.WithTemporaryAssignment(
            environment: ownEnvironment,
            name: "GNUPGHOME",
            value: Bytes(gnupgHome)
        );
        ShellIo io = ShellIo.Piped(bytes: exported.Output, output: ShellOutput.Inherit, errors: ShellErrors.Null);
        SessionOutput imported = Run(
            path: gpg,
            arguments: ["gpg", "--batch", "--no-tty", "--import", "--quiet"],
            environment: environment,
            io: io
        );

        return imported.Status;
    }

    public DateTimeOffset Now()
    {
        return this._time.GetLocalNow();
    }

    public ValueTask PauseAsync(int seconds, CancellationToken cancellationToken)
    {
        return LocalSteps.PauseAsync(seconds: seconds, timeProvider: this._time, cancellationToken: cancellationToken);
    }

    public void MarkStarted()
    {
        File.WriteAllBytes(path: this._answer, bytes: SessionAnswer.StartedBytes);
    }

    private static SessionOutput Run(
        ReadOnlySpan<byte> path,
        IReadOnlyList<string> arguments,
        IReadOnlyList<ReadOnlyMemory<byte>> environment,
        ShellIo io
    )
    {
        List<ReadOnlyMemory<byte>> words = [];

        foreach (string argument in arguments)
        {
            words.Add(Bytes(argument));
        }

        ChildOutput output = ChildProcess.Shell(
            path: path,
            arguments: words,
            environment: environment,
            blockedSignals: 0,
            io: io
        );

        return new(Status: output.Started ? output.Status : RestRun.NotFound, Output: output.Output);
    }

    private static IReadOnlyList<ReadOnlyMemory<byte>> WithMcp(SessionRequest request)
    {
        return ChildEnvironment.WithTemporaryAssignment(
            environment: ProcessEnvironment.ReadOwn(),
            name: MCP_URL_VARIABLE,
            value: Bytes(request.Text("CFWF_MCP_URL"))
        );
    }

    // The first executable regular file of that name in PATH's directories, an empty one being the current directory
    private static byte[]? FindOnPath(string name)
    {
        string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;

        return path.Length == 0
            ? null
            : path.Split(':')
                .Select(directory => Path.Combine(path1: directory.Length == 0 ? "." : directory, path2: name))
                .Where(candidate =>
                    File.Exists(candidate) && File.GetUnixFileMode(candidate).HasFlag(UnixFileMode.UserExecute)
                )
                .Select(Bytes)
                .FirstOrDefault();
    }

    private static void Write(int descriptor, byte[] bytes)
    {
        _ = PullRequestReadTools.WriteAll(descriptor: descriptor, bytes: bytes);
    }

    private static byte[] Bytes(string text)
    {
        return Encoding.UTF8.GetBytes(text);
    }
}
