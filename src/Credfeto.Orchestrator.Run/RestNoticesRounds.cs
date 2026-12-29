using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// $(enrich_substatus_with_round_progress <number> <substatus> <branch> <comments>) for RestNotices' waiting notice
// (slice 124 of ~128 of #252): a round-tracked sub-status gets "(round <count> of <cap>)", the count from
// count_pr_comments_matching (jq over the comments, or over gh's read of them when the caller had none), and AI
// Coverage the summary coverage_summary_for_branch reads from the branch's COVERAGE.md
internal static class RestNoticesRounds
{
    private const string COUNT_PROGRAM = "[.comments[]? | select(.body // \"\" | contains($m))] | length";

    private const string COVERAGE_PATTERN = @"\*\*Overall \([^)]+\)\*\* \| \*\*[0-9]+(\.[0-9]+)?%\*\*";

    private const string COVERAGE_EXPRESSION = @"s/\*\*Overall \(([^)]+)\)\*\* \| \*\*([0-9.]+%)\*\*/\1 \2/";

    private static readonly IReadOnlyList<ReadOnlyMemory<byte>> CountArguments =
    [
        RestRun.Ascii("jq"),
        RestRun.Ascii("--arg"),
        RestRun.Ascii("m"),
    ];

    private static readonly byte[] CountProgram = RestRun.Ascii(COUNT_PROGRAM);

    public static async ValueTask<byte[]> EnrichAsync(
        RestRun run,
        byte[] substatus,
        byte[] branch,
        byte[] comments,
        CancellationToken cancellationToken
    )
    {
        string name = Encoding.UTF8.GetString(substatus);
        (string Marker, ReadOnlyMemory<byte> Cap)? round = Round(run: run, name: name);

        if (round is not { } tracked)
        {
            return substatus;
        }

        byte[] count = await CountAsync(
            run: run,
            marker: tracked.Marker,
            comments: comments,
            cancellationToken: cancellationToken
        );
        byte[] summary = StringComparer.Ordinal.Equals(x: name, y: "AI Coverage")
            ? Coverage(run: run, branch: branch)
            : [];
        byte[] suffix = summary.Length > 0 ? [.. ", "u8, .. summary] : [];
        byte[] cap = CommandSubstitution.Text(tracked.Cap.Span);

        return CommandSubstitution.Text([
            .. substatus,
            .. " (round "u8,
            .. count,
            .. " of "u8,
            .. cap,
            .. suffix,
            (byte)')',
        ]);
    }

    // _round_marker_and_cap_for_substatus: lib/globals' marker and the child's cap, or null for an untracked status
    private static (string Marker, ReadOnlyMemory<byte> Cap)? Round(RestRun run, string name)
    {
        return name switch
        {
            "AI Simplify" => ("Simplify: applied cleanups", run.RequireLimits().SimplifyCap),
            "AI Review" => ("Code review round:", run.RequireLimits().ReviewCap),
            "AI Security Review" => ("Security review round:", run.RequireLimits().SecurityCap),
            "AI Coverage" => (" - returning to Development", run.RequireLimits().CoverageCap),
            _ => null,
        };
    }

    // count_pr_comments_matching <number> <marker> <comments>: jq's count, "0" for anything that is not digits
    private static async ValueTask<byte[]> CountAsync(
        RestRun run,
        string marker,
        byte[] comments,
        CancellationToken cancellationToken
    )
    {
        byte[] source =
            comments.Length > 0
                ? [.. "{\"comments\":"u8, .. comments, (byte)'}']
                : await FetchCommentsAsync(run: run, cancellationToken: cancellationToken);
        byte[] markerText = Encoding.UTF8.GetBytes(marker);
        ShellIo piped = ShellIo.Piped(bytes: source, output: ShellOutput.Capture, errors: ShellErrors.Null);
        ChildOutput output = run.Run(
            path: run.Plan.Jq,
            arguments: [.. CountArguments, markerText, CountProgram],
            io: piped
        );
        byte[] count = CommandSubstitution.Text(output.Output.Span);

        bool digits =
            count.Length > 0
            && !count.AsSpan().ContainsAnyExceptInRange(lowInclusive: (byte)'0', highInclusive: (byte)'9');

        return digits ? count : "0"u8.ToArray();
    }

