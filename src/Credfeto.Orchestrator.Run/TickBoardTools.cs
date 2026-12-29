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

// TickWorkflowBoard's tools as the run gives them (slice 128 of 128 of #252): the log lines, the tool's github-api and the shell's
// temporary stderr file through SessionTools, the tool's own reads as WorkTools runs them (the cfwf MCP URL assigned),
// the project cache read in process, the files and curl
[SupportedOSPlatform("linux")]
public sealed class TickBoardTools : ITickBoardTools
{
    private const string MCP_URL_VARIABLE = "ORCHESTRATOR_CFWF_MCP_URL";

    private const int NOT_FOUND = 127;

    private readonly SessionTools _session;
    private readonly TickSettings _settings;

    public TickBoardTools(TickSettings settings, TimeProvider time)
    {
        this._settings = settings;
        this._session = new(
            answer: string.Empty,
            command: settings.OrchestratorCmd,
            mcpEndpoint: settings.OrchestratorCfwfMcpEndpoint,
            time: time
        );
    }

    public void Info(string message)
    {
        this._session.Info(message);
    }

    public void Warn(string message)
    {
        this._session.Warn(message);
    }

    public long Now()
    {
        return TimeProvider.System.GetUtcNow().ToUnixTimeSeconds();
    }

    public SessionOutput GitHub(IReadOnlyList<string> arguments, string? input)
    {
        return this._session.GitHub(arguments: arguments, input: input);
    }

    public SessionOutput Tool(IReadOnlyList<string> arguments)
    {
        string command = this._settings.OrchestratorCmd;
        ChildOutput output = ChildProcess.Read(
            path: Bytes(command),
            arguments: Words([command, .. arguments]),
            environment: ChildEnvironment.WithTemporaryAssignment(
                environment: ProcessEnvironment.ReadOwn(),
                name: MCP_URL_VARIABLE,
                value: Bytes(this._settings.OrchestratorCfwfMcpEndpoint)
            ),
            blockedSignals: 0
        );

        return new(Status: output.Started ? output.Status : NOT_FOUND, Output: output.Output);
    }

    public async ValueTask<StateResult> LoadProjectCacheAsync(
        string sessionDirectory,
        string repository,
        string cacheVersion,
        long ttl,
        long now,
        CancellationToken cancellationToken
    )
    {
        try
        {
            return await ProjectCache.LoadAsync(
                sessionDirectory: sessionDirectory,
                repository: repository,
                cacheVersion: cacheVersion,
                ttl: ttl,
                now: now,
                cancellationToken: cancellationToken
            );
        }
        catch (StateRefusedException exception)
        {
            return new(Output: ReadOnlyMemory<byte>.Empty, ExitCode: 3, Warning: exception.Message);
        }
    }

    public string? ReadFile(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path: path, encoding: Encoding.UTF8) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public bool WriteFile(string directory, string path, string content)
    {
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(path: path, contents: content, encoding: new UTF8Encoding(false));

            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void RemoveFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A file that cannot be deleted is left, as bash ignored the failure
        }
    }

    public async ValueTask PauseAsync(int seconds, CancellationToken cancellationToken)
    {
        await Task.Delay(delay: TimeSpan.FromSeconds(seconds), cancellationToken: cancellationToken);
    }

    public int PostWebhook(string url, string payload)
    {
        byte[]? curl = FindOnPath("curl");

        return curl is null
            ? NOT_FOUND
            : ChildProcess.Run(
                path: curl,
                arguments: Words([
                    "curl",
                    "--silent",
                    "--fail",
                    "--max-time",
                    "5",
                    "-H",
                    "Content-Type: application/json",
                    "-d",
                    payload,
                    url,
                ]),
                environment: ProcessEnvironment.ReadOwn(),
                discardOutput: true,
                blockedSignals: 0
            );
    }

    private static byte[]? FindOnPath(string name)
    {
        string search = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        string[] directories = search.Length == 0 ? [] : search.Split(':');
        string? found = directories
            .Select(directory => Path.Combine(path1: directory.Length == 0 ? "." : directory, path2: name))
            .FirstOrDefault(IsExecutable);

        return found is null ? null : Bytes(found);
    }

    private static bool IsExecutable(string candidate)
    {
        return File.Exists(candidate) && File.GetUnixFileMode(candidate).HasFlag(UnixFileMode.UserExecute);
    }

    private static List<ReadOnlyMemory<byte>> Words(IReadOnlyList<string> words)
    {
        return [.. words.Select(static word => (ReadOnlyMemory<byte>)Bytes(word))];
    }

    private static byte[] Bytes(string text)
    {
        return Encoding.UTF8.GetBytes(text);
    }
}
