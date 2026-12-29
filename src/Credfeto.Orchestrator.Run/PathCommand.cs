using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// What run issue-path and run pr-path share (slices 126 and 127 of 128 of #252): run <name> --answer <file>, the
// request's NUL-ended values on stdin, the path's answer written to the file. Exit 0 with the answer written, 2 for a
// usage error or a request that is not one (nothing written, nothing done)
internal static class PathCommand
{
    private const string ANSWER = "--answer";

    public static bool Matches(IReadOnlyList<string> args, string name)
    {
        return args.Count >= 2
            && StringComparer.Ordinal.Equals(x: args[0], y: RunCommandParser.Verb)
            && StringComparer.Ordinal.Equals(x: args[1], y: name);
    }

    // decide is given the request's values and gives the answer, or null for a request that is not one
    public static async ValueTask<int> RunAsync(
        IReadOnlyList<string> args,
        Stream input,
        TextWriter error,
        (string Name, int FieldCount) command,
        Func<IReadOnlyList<byte[]>, CancellationToken, ValueTask<byte[]?>> decide,
        CancellationToken cancellationToken
    )
    {
        if (args.Count != 4 || !StringComparer.Ordinal.Equals(x: args[2], y: ANSWER) || args[3].Length == 0)
        {
            await error.WriteLineAsync(
                $"run: expected: {RunCommandParser.Verb} {command.Name} {ANSWER} <file>".AsMemory(),
                cancellationToken
            );

            return RunCommandRunner.Usage;
        }

        using MemoryStream buffer = new();
        await input.CopyToAsync(destination: buffer, cancellationToken: cancellationToken);
        byte[]? answer = await decide(IssuePathCommand.Fields(buffer.ToArray()), cancellationToken);

        if (answer is null)
        {
            await error.WriteLineAsync(
                $"run: {command.Name}: expected {command.FieldCount} NUL-ended values on stdin".AsMemory(),
                cancellationToken
            );

            return RunCommandRunner.Usage;
        }

        await File.WriteAllBytesAsync(path: args[3], bytes: answer, cancellationToken: cancellationToken);

        return RunCommandRunner.Ready;
    }
}
