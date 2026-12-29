using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Fingerprints;

namespace Credfeto.Orchestrator.Run;

// run session --answer <file> (slice 127 of 128 of #252): oneshot hands the tool a work item's session and the steps
// after it, on every host: the request's NUL-ended NAME=value pairs on stdin (SessionRequest), the session run and
// accounted for (Session) with oneshot's lines printed as it prints them, and the answer written to the file
// (SessionAnswer; "started" alone once the container may have started). A signal that ends the tool still removes the
// container's secrets. Exit 0 with the answer written, 2 for a usage error or a request that is not one (nothing
// written, nothing done)
public static class SessionCommand
{
    public const string Name = "session";

    private const string ANSWER = "--answer";

    public static bool Matches(IReadOnlyList<string> args)
    {
        return args.Count >= 2
            && StringComparer.Ordinal.Equals(x: args[0], y: RunCommandParser.Verb)
            && StringComparer.Ordinal.Equals(x: args[1], y: Name);
    }

    [SupportedOSPlatform("linux")]
    public static async ValueTask<int> RunAsync(
        IReadOnlyList<string> args,
        Stream input,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        if (args.Count != 4 || !StringComparer.Ordinal.Equals(x: args[2], y: ANSWER) || args[3].Length == 0)
        {
            await error.WriteLineAsync(
                $"run: expected: {RunCommandParser.Verb} {Name} {ANSWER} <file>".AsMemory(),
                cancellationToken
            );

            return RunCommandRunner.Usage;
        }

        using MemoryStream buffer = new();
        await input.CopyToAsync(destination: buffer, cancellationToken: cancellationToken);
        SessionRequest? request = SessionRequest.Read(IssuePathCommand.Fields(buffer.ToArray()));

        if (request is null)
        {
            await error.WriteLineAsync(
                $"run: {Name}: expected NUL-ended NAME=value pairs on stdin, each of its names once".AsMemory(),
                cancellationToken
            );

            return RunCommandRunner.Usage;
        }

        SessionTools tools = new(
            answer: args[3],
            command: request.Command,
            mcpEndpoint: request.Text("CFWF_MCP_URL"),
            time: TimeProvider.System
        );
        Session session = new(tools: tools, fingerprints: new FingerprintCalculator());
        using PosixSignalRegistration terminate = OnSignal(
            signal: PosixSignal.SIGTERM,
            session: session,
            tools: tools,
            request: request
        );
        using PosixSignalRegistration hangUp = OnSignal(
            signal: PosixSignal.SIGHUP,
            session: session,
            tools: tools,
            request: request
        );
        using PosixSignalRegistration interrupt = OnSignal(
            signal: PosixSignal.SIGINT,
            session: session,
            tools: tools,
            request: request
        );
        SessionAnswer answer = await session.RunAsync(request, cancellationToken: cancellationToken);
        await File.WriteAllBytesAsync(path: args[3], bytes: answer.Bytes(), cancellationToken: cancellationToken);

        return RunCommandRunner.Ready;
    }

    // The session's temporary files and directories and the container's three secrets removed before the signal
    // ends the tool
    [SupportedOSPlatform("linux")]
    private static PosixSignalRegistration OnSignal(
        PosixSignal signal,
        Session session,
        SessionTools tools,
        SessionRequest request
    )
    {
        string container = "orchestrator-" + request.Owner;

        return PosixSignalRegistration.Create(signal: signal, handler: _ =>
            Abandon(session: session, tools: tools, request: request, container: container)
        );
    }

    [SupportedOSPlatform("linux")]
    private static void Abandon(Session session, SessionTools tools, SessionRequest request, string container)
    {
        session.Abandon();
        RemoveSecrets(tools: tools, request: request, container: container);
    }

    [SupportedOSPlatform("linux")]
    private static void RemoveSecrets(SessionTools tools, SessionRequest request, string container)
    {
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
    }
}
