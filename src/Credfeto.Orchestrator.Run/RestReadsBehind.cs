using System;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Git;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// lib/github-status's pr_merge_state_stuck_behind for PullRequestRest (slice 124 of ~128 of #252), with
// lib/fingerprints' pr_unknown_merge_state_recheck_due and its record, and lib/github's pr_branch_behind_base over the
// run's own read of the pull request's fields. [[ =~ ^[0-9]+$ ]] is taken in the child's locale (StateText.IsDigits).
// An arithmetic error, which in bash ends oneshot's whole main, refuses before the first write and is a death
// (RestReadsDeaths.ARITHMETIC) after it; a [ -gt ] test bash cannot read (a number past 64 bits, or digits an English
// collation's [0-9] takes) is a failed lookup, as in bash, without bash's "integer expression expected" message.
internal static class RestReadsBehind
{
    private const int SECONDS_PER_MINUTE = 60;

    private const int BEHIND = 0;

    private const int NOT_BEHIND = 1;

    private const int LOOKUP_FAILED = 2;

    // pr_merge_state_stuck_behind "${item_id}" "${item_repo}" "${pr_merge_state}"
    public static async ValueTask<bool> StuckBehindAsync(RestRun run, CancellationToken cancellationToken)
    {
        byte[] file = run.SessionFile(".unknown_merge_state");

        if (!run.State.MergeState.AsSpan().SequenceEqual("UNKNOWN"u8))
        {
            run.RemoveQuietly(file);

            return false;
        }

        if (!await RecheckDueAsync(run: run, file: file, cancellationToken: cancellationToken))
        {
            return false;
        }

        int behind = BehindBase(run);

        if (behind == BEHIND)
        {
            run.RemoveQuietly(file);

            return true;
        }

        if (behind == NOT_BEHIND)
        {
            Save(run: run, file: file);
        }

        return false;
    }

    // [[ "${text}" =~ ^[0-9]+$ ]] in the child's locale; a non-ASCII text in a locale the tool does not know refuses
    // before the first write and is taken as the C locale takes it after
    public static bool IsDigits(RestRun run, byte[] text)
    {
        GitTextLocale? locale = StateTextLocales.From(
            ctype: Encoding.UTF8.GetString(run.Request.CharacterType.Span),
            collate: Encoding.UTF8.GetString(run.Request.Collation.Span)
        );

        try
        {
            return StateText.IsDigits(text: text, locale: locale, path: "a merge-state read");
        }
        catch (StateRefusedException) when (run.Wrote)
        {
            return StateText.IsDigits(text);
        }
        catch (StateRefusedException exception)
        {
            throw new RestRefusedException(message: exception.Message, innerException: exception);
        }
    }

    // pr_unknown_merge_state_recheck_due for an UNKNOWN merge state: no readable record, or one at least
    // UNKNOWN_MERGE_STATE_TIMEOUT_MINUTES old
    private static async ValueTask<bool> RecheckDueAsync(RestRun run, byte[] file, CancellationToken cancellationToken)
    {
        byte[] now = run.Now();
        byte[] saved = run.Tools.IsRegularFile(file)
            ? await run.CatAsync(path: file, cancellationToken: cancellationToken)
            : [];

        if (!IsDigits(run: run, text: saved))
        {
            return true;
        }

        long current = Value(run: run, text: now);
        long since = Value(run: run, text: saved);
        long minutes = unchecked(current - since) / SECONDS_PER_MINUTE;
        _ = PullRequestRead.Plain(text: run.Request.UnknownMergeStateMinutes.Span, value: out int timeout);

        return minutes >= timeout;
    }

    // A variable's value in $(( )): empty is 0, ASCII digits as bash reads them (octal after a leading 0); anything
    // else is bash's arithmetic error
    private static long Value(RestRun run, byte[] text)
    {
        if (text.Length == 0)
        {
            return 0;
        }

        if (BashArithmetic.TryValue(value: text, result: out long value))
        {
            return value;
        }

        if (!run.Wrote)
        {
            throw new RestRefusedException("an arithmetic error ends main in bash");
        }

        throw new RestDiedException(RestReadsDeaths.ARITHMETIC);
    }

    // pr_branch_behind_base "${repo_full}": BEHIND, NOT_BEHIND (also a fork's or a branch not named) or LOOKUP_FAILED
    private static int BehindBase(RestRun run)
    {
        ReadOnlyMemory<byte> headBranch = run.Read.Fields[RestFields.HEAD_BRANCH];
        ReadOnlyMemory<byte> baseBranch = run.Merge(RestFields.BASE_BRANCH);
        bool fork = run.Read.Fields[RestFields.CROSS_REPOSITORY].Span.SequenceEqual("true"u8);

        if (fork || baseBranch.IsEmpty || headBranch.IsEmpty)
        {
            return NOT_BEHIND;
        }

        (int status, byte[] behindBy) = run.GitHubRead([
            RestRun.Ascii("branch-behind-by"),
            RestRun.Ascii("--repo"),
            run.Request.Repository,
            RestRun.Ascii("--base"),
            baseBranch,
            RestRun.Ascii("--head"),
            headBranch,
        ]);

        long count = 0;
        bool read =
            status == 0
            && IsDigits(run: run, text: behindBy)
            && StateText.TryLegalNumber(text: behindBy, value: out count);

        return (read, count > 0) switch
        {
            (false, _) => LOOKUP_FAILED,
            (true, true) => BEHIND,
            _ => NOT_BEHIND,
        };
    }

    // save_pr_unknown_merge_state_since "${item_id}" "$(date +%s)"
    private static void Save(RestRun run, byte[] file)
    {
        byte[] now = run.Now();
        run.MakeSessionDirectory();
        run.WriteOrDie(path: file, content: [.. now, (byte)'\n'], reason: RestDeaths.MERGE_STATE_FILE);
    }
}
