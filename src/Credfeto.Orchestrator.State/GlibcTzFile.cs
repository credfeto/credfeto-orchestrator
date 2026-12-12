using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Credfeto.Orchestrator.State;

// A TZif zone file as glibc 2.44 reads it (time/tzfile.c, __tzfile_read): the version 1 data, or for version 2 and
// later the 64-bit data after it and the POSIX TZ string footer that applies after the last transition. Anything
// glibc would give up on (a short or inconsistent file, a type index out of range, a bad dst flag) is null, as glibc
// then reads TZ as a POSIX string instead. Times are worked out as __tzfile_compute does.
public sealed class GlibcTzFile
{
    private const int HEADER_SIZE = 44;
    private const int VERSION_OFFSET = 4;
    private const int COUNTS_OFFSET = 20;
    private const int TYPE_SIZE = 6;
    private const int SHORT_WIDTH = 4;
    private const int LONG_WIDTH = 8;
    private const int LEAP_CHANGE_SIZE = 4;

    // Half a Gregorian year, glibc's guess of the spacing of transitions
    private const long HALF_YEAR = 15778476;
    private const int LINEAR_SEARCH = 10;

    private static ReadOnlySpan<byte> Magic => "TZif"u8;

    private GlibcTzFile(
        long[] transitions,
        byte[] typeIndexes,
        GlibcTzType[] types,
        (long Transition, long Change)[] leaps,
        byte[]? footer
    )
    {
        this.Transitions = transitions;
        this.TypeIndexes = typeIndexes;
        this.Types = types;
        this.Leaps = leaps;
        this.Footer = footer;
    }

    public long[] Transitions { get; }

    public byte[] TypeIndexes { get; }

    public GlibcTzType[] Types { get; }

    public (long Transition, long Change)[] Leaps { get; }

    // The POSIX TZ string after the last transition, up to its first NUL byte; null when the file has none
    public byte[]? Footer { get; }

    // rule_stdoff as __tzfile_read leaves it: the offset of the last transition to standard time (0 with none), or
    // the first type's with no transitions
    public long StandardOffset { get; private set; }

    // The offset __tzfile_read sets rule_dstoff to (the first type's, with no transitions), or null when it leaves
    // rule_dstoff as it was
    public long? DaylightOffset { get; private set; }

    // __tzfile_read over the file's bytes; null when glibc gives the file up
    public static GlibcTzFile? Read(ReadOnlySpan<byte> file)
    {
        if (!TryHeader(file: file, start: 0, out Counts counts))
        {
            return null;
        }

        int width = SHORT_WIDTH;
        int position = HEADER_SIZE;

        if (file[VERSION_OFFSET] != 0)
        {
            // The 64-bit data after the version 1 data
            width = LONG_WIDTH;
            long second = position + counts.SkipVersionOne;

            if (second > file.Length || !TryHeader(file: file, start: (int)second, out counts))
            {
                return null;
            }

            position = (int)second + HEADER_SIZE;
        }

        int footerLength = 0;

        if (width == LONG_WIDTH && !TryFooterLength(file: file, position: position, counts: counts, out footerLength))
        {
            return null;
        }

        return Body(file: file, position: position, width: width, counts: counts, footerLength: footerLength);
    }

    // __tzfile_default: the posixrules file's transitions moved for the standard and DST offsets TZ gave, and only
    // its two types (standard, then DST) with those offsets
    public GlibcTzFile WithDefaultRules(long standardOffset, long daylightOffset, long ruleDaylightOffset)
    {
        long[] transitions = [.. this.Transitions];
        byte[] indexes = [.. this.TypeIndexes];
        bool dst = false;

        for (int index = 0; index < transitions.Length; index++)
        {
            GlibcTzType type = this.Types[indexes[index]];
            indexes[index] = type.IsDst;

            if (type.IsGmt)
            {
                // A transition in UTC: nothing to correct
            }
            else if (dst && !type.IsStd)
            {
                transitions[index] += daylightOffset - ruleDaylightOffset;
            }
            else
            {
                transitions[index] += standardOffset - this.StandardOffset;
            }

            dst = type.IsDst != 0;
        }

        GlibcTzType[] types =
        [
            this.Types[0] with
            {
                Offset = (int)standardOffset,
                IsDst = 0,
            },
            this.Types[1] with
            {
                Offset = (int)daylightOffset,
                IsDst = 1,
            },
        ];

        return new(transitions: transitions, typeIndexes: indexes, types: types, leaps: this.Leaps, footer: this.Footer)
        {
            StandardOffset = standardOffset,
            DaylightOffset = daylightOffset,
        };
    }

