using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Config;
using Credfeto.Orchestrator.Fingerprints;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// The tick's steps in this process (slice 128 of 128 of #252): run pr-path, issue-path, the Work block's steps and
// run session decided by the classes those commands use, each given the request bash sent and giving the answer bash
// read, and the commands main's glue ran (git, the tool's predicate, state and podman commands) as processes, in this
// process's environment as the tick set it (ProcessEnvironment)
[SupportedOSPlatform("linux")]
public sealed class TickSteps : ITickSteps
{
    private readonly Func<CancellationToken, ValueTask<string>> _resolveLogin;
    private readonly TimeProvider _time;

    // resolveLogin is resolve_gh_me (the start-up's GitHub login lookup); time is the clock the steps' retry delays
    // wait on
    public TickSteps(Func<CancellationToken, ValueTask<string>> resolveLogin, TimeProvider time)
    {
        this._resolveLogin = resolveLogin;
        this._time = time;
    }

    public async ValueTask<IReadOnlyList<string>?> PullRequestPathAnswerAsync(
        IReadOnlyList<string> request,
        CancellationToken cancellationToken
    )
    {
        PullRequestPathRequest? read = PullRequestPathRequest.Read(Bytes(request));

        if (read is null)
        {
            return null;
        }

        PullRequestPath path = new(new PullRequestPathSteps(this._time));
        PullRequestPathDecision decision = await path.DecideAsync(request: read, cancellationToken: cancellationToken);

        return Fields(decision.Answer());
    }

    public async ValueTask<IReadOnlyList<string>?> IssuePathAnswerAsync(
        IReadOnlyList<string> request,
        CancellationToken cancellationToken
    )
    {
        IssueEntryRequest? read = IssueEntryRequest.Read(Bytes(request));

        if (read is null)
        {
            return null;
        }

        IssuePath path = new(tools: new IssuePathTools(this._time), fingerprints: new FingerprintCalculator());

        return Fields(IssuePath.Answer(await path.EnterAsync(entry: read, cancellationToken: cancellationToken)));
    }

    public async ValueTask<IReadOnlyList<string>?> WorkStepAnswerAsync(
        string step,
        IReadOnlyList<string> records,
        CancellationToken cancellationToken
    )
    {
        WorkRecords? read = WorkRecords.Read(Bytes(records));
        WorkAnswer? answer = read is null
            ? null
            : await WorkCommand.AnswerAsync(
                step: step,
                records: read,
                tools: new WorkTools(this._time),
                cancellationToken: cancellationToken
            );

        return answer is null ? null : Fields(answer.Bytes());
    }

    // As run session runs it: a signal that ends the tool removes the session's files and the container's secrets
    // first; the answer file holds "started" once the container may have started, which is the answer when the run
    // ends in an error after that
    public async ValueTask<IReadOnlyList<string>?> SessionRunAnswerAsync(
        IReadOnlyList<string> records,
        CancellationToken cancellationToken
    )
    {
        SessionRequest? request = SessionRequest.Read(Bytes(records));

        if (request is null)
        {
            return null;
        }

        string answerFile = Path.Combine(path1: Path.GetTempPath(), path2: Path.GetRandomFileName());

        try
        {
            return await this.RunSessionAsync(
                request: request,
                answerFile: answerFile,
                cancellationToken: cancellationToken
            );
        }
        finally
        {
            File.Delete(answerFile);
        }
    }

    private async ValueTask<IReadOnlyList<string>?> RunSessionAsync(
        SessionRequest request,
        string answerFile,
        CancellationToken cancellationToken
    )
    {
        SessionTools tools = new(
            answer: answerFile,
            command: request.Command,
            mcpEndpoint: request.Text("CFWF_MCP_URL"),
            time: this._time
        );
        Session session = new(tools: tools, fingerprints: new FingerprintCalculator());
        string container = "orchestrator-" + request.Owner;

        using PosixSignalRegistration terminate = OnSignal(PosixSignal.SIGTERM, session, tools, request, container);
        using PosixSignalRegistration hangUp = OnSignal(PosixSignal.SIGHUP, session, tools, request, container);
        using PosixSignalRegistration interrupt = OnSignal(PosixSignal.SIGINT, session, tools, request, container);

        try
        {
            return Fields((await session.RunAsync(request, cancellationToken: cancellationToken)).Bytes());
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or Win32Exception)
        {
            byte[] written = File.Exists(answerFile)
                ? await File.ReadAllBytesAsync(path: answerFile, cancellationToken: cancellationToken)
                : [];

            return written.AsSpan().SequenceEqual(SessionAnswer.StartedBytes)
                ? ["session", SessionAnswer.Started]
                : null;
        }
    }

    private static PosixSignalRegistration OnSignal(
        PosixSignal signal,
        Session session,
        SessionTools tools,
        SessionRequest request,
        string container
    )
    {
        return PosixSignalRegistration.Create(signal: signal, handler: context =>
        {
            session.Abandon();
            int removed = tools.ToolRun(
                request: request,
                arguments:
                [
                    "podman",
                    "remove-secrets",
                    "--name",
                    "claude-oauth-" + container,
                    "--name",
                    "gh-enterprise-token-" + container,
                    "--name",
                    "kb-mcp-token-" + container,
                ],
                toErrors: true
            );

            if (SecretsRemoval.Warning(command: request.Command, status: removed) is { } warning)
            {
                tools.Warn(warning);
            }

            // The signal still ends the tool once the secrets are gone, as the trap in bash exited
            context.Cancel = false;
        });
    }

