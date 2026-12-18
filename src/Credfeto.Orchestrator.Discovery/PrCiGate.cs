using System;
using System.Runtime.Versioning;
using System.Text;
using Credfeto.Orchestrator.Predicates;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Discovery;

// The CI gate oneshot's main ran on a pull request before the tool decided it (slice 103 of ~110): whether
// pr_json_has_pending_ci_checks held for it and, when it did, what lib/fingerprints' ci_checks_timed_out made of the
// pull request's CI-pending state file. The answer is one word on a line:
//   clear            no CI check is pending (or the predicate fails on the pull request, which the shell read as not
//                    pending); main clears the state file and goes on
//   pending          a check is pending and the clock that file keeps has not run out (or there is no head commit
//                    to keep one for)
//   pending-restart  a check is pending and the clock starts again: the file is missing, not a regular file, empty,
//                    for another head commit, or its time is not a number bash reads; main writes the head commit and
//                    --now to it
//   timed-out        a check is pending and CI_CHECK_TIMEOUT_MINUTES have passed since the time in the file
public static class PrCiGate
{
    public const string CLEAR = "clear";
    public const string PENDING = "pending";
    public const string PENDING_RESTART = "pending-restart";
    public const string TIMED_OUT = "timed-out";

    private const long SECONDS_PER_MINUTE = 60;
    private const byte SPACE = (byte)' ';

    // The answer and a newline. <pr> is the pull request as the pr-has-pending-ci-checks predicate reads it; <headSha>
    // is pr_field head-sha's answer (empty for none); <now> is date +%s
    [SupportedOSPlatform("linux")]
    public static string Decide(string pr, string stateFile, string headSha, long now, long timeoutMinutes)
    {
        if (!PullRequestPredicates.HasPendingCiChecks(pr).Holds)
        {
            return CLEAR + "\n";
        }

        if (headSha.Length == 0)
        {
            return PENDING + "\n";
        }

        // load_pr_head_oid: $(cat file) when [ -f file ], else nothing
        byte[] saved = UnixFiles.IsRegularFileFollowingLinks(stateFile)
            ? StateText.CommandSubstitutionDroppingNul(content: UnixFiles.ReadAsCat(stateFile), droppedNul: out _)
            : [];

        return Clock(saved: saved, head: Encoding.UTF8.GetBytes(headSha), now: now, timeoutMinutes: timeoutMinutes)
            + "\n";
    }

    // ci_checks_timed_out from the saved "<oid> <timestamp>" on: the oid is everything before the first space
    // (${saved%% *}) and the timestamp everything after the last (${saved##* }), each the whole text when it holds no
    // space. bash's [[ =~ ^[0-9]+$ ]] and $(( )) are taken as the C locale takes them, and a timestamp bash's
    // arithmetic fails on (an 8 or 9 after a leading 0) starts the clock again: in bash that error ended oneshot's
    // whole main
    public static string Clock(ReadOnlySpan<byte> saved, ReadOnlySpan<byte> head, long now, long timeoutMinutes)
    {
        if (saved.IsEmpty)
        {
            return PENDING_RESTART;
        }

        int first = saved.IndexOf(SPACE);
        ReadOnlySpan<byte> oid = first < 0 ? saved : saved[..first];

        if (!oid.SequenceEqual(head))
        {
            return PENDING_RESTART;
        }

        int last = saved.LastIndexOf(SPACE);
        ReadOnlySpan<byte> timestamp = last < 0 ? saved : saved[(last + 1)..];

        if (!BashArithmetic.TryValue(value: timestamp, result: out long started))
        {
            return PENDING_RESTART;
        }

        long elapsedMinutes = unchecked(now - started) / SECONDS_PER_MINUTE;

        return elapsedMinutes >= timeoutMinutes ? TIMED_OUT : PENDING;
    }
}
