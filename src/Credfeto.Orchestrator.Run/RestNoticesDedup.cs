using System;
using System.Globalization;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// _discord_dedup_allowed <state_file> <now> for RestNotices (slice 124 of ~128 of #252), as NoticeDedup decides it
internal static class RestNoticesDedup
{
    // The died reason when bash's arithmetic failed on a recorded time: main ended there in bash
    public const string ENDED = "notice-dedup";

    // Whether the notice may be sent: no send recorded within the hour. A recorded time bash's arithmetic fails on
    // ended main in bash: refused before the first write, else bash's death (RestDiedException, ENDED)
    public static bool Allowed(RestRun run, byte[] stateFile, byte[] now)
    {
        bool regular = run.Tools.IsRegularFile(stateFile);
        byte[] line = regular ? run.Tools.ReadFirstLine(stateFile) ?? [] : [];
        NoticeDecision decision = NoticeDedup.Decide(isRegularFile: regular, firstLine: line, now: Seconds(now));

        if (decision != NoticeDecision.Ended)
        {
            return decision == NoticeDecision.Send;
        }

        if (!run.Wrote)
        {
            throw new RestRefusedException("a recorded notice time bash's arithmetic fails on");
        }

        throw new RestDiedException(ENDED);
    }

    // $(date +%s) as bash's $(( )) reads it: empty is 0
    private static long Seconds(byte[] now)
    {
        return long.TryParse(
            s: Encoding.ASCII.GetString(now),
            style: NumberStyles.None,
            provider: CultureInfo.InvariantCulture,
            result: out long seconds
        )
            ? seconds
            : 0;
    }
}
