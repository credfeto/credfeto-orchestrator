using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// lib/github-status's missing auto-merge for PullRequestRest (slice 124 of ~128 of #252):
// pr_should_arm_missing_auto_merge (with repo_allows_auto_merge and its per-tick cache, and
// fetch_branch_requires_status_checks) and arm_missing_auto_merge (gh pr merge --auto, then the re-read), each gh read
// as _wf_gh_read runs it
internal static class RestAutoMerge
{
    private const int HEAD_LENGTH = 40;

    // pr_should_arm_missing_auto_merge "${pr_json}" "${item_repo}"
    public static bool ShouldArm(RestRun run)
    {
        if (RestSettledChecks.MergeAnswer(run: run, index: RestFields.AUTO_MERGE_UNSET) != 0)
        {
            return false;
        }

        if (!RestSettledChecks.IsTerminal(run: run, pipelineFinished: true) || !RepositoryAllows(run))
        {
            return false;
        }

        int gated = RestSettledChecks.MergeAnswer(run: run, index: RestFields.REVIEW_GATED);

        return gated != 1 ? gated == 0 : BaseRequiresChecks(run);
    }

    // arm_missing_auto_merge "${item_id}" "${item_repo}"
    public static bool Arm(RestRun run)
    {
        byte[] head = run.Field(RestFields.HEAD_SHA);

        if (!IsHead(head))
        {
            return false;
        }

        run.Writes();
        ChildOutput merged = run.GitHub(
            arguments:
            [
                RestRun.Ascii("pr"),
                RestRun.Ascii("merge"),
                run.Request.Number,
                RestRun.Ascii("--repo"),
                run.Request.Repository,
                RestRun.Ascii("--auto"),
                RestRun.Ascii("--merge"),
                RestRun.Ascii("--match-head-commit"),
                head,
            ],
            io: ShellIo.Silently
        );

        if (merged.Status != 0)
        {
            return false;
        }

        byte[]? armed = ResponseField(
            run: run,
            field: "auto-merge-armed",
            arguments:
            [
                RestRun.Ascii("pr"),
                RestRun.Ascii("view"),
                run.Request.Number,
                RestRun.Ascii("--repo"),
                run.Request.Repository,
                RestRun.Ascii("--json"),
                RestRun.Ascii("autoMergeRequest"),
            ]
        );

        return armed is not null && armed.AsSpan().SequenceEqual("true"u8);
    }

    // repo_allows_auto_merge "${repo}": the cached answer, else the read (cached when it is true or false)
    private static bool RepositoryAllows(RestRun run)
    {
        byte[] allowed = run.State.AutoMergeAllowed;

        if (allowed.Length == 0)
        {
            byte[]? read = AutoMergeAllowed(run);

            if (read is null || !IsBoolean(read))
            {
                return false;
            }

            run.State.AutoMergeAllowed = read;
            allowed = read;
        }

        return allowed.AsSpan().SequenceEqual("true"u8);
    }

    // requires_checks=$(fetch_branch_requires_status_checks "${base}" "${repo}") || return 1; [ ... = true ]
    private static bool BaseRequiresChecks(RestRun run)
    {
        ReadOnlyMemory<byte> branch = run.Merge(RestFields.BASE_BRANCH);

        if (branch.IsEmpty)
        {
            return false;
        }

        (int status, byte[] text) = run.GitHubRead([
            RestRun.Ascii("branch-requires-status-checks"),
            RestRun.Ascii("--repo"),
            run.Request.Repository,
            RestRun.Ascii("--branch"),
            branch,
        ]);

        return status == 0 && text.AsSpan().SequenceEqual("true"u8);
    }

    // $(_wf_gh_read /dev/null github-response-field --field <field> $'^(true|false)\n$' <gh arguments>): what the
    // caller's $(...) kept, or null when it returned non-zero
    private static byte[]? ResponseField(RestRun run, string field, IReadOnlyList<ReadOnlyMemory<byte>> arguments)
    {
        ChildOutput response = run.GitHub(arguments: arguments, io: ShellIo.ReadQuietly);

        if (response.Status != 0)
        {
            return null;
        }

        byte[] kept = RestRun.DropNul(response.Output.Span);
        byte[]? text = run.DiscoveryRead(
            read: "github-response-field",
            response: kept,
            options: [RestRun.Ascii("--field"), RestRun.Ascii(field)],
            readable: IsBooleanLine,
            asynchronous: false
        );

        return text is null ? null : CommandSubstitution.Text(text);
    }

    // Whether the repository allows auto-merge, as the cfwf MCP server's repo_view says (the tool's github-api, #2348):
    // what $(...) kept, or null when the read failed
    private static byte[]? AutoMergeAllowed(RestRun run)
    {
        ChildOutput response = run.GitHub(
            arguments:
            [
                RestRun.Ascii("repo"),
                RestRun.Ascii("view"),
                run.Request.Repository,
                RestRun.Ascii("--json"),
                RestRun.Ascii("autoMergeAllowed"),
                RestRun.Ascii("--jq"),
                RestRun.Ascii(".autoMergeAllowed"),
            ],
            io: ShellIo.ReadQuietly
        );

        return response.Status == 0 ? CommandSubstitution.Text(RestRun.DropNul(response.Output.Span)) : null;
    }

    // [[ "${text}" =~ ^(true|false)$'\n'$ ]]
    private static bool IsBooleanLine(byte[] text)
    {
        return text.Length > 0 && text[^1] == (byte)'\n' && IsBoolean(text[..^1]);
    }

    // [[ "${allowed}" =~ ^(true|false)$ ]]
    private static bool IsBoolean(byte[] text)
    {
        return text.AsSpan().SequenceEqual("true"u8) || text.AsSpan().SequenceEqual("false"u8);
    }

    // [[ "${head}" =~ ^[0-9a-f]{40}$ ]]
    private static bool IsHead(byte[] head)
    {
        if (head.Length != HEAD_LENGTH)
        {
            return false;
        }

        foreach (byte digit in head)
        {
            bool hex = digit is >= (byte)'0' and <= (byte)'9' or >= (byte)'a' and <= (byte)'f';

            if (!hex)
            {
                return false;
            }
        }

        return true;
    }
}