    // __tzfile_compute for localtime: the type in force at the time (null when the footer's rules apply), and the leap
    // second correction and how many leap seconds the time is on
    public (GlibcTzType? Type, long LeapCorrection, int LeapHit) Compute(long time)
    {
        GlibcTzType? type = null;

        if (this.Transitions.Length == 0 || time < this.Transitions[0])
        {
            type = this.FirstStandardType();
        }
        else if (time >= this.Transitions[^1])
        {
            if (this.Footer is null)
            {
                type = this.LastType();
            }
        }
        else
        {
            type = this.Types[this.TypeIndexes[this.FindTransition(time) - 1]];
        }

        (long correction, int hit) = this.LeapSeconds(time);

        return (type, correction, hit);
    }

    // The type of the last transition, which applies after it when the footer cannot be used
    public GlibcTzType LastType()
    {
        return this.Types[this.TypeIndexes[^1]];
    }

    // Before the first transition: the first non-DST type, or the first type if all are DST
    private GlibcTzType FirstStandardType()
    {
        foreach (GlibcTzType type in this.Types)
        {
            if (type.IsDst == 0)
            {
                return type;
            }
        }

        return this.Types[0];
    }

    // The index of the first transition after the time (its guess from the last transition, then a linear or binary
    // search, as glibc does it, so an unsorted file is searched the same way)
    private int FindTransition(long time)
    {
        long[] transitions = this.Transitions;
        int count = transitions.Length;
        int low = 0;
        int high = count - 1;
        long guess = (transitions[^1] - time) / HALF_YEAR;

        if (guess < count)
        {
            int index = count - 1 - (int)guess;

            if (time < transitions[index])
            {
                if (index < LINEAR_SEARCH || time >= transitions[index - LINEAR_SEARCH])
                {
                    while (time < transitions[Checked(index - 1, count)])
                    {
                        index--;
                    }

                    return index;
                }

                high = index - LINEAR_SEARCH;
            }
            else
            {
                if (index + LINEAR_SEARCH >= count || time < transitions[index + LINEAR_SEARCH])
                {
                    while (time >= transitions[Checked(index, count)])
                    {
                        index++;
                    }

                    return index;
                }

                low = index + LINEAR_SEARCH;
            }
        }

        while (low + 1 < high)
        {
            int middle = (low + high) / 2;

            if (time < transitions[middle])
            {
                high = middle;
            }
            else
            {
                low = middle;
            }
        }

        return high;
    }

    private static int Checked(int index, int count)
    {
        return index >= 0 && index < count
            ? index
            : throw new StateRefusedException("the zone file's transitions are out of order, which glibc misreads");
    }

    // The leap second records: the correction of the last one at or before the time, and on the record's own second
    // how many leap seconds are inserted there
    private (long Correction, int Hit) LeapSeconds(long time)
    {
        int index = this.Leaps.Length;

        do
        {
            if (index-- == 0)
            {
                return (0, 0);
            }
        } while (time < this.Leaps[index].Transition);

        long correction = this.Leaps[index].Change;
        int hit = 0;

        if (time == this.Leaps[index].Transition && correction > (index == 0 ? 0 : this.Leaps[index - 1].Change))
        {
            hit = 1;

            while (
                index > 0
                && this.Leaps[index].Transition == this.Leaps[index - 1].Transition + 1
                && this.Leaps[index].Change == this.Leaps[index - 1].Change + 1
            )
            {
                hit++;
                index--;
            }
        }

        return (correction, hit);
    }

