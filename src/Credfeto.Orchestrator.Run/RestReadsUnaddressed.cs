using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// lib/github-status's set_pr_has_unaddressed_comment for PullRequestRest (slice 124 of ~128 of #252):
// load_pr_last_agent_comment_seen, then pr_json_has_unaddressed_trusted_comment with
// pr_json_latest_trusted_comment_timestamp's predicate. [[ latest > last_seen ]] is strcoll in the child's
// LC_COLLATE: bytes in C, POSIX and C.UTF-8; in en_US and en_GB glibc's order, which for two texts of one shape (the
// same length, differing only where both hold an ASCII digit) is the bytes' order too, and otherwise StateCollation's
// where it has the weights. Any other comparison refuses before the first write and is taken in byte order after it
// (a known difference).
internal static class RestReadsUnaddressed
{
    // pr_has_unaddressed_comment=false, then true when pr_json_has_unaddressed_trusted_comment says so
    public static async ValueTask<bool> HasUnaddressedAsync(RestRun run, CancellationToken cancellationToken)
    {
        byte[] lastSeen = await run.CatIfFileAsync(
            path: run.SessionFile(".last-agent-comment-seen"),
            cancellationToken: cancellationToken
        );
        byte[] latest = Latest(run);

        return latest.Length > 0 && (lastSeen.Length == 0 || IsAfter(run: run, latest: latest, lastSeen: lastSeen));
    }

    // latest=$(pr_json_latest_trusted_comment_timestamp "${pr_json}" ...): empty when the predicate failed
    private static byte[] Latest(RestRun run)
    {
        RestState state = run.State;
        byte[] trusted = RestReads.OrDefault(value: run.TrustedLogins, fallback: "null"u8);
        byte[] reviews = RestReads.OrDefault(value: state.ReviewComments, fallback: "[]"u8);
        byte[] issues = RestReads.OrDefault(value: state.IssueComments, fallback: "[]"u8);
        (int status, byte[] output) = run.Predicate(
            name: "pr-latest-trusted-comment-timestamp",
            json: state.Json,
            options:
            [
                ("--trusted-file", trusted),
                ("--review-comments-file", reviews),
                ("--issue-comments-file", issues),
                ("--exclude-login", run.Request.Login),
            ],
            output: ShellOutput.Capture,
            errors: ShellErrors.Inherit
        );

        return status == 0 ? CommandSubstitution.Text(output) : [];
    }

    // [[ "${latest}" > "${last_seen_timestamp}" ]]
    private static bool IsAfter(RestRun run, byte[] latest, byte[] lastSeen)
    {
        bool? english = StateTextLocales.IsEnglishCollation(Encoding.UTF8.GetString(run.Request.Collation.Span));
        bool bytes = english == false || english == true && SameShape(left: latest, right: lastSeen);

        int compared = 0;
        bool tried = !bytes && english == true && TryEnglish(left: latest, right: lastSeen, compared: out compared);

        return (bytes, tried, run.Wrote) switch
        {
            (true, _, _) => latest.AsSpan().SequenceCompareTo(lastSeen) > 0,
            (_, true, _) => compared > 0,
            (_, _, true) => latest.AsSpan().SequenceCompareTo(lastSeen) > 0,
            _ => throw new RestRefusedException("a comparison in a collation the tool cannot answer"),
        };
    }

    // The same length, every byte the same or both ASCII digits
    private static bool SameShape(byte[] left, byte[] right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        for (int index = 0; index < left.Length; index++)
        {
            if (left[index] != right[index] && !(IsDigit(left[index]) && IsDigit(right[index])))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsDigit(byte value)
    {
        return value is >= (byte)'0' and <= (byte)'9';
    }

    // strcoll in en_US.UTF-8, where StateCollation has the weights of every character
    private static bool TryEnglish(byte[] left, byte[] right, out int compared)
    {
        try
        {
            compared = StateCollation.Compare(left: left, right: right, english: true);

            return true;
        }
        catch (StateRefusedException)
        {
            compared = 0;

            return false;
        }
    }
}
