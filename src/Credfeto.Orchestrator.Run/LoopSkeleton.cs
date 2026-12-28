using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// oneshot's per-item loop driven by the tool's run (slice 118 of ~123 of #252): before each item the child oneshot asks
// with the fields "next" and the index of the item it would run next (from 0), each ended by a NUL; the answer is
// "item" and the index of the next item in the work queue's order, or, once every item has been given, "end". The
// child takes only the item it would run next itself, or the end once it has run every item (lib/pinned-exec's
// run_loop_next_item), and finishes the loop itself on any other answer. Take returns the answers to every whole
// request in what the child wrote, or null once the child wrote anything that is not a request: the run then stops
// answering. The pull-request steps the child once asked for over this channel (slices 119 to 124) are oneshot's own
// direct run pr-path since slice 127 of 128.
public sealed class LoopSkeleton
{
    // The most digits an index in a request may have, as the work queue's counts
    private const int MAX_INDEX_DIGITS = 9;

    private static readonly byte[] Next = "next"u8.ToArray();

    private readonly int _count;
    private readonly List<byte> _pending = [];
    private bool _stopped;

    public LoopSkeleton(int count)
    {
        this._count = count;
    }

    // How many items have been given
    public int Given { get; private set; }

    public byte[]? Take(ReadOnlySpan<byte> written)
    {
        if (this._stopped)
        {
            return null;
        }

        this._pending.AddRange(written);
        List<byte> answers = [];

        while (true)
        {
            int? used = this.TakeOne(answers);

            if (used is null)
            {
                this._stopped = true;

                return null;
            }

            if (used.Value == 0)
            {
                return [.. answers];
            }

            this._pending.RemoveRange(index: 0, count: used.Value);
        }
    }

    // Answers the request at the start of what is pending: the bytes it used (0 when it is not whole yet), or null when
    // it is not a request
    private int? TakeOne(List<byte> answers)
    {
        int first = this._pending.IndexOf(0);

        if (first < 0)
        {
            return this.PendingIsPrefixOf(Next) ? 0 : null;
        }

        if (first != Next.Length || !this.PendingStartsWith(Next))
        {
            return null;
        }

        int second = this._pending.IndexOf(item: 0, index: first + 1);

        if (second < 0)
        {
            return this._pending.Count - (first + 1) <= MAX_INDEX_DIGITS ? 0 : null;
        }

        int digits = second - (first + 1);

        if (digits is 0 or > MAX_INDEX_DIGITS || !this.AllDigits(from: first + 1, count: digits))
        {
            return null;
        }

        answers.AddRange(this.Answer());

        return second + 1;
    }

    private byte[] Answer()
    {
        if (this.Given >= this._count)
        {
            return "end\0"u8.ToArray();
        }

        string index = this.Given.ToString(CultureInfo.InvariantCulture);
        ++this.Given;

        return Encoding.ASCII.GetBytes("item\0" + index + "\0");
    }

    private bool PendingIsPrefixOf(byte[] kind)
    {
        return this._pending.Count <= kind.Length && this.PendingStartsWith(kind[..this._pending.Count]);
    }

    private bool PendingStartsWith(byte[] prefix)
    {
        for (int i = 0; i < prefix.Length; ++i)
        {
            if (this._pending[i] != prefix[i])
            {
                return false;
            }
        }

        return true;
    }

    private bool AllDigits(int from, int count)
    {
        for (int i = from; i < from + count; ++i)
        {
            if (this._pending[i] is < (byte)'0' or > (byte)'9')
            {
                return false;
            }
        }

        return true;
    }
}