    private static bool TryHeader(ReadOnlySpan<byte> file, int start, out Counts counts)
    {
        counts = default;

        if (start < 0 || file.Length - start < HEADER_SIZE || !file.Slice(start: start, length: 4).SequenceEqual(Magic))
        {
            return false;
        }

        ReadOnlySpan<byte> values = file.Slice(start: start + COUNTS_OFFSET, length: 6 * 4);
        long[] decoded = new long[6];

        for (int index = 0; index < decoded.Length; index++)
        {
            decoded[index] = BinaryPrimitives.ReadInt32BigEndian(values.Slice(start: index * 4, length: 4));

            if (decoded[index] < 0)
            {
                throw new StateRefusedException("the zone file has a negative count, which glibc reads as huge");
            }
        }

        counts = new(
            IsGmt: decoded[0],
            IsStd: decoded[1],
            Leaps: decoded[2],
            Transitions: decoded[3],
            Types: decoded[4],
            Characters: decoded[5]
        );

        return counts.IsStd <= counts.Types && counts.IsGmt <= counts.Types;
    }

    // The footer's length as glibc works it out from the file's size (tzspec_len), or false when glibc gives up
    private static bool TryFooterLength(ReadOnlySpan<byte> file, int position, Counts counts, out int length)
    {
        length = 0;
        long remaining = file.Length - (long)position;
        long data = counts.Transitions * (LONG_WIDTH + 1) + counts.Types * TYPE_SIZE + counts.Characters;

        if (remaining < data)
        {
            return false;
        }

        long footer = remaining - data;

        if (footer < counts.Leaps * (LONG_WIDTH + LEAP_CHANGE_SIZE))
        {
            return false;
        }

        footer -= counts.Leaps * (LONG_WIDTH + LEAP_CHANGE_SIZE);

        if (footer < counts.IsStd)
        {
            return false;
        }

        footer -= counts.IsStd;

        if (footer == 0 || footer - 1 < counts.IsGmt)
        {
            return false;
        }

        footer -= counts.IsGmt + 1;
        length = (int)footer;

        return footer != 0;
    }

    private static GlibcTzFile? Body(ReadOnlySpan<byte> file, int position, int width, Counts counts, int footerLength)
    {
        Reader reader = new(position);

        if (
            !reader.TryTake(file: file, count: counts.Transitions * width, out ReadOnlySpan<byte> times)
            || !reader.TryTake(file: file, count: counts.Transitions, out ReadOnlySpan<byte> indexes)
        )
        {
            return null;
        }

        byte[] typeIndexes = indexes.ToArray();
        long[] transitions = Times(times: times, width: width);

        if (Array.Exists(array: typeIndexes, match: index => index >= counts.Types))
        {
            return null;
        }

        if (!TryTypes(file: file, reader: reader, counts: counts, out GlibcTzType[] types))
        {
            return null;
        }

        if (
            !TryLeaps(
                file: file,
                reader: reader,
                counts: counts,
                width: width,
                out (long Transition, long Change)[] leaps
            )
        )
        {
            return null;
        }

        if (
            !TryFlags(file: file, reader: reader, count: counts.IsStd, types: types, standard: true)
            || !TryFlags(file: file, reader: reader, count: counts.IsGmt, types: types, standard: false)
        )
        {
            return null;
        }

        if (types.Length == 0)
        {
            throw new StateRefusedException("the zone file has no time types, which glibc reads out of bounds");
        }

        GlibcTzFile zone = new(
            transitions: transitions,
            typeIndexes: typeIndexes,
            types: types,
            leaps: leaps,
            footer: width == LONG_WIDTH ? ReadFooter(file: file, reader: reader, length: footerLength) : null
        );
        zone.SetRuleOffsets();

        return zone;
    }

    private static long[] Times(ReadOnlySpan<byte> times, int width)
    {
        long[] transitions = new long[times.Length / width];

        for (int index = 0; index < transitions.Length; index++)
        {
            ReadOnlySpan<byte> time = times.Slice(start: index * width, length: width);
            transitions[index] =
                width == LONG_WIDTH
                    ? BinaryPrimitives.ReadInt64BigEndian(time)
                    : BinaryPrimitives.ReadInt32BigEndian(time);
        }

        return transitions;
    }

    // The types: a 4-byte offset, the DST flag (0 or 1) and the name's index (at most the names' length)
    private static bool TryTypes(ReadOnlySpan<byte> file, Reader reader, Counts counts, out GlibcTzType[] types)
    {
        types = new GlibcTzType[counts.Types];

        for (int index = 0; index < types.Length; index++)
        {
            if (!reader.TryTake(file: file, count: TYPE_SIZE, out ReadOnlySpan<byte> type))
            {
                // glibc reads the offset with fread, then the flag and index with getc: a file cut short gives up
                return false;
            }

            if (type[4] > 1 || type[5] > counts.Characters)
            {
                return false;
            }

            types[index] = new(
                Offset: BinaryPrimitives.ReadInt32BigEndian(type),
                IsDst: type[4],
                IsStd: false,
                IsGmt: false
            );
        }

        return reader.TryTake(file: file, count: counts.Characters, out _);
    }

