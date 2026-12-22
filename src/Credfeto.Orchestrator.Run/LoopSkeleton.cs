using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// oneshot's per-item loop driven by the tool's run (slice 118 of ~123 of #252): before each item the child oneshot asks
// with the fields "next" and the index of the item it would run next (from 0), each ended by a NUL; the answer is
// "item" and the index of the next item in the work queue's order, or, once every item has been given, "end". The
// child takes only the item it would run next itself, or the end once it has run every item (lib/pinned-exec's
// run_loop_next_item), and finishes the loop itself on any other answer. With a pull request reader (--pr-read, slice
// 119 of ~126) the child may also ask for the pull request read of the item it is running: the fields "pr", the item's
// index (the one given last), the request's twelve values (PullRequestReadRequest: the number, repository, login,
// retry count and delay, command, MCP URL, "set" or nothing and PATH, "set" or nothing and HOME, and the count of
// environment entries) and that many entries, each ended by a NUL; the answer is the reader's (PullRequestRead), or
// "refused" for an index that is not the item given last. Take returns the answers to every whole request in what the
// child wrote, or null once the child wrote anything that is not a request: the run then stops answering.
public sealed class LoopSkeleton
{
    // The most digits an index in a request may have, as the work queue's counts
    private const int MAX_INDEX_DIGITS = 9;

    // The fields of a pull request read request after "pr" and the index, and the most digits its entry count and the
    // most bytes it may have
    private const int READ_FIELDS = 12;

    private const int MAX_ENTRY_DIGITS = 6;

    private const int MAX_REQUEST_BYTES = 16 * 1024 * 1024;

    // Where the set marks and values of PATH and HOME are among the values after the index
    private const int PATH_SET = 7;

    private const int PATH_VALUE = 8;

    private const int HOME_SET = 9;

    private const int HOME_VALUE = 10;

    private static readonly byte[] Next = "next"u8.ToArray();

    private static readonly byte[] Read = "pr"u8.ToArray();

    private readonly int _count;
    private readonly List<byte> _pending = [];
    private readonly PullRequestRead? _reader;
    private bool _stopped;

    public LoopSkeleton(int count, PullRequestRead? reader = null)
    {
        this._count = count;
        this._reader = reader;
    }

    // How many items have been given
    public int Given { get; private set; }

    // The child oneshot's pid, in whose working directory a pull request read's commands run
    public int Child { get; set; }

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
            return this._pending.Count <= Next.Length ? 0 : null;
        }

        if (first == Read.Length && this.PendingStartsWith(Read))
        {
            return this.TakeRead(answers);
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

    // A pull request read request at the start of what is pending: the bytes it used (0 when it is not whole yet), or
    // null when it is not one, or the run has no reader
    private int? TakeRead(List<byte> answers)
    {
        if (this._reader is null)
        {
            return null;
        }

        List<byte[]> fields = [];
        int at = Read.Length + 1;
        int? entries = null;

        while (entries is null || fields.Count < 1 + READ_FIELDS + entries.Value)
        {
            int end = this._pending.IndexOf(item: 0, index: at);

            if (end < 0)
            {
                return this._pending.Count <= MAX_REQUEST_BYTES ? 0 : null;
            }

            fields.Add([.. this._pending.GetRange(index: at, count: end - at)]);
            at = end + 1;

            if (fields.Count == 1 + READ_FIELDS)
            {
                entries = Digits(field: fields[^1], most: MAX_ENTRY_DIGITS);

                if (entries is null)
                {
                    return null;
                }
            }
        }

        PullRequestReadRequest? request = Request(fields);

        if (request is null)
        {
            return null;
        }

        answers.AddRange(
            this.Given > 0 && request.Index == this.Given - 1
                ? this._reader.Read(request: request, child: this.Child)
                : PullRequestRead.RefusedAnswer
        );

        return at;
    }

    // The request in the fields after "pr" (the index first), or null when the index or a set mark is not one
    private static PullRequestReadRequest? Request(List<byte[]> fields)
    {
        int? index = Digits(field: fields[0], most: MAX_INDEX_DIGITS);

        if (index is null || !Mark(fields[1 + PATH_SET]) || !Mark(fields[1 + HOME_SET]))
        {
            return null;
        }

        return new(
            Index: index.Value,
            Number: fields[1],
            Repository: fields[2],
            Login: fields[3],
            Attempts: fields[4],
            Delay: fields[5],
            Command: fields[6],
            McpUrl: fields[7],
            Path: Optional(set: fields[1 + PATH_SET], value: fields[1 + PATH_VALUE]),
            Home: Optional(set: fields[1 + HOME_SET], value: fields[1 + HOME_VALUE]),
            Environment: [.. fields.Skip(1 + READ_FIELDS).Select(static entry => (ReadOnlyMemory<byte>)entry)]
        );
    }

    // "set" or nothing
    private static bool Mark(byte[] set)
    {
        return set.Length == 0 || set.AsSpan().SequenceEqual("set"u8);
    }

    // null for unset (an if, not ?:, whose null would convert through byte[] to an empty value)
    private static ReadOnlyMemory<byte>? Optional(byte[] set, byte[] value)
    {
        if (set.Length == 0)
        {
            return null;
        }

        return value;
    }

    // 1 to most ASCII digits, as a number, else null
    private static int? Digits(byte[] field, int most)
    {
        if (field.Length == 0 || field.Length > most)
        {
            return null;
        }

        int value = 0;

        foreach (byte digit in field)
        {
            if (digit is < (byte)'0' or > (byte)'9')
            {
                return null;
            }

            value = value * 10 + digit - '0';
        }

        return value;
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
