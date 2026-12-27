using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Fingerprints;

namespace Credfeto.Orchestrator.Run;

// run issue-path --answer <file> (slice 126 of 128 of #252): oneshot's Issue block hands the tool an Issue's path from
// its board read on, whether or not the tool runs the tick: the request's NUL-ended values on stdin
// (IssuePathRequest), the path taken (IssuePath) with its info and warn lines printed as oneshot prints them, and the
// answer written to the file. Exit 0 with the answer written, 2 for a usage error or a request that is not one (nothing
// written, nothing done)
public static class IssuePathCommand
{
    public const string Name = "issue-path";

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
        IssuePathRequest? request = IssuePathRequest.Read(Fields(buffer.ToArray()));

        if (request is null)
        {
            await error.WriteLineAsync(
                $"run: {Name}: expected {IssuePathRequest.FieldCount} NUL-ended values on stdin".AsMemory(),
                cancellationToken
            );

            return RunCommandRunner.Usage;
        }

        IssuePath path = new(tools: new IssuePathTools(), fingerprints: new FingerprintCalculator());
        await File.WriteAllBytesAsync(
            path: args[3],
            bytes: IssuePath.Answer(path.Decide(request)),
            cancellationToken: cancellationToken
        );

        return RunCommandRunner.Ready;
    }

    // The NUL-ended values in input; what follows the last NUL is not a value
    public static IReadOnlyList<byte[]> Fields(ReadOnlySpan<byte> input)
    {
        ReadOnlySpan<byte> rest = input;
        List<byte[]> fields = [];

        for (int end = rest.IndexOf((byte)0); end >= 0; end = rest.IndexOf((byte)0))
        {
            fields.Add(rest[..end].ToArray());
            rest = rest[(end + 1)..];
        }

        return fields;
    }
}
