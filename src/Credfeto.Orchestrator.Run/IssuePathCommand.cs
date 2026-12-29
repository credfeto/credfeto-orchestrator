using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Fingerprints;

namespace Credfeto.Orchestrator.Run;

// run issue-path --answer <file> (slices 126 and 127 of 128 of #252): oneshot's Issue block hands the tool an Issue
// with no bot-driven pull request, whether or not the tool runs the tick: the request's NUL-ended values on stdin
// (IssueEntryRequest), the path taken from the Issue's fetch on (IssuePath.Enter, then IssuePath.Decide) with its info
// and warn lines printed as oneshot prints them, and the answer written to the file. Exit 0 with the answer written, 2
// for a usage error or a request that is not one (nothing written, nothing done)
public static class IssuePathCommand
{
    public const string Name = "issue-path";

    public static bool Matches(IReadOnlyList<string> args)
    {
        return PathCommand.Matches(args: args, name: Name);
    }

    [SupportedOSPlatform("linux")]
    public static ValueTask<int> RunAsync(
        IReadOnlyList<string> args,
        Stream input,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        return PathCommand.RunAsync(
            args: args,
            input: input,
            error: error,
            command: (Name, IssueEntryRequest.FieldCount),
            decide: DecideAsync,
            cancellationToken: cancellationToken
        );
    }

    [SupportedOSPlatform("linux")]
    private static async ValueTask<byte[]?> DecideAsync(
        IReadOnlyList<byte[]> fields,
        CancellationToken cancellationToken
    )
    {
        IssueEntryRequest? request = IssueEntryRequest.Read(fields);

        if (request is null)
        {
            return null;
        }

        IssuePath path = new(tools: new IssuePathTools(TimeProvider.System), fingerprints: new FingerprintCalculator());

        return IssuePath.Answer(await path.EnterAsync(entry: request, cancellationToken: cancellationToken));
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
