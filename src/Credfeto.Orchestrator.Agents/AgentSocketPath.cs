using System;
using System.Collections.Generic;
using System.Text;

namespace Credfeto.Orchestrator.Agents;

// The bytes of the --socket path, which ssh-add would get from SSH_AUTH_SOCK. .NET hands Main its arguments decoded as
// UTF-8, with U+FFFD in place of every sequence that is not, which loses the bytes; so a path holding U+FFFD is read
// again from the process's command line, where it is the last argument. Refuses when the command line cannot be read
// or its last argument is not the path Main got (compared with every U+FFFD left out, since the runtime does not
// always put as many U+FFFD in as a decoder would).
internal static class AgentSocketPath
{
    private const char REPLACEMENT = '\uFFFD';

    private static readonly UTF8Encoding Lossy = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: false
    );

    public static ReadOnlyMemory<byte> Bytes(string socket, Func<IReadOnlyList<ReadOnlyMemory<byte>>?> rawArguments)
    {
        if (!socket.Contains(REPLACEMENT, StringComparison.Ordinal))
        {
            return Encoding.UTF8.GetBytes(socket);
        }

        IReadOnlyList<ReadOnlyMemory<byte>>? commandLine = rawArguments();

        if (commandLine is null || commandLine.Count == 0)
        {
            throw new AgentRefusedException("the socket path is not UTF-8 and its bytes cannot be read");
        }

        ReadOnlyMemory<byte> raw = commandLine[^1];

        return StringComparer.Ordinal.Equals(
            x: WithoutReplacements(Lossy.GetString(raw.Span)),
            y: WithoutReplacements(socket)
        )
            ? raw
            : throw new AgentRefusedException("the socket path is not UTF-8 and its bytes cannot be read");
    }

    private static string WithoutReplacements(string text)
    {
        return text.Replace(oldValue: "\uFFFD", newValue: string.Empty, comparisonType: StringComparison.Ordinal);
    }
}