    private static bool TryLeaps(
        ReadOnlySpan<byte> file,
        Reader reader,
        Counts counts,
        int width,
        out (long Transition, long Change)[] leaps
    )
    {
        leaps = new (long Transition, long Change)[counts.Leaps];

        for (int index = 0; index < leaps.Length; index++)
        {
            if (
                !reader.TryTake(file: file, count: width, out ReadOnlySpan<byte> time)
                || !reader.TryTake(file: file, count: LEAP_CHANGE_SIZE, out ReadOnlySpan<byte> change)
            )
            {
                return false;
            }

            long transition =
                width == LONG_WIDTH
                    ? BinaryPrimitives.ReadInt64BigEndian(time)
                    : BinaryPrimitives.ReadInt32BigEndian(time);
            leaps[index] = (transition, BinaryPrimitives.ReadInt32BigEndian(change));
        }

        return true;
    }

    private static bool TryFlags(ReadOnlySpan<byte> file, Reader reader, long count, GlibcTzType[] types, bool standard)
    {
        for (int index = 0; index < count; index++)
        {
            if (!reader.TryTake(file: file, count: 1, out ReadOnlySpan<byte> flag))
            {
                return false;
            }

            types[index] = standard
                ? types[index] with
                {
                    IsStd = flag[0] != 0,
                }
                : types[index] with
                {
                    IsGmt = flag[0] != 0,
                };
        }

        return true;
    }

    // The footer: a newline, then the TZ string up to the file's last byte (which glibc overwrites with a NUL), read
    // as a C string; none when the newline is missing or the string is empty
    private static byte[]? ReadFooter(ReadOnlySpan<byte> file, Reader reader, int length)
    {
        if (!reader.TryTake(file: file, count: 1, out ReadOnlySpan<byte> newline) || newline[0] != '\n')
        {
            return null;
        }

        if (!reader.TryTake(file: file, count: length - 1, out ReadOnlySpan<byte> text))
        {
            return null;
        }

        int end = text.IndexOf((byte)0);
        ReadOnlySpan<byte> footer = end < 0 ? text : text[..end];

        return footer.IsEmpty ? null : footer.ToArray();
    }

    // rule_stdoff and rule_dstoff as __tzfile_read sets them
    private void SetRuleOffsets()
    {
        if (this.Transitions.Length == 0)
        {
            this.StandardOffset = this.Types[0].Offset;
            this.DaylightOffset = this.Types[0].Offset;

            return;
        }

        this.StandardOffset = 0;

        for (int index = this.Transitions.Length - 1; index >= 0; index--)
        {
            GlibcTzType type = this.Types[this.TypeIndexes[index]];

            if (type.IsDst == 0)
            {
                this.StandardOffset = type.Offset;

                break;
            }
        }
    }

    [DebuggerDisplay("Transitions={Transitions}, Types={Types}")]
    [StructLayout(LayoutKind.Auto)]
    private readonly record struct Counts(
        long IsGmt,
        long IsStd,
        long Leaps,
        long Transitions,
        long Types,
        long Characters
    )
    {
        // The version 1 data a version 2 file starts with, which glibc skips
        public long SkipVersionOne =>
            this.Transitions * (SHORT_WIDTH + 1)
            + this.Types * TYPE_SIZE
            + this.Characters
            + this.Leaps * (SHORT_WIDTH + LEAP_CHANGE_SIZE)
            + this.IsStd
            + this.IsGmt;
    }

    // fread over the file's bytes: false when fewer are left than asked for
    private sealed class Reader
    {
        public Reader(int position)
        {
            this.Position = position;
        }

        private int Position { get; set; }

        public bool TryTake(ReadOnlySpan<byte> file, long count, out ReadOnlySpan<byte> taken)
        {
            taken = [];

            if (count < 0 || file.Length - (long)this.Position < count)
            {
                return false;
            }

            taken = file.Slice(start: this.Position, length: (int)count);
            this.Position += (int)count;

            return true;
        }
    }
}