    // $(fetch_pr_fields_json <number> comments) || "": gh pr view of the comments, retried as bash retries it
    private static async ValueTask<byte[]> FetchCommentsAsync(RestRun run, CancellationToken cancellationToken)
    {
        int attempts = Plain(run.Request.Attempts.Span);
        int delay = Plain(run.Request.Delay.Span);

        for (int attempt = 1; attempt <= attempts; ++attempt)
        {
            ChildOutput output = run.GitHub(
                arguments:
                [
                    RestRun.Ascii("pr"),
                    RestRun.Ascii("view"),
                    run.Request.Number,
                    RestRun.Ascii("--repo"),
                    run.Request.RepositoryFull,
                    RestRun.Ascii("--json"),
                    RestRun.Ascii("comments"),
                ],
                io: ShellIo.ReadQuietly
            );

            if (output.Status == 0)
            {
                return CommandSubstitution.Text(output.Output.Span);
            }

            if (attempt < attempts && delay > 0)
            {
                await run.SleepAsync(run.Request.Delay, cancellationToken: cancellationToken);
            }
        }

        return [];
    }

    // coverage_summary_for_branch <branch>: each line sed printed, joined by ", "
    private static byte[] Coverage(RestRun run, byte[] branch)
    {
        ReadOnlyMemory<byte> directory = run.RequireLimits().WorkDirectory;
        byte[] git = [.. directory.Span, .. "/.git"u8];

        // [ -d ]: something there that is not a regular file (a known approximation for a link to nothing)
        if (branch.Length == 0 || !run.Tools.Exists(git) || run.Tools.IsRegularFile(git))
        {
            return [];
        }

        IReadOnlyList<string>? directories = ShellCommands.Directories(path: run.Request.Path, home: run.Request.Home);
        byte[]? gitPath = directories is null ? null : run.Tools.Find(directories: directories, name: "git");
        byte[]? sedPath = directories is null ? null : run.Tools.Find(directories: directories, name: "sed");

        if (gitPath is null)
        {
            return [];
        }

        ChildOutput shown = run.Run(
            path: gitPath,
            arguments:
            [
                RestRun.Ascii("git"),
                RestRun.Ascii("-C"),
                directory,
                RestRun.Ascii("show"),
                (byte[])[.. "origin/"u8, .. branch, .. ":COVERAGE.md"u8],
            ],
            io: ShellIo.ReadQuietly
        );

        return shown.Status == 0
            ? Summary(run: run, content: CommandSubstitution.Text(shown.Output.Span), sed: sedPath)
            : [];
    }

    // The process substitution printf | grep -oE | sed -E, its lines read by while IFS= read -r line
    private static byte[] Summary(RestRun run, byte[] content, byte[]? sed)
    {
        if (sed is null)
        {
            // bash prints its not-found message: refused before the first write, nothing after it
            return run.Wrote ? [] : throw new RestRefusedException("sed is not found");
        }

        ChildOutput matched = run.Run(
            path: run.Plan.Grep,
            arguments: [RestRun.Ascii("grep"), RestRun.Ascii("-oE"), RestRun.Ascii(COVERAGE_PATTERN)],
            io: ShellIo.Piped(bytes: content, output: ShellOutput.Capture, errors: ShellErrors.Inherit) with
            {
                Asynchronous = true,
            }
        );
        ChildOutput edited = run.Run(
            path: sed,
            arguments: [RestRun.Ascii("sed"), RestRun.Ascii("-E"), RestRun.Ascii(COVERAGE_EXPRESSION)],
            io: ShellIo.Piped(bytes: matched.Output, output: ShellOutput.Capture, errors: ShellErrors.Inherit) with
            {
                Asynchronous = true,
            }
        );

        return Joined(RestRun.DropNul(edited.Output.Span));
    }

    // The non-empty lines ended by a newline (read fails on a last line without one), joined by ", "
    private static byte[] Joined(byte[] text)
    {
        List<byte> joined = [];
        int start = 0;
        int newline;

        while ((newline = Array.IndexOf(array: text, value: (byte)'\n', startIndex: start)) >= 0)
        {
            if (newline > start)
            {
                if (joined.Count > 0)
                {
                    joined.Add((byte)',');
                    joined.Add((byte)' ');
                }

                joined.AddRange(text[start..newline]);
            }

            start = newline + 1;
        }

        return [.. joined];
    }

    // A number the child checked is plain (PullRequestRest's PlainSettings)
    private static int Plain(ReadOnlySpan<byte> text)
    {
        return PullRequestRead.Plain(text: text, value: out int value) ? value : 0;
    }
}
