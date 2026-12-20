using System;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// lib/discord's _discord_dedup_allowed, which a notice asks before sending: allowed unless the state file records a
// send within the last hour. The file is taken when [ -f ] takes it; `read -r last_sent` takes its first line, every
// NUL dropped and the white space at either end stripped. A time that is not ASCII digits allows the send: bash's
// [[ =~ ^[0-9]+$ ]] is taken as the C locale takes it (an English collation's [0-9] also takes other digits, which
// bash's arithmetic then failed on). An ASCII time bash's $(( )) fails on (an 8 or 9 after a leading 0) ended
// oneshot's whole main in bash: no send, and the run ends as the stale check ends it.
public static class NoticeDedup
{
    private const long WINDOW_SECONDS = 3600;

    public static NoticeDecision Decide(bool isRegularFile, ReadOnlySpan<byte> firstLine, long now)
    {
        if (!isRegularFile)
        {
            return NoticeDecision.Send;
        }

        ReadOnlySpan<byte> time = Trim(Without(firstLine, nul: 0));

        if (time.IsEmpty || !IsAsciiDigits(time))
        {
            return NoticeDecision.Send;
        }

        if (!BashArithmetic.TryValue(value: time, result: out long lastSent))
        {
            return NoticeDecision.Ended;
        }

        long elapsed = unchecked(now - lastSent);

        return elapsed < WINDOW_SECONDS ? NoticeDecision.Suppressed : NoticeDecision.Send;
    }

    private static ReadOnlySpan<byte> Without(ReadOnlySpan<byte> line, byte nul)
    {
        if (!line.Contains(nul))
        {
            return line;
        }

        byte[] kept = new byte[line.Length];
        int length = 0;

        foreach (byte b in line)
        {
            if (b != nul)
            {
                kept[length++] = b;
            }
        }

        return kept.AsSpan(start: 0, length: length);
    }

    // IFS white space: space, tab and newline
    private static ReadOnlySpan<byte> Trim(ReadOnlySpan<byte> text)
    {
        return text.Trim(" \t\n"u8);
    }

    private static bool IsAsciiDigits(ReadOnlySpan<byte> text)
    {
        return !text.ContainsAnyExceptInRange(lowInclusive: (byte)'0', highInclusive: (byte)'9');
    }
}