    public string OriginMain(string checkout)
    {
        byte[]? git = FindOnPath("git");

        if (git is null)
        {
            return string.Empty;
        }

        ChildOutput output = ChildProcess.ReadQuietly(
            path: git,
            arguments: Words("git", "-C", checkout, "rev-parse", "--verify", "-q", "origin/main"),
            environment: ProcessEnvironment.ReadOwn(),
            blockedSignals: 0
        );

        return output.Started ? Text(output.Output.Span) : string.Empty;
    }

    public string? LowestClosingIssue(string command, string pullRequestJson, string repository)
    {
        byte[] toolPath = Encoding.UTF8.GetBytes(command);
        IReadOnlyList<ReadOnlyMemory<byte>> toolEnvironment = ProcessEnvironment.ReadOwn();
        IReadOnlyList<ReadOnlyMemory<byte>> toolArguments = Words(
            command,
            "predicate",
            "pr-lowest-closing-issue",
            "--repo",
            repository
        );
        ReadOnlyMemory<byte> toolInput = Encoding.UTF8.GetBytes(pullRequestJson);
        ChildOutput output = ToolProcess.ReadFromInputQuietly(
            path: toolPath,
            arguments: toolArguments,
            environment: toolEnvironment,
            blockedSignals: 0,
            input: toolInput
        );

        if (output is not { Started: true, Status: 0 })
        {
            return null;
        }

        string issue = Text(output.Output.Span);

        return issue.Length != 0 && issue.All(static character => character is >= '0' and <= '9') ? issue : null;
    }

    public TickLinkOutcome LinkPivotDirectory(
        string command,
        string issueDirectory,
        string pullRequestDirectory,
        string activity
    )
    {
        byte[] toolPath = Encoding.UTF8.GetBytes(command);
        IReadOnlyList<ReadOnlyMemory<byte>> toolEnvironment = ProcessEnvironment.ReadOwn();
        IReadOnlyList<ReadOnlyMemory<byte>> toolArguments = Words(
            command,
            "state",
            "link-pivot-dir",
            "--issue-dir",
            issueDirectory,
            "--pr-dir",
            pullRequestDirectory,
            "--activity",
            activity
        );
        ChildOutput output = ToolProcess.Read(
            path: toolPath,
            arguments: toolArguments,
            environment: toolEnvironment,
            blockedSignals: 0
        );
        string text = Text(output.Output.Span);

        return new(Status: output.Started ? output.Status : 127, Words: text.Length == 0 ? [] : text.Split('\n'));
    }

    // read_token_if_safe on the owner's token file: its contents with every whitespace character taken out
    public TickOwnerToken OwnerToken(string configDirectory, string owner)
    {
        if (owner.Any(static character => !char.IsAsciiLetterOrDigit(character) && character is not ('_' or '-')))
        {
            return new(Token: string.Empty, File: string.Empty, Problem: string.Empty);
        }

        string file = configDirectory + "/orchestrator/tokens/" + owner;

        if (!UnixFiles.IsRegularFileFollowingLinks(file))
        {
            return new(Token: string.Empty, File: string.Empty, Problem: string.Empty);
        }

        string problem = ConfigValidation.TokenFileProblem(
            tokenFile: file,
            uid: UnixFiles.EffectiveUser().ToString(CultureInfo.InvariantCulture)
        );

        if (problem.Length != 0)
        {
            return new(Token: string.Empty, File: file, Problem: problem);
        }

        string token = Encoding.UTF8.GetString(UnixFiles.ReadAsCat(file));

        return new(
            Token: string.Concat(token.Where(static character => !char.IsWhiteSpace(character))),
            File: "",
            Problem: ""
        );
    }

    public int RemoveSecrets(string command, string container)
    {
        byte[] toolPath = Encoding.UTF8.GetBytes(command);
        IReadOnlyList<ReadOnlyMemory<byte>> toolEnvironment = ProcessEnvironment.ReadOwn();
        IReadOnlyList<ReadOnlyMemory<byte>> toolArguments = Words(
            command,
            "podman",
            "remove-secrets",
            "--name",
            "claude-oauth-" + container,
            "--name",
            "gh-enterprise-token-" + container,
            "--name",
            "kb-mcp-token-" + container
        );
        return ToolProcess.RunFromNull(
            path: toolPath,
            arguments: toolArguments,
            environment: toolEnvironment,
            blockedSignals: 0
        );
    }

    public ValueTask<string> ResolveLoginAsync(CancellationToken cancellationToken)
    {
        return this._resolveLogin(cancellationToken);
    }

    private static List<byte[]> Bytes(IReadOnlyList<string> fields)
    {
        return [.. fields.Select(static field => Encoding.UTF8.GetBytes(field))];
    }

    private static string[] Fields(byte[] answer)
    {
        return [.. IssuePathCommand.Fields(answer).Select(static field => Encoding.UTF8.GetString(field))];
    }

    private static List<ReadOnlyMemory<byte>> Words(params IReadOnlyList<string> words)
    {
        return [.. words.Select(static word => (ReadOnlyMemory<byte>)Encoding.UTF8.GetBytes(word))];
    }

    // As command substitution kept output: NUL bytes and trailing newlines dropped
    private static string Text(ReadOnlySpan<byte> output)
    {
        return Encoding.UTF8.GetString(CommandSubstitution.Text(output));
    }

    private static byte[]? FindOnPath(string name)
    {
        string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;

        return path.Split(':')
            .Where(static directory => directory.Length != 0)
            .Select(directory => directory + "/" + name)
            .Where(TickSettings.IsExecutableFile)
            .Select(static candidate => Encoding.UTF8.GetBytes(candidate))
            .FirstOrDefault();
    }
}
