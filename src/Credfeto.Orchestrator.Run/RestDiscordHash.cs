using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// $(printf ... | hash_sha256) for RestNotices' waiting latch (slice 124 of ~128 of #252): sha256sum (or shasum -a 256,
// when bash's command -v finds no sha256sum) of the content, then awk '{ print $1 }' of what it printed, each with
// stderr this process's. Bash runs them as one pipeline; here they run one after the other, each given all the
// previous one printed (the same bytes, argv and environment)
internal static class RestDiscordHash
{
    private static readonly IReadOnlyList<ReadOnlyMemory<byte>> ShasumArguments =
    [
        RestRun.Ascii("shasum"),
        RestRun.Ascii("-a"),
        RestRun.Ascii("256"),
    ];

    private static readonly IReadOnlyList<ReadOnlyMemory<byte>> Sha256sumArguments = [RestRun.Ascii("sha256sum")];

    private static readonly IReadOnlyList<ReadOnlyMemory<byte>> AwkArguments =
    [
        RestRun.Ascii("awk"),
        RestRun.Ascii("{ print $1 }"),
    ];

    // The hash as $(...) keeps it, or null when awk (the pipeline's status) failed
    public static byte[]? Of(RestRun run, byte[] content)
    {
        bool shasum = StringComparer.Ordinal.Equals(x: run.Plan.HashName, y: "shasum");
        IReadOnlyList<ReadOnlyMemory<byte>> hashArguments = shasum ? ShasumArguments : Sha256sumArguments;
        ShellIo hashIo = ShellIo.Piped(bytes: content, output: ShellOutput.Capture, errors: ShellErrors.Inherit);
        ChildOutput hashed = run.Run(path: run.Plan.Hash, arguments: hashArguments, io: hashIo);
        ShellIo awkIo = ShellIo.Piped(bytes: hashed.Output, output: ShellOutput.Capture, errors: ShellErrors.Inherit);
        ChildOutput printed = run.Run(path: run.Plan.Awk, arguments: AwkArguments, io: awkIo);

        return printed.Status == 0 ? CommandSubstitution.Text(printed.Output.Span) : null;
    }
}
