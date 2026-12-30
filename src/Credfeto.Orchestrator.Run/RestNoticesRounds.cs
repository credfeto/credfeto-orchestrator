using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// $(enrich_substatus_with_round_progress <number> <substatus> <branch> <comments>) for RestNotices' waiting notice
// (slice 124 of ~128 of #252): a round-tracked sub-status gets "(round <count> of <cap>)", the count from
// count_pr_comments_matching (jq over the comments, or over gh's read of them when the caller had none), and AI
// Coverage the summary coverage_summary_for_branch reads from the branch's COVERAGE.md. jq, grep and sed run in this
// process since slice 131 of 141 (RunJqPrograms, RunGrepMatches)
internal static class RestNoticesRounds
{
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

    // count_pr_comments_matching <number> <marker> <comments>: jq's count, "0" for anything that is not digits (jq's
    // status is not looked at: a failure keeps what it printed before it)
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
        byte[] printed = RunJqPrograms.Count(source: source, marker: markerText);
        byte[] count = CommandSubstitution.Text(printed);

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

        return shown.Status == 0 ? Summary(run: run, content: CommandSubstitution.Text(shown.Output.Span)) : [];
    }

    // The process substitution printf | grep -oE | sed -E, its lines read by while IFS= read -r line and joined by
    // ", " (RunGrepMatches.Coverage: every line sed prints ends with a newline and holds a label), in the locale bash
    // gave grep and sed: a locale the tool does not know is taken as C, as glibc takes one that is not installed (it
    // can differ only for a label that is not UTF-8 in such a locale that is installed and UTF-8)
    private static byte[] Summary(RestRun run, byte[] content)
    {
        bool utf8 = ExportedLocale.IsUtf8(run.Request.Environment) ?? false;

        IReadOnlyList<byte[]> summaries = RunGrepMatches.Coverage(content: content, utf8: utf8);

        return Joined(summaries);
    }

    private static byte[] Joined(IReadOnlyList<byte[]> summaries)
    {
        List<byte> joined = [];

        foreach (byte[] summary in summaries)
        {
            if (joined.Count > 0)
            {
                joined.Add((byte)',');
                joined.Add((byte)' ');
            }

            joined.AddRange(summary);
        }

        return [.. joined];
    }

    // A number the child checked is plain (PullRequestRest's PlainSettings)
    private static int Plain(ReadOnlySpan<byte> text)
    {
        return PullRequestRead.Plain(text: text, value: out int value) ? value : 0;
    }
}
