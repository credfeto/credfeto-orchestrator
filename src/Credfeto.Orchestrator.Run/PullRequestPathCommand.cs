using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// run pr-path --answer <file> (slice 127 of 128 of #252): oneshot's main hands the tool a pull request's path, from the
// work queue (direct) or from an Issue's pivot, on every host: the request's NUL-ended values on stdin
// (PullRequestPathRequest), the path taken (PullRequestPath) with its lines printed as oneshot printed them, and the
// answer (PullRequestPathDecision) written to the file. Exit 0 with the answer written, 2 for a usage error or a
// request that is not one (nothing written, nothing done)
public static class PullRequestPathCommand
{
    public const string Name = "pr-path";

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
            command: (Name, PullRequestPathRequest.FieldCount),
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
        PullRequestPathRequest? request = PullRequestPathRequest.Read(fields);

        if (request is null)
        {
            return null;
        }

        PullRequestPath path = new(new PullRequestPathSteps(TimeProvider.System));
        PullRequestPathDecision decision = await path.DecideAsync(
            request: request,
            cancellationToken: cancellationToken
        );

        return decision.Answer();
    }
}
